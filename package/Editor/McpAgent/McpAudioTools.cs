using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;

namespace UnityMcpAgent.Editor
{
    public static class McpAudioTools
    {
        private const string DefaultAudioRootName = "MCP_AudioRoot";

        [AiTool("AudioClip, AudioMixer, AudioMixerGroup 에셋을 compact JSON으로 조회합니다. 사운드/BGM 배치 전에 사용하세요.", "inspect_audio_assets")]
        public static string InspectAudioAssets(string nameFilter = "", string pathContains = "", int maxResults = 80, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 500);
            var clips = FindAssets("t:AudioClip", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeAudioClip(path, compact))
                .ToArray();

            var mixers = FindAssets("t:AudioMixer", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeAudioMixer(path, compact))
                .ToArray();

            var mixerGroups = FindAudioMixerGroups(pathContains, nameFilter, maxResults)
                .Select(group => DescribeAudioMixerGroup(group, compact))
                .ToArray();

            return new JObject
            {
                ["audioClips"] = new JArray(clips),
                ["audioMixers"] = new JArray(mixers),
                ["audioMixerGroups"] = new JArray(mixerGroups),
                ["guidance"] = "Use AudioSource tools with dryRun=true first. Use spatialBlend=0 for BGM and 1 for 3D positional SFX."
            }.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("현재 씬의 AudioSource 목록과 clip/volume/loop/spatialBlend/mixer routing을 조회합니다.", "inspect_audio_sources")]
        public static string InspectAudioSources(string nameFilter = "", int targetInstanceId = 0, int maxResults = 80, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 500);
            IEnumerable<AudioSource> sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include);

            if (targetInstanceId != 0)
            {
                UnityEngine.Object target = EditorUtility.InstanceIDToObject(targetInstanceId);
                AudioSource source = target as AudioSource;
                GameObject go = target as GameObject;
                sources = source != null
                    ? new[] { source }
                    : go != null
                        ? go.GetComponentsInChildren<AudioSource>(true)
                        : Array.Empty<AudioSource>();
            }

            var items = sources
                .Where(source => MatchesName(source.gameObject, nameFilter))
                .Take(maxResults)
                .Select(source => DescribeAudioSource(source, compact))
                .ToArray();

            return new JObject
            {
                ["returnedCount"] = items.Length,
                ["audioSources"] = new JArray(items),
                ["guidance"] = "For BGM prefer spatialBlend=0 and loop=true. For world SFX prefer spatialBlend=1 with tuned min/max distance."
            }.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("특정 GameObject에 AudioSource를 추가하거나 갱신합니다. 기본 dryRun=true입니다.", "upsert_audio_source")]
        public static string UpsertAudioSource(int targetInstanceId = 0, string targetName = "", string sourceName = "", string clipPath = "", string mixerGroupPath = "", string mixerGroupName = "", float volume = 1f, bool loop = false, bool playOnAwake = false, float spatialBlend = 0f, float minDistance = 1f, float maxDistance = 500f, bool dryRun = true, bool saveScene = false)
        {
            GameObject target = ResolveTarget(targetInstanceId, targetName);
            if (target == null)
            {
                return JsonError("Target GameObject not found. Pass targetInstanceId from inspect/get_scene_hierarchy, or targetName.");
            }

            AudioSource existing = string.IsNullOrWhiteSpace(sourceName)
                ? target.GetComponent<AudioSource>()
                : target.GetComponents<AudioSource>().FirstOrDefault(source => string.Equals(source.name, sourceName, StringComparison.Ordinal));

            var plan = BuildAudioSourcePlan(
                existing == null ? "create" : "update",
                target,
                sourceName,
                clipPath,
                mixerGroupPath,
                mixerGroupName,
                volume,
                loop,
                playOnAwake,
                spatialBlend,
                minDistance,
                maxDistance,
                dryRun);

            if (dryRun)
            {
                return plan.ToString(Formatting.None);
            }

            AudioSource sourceToEdit = existing ?? target.AddComponent<AudioSource>();
            Undo.RecordObject(sourceToEdit, "Upsert MCP AudioSource");
            ApplyAudioSourceSpec(sourceToEdit, sourceName, clipPath, mixerGroupPath, mixerGroupName, volume, loop, playOnAwake, spatialBlend, minDistance, maxDistance);
            EditorUtility.SetDirty(sourceToEdit);
            EditorSceneManager.MarkSceneDirty(target.scene);

            if (saveScene)
            {
                EditorSceneManager.SaveScene(target.scene);
            }

            plan["audioSource"] = DescribeAudioSource(sourceToEdit, true);
            return plan.ToString(Formatting.None);
        }

        [AiTool("특정 위치에 3D 사운드 emitter GameObject를 생성하거나 갱신합니다. 기본 dryRun=true입니다.", "create_audio_emitter")]
        public static string CreateAudioEmitter(string emitterName, string clipPath = "", string positionJson = "", string parentName = DefaultAudioRootName, string mixerGroupPath = "", string mixerGroupName = "", float volume = 1f, bool loop = false, bool playOnAwake = true, float spatialBlend = 1f, float minDistance = 1f, float maxDistance = 30f, bool dryRun = true, bool saveScene = false)
        {
            if (string.IsNullOrWhiteSpace(emitterName))
            {
                return JsonError("emitterName is required.");
            }

            Vector3 position = ParseOptionalVector(positionJson, Vector3.zero);
            var plan = BuildAudioSourcePlan("create_or_update_emitter", null, emitterName, clipPath, mixerGroupPath, mixerGroupName, volume, loop, playOnAwake, spatialBlend, minDistance, maxDistance, dryRun);
            plan["position"] = Vector3ToJson(position);
            plan["parentName"] = parentName;

            if (dryRun)
            {
                return plan.ToString(Formatting.None);
            }

            GameObject emitter = GameObject.Find(emitterName);
            if (emitter == null)
            {
                emitter = new GameObject(emitterName);
                Undo.RegisterCreatedObjectUndo(emitter, "Create MCP audio emitter");
            }

            ApplyParent(emitter.transform, parentName);
            Undo.RecordObject(emitter.transform, "Place MCP audio emitter");
            emitter.transform.position = position;

            AudioSource source = emitter.GetComponent<AudioSource>() ?? emitter.AddComponent<AudioSource>();
            Undo.RecordObject(source, "Configure MCP audio emitter");
            ApplyAudioSourceSpec(source, emitterName, clipPath, mixerGroupPath, mixerGroupName, volume, loop, playOnAwake, spatialBlend, minDistance, maxDistance);
            EditorUtility.SetDirty(source);
            EditorSceneManager.MarkSceneDirty(emitter.scene);

            if (saveScene)
            {
                EditorSceneManager.SaveScene(emitter.scene);
            }

            plan["audioSource"] = DescribeAudioSource(source, true);
            return plan.ToString(Formatting.None);
        }

        [AiTool("씬에 배경음악 AudioSource를 생성하거나 갱신합니다. 기본 dryRun=true, spatialBlend=0, loop=true입니다.", "assign_background_music")]
        public static string AssignBackgroundMusic(string clipPath, string sourceName = "MCP_BackgroundMusic", string mixerGroupPath = "", string mixerGroupName = "", float volume = 0.6f, bool loop = true, bool playOnAwake = true, bool dryRun = true, bool saveScene = false)
        {
            return CreateAudioEmitter(
                sourceName,
                clipPath,
                "{}",
                DefaultAudioRootName,
                mixerGroupPath,
                mixerGroupName,
                volume,
                loop,
                playOnAwake,
                0f,
                1f,
                500f,
                dryRun,
                saveScene);
        }

        private static JObject BuildAudioSourcePlan(string action, GameObject target, string sourceName, string clipPath, string mixerGroupPath, string mixerGroupName, float volume, bool loop, bool playOnAwake, float spatialBlend, float minDistance, float maxDistance, bool dryRun)
        {
            return new JObject
            {
                ["action"] = action,
                ["dryRun"] = dryRun,
                ["target"] = target != null ? DescribeObject(target) : null,
                ["sourceName"] = sourceName ?? "",
                ["clipPath"] = clipPath ?? "",
                ["clipFound"] = string.IsNullOrWhiteSpace(clipPath) || LoadAudioClip(clipPath) != null,
                ["mixerGroupPath"] = mixerGroupPath ?? "",
                ["mixerGroupName"] = mixerGroupName ?? "",
                ["mixerGroupFound"] = string.IsNullOrWhiteSpace(mixerGroupPath) || LoadAudioMixerGroup(mixerGroupPath, mixerGroupName) != null,
                ["volume"] = Round(volume),
                ["loop"] = loop,
                ["playOnAwake"] = playOnAwake,
                ["spatialBlend"] = Round(Mathf.Clamp01(spatialBlend)),
                ["minDistance"] = Round(Mathf.Max(0f, minDistance)),
                ["maxDistance"] = Round(Mathf.Max(minDistance, maxDistance))
            };
        }

        private static void ApplyAudioSourceSpec(AudioSource source, string sourceName, string clipPath, string mixerGroupPath, string mixerGroupName, float volume, bool loop, bool playOnAwake, float spatialBlend, float minDistance, float maxDistance)
        {
            if (!string.IsNullOrWhiteSpace(sourceName))
            {
                source.name = sourceName;
            }

            AudioClip clip = LoadAudioClip(clipPath);
            if (clip != null)
            {
                source.clip = clip;
            }

            AudioMixerGroup group = LoadAudioMixerGroup(mixerGroupPath, mixerGroupName);
            if (group != null)
            {
                source.outputAudioMixerGroup = group;
            }

            source.volume = Mathf.Clamp01(volume);
            source.loop = loop;
            source.playOnAwake = playOnAwake;
            source.spatialBlend = Mathf.Clamp01(spatialBlend);
            source.minDistance = Mathf.Max(0f, minDistance);
            source.maxDistance = Mathf.Max(source.minDistance, maxDistance);
        }

        private static JObject DescribeAudioClip(string path, bool compact)
        {
            AudioClip clip = LoadAudioClip(path);
            var obj = DescribeAsset(path, compact);
            if (clip != null)
            {
                obj["length"] = Round(clip.length);
                obj["channels"] = clip.channels;
                obj["frequency"] = clip.frequency;
                obj["samples"] = clip.samples;
            }

            if (!compact)
            {
                AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer != null)
                {
                    AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                    obj["loadType"] = settings.loadType.ToString();
                    obj["compressionFormat"] = settings.compressionFormat.ToString();
                    obj["quality"] = Round(settings.quality);
                    obj["preloadAudioData"] = importer.preloadAudioData;
                }
            }

            return obj;
        }

        private static JObject DescribeAudioMixer(string path, bool compact)
        {
            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(path);
            var obj = DescribeAsset(path, compact);
            if (mixer != null && !compact)
            {
                obj["groupCount"] = mixer.FindMatchingGroups("").Length;
                obj["groups"] = new JArray(mixer.FindMatchingGroups("").Select(group => group.name));
            }
            return obj;
        }

        private static JObject DescribeAudioMixerGroup(AudioMixerGroup group, bool compact)
        {
            string path = AssetDatabase.GetAssetPath(group);
            var obj = new JObject
            {
                ["name"] = group.name,
                ["path"] = path,
                ["mixer"] = group.audioMixer != null ? group.audioMixer.name : ""
            };
            if (!compact)
            {
                obj["mixerPath"] = group.audioMixer != null ? AssetDatabase.GetAssetPath(group.audioMixer) : "";
            }
            return obj;
        }

        private static JObject DescribeAudioSource(AudioSource source, bool compact)
        {
            var obj = DescribeObject(source.gameObject);
            obj["sourceName"] = source.name;
            obj["clip"] = source.clip != null ? source.clip.name : "";
            obj["clipPath"] = source.clip != null ? AssetDatabase.GetAssetPath(source.clip) : "";
            obj["volume"] = Round(source.volume);
            obj["loop"] = source.loop;
            obj["playOnAwake"] = source.playOnAwake;
            obj["spatialBlend"] = Round(source.spatialBlend);
            obj["minDistance"] = Round(source.minDistance);
            obj["maxDistance"] = Round(source.maxDistance);
            obj["mixerGroup"] = source.outputAudioMixerGroup != null ? source.outputAudioMixerGroup.name : "";
            if (!compact)
            {
                obj["mute"] = source.mute;
                obj["bypassEffects"] = source.bypassEffects;
                obj["priority"] = source.priority;
                obj["dopplerLevel"] = Round(source.dopplerLevel);
                obj["rolloffMode"] = source.rolloffMode.ToString();
            }
            return obj;
        }

        private static List<string> FindAssets(string filter, string pathContains, int maxResults)
        {
            var paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets(filter))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrWhiteSpace(pathContains) &&
                    path.IndexOf(pathContains, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                paths.Add(path);
                if (paths.Count >= maxResults)
                {
                    break;
                }
            }
            return paths;
        }

        private static IEnumerable<AudioMixerGroup> FindAudioMixerGroups(string pathContains, string nameFilter, int maxResults)
        {
            return FindAssets("t:AudioMixer", pathContains, maxResults)
                .SelectMany(path =>
                {
                    AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(path);
                    return mixer != null ? mixer.FindMatchingGroups("") : Array.Empty<AudioMixerGroup>();
                })
                .Where(group => MatchesText(group.name, nameFilter) || MatchesText(AssetDatabase.GetAssetPath(group), nameFilter))
                .Take(maxResults);
        }

        private static GameObject ResolveTarget(int targetInstanceId, string targetName)
        {
            if (targetInstanceId != 0)
            {
                UnityEngine.Object target = EditorUtility.InstanceIDToObject(targetInstanceId);
                if (target is GameObject go)
                {
                    return go;
                }
                if (target is Component component)
                {
                    return component.gameObject;
                }
            }

            return string.IsNullOrWhiteSpace(targetName) ? null : GameObject.Find(targetName);
        }

        private static AudioClip LoadAudioClip(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? null : AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        private static AudioMixerGroup LoadAudioMixerGroup(string path, string groupName)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            AudioMixerGroup directGroup = AssetDatabase.LoadAssetAtPath<AudioMixerGroup>(path);
            if (directGroup != null && (string.IsNullOrWhiteSpace(groupName) || string.Equals(directGroup.name, groupName, StringComparison.OrdinalIgnoreCase)))
            {
                return directGroup;
            }

            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(path);
            if (mixer != null)
            {
                AudioMixerGroup[] groups = mixer.FindMatchingGroups("");
                return string.IsNullOrWhiteSpace(groupName)
                    ? groups.FirstOrDefault()
                    : groups.FirstOrDefault(group => string.Equals(group.name, groupName, StringComparison.OrdinalIgnoreCase));
            }

            return AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AudioMixerGroup>()
                .FirstOrDefault(group => string.IsNullOrWhiteSpace(groupName) || string.Equals(group.name, groupName, StringComparison.OrdinalIgnoreCase));
        }

        private static void ApplyParent(Transform transform, string parentName)
        {
            if (string.IsNullOrWhiteSpace(parentName))
            {
                return;
            }

            GameObject parent = GameObject.Find(parentName);
            if (parent == null)
            {
                parent = new GameObject(parentName);
                Undo.RegisterCreatedObjectUndo(parent, "Create MCP audio parent");
            }
            transform.SetParent(parent.transform);
        }

        private static Vector3 ParseOptionalVector(string json, Vector3 fallback)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return fallback;
            }

            try
            {
                JToken token = JToken.Parse(json);
                return new Vector3(
                    token["x"]?.Value<float>() ?? fallback.x,
                    token["y"]?.Value<float>() ?? fallback.y,
                    token["z"]?.Value<float>() ?? fallback.z);
            }
            catch
            {
                return fallback;
            }
        }

        private static JObject DescribeAsset(string path, bool compact)
        {
            UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            var obj = new JObject
            {
                ["name"] = asset != null ? asset.name : Path.GetFileNameWithoutExtension(path),
                ["path"] = path
            };
            if (!compact)
            {
                obj["type"] = asset != null ? asset.GetType().Name : "Unknown";
                obj["guid"] = AssetDatabase.AssetPathToGUID(path);
            }
            return obj;
        }

        private static JObject DescribeObject(GameObject go)
        {
            return new JObject
            {
                ["name"] = go.name,
                ["instanceId"] = go.GetInstanceID(),
                ["path"] = GetTransformPath(go.transform),
                ["position"] = Vector3ToJson(go.transform.position)
            };
        }

        private static bool MatchesName(GameObject go, string filter)
        {
            return string.IsNullOrWhiteSpace(filter) || GetTransformPath(go.transform).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesText(string value, string filter)
        {
            return string.IsNullOrWhiteSpace(filter) || value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetTransformPath(Transform transform)
        {
            var names = new Stack<string>();
            Transform current = transform;
            while (current != null)
            {
                names.Push(current.name);
                current = current.parent;
            }
            return string.Join("/", names);
        }

        private static JObject Vector3ToJson(Vector3 value)
        {
            return new JObject
            {
                ["x"] = Round(value.x),
                ["y"] = Round(value.y),
                ["z"] = Round(value.z)
            };
        }

        private static double Round(float value)
        {
            return Math.Round(value, 3);
        }

        private static string JsonError(string message)
        {
            return new JObject
            {
                ["success"] = false,
                ["error"] = message
            }.ToString(Formatting.None);
        }
    }
}

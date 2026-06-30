using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UnityMcpAgent.Editor
{
    public static class McpDomainTools
    {
        private static readonly string[] ColorProperties =
        {
            "_BaseColor",
            "_Color",
            "_TintColor",
            "_EmissionColor"
        };

        [AiTool("머티리얼 작업 전용 조회 도구입니다. 씬 Renderer의 현재 머티리얼과 프로젝트 Material 에셋을 compact JSON으로 요약합니다.", "inspect_materials")]
        public static string InspectMaterials(string nameFilter = "", string pathContains = "", int targetInstanceId = 0, int maxResults = 50, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 300);
            var root = new JObject
            {
                ["sceneRenderers"] = InspectSceneRenderers(nameFilter, targetInstanceId, maxResults, compact),
                ["materialAssets"] = InspectMaterialAssets(nameFilter, pathContains, maxResults, compact),
                ["guidance"] = "Use material assets for reusable looks. Use renderer material instances only when per-object persistence is intended; use property blocks for temporary per-renderer variation."
            };

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("선택한 Renderer들에 머티리얼 에셋, 색상, 머티리얼 속성을 일괄 적용합니다. 기본 dryRun=true라 실제 변경 전 변경 계획만 반환합니다.", "apply_materials")]
        public static string ApplyMaterials(string targetInstanceIdsJson, string materialPath = "", string colorJson = "", string propertyOverridesJson = "", bool useSharedMaterial = false, bool allowSharedAssetMutation = false, bool dryRun = true, bool saveScene = false)
        {
            List<int> ids = ParseIntList(targetInstanceIdsJson);
            Material materialAsset = null;
            if (!string.IsNullOrWhiteSpace(materialPath))
            {
                materialAsset = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (materialAsset == null)
                {
                    return JsonError($"Material asset not found: {materialPath}");
                }
            }

            Color? color = TryReadColor(colorJson, out Color parsedColor) ? parsedColor : null;
            JObject overrides = ParseOptionalObject(propertyOverridesJson);
            bool mutatesMaterialProperties = color.HasValue || overrides.Count > 0;
            if (!dryRun && useSharedMaterial && mutatesMaterialProperties && !allowSharedAssetMutation)
            {
                return JsonError("Refusing to mutate shared material asset properties. Use useSharedMaterial=false for per-renderer material instances, or set allowSharedAssetMutation=true explicitly.");
            }

            var changes = new JArray();
            int changedCount = 0;

            foreach (int id in ids)
            {
                Renderer renderer = ResolveObject<Renderer>(id);
                if (renderer == null)
                {
                    GameObject go = ResolveObject<GameObject>(id);
                    renderer = go != null ? go.GetComponentInChildren<Renderer>(true) : null;
                }

                if (renderer == null)
                {
                    changes.Add(new JObject { ["instanceId"] = id, ["status"] = "missing_renderer" });
                    continue;
                }

                Material activeMaterial = renderer.sharedMaterial;
                var change = new JObject
                {
                    ["renderer"] = DescribeObject(renderer.gameObject),
                    ["dryRun"] = dryRun,
                    ["useSharedMaterial"] = useSharedMaterial,
                    ["allowSharedAssetMutation"] = allowSharedAssetMutation,
                    ["beforeMaterial"] = activeMaterial != null ? AssetDatabase.GetAssetPath(activeMaterial) : ""
                };

                if (!dryRun)
                {
                    Undo.RecordObject(renderer, "Apply MCP material changes");
                    if (materialAsset != null)
                    {
                        if (useSharedMaterial)
                        {
                            renderer.sharedMaterial = materialAsset;
                        }
                        else
                        {
                            renderer.material = new Material(materialAsset);
                        }
                    }

                    Material targetMaterial = useSharedMaterial ? renderer.sharedMaterial : renderer.material;
                    if (targetMaterial != null)
                    {
                        Undo.RecordObject(targetMaterial, "Apply MCP material properties");
                        ApplyColorIfSupported(targetMaterial, color);
                        ApplyMaterialOverrides(targetMaterial, overrides);
                        EditorUtility.SetDirty(targetMaterial);
                    }

                    EditorUtility.SetDirty(renderer);
                    EditorSceneManager.MarkSceneDirty(renderer.gameObject.scene);
                    changedCount++;
                }

                change["afterMaterial"] = materialAsset != null ? materialPath : change["beforeMaterial"];
                change["color"] = color.HasValue ? ColorToJson(color.Value) : null;
                change["propertyOverrideCount"] = overrides.Count;
                changes.Add(change);
            }

            if (!dryRun && saveScene)
            {
                EditorSceneManager.SaveOpenScenes();
            }

            return new JObject
            {
                ["dryRun"] = dryRun,
                ["changedCount"] = dryRun ? 0 : changedCount,
                ["plannedOrApplied"] = changes
            }.ToString(Formatting.None);
        }

        [AiTool("현재 씬의 조명과 RenderSettings를 compact JSON으로 조회합니다. 조명 배치/색/강도/그림자 작업 전에 사용하세요.", "inspect_lights")]
        public static string InspectLights(string nameFilter = "", int maxResults = 50, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 300);
            var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include)
                .Where(light => MatchesName(light.gameObject, nameFilter))
                .Take(maxResults)
                .Select(light => DescribeLight(light, compact))
                .ToArray();

            var root = new JObject
            {
                ["renderSettings"] = new JObject
                {
                    ["ambientLight"] = ColorToJson(RenderSettings.ambientLight),
                    ["ambientMode"] = RenderSettings.ambientMode.ToString(),
                    ["fog"] = RenderSettings.fog
                },
                ["returnedCount"] = lights.Length,
                ["lights"] = new JArray(lights),
                ["guidance"] = "Prefer explicit realtime light edits for iteration. Do not trigger baking from MCP unless a separate bake command is intentionally added."
            };

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("조명을 생성하거나 갱신합니다. lightJson에 type/color/intensity/range/spotAngle/shadows/position/rotation/parentName을 넣습니다. 기본 dryRun=true입니다.", "upsert_light")]
        public static string UpsertLight(string lightName, string lightJson, bool dryRun = true, bool saveScene = false)
        {
            if (string.IsNullOrWhiteSpace(lightName))
            {
                return JsonError("lightName is required.");
            }

            JObject spec = ParseRequiredObject(lightJson, "lightJson");
            Light existing = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include)
                .FirstOrDefault(light => string.Equals(light.name, lightName, StringComparison.Ordinal));

            var result = new JObject
            {
                ["lightName"] = lightName,
                ["action"] = existing == null ? "create" : "update",
                ["dryRun"] = dryRun,
                ["spec"] = spec
            };

            if (dryRun)
            {
                return result.ToString(Formatting.None);
            }

            GameObject lightObject;
            if (existing == null)
            {
                lightObject = new GameObject(lightName);
                Undo.RegisterCreatedObjectUndo(lightObject, "Create MCP light");
                existing = lightObject.AddComponent<Light>();
            }
            else
            {
                lightObject = existing.gameObject;
                Undo.RecordObject(lightObject.transform, "Update MCP light transform");
                Undo.RecordObject(existing, "Update MCP light");
            }

            ApplyParent(lightObject.transform, spec["parentName"]?.ToString());
            ApplyTransform(lightObject.transform, spec);
            ApplyLightSpec(existing, spec);
            EditorUtility.SetDirty(existing);
            EditorSceneManager.MarkSceneDirty(lightObject.scene);

            if (saveScene)
            {
                EditorSceneManager.SaveScene(lightObject.scene);
            }

            result["light"] = DescribeLight(existing, true);
            return result.ToString(Formatting.None);
        }

        [AiTool("캐릭터/Animator가 붙은 씬 오브젝트와 캐릭터 후보 prefab/fbx를 조회합니다. 배치/애니메이션 연결 전 사용하세요.", "inspect_characters")]
        public static string InspectCharacters(string nameFilter = "", string pathContains = "", int maxResults = 50, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 300);
            var animators = UnityEngine.Object.FindObjectsByType<Animator>(FindObjectsInactive.Include)
                .Where(animator => MatchesName(animator.gameObject, nameFilter))
                .Take(maxResults)
                .Select(animator => DescribeAnimator(animator, compact))
                .ToArray();

            var candidates = FindAssets("t:Prefab t:Model", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeAsset(path, compact))
                .ToArray();

            var root = new JObject
            {
                ["sceneAnimators"] = new JArray(animators),
                ["characterAssetCandidates"] = new JArray(candidates),
                ["guidance"] = "For characters, place prefab/model instances first, then assign RuntimeAnimatorController and material overrides on the instance."
            };

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("캐릭터 prefab/fbx를 씬에 배치하고 선택적으로 Animator Controller와 머티리얼을 연결합니다. 기본 dryRun=true입니다.", "place_character")]
        public static string PlaceCharacter(string prefabPath, string name = "", string positionJson = "", string rotationJson = "", string scaleJson = "", string parentName = "", string animatorControllerPath = "", string materialPath = "", bool dryRun = true, bool saveScene = false)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                return JsonError($"Character prefab/model not found: {prefabPath}");
            }

            RuntimeAnimatorController controller = LoadOptionalAsset<RuntimeAnimatorController>(animatorControllerPath);
            Material material = LoadOptionalAsset<Material>(materialPath);
            var result = new JObject
            {
                ["prefabPath"] = prefabPath,
                ["name"] = string.IsNullOrWhiteSpace(name) ? prefab.name : name,
                ["dryRun"] = dryRun,
                ["animatorControllerPath"] = animatorControllerPath ?? "",
                ["materialPath"] = materialPath ?? ""
            };

            if (dryRun)
            {
                return result.ToString(Formatting.None);
            }

            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
            {
                return JsonError($"Failed to instantiate: {prefabPath}");
            }

            Undo.RegisterCreatedObjectUndo(instance, "Place MCP character");
            instance.name = result["name"].ToString();
            ApplyParent(instance.transform, parentName);
            ApplyTransform(instance.transform, new JObject
            {
                ["position"] = Vector3ToJson(ParseOptionalVector(positionJson, Vector3.zero)),
                ["rotation"] = Vector3ToJson(ParseOptionalVector(rotationJson, Vector3.zero)),
                ["scale"] = Vector3ToJson(ParseOptionalVector(scaleJson, Vector3.one))
            });

            Animator animator = instance.GetComponentInChildren<Animator>(true) ?? instance.AddComponent<Animator>();
            if (controller != null)
            {
                Undo.RecordObject(animator, "Assign MCP animator controller");
                animator.runtimeAnimatorController = controller;
            }

            if (material != null)
            {
                foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
                {
                    Undo.RecordObject(renderer, "Assign MCP character material");
                    renderer.sharedMaterial = material;
                    EditorUtility.SetDirty(renderer);
                }
            }

            EditorSceneManager.MarkSceneDirty(instance.scene);
            if (saveScene)
            {
                EditorSceneManager.SaveScene(instance.scene);
            }

            result["instance"] = DescribeObject(instance);
            result["animator"] = DescribeAnimator(animator, true);
            return result.ToString(Formatting.None);
        }

        [AiTool("AnimationClip, AnimatorController, AnimatorOverrideController 에셋을 compact JSON으로 조회합니다.", "inspect_animation_assets")]
        public static string InspectAnimationAssets(string nameFilter = "", string pathContains = "", int maxResults = 80, bool compact = true)
        {
            maxResults = Mathf.Clamp(maxResults, 1, 500);
            var animationClips = FindAssets("t:AnimationClip", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeAnimationClip(path, compact))
                .ToArray();
            var controllers = FindAssets("t:AnimatorController t:AnimatorOverrideController", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeAsset(path, compact))
                .ToArray();

            var root = new JObject
            {
                ["animationClips"] = new JArray(animationClips),
                ["controllers"] = new JArray(controllers),
                ["guidance"] = "Use AnimatorOverrideController when swapping clips while preserving the existing state machine."
            };

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        [AiTool("기존 AnimatorController/OverrideController를 기반으로 AnimatorOverrideController 에셋을 만들거나 갱신합니다. overridesJson은 원본 클립명/경로와 교체 클립 경로 배열입니다. 기본 dryRun=true입니다.", "create_animator_override")]
        public static string CreateAnimatorOverride(string overridePath, string baseControllerPath, string overridesJson, bool dryRun = true)
        {
            RuntimeAnimatorController baseController = LoadOptionalAsset<RuntimeAnimatorController>(baseControllerPath);
            if (baseController == null)
            {
                return JsonError($"Base controller not found: {baseControllerPath}");
            }

            JArray overrideSpecs = ParseRequiredArray(overridesJson, "overridesJson");
            AnimatorOverrideController previewController = new AnimatorOverrideController(baseController);
            List<KeyValuePair<AnimationClip, AnimationClip>> currentOverrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            previewController.GetOverrides(currentOverrides);
            JArray planned = BuildAnimationOverridePlan(overrideSpecs, currentOverrides);

            var result = new JObject
            {
                ["overridePath"] = overridePath,
                ["baseControllerPath"] = baseControllerPath,
                ["dryRun"] = dryRun,
                ["plannedOverrides"] = planned,
                ["validOverrideCount"] = planned.Count(item => item["status"]?.ToString() == "ready")
            };

            if (dryRun)
            {
                return result.ToString(Formatting.None);
            }

            AnimatorOverrideController overrideController = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(overridePath);
            if (overrideController == null)
            {
                EnsureAssetFolder(overridePath);
                overrideController = new AnimatorOverrideController(baseController);
                AssetDatabase.CreateAsset(overrideController, overridePath);
            }
            else
            {
                Undo.RecordObject(overrideController, "Update MCP animator override");
                overrideController.runtimeAnimatorController = baseController;
            }

            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrideController.GetOverrides(overrides);
            int applied = 0;

            for (int i = 0; i < overrides.Count; i++)
            {
                string originalName = overrides[i].Key != null ? overrides[i].Key.name : "";
                JToken spec = overrideSpecs.FirstOrDefault(token =>
                    string.Equals(token["original"]?.ToString(), originalName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token["originalClipName"]?.ToString(), originalName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token["originalPath"]?.ToString(), AssetDatabase.GetAssetPath(overrides[i].Key), StringComparison.OrdinalIgnoreCase));

                if (spec == null)
                {
                    continue;
                }

                string replacementPath = spec["replacementPath"]?.ToString() ?? spec["clipPath"]?.ToString();
                AnimationClip replacement = LoadAnimationClip(replacementPath);
                if (replacement == null)
                {
                    result["warning"] = $"Skipped missing replacement clip: {replacementPath}";
                    continue;
                }

                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, replacement);
                applied++;
            }

            overrideController.ApplyOverrides(overrides);
            EditorUtility.SetDirty(overrideController);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            result["appliedCount"] = applied;
            return result.ToString(Formatting.None);
        }

        private static JArray BuildAnimationOverridePlan(JArray overrideSpecs, List<KeyValuePair<AnimationClip, AnimationClip>> currentOverrides)
        {
            var plan = new JArray();
            foreach (JToken spec in overrideSpecs)
            {
                string original = spec["original"]?.ToString() ?? spec["originalClipName"]?.ToString() ?? "";
                string originalPath = spec["originalPath"]?.ToString() ?? "";
                string replacementPath = spec["replacementPath"]?.ToString() ?? spec["clipPath"]?.ToString() ?? "";
                KeyValuePair<AnimationClip, AnimationClip>? match = currentOverrides
                    .Cast<KeyValuePair<AnimationClip, AnimationClip>?>()
                    .FirstOrDefault(item =>
                        item.Value.Key != null &&
                        (string.Equals(item.Value.Key.name, original, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(AssetDatabase.GetAssetPath(item.Value.Key), originalPath, StringComparison.OrdinalIgnoreCase)));
                AnimationClip replacement = LoadAnimationClip(replacementPath);

                var itemObj = new JObject
                {
                    ["original"] = original,
                    ["originalPath"] = originalPath,
                    ["replacementPath"] = replacementPath,
                    ["matchedOriginal"] = match.HasValue && match.Value.Key != null ? match.Value.Key.name : "",
                    ["replacementFound"] = replacement != null,
                    ["status"] = match.HasValue && match.Value.Key != null && replacement != null ? "ready" : "invalid"
                };
                plan.Add(itemObj);
            }
            return plan;
        }

        private static JArray InspectSceneRenderers(string nameFilter, int targetInstanceId, int maxResults, bool compact)
        {
            IEnumerable<Renderer> renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include);
            if (targetInstanceId != 0)
            {
                UnityEngine.Object target = EditorUtility.InstanceIDToObject(targetInstanceId);
                GameObject go = target as GameObject;
                Renderer renderer = target as Renderer;
                renderers = renderer != null
                    ? new[] { renderer }
                    : go != null
                        ? go.GetComponentsInChildren<Renderer>(true)
                        : Array.Empty<Renderer>();
            }

            return new JArray(renderers
                .Where(renderer => MatchesName(renderer.gameObject, nameFilter))
                .Take(maxResults)
                .Select(renderer => DescribeRenderer(renderer, compact)));
        }

        private static JArray InspectMaterialAssets(string nameFilter, string pathContains, int maxResults, bool compact)
        {
            return new JArray(FindAssets("t:Material", pathContains, maxResults)
                .Where(path => MatchesText(path, nameFilter))
                .Select(path => DescribeMaterialAsset(path, compact)));
        }

        private static JObject DescribeRenderer(Renderer renderer, bool compact)
        {
            var obj = DescribeObject(renderer.gameObject);
            obj["rendererType"] = renderer.GetType().Name;
            obj["materials"] = new JArray(renderer.sharedMaterials.Select(material =>
            {
                var mat = new JObject
                {
                    ["name"] = material != null ? material.name : "",
                    ["path"] = material != null ? AssetDatabase.GetAssetPath(material) : ""
                };
                if (!compact && material != null)
                {
                    mat["shader"] = material.shader != null ? material.shader.name : "";
                    mat["color"] = ReadMaterialColor(material);
                }
                return mat;
            }));
            return obj;
        }

        private static JObject DescribeMaterialAsset(string path, bool compact)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var obj = DescribeAsset(path, compact);
            if (material != null)
            {
                obj["shader"] = material.shader != null ? material.shader.name : "";
                obj["color"] = ReadMaterialColor(material);
                if (!compact)
                {
                    obj["renderQueue"] = material.renderQueue;
                    obj["enabledKeywords"] = new JArray(material.enabledKeywords.Select(keyword => keyword.name));
                }
            }
            return obj;
        }

        private static JObject DescribeLight(Light light, bool compact)
        {
            var obj = DescribeObject(light.gameObject);
            obj["type"] = light.type.ToString();
            obj["color"] = ColorToJson(light.color);
            obj["intensity"] = Round(light.intensity);
            obj["range"] = Round(light.range);
            obj["shadows"] = light.shadows.ToString();
            if (!compact)
            {
                obj["spotAngle"] = Round(light.spotAngle);
                obj["bounceIntensity"] = Round(light.bounceIntensity);
                obj["renderMode"] = light.renderMode.ToString();
            }
            return obj;
        }

        private static JObject DescribeAnimator(Animator animator, bool compact)
        {
            var obj = DescribeObject(animator.gameObject);
            obj["isHuman"] = animator.isHuman;
            obj["avatar"] = animator.avatar != null ? animator.avatar.name : "";
            obj["controller"] = animator.runtimeAnimatorController != null ? AssetDatabase.GetAssetPath(animator.runtimeAnimatorController) : "";
            if (!compact)
            {
                obj["cullingMode"] = animator.cullingMode.ToString();
                obj["updateMode"] = animator.updateMode.ToString();
                obj["parameterCount"] = animator.parameters.Length;
                obj["parameters"] = new JArray(animator.parameters.Select(parameter => new JObject
                {
                    ["name"] = parameter.name,
                    ["type"] = parameter.type.ToString()
                }));
            }
            return obj;
        }

        private static JObject DescribeAnimationClip(string path, bool compact)
        {
            AnimationClip clip = LoadAnimationClip(path);
            var obj = DescribeAsset(path, compact);
            if (clip != null)
            {
                obj["length"] = Round(clip.length);
                obj["frameRate"] = Round(clip.frameRate);
                obj["loopTime"] = AnimationUtility.GetAnimationClipSettings(clip).loopTime;
                if (!compact)
                {
                    obj["legacy"] = clip.legacy;
                    obj["humanMotion"] = clip.humanMotion;
                    obj["empty"] = clip.empty;
                }
            }
            return obj;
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

        private static void ApplyLightSpec(Light light, JObject spec)
        {
            if (Enum.TryParse(spec["type"]?.ToString(), true, out LightType lightType))
            {
                light.type = lightType;
            }
            if (TryReadColor(spec["color"]?.ToString(), out Color color))
            {
                light.color = color;
            }
            if (spec["intensity"] != null) light.intensity = spec["intensity"].Value<float>();
            if (spec["range"] != null) light.range = spec["range"].Value<float>();
            if (spec["spotAngle"] != null) light.spotAngle = spec["spotAngle"].Value<float>();
            if (Enum.TryParse(spec["shadows"]?.ToString(), true, out LightShadows shadows))
            {
                light.shadows = shadows;
            }
        }

        private static void ApplyTransform(Transform transform, JObject spec)
        {
            if (TryReadVector(spec["position"], out Vector3 position))
            {
                transform.position = position;
            }
            if (TryReadVector(spec["rotation"], out Vector3 rotation))
            {
                transform.eulerAngles = rotation;
            }
            if (TryReadVector(spec["scale"], out Vector3 scale))
            {
                transform.localScale = scale;
            }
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
                Undo.RegisterCreatedObjectUndo(parent, "Create MCP parent");
            }
            transform.SetParent(parent.transform);
        }

        private static void ApplyColorIfSupported(Material material, Color? color)
        {
            if (!color.HasValue)
            {
                return;
            }

            string property = ColorProperties.FirstOrDefault(material.HasProperty);
            if (!string.IsNullOrEmpty(property))
            {
                material.SetColor(property, color.Value);
            }
        }

        private static void ApplyMaterialOverrides(Material material, JObject overrides)
        {
            foreach (var property in overrides.Properties())
            {
                if (!material.HasProperty(property.Name))
                {
                    continue;
                }

                JToken value = property.Value;
                if (value.Type == JTokenType.Float || value.Type == JTokenType.Integer)
                {
                    material.SetFloat(property.Name, value.Value<float>());
                }
                else if (value.Type == JTokenType.Boolean)
                {
                    material.SetFloat(property.Name, value.Value<bool>() ? 1f : 0f);
                }
                else if (TryReadColor(value.ToString(), out Color color))
                {
                    material.SetColor(property.Name, color);
                }
            }
        }

        private static JObject ReadMaterialColor(Material material)
        {
            string property = ColorProperties.FirstOrDefault(material.HasProperty);
            return string.IsNullOrEmpty(property) ? null : ColorToJson(material.GetColor(property));
        }

        private static List<int> ParseIntList(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new List<int>();
            }

            JToken token = JToken.Parse(json);
            if (token.Type == JTokenType.Array)
            {
                return token.Values<int>().ToList();
            }

            return new List<int> { token.Value<int>() };
        }

        private static JObject ParseOptionalObject(string json)
        {
            return string.IsNullOrWhiteSpace(json) ? new JObject() : JObject.Parse(json);
        }

        private static JObject ParseRequiredObject(string json, string name)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException($"{name} is required.");
            }
            return JObject.Parse(json);
        }

        private static JArray ParseRequiredArray(string json, string name)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException($"{name} is required.");
            }
            return JArray.Parse(json);
        }

        private static Vector3 ParseOptionalVector(string json, Vector3 fallback)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return fallback;
            }
            return ReadVector3(JToken.Parse(json), fallback);
        }

        private static bool TryReadVector(JToken token, out Vector3 value)
        {
            value = Vector3.zero;
            if (token == null)
            {
                return false;
            }

            value = ReadVector3(token, Vector3.zero);
            return true;
        }

        private static Vector3 ReadVector3(JToken token, Vector3 fallback)
        {
            if (token == null)
            {
                return fallback;
            }

            return new Vector3(
                token["x"]?.Value<float>() ?? fallback.x,
                token["y"]?.Value<float>() ?? fallback.y,
                token["z"]?.Value<float>() ?? fallback.z);
        }

        private static bool TryReadColor(string json, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (ColorUtility.TryParseHtmlString(json, out color))
            {
                return true;
            }

            try
            {
                JToken token = JToken.Parse(json);
                if (token.Type == JTokenType.String)
                {
                    return ColorUtility.TryParseHtmlString(token.Value<string>(), out color);
                }

                color = new Color(
                    token["r"]?.Value<float>() ?? 1f,
                    token["g"]?.Value<float>() ?? 1f,
                    token["b"]?.Value<float>() ?? 1f,
                    token["a"]?.Value<float>() ?? 1f);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static T LoadOptionalAsset<T>(string path) where T : UnityEngine.Object
        {
            return string.IsNullOrWhiteSpace(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static AnimationClip LoadAnimationClip(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<AnimationClip>(path)
                ?? AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault();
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

        private static T ResolveObject<T>(int instanceId) where T : UnityEngine.Object
        {
            return EditorUtility.InstanceIDToObject(instanceId) as T;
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

        private static void EnsureAssetFolder(string assetPath)
        {
            string folder = Path.GetDirectoryName(assetPath);
            if (string.IsNullOrWhiteSpace(folder) || AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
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

        private static JObject ColorToJson(Color value)
        {
            return new JObject
            {
                ["r"] = Round(value.r),
                ["g"] = Round(value.g),
                ["b"] = Round(value.b),
                ["a"] = Round(value.a)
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

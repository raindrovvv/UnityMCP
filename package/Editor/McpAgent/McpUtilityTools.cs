using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;


namespace UnityMcpAgent.Editor
{
    public static class McpUtilityTools
    {
        [AiTool("AI 에이전트 연결 상태를 점검하기 위한 테스트용 에코 도구입니다.", "echo_test")]
        public static string EchoTest(string message, int count = 1)
        {
            string result = "";
            for (int i = 0; i < count; i++)
            {
                result += $"{message} ";
            }
            Debug.Log($"[McpAgent Test] EchoTest 호출됨: {result.Trim()}");
            return $"[Unity MCP] Echo: {result.Trim()}";
        }

        [AiTool("현재 활성화된 씬에 테스트 큐브를 배치합니다. 기본 dryRun=true라 실제 생성 전 계획만 반환합니다.", "spawn_test_cube")]
        public static string SpawnTestCube(string cubeName, float x = 0, float y = 0, float z = 0, bool dryRun = true)
        {
            var result = new JObject
            {
                ["dryRun"] = dryRun,
                ["cubeName"] = cubeName,
                ["position"] = Vector3ToJson(new Vector3(x, y, z))
            };

            if (dryRun)
            {
                return result.ToString(Formatting.None);
            }

            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = cubeName;
            cube.transform.position = new Vector3(x, y, z);

            // Undo 등록
            UnityEditor.Undo.RegisterCreatedObjectUndo(cube, "Spawn Test Cube via AI");

            Debug.Log($"[McpAgent Test] SpawnTestCube 호출됨: {cubeName} (위치: {cube.transform.position})");
            result["instanceId"] = cube.GetInstanceID();
            return result.ToString(Formatting.None);
        }

        [AiTool("프리팹 경로/위치/회전/스케일 JSON 배열을 받아 현재 씬에 내부 프랍 에셋을 일괄 배치합니다. 기본 dryRun=true입니다.", "place_prefab_layout")]
        public static string PlacePrefabLayout(string layoutJson, string parentName = "MCP_LevelDesignProps", bool dryRun = true, bool saveScene = false)
        {
            JArray placements = JArray.Parse(layoutJson);
            var plan = new JArray();
            foreach (JToken token in placements)
            {
                string prefabPath = token["prefabPath"]?.ToString();
                GameObject prefab = string.IsNullOrWhiteSpace(prefabPath) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                plan.Add(new JObject
                {
                    ["name"] = token["name"]?.ToString() ?? prefab?.name ?? "",
                    ["prefabPath"] = prefabPath ?? "",
                    ["prefabFound"] = prefab != null,
                    ["position"] = Vector3ToJson(ReadVector3(token["position"], Vector3.zero)),
                    ["rotation"] = Vector3ToJson(ReadVector3(token["rotation"], Vector3.zero)),
                    ["scale"] = Vector3ToJson(ReadVector3(token["scale"], Vector3.one))
                });
            }

            if (dryRun)
            {
                return new JObject
                {
                    ["dryRun"] = true,
                    ["parentName"] = parentName,
                    ["plannedCount"] = placements.Count,
                    ["placements"] = plan
                }.ToString(Formatting.None);
            }

            GameObject parent = GameObject.Find(parentName);
            if (parent == null)
            {
                parent = new GameObject(parentName);
                Undo.RegisterCreatedObjectUndo(parent, "Create MCP level design parent");
            }

            int placedCount = 0;
            foreach (JToken token in placements)
            {
                string prefabPath = token["prefabPath"]?.ToString();
                if (string.IsNullOrWhiteSpace(prefabPath))
                {
                    continue;
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    Debug.LogWarning($"[McpAgent] 프리팹을 찾을 수 없습니다: {prefabPath}");
                    continue;
                }

                GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                if (instance == null)
                {
                    continue;
                }

                Undo.RegisterCreatedObjectUndo(instance, "Place prefab layout via AI");
                instance.name = token["name"]?.ToString() ?? prefab.name;
                instance.transform.SetParent(parent.transform);
                instance.transform.position = ReadVector3(token["position"], Vector3.zero);
                instance.transform.eulerAngles = ReadVector3(token["rotation"], Vector3.zero);
                instance.transform.localScale = ReadVector3(token["scale"], Vector3.one);
                placedCount++;
            }

            EditorSceneManager.MarkSceneDirty(parent.scene);
            if (saveScene)
            {
                EditorSceneManager.SaveScene(parent.scene);
            }

            Debug.Log($"[McpAgent] 프리팹 레벨 디자인 배치 완료: {placedCount}개");
            return new JObject
            {
                ["dryRun"] = false,
                ["parentName"] = parentName,
                ["placedCount"] = placedCount
            }.ToString(Formatting.None);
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
                token["z"]?.Value<float>() ?? fallback.z
            );
        }

        private static JObject Vector3ToJson(Vector3 value)
        {
            return new JObject
            {
                ["x"] = value.x,
                ["y"] = value.y,
                ["z"] = value.z
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnityMcpAgent.Editor
{
    [InitializeOnLoad]
    public static class McpTools
    {
        private static readonly Dictionary<string, MethodInfo> CustomTools = new Dictionary<string, MethodInfo>();
        private static readonly Dictionary<string, string> CustomToolDescriptions = new Dictionary<string, string>();

        static McpTools()
        {
            ScanCustomTools();
        }

        /// <summary>
        /// 프로젝트의 모든 C# 스크립트에서 [AiTool] 어트리뷰트가 적용된 public static 메서드를 검색합니다.
        /// </summary>
        public static void ScanCustomTools()
        {
            CustomTools.Clear();
            CustomToolDescriptions.Clear();

            // Assembly-CSharp, Assembly-CSharp-Editor 및 기타 프로젝트 로컬 어셈블리 검색
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var assembly in assemblies)
            {
                string name = assembly.GetName().Name;
                // 기본 유니티 시스템 어셈블리나 외부 DLL은 검색 성능을 위해 패스
                if (name.StartsWith("UnityEngine") || name.StartsWith("UnityEditor") || name.StartsWith("System") || name.StartsWith("Microsoft") || name.StartsWith("mscorlib"))
                    continue;

                try
                {
                    var types = assembly.GetTypes();
                    foreach (var type in types)
                    {
                        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        foreach (var method in methods)
                        {
                            var attr = method.GetCustomAttribute<AiToolAttribute>();
                            if (attr != null)
                            {
                                string toolName = attr.Name;
                                if (string.IsNullOrEmpty(toolName))
                                {
                                    toolName = ToSnakeCase(method.Name);
                                }

                                if (CustomTools.ContainsKey(toolName))
                                {
                                    Debug.LogWarning($"[McpAgent] 중복된 AI 도구 감지: {toolName}. '{method.DeclaringType.Name}.{method.Name}' 등록을 건너뜁니다.");
                                    continue;
                                }

                                CustomTools[toolName] = method;
                                CustomToolDescriptions[toolName] = attr.Description;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // 특정 어셈블리 로드 실패 시 무시
                }
            }

            Debug.Log($"[McpAgent] 커스텀 C# AI 도구 스캔 완료: {CustomTools.Count}개 등록됨.");
        }

        /// <summary>
        /// 등록된 커스텀 툴 목록을 MCP가 해석할 수 있는 JSON Schema 형식으로 반환합니다.
        /// </summary>
        public static JArray GetCustomToolsSchema()
        {
            ScanCustomTools();

            var toolsArray = new JArray();

            foreach (var kvp in CustomTools)
            {
                string toolName = kvp.Key;
                MethodInfo method = kvp.Value;
                string desc = CustomToolDescriptions[toolName];

                var toolObj = new JObject();
                toolObj["name"] = toolName;
                toolObj["description"] = desc;

                var inputSchema = new JObject();
                inputSchema["type"] = "object";

                var properties = new JObject();
                var requiredList = new JArray();

                foreach (var param in method.GetParameters())
                {
                    JObject paramObj = BuildParameterSchema(toolName, param);
                    paramObj["description"] = GetParameterDescription(toolName, param);

                    if (param.HasDefaultValue)
                    {
                        paramObj["default"] = param.DefaultValue != null ? JToken.FromObject(param.DefaultValue) : JValue.CreateNull();
                    }
                    else
                    {
                        requiredList.Add(param.Name);
                    }

                    properties[param.Name] = paramObj;
                }

                inputSchema["properties"] = properties;
                if (requiredList.Count > 0)
                {
                    inputSchema["required"] = requiredList;
                }
                else
                {
                    inputSchema["required"] = new JArray();
                }

                toolObj["inputSchema"] = inputSchema;
                toolsArray.Add(toolObj);
            }

            return toolsArray;
        }

        /// <summary>
        /// 들어온 요청을 분석하여 적절한 도구를 실행하고 결과를 JSON 결과 객체로 반환합니다.
        /// </summary>
        public static JObject ExecuteTool(string name, JObject arguments)
        {
            try
            {
                string rawResult;
                switch (name)
                {
                    case "get_scene_hierarchy":
                        rawResult = GetSceneHierarchy(arguments);
                        break;

                    case "modify_scene_object":
                        rawResult = ModifySceneObject(arguments);
                        break;

                    case "search_assets":
                        rawResult = SearchAssets(arguments);
                        break;

                    case "set_play_mode":
                        rawResult = SetPlayMode(arguments);
                        break;

                    default:
                        // 커스텀 툴 실행 시도
                        if (CustomTools.TryGetValue(name, out MethodInfo method))
                        {
                            rawResult = ExecuteCustomTool(method, arguments);
                        }
                        else
                        {
                            return ErrorResult($"알 수 없는 도구 이름입니다: {name}");
                        }
                        break;
                }

                return NormalizeToolResult(rawResult);
            }
            catch (Exception ex)
            {
                return ErrorResult($"도구 실행 중 예외 발생 ({name}): {ex.Message}", ex.StackTrace);
            }
        }

        #region Built-in Tools Implementation

        private static string GetSceneHierarchy(JObject args)
        {
            bool compact = args?["compact"]?.Value<bool>() ?? true;
            bool includeComponents = args?["includeComponents"]?.Value<bool>() ?? !compact;
            bool includeTransform = args?["includeTransform"]?.Value<bool>() ?? true;
            int maxDepth = Mathf.Clamp(args?["maxDepth"]?.Value<int>() ?? 4, 0, 32);
            string nameFilter = args?["nameFilter"]?.ToString();

            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var rootObjects = activeScene.GetRootGameObjects();
            var hierarchyArray = new JArray();
            int totalObjects = 0;
            int returnedObjects = 0;

            foreach (var go in rootObjects)
            {
                JObject serialized = SerializeGameObject(
                    go,
                    0,
                    maxDepth,
                    compact,
                    includeComponents,
                    includeTransform,
                    nameFilter,
                    go.name,
                    ref totalObjects,
                    ref returnedObjects);

                if (serialized != null)
                {
                    hierarchyArray.Add(serialized);
                }
            }

            var root = new JObject();
            root["sceneName"] = activeScene.name;
            root["path"] = activeScene.path;
            root["totalObjects"] = totalObjects;
            root["returnedObjects"] = returnedObjects;
            root["maxDepth"] = maxDepth;
            root["compact"] = compact;
            root["gameObjects"] = hierarchyArray;

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        private static JObject SerializeGameObject(
            GameObject go,
            int depth,
            int maxDepth,
            bool compact,
            bool includeComponents,
            bool includeTransform,
            string nameFilter,
            string path,
            ref int totalObjects,
            ref int returnedObjects)
        {
            totalObjects++;

            var obj = new JObject();
            obj["name"] = go.name;
            obj["instanceId"] = go.GetInstanceID();
            obj["path"] = path;
            obj["active"] = go.activeInHierarchy;

            if (!compact)
            {
                obj["activeSelf"] = go.activeSelf;
                obj["tag"] = go.tag;
                obj["layer"] = LayerMask.LayerToName(go.layer);
            }

            if (includeTransform)
            {
                obj["position"] = Vector3ToJson(go.transform.position);
                obj["rotation"] = Vector3ToJson(go.transform.eulerAngles);
                obj["scale"] = Vector3ToJson(go.transform.localScale);
            }

            // 컴포넌트 정보 간략화
            if (includeComponents)
            {
                var componentsArray = new JArray();
                var components = go.GetComponents<Component>();
                foreach (var comp in components)
                {
                    if (comp != null)
                    {
                        componentsArray.Add(comp.GetType().Name);
                    }
                }
                obj["components"] = componentsArray;
            }

            // 자식 오브젝트들 재귀 직렬화
            var childrenArray = new JArray();
            if (depth < maxDepth)
            {
                for (int i = 0; i < go.transform.childCount; i++)
                {
                    Transform child = go.transform.GetChild(i);
                    JObject childObject = SerializeGameObject(
                        child.gameObject,
                        depth + 1,
                        maxDepth,
                        compact,
                        includeComponents,
                        includeTransform,
                        nameFilter,
                        $"{path}/{child.name}",
                        ref totalObjects,
                        ref returnedObjects);

                    if (childObject != null)
                    {
                        childrenArray.Add(childObject);
                    }
                }
            }

            obj["childCount"] = go.transform.childCount;
            if (childrenArray.Count > 0)
            {
                obj["children"] = childrenArray;
            }

            bool matchesFilter = string.IsNullOrWhiteSpace(nameFilter)
                || path.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) >= 0
                || childrenArray.Count > 0;

            if (!matchesFilter)
            {
                return null;
            }

            returnedObjects++;

            return obj;
        }

        private static string ModifySceneObject(JObject args)
        {
            string action = args["action"]?.ToString();
            if (string.IsNullOrEmpty(action))
                return "에러: action 파라미터가 비어있습니다.";

            bool dryRun = args["dryRun"]?.Value<bool>() ?? true;
            if (action == "create")
            {
                string name = args["name"]?.ToString() ?? "New Game Object";
                if (dryRun)
                {
                    return $"DRY-RUN: Game Object '{name}' 생성 예정. 실제 생성하려면 dryRun=false를 전달하세요.";
                }

                GameObject go = new GameObject(name);

                if (args["parentInstanceId"] != null)
                {
                    int parentId = args["parentInstanceId"].Value<int>();
                    var parentGo = EditorUtility.InstanceIDToObject(parentId) as GameObject;
                    if (parentGo != null)
                    {
                        go.transform.SetParent(parentGo.transform);
                    }
                }

                // 컴포넌트 추가 처리
                if (args["components"] is JArray components)
                {
                    foreach (var compToken in components)
                    {
                        string compTypeStr = compToken["type"]?.ToString();
                        if (string.IsNullOrEmpty(compTypeStr)) continue;

                        Type type = FindTypeInLoadedAssemblies(compTypeStr);
                        if (type != null && typeof(Component).IsAssignableFrom(type))
                        {
                            Component newComp = go.AddComponent(type);
                            if (compToken["properties"] is JObject props)
                            {
                                ApplyPropertiesToComponent(newComp, props);
                            }
                        }
                    }
                }

                Undo.RegisterCreatedObjectUndo(go, "Create GameObject via AI");
                return $"성공: Game Object '{go.name}' 생성됨 (InstanceID: {go.GetInstanceID()})";
            }
            else if (action == "update")
            {
                int instanceId = args["instanceId"]?.Value<int>() ?? 0;
                if (instanceId == 0)
                    return "에러: update 액션에는 instanceId가 필요합니다.";

                var go = EditorUtility.InstanceIDToObject(instanceId) as GameObject;
                if (go == null)
                    return $"에러: ID가 {instanceId}인 GameObject를 찾을 수 없습니다.";

                if (dryRun)
                {
                    return $"DRY-RUN: Game Object '{go.name}' (InstanceID: {instanceId}) 업데이트 예정. 실제 변경하려면 dryRun=false를 전달하세요.";
                }

                Undo.RecordObject(go, "Modify GameObject via AI");

                if (args["name"] != null)
                {
                    go.name = args["name"].ToString();
                }

                if (args["parentInstanceId"] != null)
                {
                    int parentId = args["parentInstanceId"].Value<int>();
                    var parentGo = EditorUtility.InstanceIDToObject(parentId) as GameObject;
                    if (parentGo != null)
                    {
                        go.transform.SetParent(parentGo.transform);
                    }
                    else
                    {
                        go.transform.SetParent(null); // 최상위로 이동
                    }
                }

                if (args["components"] is JArray components)
                {
                    foreach (var compToken in components)
                    {
                        string compTypeStr = compToken["type"]?.ToString();
                        if (string.IsNullOrEmpty(compTypeStr)) continue;

                        Component comp = go.GetComponent(compTypeStr);
                        if (comp == null)
                        {
                            Type type = FindTypeInLoadedAssemblies(compTypeStr);
                            if (type != null && typeof(Component).IsAssignableFrom(type))
                            {
                                comp = go.AddComponent(type);
                            }
                        }

                        if (comp != null && compToken["properties"] is JObject props)
                        {
                            Undo.RecordObject(comp, "Modify Component Properties");
                            ApplyPropertiesToComponent(comp, props);
                        }
                    }
                }

                return $"성공: Game Object '{go.name}' (InstanceID: {instanceId}) 업데이트됨.";
            }
            else if (action == "delete")
            {
                int instanceId = args["instanceId"]?.Value<int>() ?? 0;
                if (instanceId == 0)
                    return "에러: delete 액션에는 instanceId가 필요합니다.";

                var go = EditorUtility.InstanceIDToObject(instanceId) as GameObject;
                if (go == null)
                    return $"에러: ID가 {instanceId}인 GameObject를 찾을 수 없습니다.";

                if (dryRun)
                {
                    return $"DRY-RUN: Game Object '{go.name}' (InstanceID: {instanceId}) 삭제 예정. 실제 삭제하려면 dryRun=false를 전달하세요.";
                }

                string objName = go.name;
                Undo.DestroyObjectImmediate(go);
                return $"성공: Game Object '{objName}' (InstanceID: {instanceId}) 삭제됨.";
            }

            return $"에러: 알 수 없는 액션 '{action}'";
        }

        private static string SearchAssets(JObject args)
        {
            string filter = args["filter"]?.ToString() ?? "";
            string pathContains = args["pathContains"]?.ToString();
            int maxResults = Mathf.Clamp(args["maxResults"]?.Value<int>() ?? 50, 1, 500);
            bool compact = args["compact"]?.Value<bool>() ?? true;
            string[] guids = AssetDatabase.FindAssets(filter);
            var resultsArray = new JArray();
            int matchedCount = 0;

            foreach (var guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrWhiteSpace(pathContains) &&
                    path.IndexOf(pathContains, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                matchedCount++;
                if (resultsArray.Count >= maxResults)
                {
                    continue;
                }

                var item = new JObject();
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);

                item["name"] = asset != null ? asset.name : System.IO.Path.GetFileNameWithoutExtension(path);
                item["path"] = path;
                if (!compact)
                {
                    item["guid"] = guid;
                    item["type"] = asset != null ? asset.GetType().Name : "Unknown";
                }

                resultsArray.Add(item);
            }

            var root = new JObject();
            root["filter"] = filter;
            root["pathContains"] = pathContains ?? "";
            root["matchedCount"] = matchedCount;
            root["returnedCount"] = resultsArray.Count;
            root["truncated"] = matchedCount > resultsArray.Count;
            root["items"] = resultsArray;

            return root.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        private static string SetPlayMode(JObject args)
        {
            string state = args["state"]?.ToString();
            if (string.IsNullOrEmpty(state))
                return "에러: state 파라미터가 비어있습니다.";

            switch (state.ToLower())
            {
                case "play":
                    EditorApplication.isPlaying = true;
                    return "성공: 플레이 모드 진입";
                case "stop":
                    EditorApplication.isPlaying = false;
                    return "성공: 플레이 모드 정지";
                case "pause":
                    EditorApplication.isPaused = true;
                    return "성공: 플레이 모드 일시정지";
                case "unpause":
                    EditorApplication.isPaused = false;
                    return "성공: 플레이 모드 일시정지 해제";
                default:
                    return $"에러: 알 수 없는 플레이 모드 상태 '{state}'";
            }
        }

        #endregion

        #region Custom [AiTool] Execution

        private static string ExecuteCustomTool(MethodInfo method, JObject arguments)
        {
            ParameterInfo[] parameters = method.GetParameters();
            object[] paramValues = new object[parameters.Length];

            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo p = parameters[i];
                if (arguments != null && arguments.TryGetValue(p.Name, out JToken token))
                {
                    paramValues[i] = DeserializeToolArgument(token, p.ParameterType, p.Name);
                }
                else if (p.HasDefaultValue)
                {
                    paramValues[i] = p.DefaultValue;
                }
                else
                {
                    throw new ArgumentException($"필수 인자 '{p.Name}'이 전달되지 않았습니다.");
                }
            }

            object result = method.Invoke(null, paramValues);
            if (result == null)
            {
                return "성공 (반환값 없음)";
            }

            if (result is string str)
            {
                return str;
            }

            return JsonConvert.SerializeObject(result, Formatting.Indented);
        }

        #endregion

        #region Utilities

        private static string MapTypeToJsonSchemaType(Type type)
        {
            if (type == typeof(string)) return "string";
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)) return "integer";
            if (type == typeof(float) || type == typeof(double) || type == typeof(decimal)) return "number";
            if (type == typeof(bool)) return "boolean";
            if (type.IsArray || (type.IsGenericType && typeof(IEnumerable<JToken>).IsAssignableFrom(type))) return "array";

            return "string"; // 기본값
        }

        private static JObject BuildParameterSchema(string toolName, ParameterInfo param)
        {
            Type type = param.ParameterType;
            string name = param.Name ?? "";
            string lowerName = name.ToLowerInvariant();

            if (type == typeof(Vector3))
            {
                return BuildVector3Schema();
            }

            if (type == typeof(Vector2))
            {
                return BuildVector2Schema();
            }

            if (type == typeof(Color))
            {
                return BuildColorSchema();
            }

            if (type == typeof(string) && lowerName.EndsWith("json", StringComparison.Ordinal))
            {
                var schema = new JObject
                {
                    ["oneOf"] = new JArray
                    {
                        new JObject { ["type"] = "string" },
                        new JObject { ["type"] = "object" },
                        new JObject { ["type"] = "array" }
                    }
                };

                if (lowerName.Contains("position") || lowerName.Contains("rotation") || lowerName.Contains("scale"))
                {
                    schema["examples"] = new JArray { new JObject { ["x"] = 0, ["y"] = 1, ["z"] = 0 } };
                }
                else if (lowerName.Contains("color"))
                {
                    schema["examples"] = new JArray { "#22CCFF", new JObject { ["r"] = 0.1, ["g"] = 0.8, ["b"] = 1, ["a"] = 1 } };
                }
                else if (lowerName.Contains("targetinstanceids"))
                {
                    schema["examples"] = new JArray { new JArray { 12345, 67890 } };
                }
                else if (lowerName.Contains("light"))
                {
                    schema["examples"] = new JArray
                    {
                        new JObject
                        {
                            ["type"] = "Point",
                            ["intensity"] = 1.5,
                            ["position"] = new JObject { ["x"] = 0, ["y"] = 2, ["z"] = 0 }
                        }
                    };
                }
                else if (lowerName.Contains("override"))
                {
                    schema["examples"] = new JArray
                    {
                        new JArray
                        {
                            new JObject { ["original"] = "Idle", ["replacementPath"] = "Assets/.../Idle.anim" }
                        }
                    };
                }

                return schema;
            }

            return new JObject { ["type"] = MapTypeToJsonSchemaType(type) };
        }

        private static JObject BuildVector3Schema()
        {
            return new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["x"] = new JObject { ["type"] = "number" },
                    ["y"] = new JObject { ["type"] = "number" },
                    ["z"] = new JObject { ["type"] = "number" }
                },
                ["required"] = new JArray { "x", "y", "z" }
            };
        }

        private static JObject BuildVector2Schema()
        {
            return new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["x"] = new JObject { ["type"] = "number" },
                    ["y"] = new JObject { ["type"] = "number" }
                },
                ["required"] = new JArray { "x", "y" }
            };
        }

        private static JObject BuildColorSchema()
        {
            return new JObject
            {
                ["oneOf"] = new JArray
                {
                    new JObject { ["type"] = "string", ["description"] = "HTML color string, e.g. #22CCFF." },
                    new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["r"] = new JObject { ["type"] = "number" },
                            ["g"] = new JObject { ["type"] = "number" },
                            ["b"] = new JObject { ["type"] = "number" },
                            ["a"] = new JObject { ["type"] = "number" }
                        }
                    }
                }
            };
        }

        private static string GetParameterDescription(string toolName, ParameterInfo param)
        {
            string name = param.Name ?? "";
            string lowerName = name.ToLowerInvariant();
            string typeName = param.ParameterType.Name;

            if (lowerName.EndsWith("json", StringComparison.Ordinal))
            {
                if (lowerName.Contains("position") || lowerName.Contains("rotation") || lowerName.Contains("scale"))
                {
                    return "JSON vector object, e.g. {\"x\":0,\"y\":1,\"z\":0}.";
                }
                if (lowerName.Contains("color"))
                {
                    return "JSON color object or HTML color string, e.g. {\"r\":0.1,\"g\":0.8,\"b\":1,\"a\":1} or \"#22CCFF\".";
                }
                if (lowerName.Contains("targetinstanceids"))
                {
                    return "JSON array of Unity instance IDs, e.g. [12345,67890].";
                }
                if (lowerName.Contains("propertyoverride"))
                {
                    return "JSON object of material shader properties to set, e.g. {\"_BaseColor\":\"#22CCFF\",\"_Metallic\":0.2}. Unsupported properties are ignored.";
                }
                if (lowerName.Contains("override"))
                {
                    return "JSON array/object for overrides. For animation overrides use [{\"original\":\"Idle\",\"replacementPath\":\"Assets/.../Idle.fbx\"}].";
                }
                if (lowerName.Contains("light"))
                {
                    return "JSON light spec with optional type, color, intensity, range, spotAngle, shadows, position, rotation, scale, parentName.";
                }
                return $"JSON string consumed by {toolName}.";
            }

            if (lowerName == "pathcontains")
            {
                return "Optional case-insensitive asset path substring, e.g. Motion_WithRifle or Core/Art/Materials.";
            }
            if (lowerName.Contains("path"))
            {
                return "Unity project asset path under Assets/..., e.g. Assets/Characters/ExampleAnimator.overrideController.";
            }
            if (lowerName.Contains("instanceid"))
            {
                return "Unity InstanceID from inspect/get_scene_hierarchy output.";
            }
            if (lowerName == "dryrun")
            {
                return "Default true. When true, returns the planned changes without modifying the scene or assets.";
            }
            if (lowerName == "allowsharedassetmutation")
            {
                return "Default false. Must be true before shared Material asset properties can be changed.";
            }
            if (lowerName == "usesharedmaterial")
            {
                return "Default false for safer per-renderer material instances. Set true only when assigning or intentionally editing a shared Material asset.";
            }
            if (lowerName == "savescene")
            {
                return "Save the open scene after successful changes. Default false unless the tool declares otherwise.";
            }
            if (lowerName == "compact")
            {
                return "Default true. Keep output token-efficient; set false only for detailed inspection.";
            }
            if (lowerName == "maxresults")
            {
                return "Maximum number of items returned to keep responses bounded.";
            }
            if (lowerName.Contains("filter"))
            {
                return "Case-insensitive substring filter for names or paths.";
            }

            return $"Type: {typeName}";
        }

        private static string ToSnakeCase(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return Regex.Replace(
                Regex.Replace(
                    Regex.Replace(text, @"([\p{Lu}]+)([\p{Lu}][\p{Ll}])", "$1_$2"),
                    @"([\p{Ll}\d])([\p{Lu}])",
                    "$1_$2"
                ),
                @"\s+",
                "_"
            ).ToLower();
        }

        private static JObject Vector3ToJson(Vector3 value)
        {
            var obj = new JObject();
            obj["x"] = Math.Round(value.x, 3);
            obj["y"] = Math.Round(value.y, 3);
            obj["z"] = Math.Round(value.z, 3);
            return obj;
        }

        private static Type FindTypeInLoadedAssemblies(string typeName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(typeName);
                if (type != null) return type;

                // 네임스페이스 없이 비교
                type = assembly.GetType("UnityEngine." + typeName);
                if (type != null) return type;
            }
            return null;
        }

        private static void ApplyPropertiesToComponent(Component comp, JObject properties)
        {
            Type compType = comp.GetType();
            foreach (var kvp in properties)
            {
                string propName = kvp.Key;
                JToken valueToken = kvp.Value;

                // 1) 프로퍼티 우선 시도
                PropertyInfo propInfo = compType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (propInfo != null && propInfo.CanWrite)
                {
                    object convertedValue = DeserializeValueForType(valueToken, propInfo.PropertyType);
                    propInfo.SetValue(comp, convertedValue);
                    continue;
                }

                // 2) 필드 시도
                FieldInfo fieldInfo = compType.GetField(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (fieldInfo != null)
                {
                    object convertedValue = DeserializeValueForType(valueToken, fieldInfo.FieldType);
                    fieldInfo.SetValue(comp, convertedValue);
                }
            }
        }

        private static object DeserializeValueForType(JToken token, Type targetType)
        {
            // Vector3, Vector2, Color 등의 특수 타입 파싱 지원
            if (targetType == typeof(Vector3))
            {
                float x = token["x"]?.Value<float>() ?? 0;
                float y = token["y"]?.Value<float>() ?? 0;
                float z = token["z"]?.Value<float>() ?? 0;
                return new Vector3(x, y, z);
            }
            if (targetType == typeof(Vector2))
            {
                float x = token["x"]?.Value<float>() ?? 0;
                float y = token["y"]?.Value<float>() ?? 0;
                return new Vector2(x, y);
            }
            if (targetType == typeof(Color))
            {
                float r = token["r"]?.Value<float>() ?? 1;
                float g = token["g"]?.Value<float>() ?? 1;
                float b = token["b"]?.Value<float>() ?? 1;
                float a = token["a"]?.Value<float>() ?? 1;
                return new Color(r, g, b, a);
            }

            return token.ToObject(targetType);
        }

        private static object DeserializeToolArgument(JToken token, Type targetType, string paramName)
        {
            if (targetType == typeof(string) && IsJsonStringParameter(paramName) &&
                (token.Type == JTokenType.Object || token.Type == JTokenType.Array))
            {
                return token.ToString(Formatting.None);
            }

            return DeserializeValueForType(token, targetType);
        }

        private static bool IsJsonStringParameter(string paramName)
        {
            return !string.IsNullOrEmpty(paramName) && paramName.EndsWith("Json", StringComparison.Ordinal);
        }

        private static JObject NormalizeToolResult(string rawResult)
        {
            var resultObj = new JObject
            {
                ["success"] = true
            };

            if (string.IsNullOrWhiteSpace(rawResult))
            {
                resultObj["result"] = "";
                return resultObj;
            }

            string trimmed = rawResult.Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    JToken parsed = JToken.Parse(trimmed);
                    if (parsed is JObject parsedObj)
                    {
                        if (parsedObj["success"]?.Type == JTokenType.Boolean)
                        {
                            resultObj["success"] = parsedObj["success"].Value<bool>();
                        }

                        if (parsedObj["error"] != null)
                        {
                            resultObj["error"] = parsedObj["error"];
                        }

                        if (parsedObj["warnings"] != null)
                        {
                            resultObj["warnings"] = parsedObj["warnings"];
                        }

                        if (parsedObj["dryRun"] != null)
                        {
                            resultObj["dryRun"] = parsedObj["dryRun"];
                        }

                        resultObj["result"] = parsedObj;
                        return resultObj;
                    }

                    resultObj["result"] = parsed;
                    return resultObj;
                }
                catch
                {
                    // 문자열 결과로 계속 처리합니다.
                }
            }

            bool isStringError = trimmed.StartsWith("에러:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase);
            resultObj["success"] = !isStringError;
            if (isStringError)
            {
                resultObj["error"] = trimmed;
            }
            resultObj["result"] = rawResult;
            return resultObj;
        }

        private static JObject ErrorResult(string message, string details = null)
        {
            var resultObj = new JObject
            {
                ["success"] = false,
                ["error"] = message,
                ["result"] = ""
            };

            if (!string.IsNullOrWhiteSpace(details))
            {
                resultObj["details"] = details;
            }

            return resultObj;
        }

        #endregion
    }
}

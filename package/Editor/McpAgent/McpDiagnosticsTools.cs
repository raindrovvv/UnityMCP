using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityMcpAgent.Editor
{
    public static class McpDiagnosticsTools
    {
        private const int DefaultPort = 24892;
        private const string PortSessionKey = "UnityMcpAgent.Server.Port";
        private const string DesiredRunningSessionKey = "UnityMcpAgent.Server.DesiredRunning";
        private static readonly string TokenFilePath = Path.Combine(Application.dataPath, "..", "Library", "UnityMcpAgent", "token.txt");

        [AiTool("Unity MCP 연결/환경 진단 정보를 반환합니다. 설치 확인, 도구 스캔, 토큰/포트/씬 상태 점검에 사용하세요.", "mcp_diagnose")]
        public static string McpDiagnose(bool includeToolNames = true, bool compact = true)
        {
            JArray tools = McpTools.GetCustomToolsSchema();
            Scene activeScene = SceneManager.GetActiveScene();
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

            var result = new JObject
            {
                ["status"] = "ok",
                ["diagnosticMeaning"] = "If this response is visible in your AI client, the bridge-to-Unity execute path is working.",
                ["unity"] = new JObject
                {
                    ["version"] = Application.unityVersion,
                    ["platform"] = Application.platform.ToString(),
                    ["isEditor"] = Application.isEditor,
                    ["isPlaying"] = EditorApplication.isPlaying,
                    ["isCompiling"] = EditorApplication.isCompiling,
                    ["isUpdating"] = EditorApplication.isUpdating
                },
                ["project"] = new JObject
                {
                    ["root"] = projectRoot,
                    ["assetsPath"] = Application.dataPath
                },
                ["scene"] = new JObject
                {
                    ["name"] = activeScene.name,
                    ["path"] = activeScene.path,
                    ["isLoaded"] = activeScene.isLoaded,
                    ["isDirty"] = activeScene.isDirty,
                    ["rootCount"] = activeScene.IsValid() ? activeScene.rootCount : 0
                },
                ["server"] = new JObject
                {
                    ["port"] = SessionState.GetInt(PortSessionKey, DefaultPort),
                    ["desiredRunning"] = SessionState.GetBool(DesiredRunningSessionKey, false),
                    ["tokenFilePath"] = TokenFilePath,
                    ["tokenFileExists"] = File.Exists(TokenFilePath),
                    ["tokenFileReadable"] = CanReadTokenFile()
                },
                ["tools"] = new JObject
                {
                    ["registeredCount"] = tools.Count,
                    ["names"] = includeToolNames ? new JArray(tools.Select(tool => tool["name"]?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name))) : null
                },
                ["nextChecks"] = new JArray
                {
                    "If tools/list does not show custom tools, click C# tool rescan in the Unity MCP window.",
                    "If tools/call fails with unauthorized, restart the Unity MCP server so the bridge can read the generated token.",
                    "On Windows Access is denied errors, run the netsh urlacl commands from docs/WINDOWS.md."
                }
            };

            return result.ToString(compact ? Formatting.None : Formatting.Indented);
        }

        private static bool CanReadTokenFile()
        {
            try
            {
                return File.Exists(TokenFilePath) && !string.IsNullOrWhiteSpace(File.ReadAllText(TokenFilePath).Trim());
            }
            catch
            {
                return false;
            }
        }
    }
}

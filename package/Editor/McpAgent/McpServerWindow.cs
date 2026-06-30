using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnityMcpAgent.Editor
{
    [InitializeOnLoad]
    public class McpServerWindow : EditorWindow
    {
        private const int DefaultPort = 24892;
        private const string DesiredRunningSessionKey = "UnityMcpAgent.Server.DesiredRunning";
        private const string PortSessionKey = "UnityMcpAgent.Server.Port";
        private const string TokenSessionKey = "UnityMcpAgent.Server.Token";
        private static readonly string TokenFilePath = Path.Combine(Application.dataPath, "..", "Library", "UnityMcpAgent", "token.txt");
        private static int _port = DefaultPort;
        private static string _authToken;
        private static HttpListener _listener;
        private static bool _isRunning = false;
        private static ConcurrentQueue<McpHttpRequest> _pendingRequests = new ConcurrentQueue<McpHttpRequest>();
        private static StringBuilder _logBuffer = new StringBuilder();
        private static readonly object LogLock = new object();
        private static Vector2 _logScroll;
        private static Dictionary<string, DateTime> _connectedClients = new Dictionary<string, DateTime>();
        private static string _startupHint;

        // HTTP 요청을 관리하기 위한 내부 클래스
        private class McpHttpRequest
        {
            public HttpListenerContext Context { get; }
            public TaskCompletionSource<string> Tcs { get; }
            public string Path { get; }
            public string Method { get; }
            public string Body { get; }
            public string ClientName { get; }

            public McpHttpRequest(HttpListenerContext context, string path, string method, string body, string clientName)
            {
                Context = context;
                Path = path;
                Method = method;
                Body = body;
                ClientName = clientName;
                Tcs = new TaskCompletionSource<string>();
            }
        }

        static McpServerWindow()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= HandleBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += HandleBeforeAssemblyReload;
        }

        [MenuItem("Window/MCP Agent Server")]
        public static void ShowWindow()
        {
            var window = GetWindow<McpServerWindow>("MCP Agent Server");
            window.minSize = new Vector2(400, 350);
            window.Show();
        }

        [MenuItem("Tools/Unity MCP/Start Agent Server")]
        public static void StartServerFromMenu()
        {
            StartServer();
            ShowWindow();
        }

        [MenuItem("Tools/Unity MCP/Stop Agent Server")]
        public static void StopServerFromMenu()
        {
            StopServer();
            ShowWindow();
        }

        private void OnEnable()
        {
            // 에디터 컴파일 시 스캔 상태 최신화
            McpTools.ScanCustomTools();
            EnsureMainThreadQueueProcessing();
        }

        private void OnDisable()
        {
            // 창이 닫혀도 서버가 꺼지지 않고 유지되기를 원할 수 있으므로,
            // 윈도우 라이프사이클과 서버 동작 상태를 강제 결합하지 않습니다.
        }

        private void OnGUI()
        {
            GUILayout.Space(10);
            GUILayout.Label("Unity MCP Agent Server", EditorStyles.boldLabel);
            GUILayout.Label("유니티 에디터를 Claude Code, Antigravity 등의 AI 에이전트와 연결합니다.", EditorStyles.miniLabel);

            GUILayout.Space(10);

            // 상태 표시 영역
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("서버 상태: ", GUILayout.Width(70));
                if (_isRunning)
                {
                    GUI.color = Color.green;
                    GUILayout.Label("● RUNNING", EditorStyles.boldLabel);
                }
                else
                {
                    GUI.color = Color.red;
                    GUILayout.Label("● STOPPED", EditorStyles.boldLabel);
                }
                GUI.color = Color.white;
            }

            GUILayout.Space(10);

            // 설정 필드
            using (new EditorGUI.DisabledScope(_isRunning))
            {
                _port = EditorGUILayout.IntField("HTTP 포트 번호", _port);
            }

            GUILayout.Space(15);

            // 제어 버튼
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!_isRunning)
                {
                    if (GUILayout.Button("서버 시작", GUILayout.Height(30)))
                    {
                        StartServer();
                    }
                }
                else
                {
                    if (GUILayout.Button("서버 중지", GUILayout.Height(30)))
                    {
                        StopServer();
                    }
                }

                if (GUILayout.Button("C# 도구 재스캔", GUILayout.Height(30), GUILayout.Width(110)))
                {
                    McpTools.ScanCustomTools();
                    Log("C# AI 도구 목록을 수동으로 재스캔했습니다.");
                }
            }

            GUILayout.Space(15);

            DrawConnectedClients();

            GUILayout.Space(15);

            if (!string.IsNullOrEmpty(_startupHint))
            {
                EditorGUILayout.HelpBox(_startupHint, MessageType.Warning);
                GUILayout.Space(10);
            }

            // 로그 영역
            GUILayout.Label("서버 콘솔 로그", EditorStyles.boldLabel);
            _logScroll = EditorGUILayout.BeginScrollView(_logScroll, EditorStyles.helpBox, GUILayout.Height(150));

            // GUI Layout의 제약 상 너무 긴 로그는 성능 저하를 유발하므로 최근 로그 2000글자만 보여줍니다.
            string logText = _logBuffer.Length > 4000 ? _logBuffer.ToString(_logBuffer.Length - 4000, 4000) : _logBuffer.ToString();
            EditorGUILayout.TextArea(logText, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("로그 지우기", GUILayout.Width(90)))
            {
                _logBuffer.Clear();
            }

            GUILayout.Space(10);

            // CLI 연동 팁 정보 박스
            EditorGUILayout.HelpBox($"[에이전트 연결 정보]\n* URL: http://localhost:{_port}\n* 중계 서버(bridge) 설정 시 아래 경로를 사용하세요.\n  node \"[프로젝트루트]/mcp-bridge/index.js\"", MessageType.Info);
        }

        private static void DrawConnectedClients()
        {
            GUILayout.Label("연결된 AI 도구", EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (_connectedClients.Count == 0)
                {
                    GUILayout.Label("아직 연결된 AI 도구가 없습니다.", EditorStyles.miniLabel);
                    return;
                }

                foreach (var client in _connectedClients)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUI.color = Color.green;
                        GUILayout.Label("●", GUILayout.Width(18));
                        GUI.color = Color.white;
                        GUILayout.Label(client.Key, EditorStyles.boldLabel);
                        GUILayout.FlexibleSpace();
                        GUILayout.Label($"마지막 요청 {client.Value:HH:mm:ss}", EditorStyles.miniLabel);
                    }
                }
            }
        }

        private static void Log(string message)
        {
            string log = $"[{DateTime.Now:HH:mm:ss}] {message}\n";
            lock (LogLock)
            {
                _logBuffer.Append(log);
            }
        }

        private static void StartServer()
        {
            if (_isRunning) return;

            try
            {
                _startupHint = null;
                EnsureAuthToken();
                EnsureMainThreadQueueProcessing();
                StartListenerWithFallback();
                _isRunning = true;
                SessionState.SetBool(DesiredRunningSessionKey, true);
                SessionState.SetInt(PortSessionKey, _port);
                Log($"MCP HTTP 서버가 포트 {_port}에서 시작되었습니다.");

                // 비동기 요청 수신 루프 실행
                Task.Run(() => ListenLoop());
            }
            catch (Exception ex)
            {
                Log($"서버 시작 오류: {ex.Message}");
                _startupHint = BuildStartupHint(ex);
                _isRunning = false;
                SessionState.SetBool(DesiredRunningSessionKey, false);
                if (_listener != null)
                {
                    _listener.Close();
                    _listener = null;
                }
            }
        }

        private static void StartListenerWithFallback()
        {
            string localhostPrefix = $"http://localhost:{_port}/";
            string ipv4Prefix = $"http://127.0.0.1:{_port}/";

            try
            {
                _listener = CreateListener(localhostPrefix, ipv4Prefix);
                _listener.Start();
            }
            catch (HttpListenerException ex) when (Application.platform == RuntimePlatform.WindowsEditor)
            {
                CloseListener();

                try
                {
                    _listener = CreateListener(localhostPrefix);
                    _listener.Start();
                    Log($"Windows에서 127.0.0.1 바인딩 실패 후 localhost 전용으로 재시작했습니다. 원인: {ex.Message}");
                }
                catch
                {
                    CloseListener();
                    throw;
                }
            }
        }

        private static HttpListener CreateListener(params string[] prefixes)
        {
            var listener = new HttpListener();
            foreach (string prefix in prefixes)
            {
                listener.Prefixes.Add(prefix);
            }

            return listener;
        }

        private static void CloseListener()
        {
            if (_listener == null)
            {
                return;
            }

            _listener.Close();
            _listener = null;
        }

        private static string BuildStartupHint(Exception ex)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                return $"서버를 시작하지 못했습니다: {ex.Message}";
            }

            if (ex is HttpListenerException)
            {
                return "Windows에서 MCP 서버 포트 권한을 얻지 못했습니다.\n"
                    + "관리자 PowerShell에서 아래 명령을 한 번 실행한 뒤 Unity MCP 서버를 다시 시작하세요.\n\n"
                    + $"netsh http add urlacl url=http://localhost:{_port}/ user=%USERNAME%\n"
                    + $"netsh http add urlacl url=http://127.0.0.1:{_port}/ user=%USERNAME%\n\n"
                    + "이미 등록된 포트이거나 다른 앱이 사용 중이면 HTTP 포트 번호를 바꿔 다시 시도하세요.";
            }

            return $"Windows에서 MCP 서버를 시작하지 못했습니다: {ex.Message}";
        }

        private static void StopServer()
        {
            StopServer(false);
        }

        private static void StopServer(bool preserveDesiredState)
        {
            if (!_isRunning) return;

            _isRunning = false;
            if (!preserveDesiredState)
            {
                SessionState.SetBool(DesiredRunningSessionKey, false);
            }

            try
            {
                if (_listener != null)
                {
                    _listener.Stop();
                    CloseListener();
                }
                Log("MCP HTTP 서버가 중지되었습니다.");
            }
            catch (Exception ex)
            {
                Log($"서버 중지 오류: {ex.Message}");
            }
        }

        private static async Task ListenLoop()
        {
            while (_isRunning && _listener != null && _listener.IsListening)
            {
                try
                {
                    HttpListenerContext context = await _listener.GetContextAsync();
                    string path = context.Request.Url.AbsolutePath;
                    string method = context.Request.HttpMethod;
                    string body = "";

                    if (method == "POST")
                    {
                        using (var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding))
                        {
                            body = await reader.ReadToEndAsync();
                        }
                    }

                    // 메인 스레드 큐에 넣어 처리 예약
                    string clientName = GetClientName(context.Request);
                    if (!IsAuthorizedRequest(context.Request))
                    {
                        await WriteResponse(context, BuildUnauthorizedResponse(), HttpStatusCode.Unauthorized);
                        Log($"[{clientName}] 인증 실패: {method} {path}");
                        continue;
                    }

                    var req = new McpHttpRequest(context, path, method, body, clientName);
                    _pendingRequests.Enqueue(req);

                    // 메인 스레드 작업이 완료될 때까지 비동기 대기
                    string responseJson = await req.Tcs.Task;

                    // 응답 작성
                    await WriteResponse(context, responseJson, HttpStatusCode.OK);
                }
                catch (HttpListenerException)
                {
                    // 서버가 Stop될 때 발생하는 익셉션은 정상적이므로 무시
                }
                catch (Exception ex)
                {
                    Log($"HTTP 요청 수신 핸들러 에러: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Unity Editor 메인 스레드 업데이트 틱에서 대기열의 요청을 하나씩 꺼내 처리합니다.
        /// 이를 통해 Unity API를 메인 스레드에서 안전하게 호출할 수 있게 됩니다.
        /// </summary>
        private static void ProcessMainThreadQueue()
        {
            if (_pendingRequests.IsEmpty) return;

            // 틱당 최대 10개의 대기 요청을 처리합니다 (프레임 스파이크 방지)
            int processedCount = 0;
            while (processedCount < 10 && _pendingRequests.TryDequeue(out McpHttpRequest req))
            {
                processedCount++;
                try
                {
                    string responseString = "";
                    RegisterClient(req.ClientName);

                    if (req.Path == "/tools" && req.Method == "GET")
                    {
                        var toolsObj = new JObject();
                        toolsObj["tools"] = McpTools.GetCustomToolsSchema();
                        responseString = toolsObj.ToString(Formatting.None);
                        Log($"[{req.ClientName}] 도구 목록 조회 요청 수신 (GET /tools)");
                    }
                    else if (req.Path == "/execute" && req.Method == "POST")
                    {
                        var executeReq = JsonConvert.DeserializeObject<JObject>(req.Body);
                        string toolName = executeReq["tool"]?.ToString();
                        JObject args = executeReq["arguments"] as JObject ?? new JObject();

                        Log($"[{req.ClientName}] 도구 실행 요청 수신: {toolName}");

                        JObject result = McpTools.ExecuteTool(toolName, args);
                        responseString = result.ToString(Formatting.None);
                    }
                    else
                    {
                        var errObj = new JObject();
                        errObj["success"] = false;
                        errObj["result"] = $"지원하지 않는 경로 또는 HTTP 메서드입니다: {req.Method} {req.Path}";
                        responseString = errObj.ToString(Formatting.None);
                        Log($"[{req.ClientName}] 지원되지 않는 요청: {req.Method} {req.Path}");
                    }

                    req.Tcs.SetResult(responseString);
                }
                catch (Exception ex)
                {
                    var errObj = new JObject();
                    errObj["success"] = false;
                    errObj["result"] = $"Unity 메인 스레드 실행 에러: {ex.Message}";
                    req.Tcs.SetResult(errObj.ToString(Formatting.None));
                    Log($"요청 처리 에러: {ex.Message}");
                }
            }
        }

        private static void EnsureMainThreadQueueProcessing()
        {
            EditorApplication.update -= ProcessMainThreadQueue;
            EditorApplication.update += ProcessMainThreadQueue;
        }

        private static void EnsureAuthToken()
        {
            if (!string.IsNullOrWhiteSpace(_authToken))
            {
                return;
            }

            _authToken = SessionState.GetString(TokenSessionKey, "");
            if (string.IsNullOrWhiteSpace(_authToken) && File.Exists(TokenFilePath))
            {
                _authToken = File.ReadAllText(TokenFilePath).Trim();
            }

            if (string.IsNullOrWhiteSpace(_authToken))
            {
                _authToken = Guid.NewGuid().ToString("N");
            }

            SessionState.SetString(TokenSessionKey, _authToken);
            Directory.CreateDirectory(Path.GetDirectoryName(TokenFilePath));
            File.WriteAllText(TokenFilePath, _authToken);
        }

        private static bool IsAuthorizedRequest(HttpListenerRequest request)
        {
            EnsureAuthToken();
            string token = request.Headers["X-Unity-MCP-Token"];
            return !string.IsNullOrWhiteSpace(token) && string.Equals(token.Trim(), _authToken, StringComparison.Ordinal);
        }

        private static string BuildUnauthorizedResponse()
        {
            var obj = new JObject();
            obj["success"] = false;
            obj["result"] = "인증 실패: mcp-bridge/index.js가 생성된 로컬 Unity MCP 토큰을 보내야 합니다.";
            return obj.ToString(Formatting.None);
        }

        private static async Task WriteResponse(HttpListenerContext context, string responseJson, HttpStatusCode statusCode)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(responseJson);
            context.Response.ContentLength64 = buffer.Length;
            context.Response.ContentType = "application/json";
            context.Response.Headers.Add("Access-Control-Allow-Origin", "http://localhost");
            context.Response.StatusCode = (int)statusCode;

            await context.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        private static string GetClientName(HttpListenerRequest request)
        {
            string clientName = request.Headers["X-Unity-MCP-Client"];
            if (string.IsNullOrWhiteSpace(clientName))
            {
                clientName = request.UserAgent;
            }

            return string.IsNullOrWhiteSpace(clientName) ? "알 수 없는 AI 도구" : clientName.Trim();
        }

        private static void RegisterClient(string clientName)
        {
            _connectedClients[clientName] = DateTime.Now;
        }

        private static void HandleBeforeAssemblyReload()
        {
            SessionState.SetBool(DesiredRunningSessionKey, _isRunning);
            SessionState.SetInt(PortSessionKey, _port);
            StopServer(true);
        }

        // 스크립트 컴파일/도메인 리로드 뒤, 사용자가 켜 둔 서버를 자동 복구합니다.
        [InitializeOnLoadMethod]
        private static void RestoreServerAfterDomainReload()
        {
            _port = SessionState.GetInt(PortSessionKey, DefaultPort);
            if (!SessionState.GetBool(DesiredRunningSessionKey, false))
            {
                return;
            }

            EditorApplication.delayCall += () =>
            {
                if (!_isRunning)
                {
                    StartServer();
                    Log("도메인 리로드 후 MCP HTTP 서버를 자동 재시작했습니다.");
                }
            };
        }
    }
}

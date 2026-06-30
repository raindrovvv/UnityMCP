import readline from "readline";
import fs from "fs";
import path from "path";
import { fileURLToPath } from "url";

const UNITY_PORT = Number.parseInt(process.env.UNITY_MCP_PORT || "24892", 10);
const UNITY_URLS = [`http://localhost:${UNITY_PORT}`, `http://[::1]:${UNITY_PORT}`, `http://127.0.0.1:${UNITY_PORT}`];
const CLIENT_NAME = process.env.UNITY_MCP_CLIENT_NAME || process.env.MCP_CLIENT_NAME || "MCP Bridge";
const BRIDGE_DIR = path.dirname(fileURLToPath(import.meta.url));
const PROJECT_ROOT = process.env.UNITY_MCP_PROJECT_ROOT
  ? path.resolve(process.env.UNITY_MCP_PROJECT_ROOT)
  : path.resolve(BRIDGE_DIR, "..");
const TOKEN_FILE = process.env.UNITY_MCP_TOKEN_FILE
  ? path.resolve(process.env.UNITY_MCP_TOKEN_FILE)
  : path.join(PROJECT_ROOT, "Library", "UnityMcpAgent", "token.txt");
const TOOLS_TIMEOUT_MS = Number.parseInt(process.env.UNITY_MCP_TOOLS_TIMEOUT_MS || "1000", 10);
const EXECUTE_TIMEOUT_MS = Number.parseInt(process.env.UNITY_MCP_EXECUTE_TIMEOUT_MS || "30000", 10);

function getUnityMcpToken() {
  if (process.env.UNITY_MCP_TOKEN) {
    return process.env.UNITY_MCP_TOKEN;
  }

  try {
    return fs.readFileSync(TOKEN_FILE, "utf8").trim();
  } catch {
    return "";
  }
}

function buildUnityRequestHeaders(extraHeaders = {}) {
  return {
    "Accept": "application/json",
    "User-Agent": `Unity-MCP-Bridge/${CLIENT_NAME}`,
    "X-Unity-MCP-Client": CLIENT_NAME,
    "X-Unity-MCP-Token": getUnityMcpToken(),
    ...extraHeaders
  };
}

async function fetchWithTimeout(url, options = {}, timeoutMs = EXECUTE_TIMEOUT_MS) {
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeoutMs);

  try {
    return await fetch(url, {
      ...options,
      signal: controller.signal
    });
  } finally {
    clearTimeout(timeoutId);
  }
}

async function readJsonResponse(response) {
  const text = await response.text();
  if (!text) {
    return {};
  }

  try {
    return JSON.parse(text);
  } catch (error) {
    return {
      success: false,
      error: `Unity returned invalid JSON: ${error.message}`,
      result: text
    };
  }
}

function formatUnityToolResult(result) {
  if (result && typeof result === "object") {
    const body = {
      success: result.success !== false
    };

    if (result.result !== undefined) {
      body.result = result.result;
    }
    if (result.error) {
      body.error = result.error;
    }
    if (result.warnings) {
      body.warnings = result.warnings;
    }
    if (result.dryRun !== undefined) {
      body.dryRun = result.dryRun;
    }

    return JSON.stringify(body, null, 2);
  }

  return String(result ?? "");
}

// 기본 내장 도구 스키마 정의
const BUILTIN_TOOLS = [
  {
    name: "get_scene_hierarchy",
    description: "Get the active scene hierarchy. Defaults to a compact, token-efficient tree with instance IDs and transforms; pass compact=false or increase maxDepth only when deeper detail is needed.",
    inputSchema: {
      type: "object",
      properties: {
        maxDepth: {
          type: "integer",
          description: "Maximum child depth to include. Default 4. Use 1-2 for orientation, higher for focused debugging."
        },
        includeComponents: {
          type: "boolean",
          description: "Include component type names. Default false to save tokens."
        },
        includeTransform: {
          type: "boolean",
          description: "Include position/rotation/scale. Default true."
        },
        nameFilter: {
          type: "string",
          description: "Optional case-insensitive name/path substring filter. Returns matching branches only."
        },
        compact: {
          type: "boolean",
          description: "Return compact JSON. Default true. Set false for full object metadata."
        }
      }
    }
  },
  {
    name: "modify_scene_object",
    description: "Create, modify, or delete GameObjects and their components in the active scene.",
    inputSchema: {
      type: "object",
      properties: {
        action: {
          type: "string",
          enum: ["create", "update", "delete"],
          description: "Action to perform on the GameObject"
        },
        instanceId: {
          type: "integer",
          description: "The InstanceID of the GameObject (required for update and delete)"
        },
        name: {
          type: "string",
          description: "Name of the GameObject (used when creating or renaming)"
        },
        parentInstanceId: {
          type: "integer",
          description: "Optional InstanceID of the parent GameObject to set"
        },
        components: {
          type: "array",
          items: {
            type: "object",
            properties: {
              type: { type: "string", description: "Component type name (e.g., Transform, BoxCollider, Light)" },
              properties: {
                type: "object",
                description: "Key-value pairs of component properties to set (e.g. for Transform, properties like position: {x: 0, y: 1, z: 0} or localScale)"
              }
            },
            required: ["type"]
          },
          description: "List of components to add or update. Properties can modify fields/properties on the component."
        },
        dryRun: {
          type: "boolean",
          description: "Default true. Returns the planned create/update/delete without changing the scene. Set false only when ready to mutate."
        }
      },
      required: ["action"]
    }
  },
  {
    name: "search_assets",
    description: "Search project assets. Defaults to compact, limited results so broad prefab searches do not flood the context.",
    inputSchema: {
      type: "object",
      properties: {
        filter: {
          type: "string",
          description: "Search filter (e.g. 't:Prefab player', 't:Scene Lobby', 'TrainingLobby')"
        },
        pathContains: {
          type: "string",
          description: "Optional case-insensitive path substring filter, e.g. 'SciFiOfficeLite/Prefabs'."
        },
        maxResults: {
          type: "integer",
          description: "Maximum assets to return. Default 50."
        },
        compact: {
          type: "boolean",
          description: "Return compact JSON. Default true."
        }
      },
      required: ["filter"]
    }
  },
  {
    name: "set_play_mode",
    description: "Control the Unity Editor Play Mode state.",
    inputSchema: {
      type: "object",
      properties: {
        state: {
          type: "string",
          enum: ["play", "stop", "pause", "unpause"],
          description: "The target Play Mode state"
        }
      },
      required: ["state"]
    }
  }
];

// 유니티 서버로부터 커스텀 툴 및 상태를 조회하는 함수
async function fetchCustomTools() {
  let lastError = "";
  for (const unityUrl of UNITY_URLS) {
    try {
      const response = await fetchWithTimeout(`${unityUrl}/tools`, {
        headers: buildUnityRequestHeaders()
      }, TOOLS_TIMEOUT_MS);

      if (response.ok) {
        const data = await response.json();
        return data.tools || [];
      }

      lastError = `HTTP ${response.status}`;
    } catch (e) {
      lastError = e.name === "AbortError" ? `timeout after ${TOOLS_TIMEOUT_MS}ms` : e.message;
      // 다음 로컬 주소 후보를 시도합니다.
    }
  }

  // stderr로 로깅하여 JSON-RPC stdout 통신 방해 금지
  console.error(`[Unity MCP Bridge] Warning: Failed to connect to Unity HTTP server. (Is Unity MCP server window open?) ${lastError}`);
  return [];
}

// 유니티 서버에 툴 실행을 요청하는 함수
async function executeUnityTool(name, args) {
  let lastError = "";
  for (const unityUrl of UNITY_URLS) {
    try {
      const response = await fetchWithTimeout(`${unityUrl}/execute`, {
        method: "POST",
        headers: buildUnityRequestHeaders({
          "Content-Type": "application/json"
        }),
        body: JSON.stringify({ tool: name, arguments: args })
      }, EXECUTE_TIMEOUT_MS);

      if (!response.ok) {
        const errorText = await response.text();
        return {
          isError: true,
          content: [{ type: "text", text: `Unity Editor Server returned error status ${response.status}: ${errorText}` }]
        };
      }

      const result = await readJsonResponse(response);
      return {
        isError: result.success === false,
        content: [{ type: "text", text: formatUnityToolResult(result) }]
      };
    } catch (e) {
      lastError = e.name === "AbortError" ? `timeout after ${EXECUTE_TIMEOUT_MS}ms` : e.message;
    }
  }

  return {
    isError: true,
    content: [{
      type: "text",
      text: `Failed to connect to Unity Editor MCP Server. Is Unity running and the MCP Web Server enabled? (Error: ${lastError})`
    }]
  };
}

// JSON-RPC stdio 메시지 처리를 위한 readline 설정
const rl = readline.createInterface({
  input: process.stdin,
  output: process.stdout,
  terminal: false
});

rl.on("line", async (line) => {
  if (!line.trim()) return;

  let request;
  try {
    request = JSON.parse(line);
  } catch (err) {
    console.error("[Unity MCP Bridge] Error parsing input line:", err.message);
    sendError(null, -32700, `Parse error: ${err.message}`);
    return;
  }

  try {
    const { method, id, params } = request;

    // JSON-RPC 알림(notification)은 id가 없으므로 응답하지 않음
    if (id === undefined && method !== "notifications/initialized") {
      return;
    }

    if (method === "initialize") {
      sendResponse(id, {
        protocolVersion: "2024-11-05",
        capabilities: {
          tools: {}
        },
        serverInfo: {
          name: "unity-mcp-bridge",
          version: "1.0.0"
        }
      });
    } else if (method === "ping") {
      sendResponse(id, {});
    } else if (method === "tools/list") {
      const customTools = await fetchCustomTools();
      const tools = [...BUILTIN_TOOLS, ...customTools];
      sendResponse(id, { tools });
    } else if (method === "tools/call") {
      if (!params || typeof params.name !== "string") {
        sendError(id, -32602, "Invalid params: tools/call requires a string name.");
        return;
      }

      const { name, arguments: args } = params;
      const result = await executeUnityTool(name, args || {});
      sendResponse(id, result);
    } else if (method === "notifications/initialized" || method === "notifications/cancelled") {
      // 초기화/취소 알림은 응답하지 않음
    } else {
      // 알 수 없는 메서드 에러 처리
      sendError(id, -32601, `Method not found: ${method}`);
    }
  } catch (err) {
    console.error("[Unity MCP Bridge] Error handling request:", err.message);
    sendError(request.id ?? null, -32603, `Internal error: ${err.message}`);
  }
});

function sendResponse(id, result) {
  const response = {
    jsonrpc: "2.0",
    id,
    result
  };
  console.log(JSON.stringify(response));
}

function sendError(id, code, message) {
  const response = {
    jsonrpc: "2.0",
    id,
    error: {
      code,
      message
    }
  };
  console.log(JSON.stringify(response));
}

console.error("[Unity MCP Bridge] Vanilla JS Bridge Server started and listening on stdio.");

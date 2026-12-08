# AI Client Setup

Use absolute paths. Replace `/path/to/...` with your real paths.

## Codex

Add an MCP server entry that runs:

```bash
node /path/to/UnityMCP/bridge/index.js
```

Recommended environment:

```json
{
  "UNITY_MCP_PROJECT_ROOT": "/path/to/MyUnityProject",
  "UNITY_MCP_CLIENT_NAME": "Codex"
}
```

## Claude Code

Use a stdio MCP server command:

```json
{
  "mcpServers": {
    "unity": {
      "command": "node",
      "args": ["/path/to/UnityMCP/bridge/index.js"],
      "env": {
        "UNITY_MCP_PROJECT_ROOT": "/path/to/MyUnityProject",
        "UNITY_MCP_CLIENT_NAME": "Claude Code"
      }
    }
  }
}
```

## Antigravity

Register a stdio MCP server:

```json
{
  "command": "node",
  "args": ["/path/to/UnityMCP/bridge/index.js"],
  "env": {
    "UNITY_MCP_PROJECT_ROOT": "/path/to/MyUnityProject",
    "UNITY_MCP_CLIENT_NAME": "Antigravity"
  }
}
```

## Grok Build

**Works with Grok (xAI).** Grok Build spawns this repository's stdio bridge. The bridge does not call `https://api.x.ai/v1` and does not read `XAI_API_KEY`.

Grok Build's own config is TOML, not the JSON shape used above. Copy [examples/grok.config.example.toml](../examples/grok.config.example.toml) into `~/.grok/config.toml`, or into the Unity project's `.grok/config.toml`. `node` must be on `PATH`. Server names may contain letters, numbers, hyphens, and underscores.

```bash
grok mcp add unity \
  -e UNITY_MCP_PROJECT_ROOT=/absolute/path/to/MyUnityProject \
  -e UNITY_MCP_CLIENT_NAME=Grok \
  -- node /absolute/path/to/UnityMCP/bridge/index.js
```

`grok mcp add` writes `~/.grok/config.toml`. Pass `--scope project` to write `.grok/config.toml` in the current directory. Equivalent block:

```toml
[mcp_servers.unity]
command = "node"
args = ["/absolute/path/to/UnityMCP/bridge/index.js"]
env = { UNITY_MCP_PROJECT_ROOT = "/absolute/path/to/MyUnityProject", UNITY_MCP_CLIENT_NAME = "Grok" }
```

Do not store the Unity token or an API key here. The bridge reads `Library/UnityMcpAgent/token.txt` from `UNITY_MCP_PROJECT_ROOT`.

The bridge answers `initialize` with protocol version `2024-11-05`. Its advertised capabilities are tools only (`tools/list`, `tools/call`). Mutating tools still default to `dryRun=true`. Tell Grok to preview with `dryRun=true` and to apply only after you accept the plan.

Grok truncates a single MCP tool result at 20,000 bytes by default. Hierarchy and asset tools already default to compact output. If a result is cut off, set `GROK_MAX_MCP_OUTPUT_BYTES` or add this to `config.toml`:

```toml
[mcp]
max_output_bytes = 40000
```

After the Unity server is running:

```bash
grok mcp doctor unity
```

`echo_test` is provided by the Unity Editor process. With Unity stopped, a handshake can still list the bridge's built-in tools, and a tool call returns a connection error instead of an echo.

### Other clients that use Grok

Cursor, and any other stdio MCP host, starts the same `node` process. The model does not speak MCP by itself. In Cursor, use the Claude Code JSON block and set `UNITY_MCP_CLIENT_NAME` to `Grok`.

## Common Test Prompt

After Unity server is running, ask your AI client:

```text
Call mcp_diagnose, then list Unity MCP tools, then call echo_test with message "hello unity".
```

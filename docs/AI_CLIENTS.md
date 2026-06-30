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

## Common Test Prompt

After Unity server is running, ask your AI client:

```text
Call mcp_diagnose, then list Unity MCP tools, then call echo_test with message "hello unity".
```

# Install Guide

## Option A: Git URL

You can install the package directly from GitHub:

```text
https://github.com/raindrovvv/UnityMCP.git?path=/package
```

In Unity Package Manager:

```text
+ > Add package from git URL...
```

Paste the URL above.

## Option B: Local Package Manager Path

1. Open Unity Package Manager.
2. Click `+`.
3. Choose `Add package from disk...`.
4. Select `UnityMCP/package/package.json`.

This keeps the package outside your project and is the best option while iterating on the MCP package.

## Option C: Copy Into A Project

Copy the `package/` folder into your Unity project, for example:

```text
MyUnityProject/Packages/com.unitymcp.agent/
```

Then reopen Unity or let the Package Manager refresh.

## Start The Unity Server

In Unity:

```text
Window > MCP Agent Server
```

Click `Server Start`.

The server writes a local token to:

```text
Library/UnityMcpAgent/token.txt
```

The bridge reads this token automatically when `UNITY_MCP_PROJECT_ROOT` points to the same Unity project.

## Verify Bridge

From a terminal:

```bash
UNITY_MCP_PROJECT_ROOT="/path/to/MyUnityProject" node "/path/to/UnityMCP/bridge/index.js"
```

The process should stay open and wait for MCP stdio JSON-RPC messages.

## Verify From An AI Client

After the Unity MCP server is running and your AI client is connected, ask:

```text
Call mcp_diagnose and summarize the Unity MCP setup status.
```

If this works, the bridge-to-Unity execute path is healthy.

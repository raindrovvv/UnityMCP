# Unity MCP Agent

[한국어 README](README.md)

Unity MCP Agent connects the Unity Editor to local AI agents such as Grok Build, Codex, Claude Code, and Antigravity through MCP.

**Works with Grok (xAI).** Grok Build launches `bridge/index.js` as a local stdio MCP server. This repository does not call the xAI API and does not use `XAI_API_KEY`.

Inside Unity, it runs an Editor HTTP server. On the AI client side, `bridge/index.js` runs as a stdio MCP server. This lets an AI agent inspect scenes, search assets, place prefabs, and work with materials, lights, audio, characters, and animation assets through the Unity Editor.

Current status: **beta for developer/team use**. It is intended for trusted local AI agents in local development environments.

## Layout

```text
UnityMCP/
  package/      Unity Editor package installed through Unity Package Manager
  bridge/       Node.js MCP stdio bridge used by AI clients
  docs/         install, Windows, safety, and AI client setup docs
  examples/     Grok Build, Claude Code, and Antigravity configuration examples
```

## Requirements

- Unity 2022.3 or newer
- Node.js 18 or newer
- An AI client that supports MCP stdio servers
- Unity package dependency: `com.unity.nuget.newtonsoft-json`

The dependency is declared in `package/package.json`, so Unity Package Manager should resolve it when the package is installed.

## Quick Setup

### 1. Install the Unity package

You can install directly from the Git URL:

```text
https://github.com/raindrovvv/UnityMCP.git?path=/package
```

In Unity, open Package Manager:

```text
Window > Package Manager > + > Add package from git URL...
```

Paste the URL above.

To install from a local checkout:

In Unity, open Package Manager:

```text
Window > Package Manager > + > Add package from disk...
```

Select:

```text
/path/to/UnityMCP/package/package.json
```

After installation, these Unity menu items should appear:

```text
Window > MCP Agent Server
Tools > Unity MCP > Start Agent Server
Tools > Unity MCP > Stop Agent Server
```

### 2. Start the Unity MCP server

In Unity:

```text
Window > MCP Agent Server
```

Open the window and click `Server Start`.

When the server starts, Unity creates a local token file:

```text
Library/UnityMcpAgent/token.txt
```

### 3. Connect the bridge to your AI client

Register the stdio MCP server in your AI client:

```json
{
  "command": "node",
  "args": ["/path/to/UnityMCP/bridge/index.js"],
  "env": {
    "UNITY_MCP_PROJECT_ROOT": "/path/to/MyUnityProject",
    "UNITY_MCP_CLIENT_NAME": "Codex"
  }
}
```

`UNITY_MCP_PROJECT_ROOT` is important. It must point to your Unity project root so the bridge can read Unity's generated token.

## Codex Example

```json
{
  "command": "node",
  "args": ["/Users/me/Project/UnityMCP/bridge/index.js"],
  "env": {
    "UNITY_MCP_PROJECT_ROOT": "/Users/me/UnityProjects/MyGame",
    "UNITY_MCP_CLIENT_NAME": "Codex"
  }
}
```

## Claude Code Example

```json
{
  "mcpServers": {
    "unity": {
      "command": "node",
      "args": ["/Users/me/Project/UnityMCP/bridge/index.js"],
      "env": {
        "UNITY_MCP_PROJECT_ROOT": "/Users/me/UnityProjects/MyGame",
        "UNITY_MCP_CLIENT_NAME": "Claude Code"
      }
    }
  }
}
```

## Antigravity Example

```json
{
  "command": "node",
  "args": ["/Users/me/Project/UnityMCP/bridge/index.js"],
  "env": {
    "UNITY_MCP_PROJECT_ROOT": "/Users/me/UnityProjects/MyGame",
    "UNITY_MCP_CLIENT_NAME": "Antigravity"
  }
}
```

## Grok Build

Grok Build keeps MCP servers in `~/.grok/config.toml`, or in a Unity project's `.grok/config.toml`. A copy-ready block is in [examples/grok.config.example.toml](examples/grok.config.example.toml). Use absolute paths, and have `node` on `PATH`.

Register the bridge from a shell:

```bash
grok mcp add unity \
  -e UNITY_MCP_PROJECT_ROOT=/absolute/path/to/MyUnityProject \
  -e UNITY_MCP_CLIENT_NAME=Grok \
  -- node /absolute/path/to/UnityMCP/bridge/index.js
```

That writes the user config. Add `--scope project` to write `.grok/config.toml` in the current directory instead. The same block by hand:

```toml
[mcp_servers.unity]
command = "node"
args = ["/absolute/path/to/UnityMCP/bridge/index.js"]
env = { UNITY_MCP_PROJECT_ROOT = "/absolute/path/to/MyUnityProject", UNITY_MCP_CLIENT_NAME = "Grok" }
```

Leave the Unity token and any API key out of this file. The bridge reads `Library/UnityMcpAgent/token.txt` under `UNITY_MCP_PROJECT_ROOT`.

The bridge answers MCP `initialize` with protocol version `2024-11-05` and exposes tools only. Mutating tools still default to `dryRun=true`. Ask Grok to preview with `dryRun=true` before applying a change. Grok truncates one MCP tool result at 20,000 bytes by default. Scene tools already default to compact JSON. When a hierarchy is cut off, raise `GROK_MAX_MCP_OUTPUT_BYTES` or set `[mcp] max_output_bytes` in `config.toml`.

Another MCP client that is running Grok, such as Cursor, uses the same `node` command. In Cursor, use the Claude Code JSON shape and set `UNITY_MCP_CLIENT_NAME` to `Grok`.

Full notes are in [AI Client Setup](docs/AI_CLIENTS.md).

## Connection Test

After starting the Unity MCP server, ask your AI client:

```text
List the Unity MCP tools, then call echo_test with "hello unity".
```

If the connection works, the Unity MCP Agent Server window will show the client name under `Connected AI Tools`.

## Main Tools

- `mcp_diagnose`: diagnose Unity MCP connection and environment state
- `get_scene_hierarchy`: inspect the active scene hierarchy
- `search_assets`: search project assets
- `modify_scene_object`: create, update, or delete GameObjects
- `inspect_materials`, `apply_materials`: inspect and apply materials
- `inspect_lights`, `upsert_light`: inspect, create, and update lights
- `inspect_audio_assets`: inspect AudioClip, AudioMixer, and AudioMixerGroup assets
- `inspect_audio_sources`: inspect AudioSources in the active scene
- `upsert_audio_source`: add or update an AudioSource on a target GameObject
- `create_audio_emitter`: create or update a 3D positional audio emitter
- `assign_background_music`: create or update a scene BGM AudioSource
- `inspect_characters`, `place_character`: inspect and place character prefabs/models
- `inspect_animation_assets`, `create_animator_override`: inspect animation assets and create Animator Override Controllers
- `echo_test`: connection test helper

## Audio Examples

Inspect assets and scene state first.

```text
Use Unity MCP to find AudioClip assets, then inspect the current scene AudioSources.
```

Plan background music before applying it.

```json
{
  "tool": "assign_background_music",
  "arguments": {
    "clipPath": "Assets/Audio/BGM/MainTheme.wav",
    "volume": 0.5,
    "dryRun": true
  }
}
```

For 3D SFX, provide position and distance attenuation.

```json
{
  "tool": "create_audio_emitter",
  "arguments": {
    "emitterName": "DoorHum_Audio",
    "clipPath": "Assets/Audio/SFX/DoorHum.wav",
    "positionJson": {"x": 2, "y": 1.5, "z": -4},
    "spatialBlend": 1,
    "minDistance": 1,
    "maxDistance": 12,
    "dryRun": true
  }
}
```

## Safe Usage

Most mutating tools default to `dryRun=true`.

Recommended workflow:

1. Inspect the current scene or assets first.
2. Call mutating tools with `dryRun=true` to review the plan.
3. Re-run with `dryRun=false` only when the plan is correct.
4. Use `saveScene=true` only when you intentionally want to save the scene.

This is a local development automation tool. Do not expose the Unity MCP HTTP server to untrusted networks.

## Windows Startup Fix

On Windows, if the server fails with `Access is denied` or URL permission errors, open PowerShell as Administrator and run:

```powershell
netsh http add urlacl url=http://localhost:24892/ user=%USERNAME%
netsh http add urlacl url=http://127.0.0.1:24892/ user=%USERNAME%
```

Then restart the Unity MCP server.

If you changed the port, replace `24892` with your actual port.

## Environment Variables

- `UNITY_MCP_PROJECT_ROOT`: Unity project root. Required when the bridge is outside the Unity project.
- `UNITY_MCP_PORT`: Unity HTTP server port. Default: `24892`.
- `UNITY_MCP_TOKEN`: Override token file authentication.
- `UNITY_MCP_TOKEN_FILE`: Explicit token file path.
- `UNITY_MCP_CLIENT_NAME`: Client name shown in the Unity window.
- `UNITY_MCP_TOOLS_TIMEOUT_MS`: Tool-list timeout. Default: `1000`.
- `UNITY_MCP_EXECUTE_TIMEOUT_MS`: Tool execution timeout. Default: `30000`.

## More Docs

- [Install Guide](docs/INSTALL.md)
- [AI Client Setup](docs/AI_CLIENTS.md)
- [Tool Safety Matrix](docs/TOOLS.md)
- [Recipes](docs/RECIPES.md)
- [Windows Notes](docs/WINDOWS.md)
- [Safety Notes](docs/SAFETY.md)

## License

MIT License. See [LICENSE](LICENSE).

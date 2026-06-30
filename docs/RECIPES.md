# Recipes

Unity MCP Agent로 자주 하는 작업을 바로 따라 할 수 있는 예시입니다. 각 예시는 먼저 `dryRun=true`로 계획을 확인한 뒤 적용하는 흐름을 기준으로 합니다.

These examples are written as prompts you can give to an AI agent after Unity MCP Agent is connected.

## 1. Add Background Music

Prompt:

```text
Use Unity MCP to find BGM AudioClip assets. Pick the best candidate for the current scene, then call assign_background_music with dryRun=true first. Show me the plan before applying.
```

Apply after review:

```json
{
  "tool": "assign_background_music",
  "arguments": {
    "clipPath": "Assets/Audio/BGM/MainTheme.wav",
    "volume": 0.5,
    "loop": true,
    "playOnAwake": true,
    "dryRun": false,
    "saveScene": false
  }
}
```

## 2. Add A 3D Sound Near A Door

Prompt:

```text
Find door-related objects in the scene and inspect available ambience or mechanical AudioClip assets. Create a 3D audio emitter near the most likely door location with dryRun=true.
```

Example call:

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
    "loop": true,
    "dryRun": true
  }
}
```

## 3. Set Scene Mood With Light And Audio

Prompt:

```text
Inspect lights and audio sources. Propose a mood pass for a tense sci-fi room: cooler key light, subtle warning light, low ambience loop. Use dryRun=true for every mutating tool.
```

Suggested flow:

1. `inspect_lights`
2. `inspect_audio_assets`
3. `upsert_light` with `dryRun=true`
4. `create_audio_emitter` or `assign_background_music` with `dryRun=true`
5. Apply only after the plan is approved.

## 4. Place Character And Connect Animation

Prompt:

```text
Inspect character prefabs and animation assets. Place one character at the scene entry point with dryRun=true, then propose an AnimatorOverrideController if matching clips exist.
```

Suggested flow:

1. `inspect_characters`
2. `inspect_animation_assets`
3. `place_character` with `dryRun=true`
4. `create_animator_override` with `dryRun=true`

## 5. Diagnose A Broken Connection

Prompt:

```text
Call mcp_diagnose and summarize what is working, what might be misconfigured, and the next step.
```

If `mcp_diagnose` is not visible:

1. Confirm Unity server window is open and running.
2. Click `C# tool rescan`.
3. Confirm the bridge has `UNITY_MCP_PROJECT_ROOT` pointing at the Unity project root.
4. On Windows, check `docs/WINDOWS.md`.

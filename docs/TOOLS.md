# Tool Safety Matrix

이 문서는 각 MCP 도구가 읽기 전용인지, dry-run 확인 후 변경하는 도구인지, 씬/에셋을 실제로 바꿀 수 있는지 빠르게 판단하기 위한 표입니다.

Use this page to decide which tools are safe to call during exploration and which tools can change the Unity project.

Risk levels:

- `read-only`: inspects state only.
- `dry-run-first`: can mutate, but defaults to `dryRun=true`.
- `mutating`: changes scene/editor state when called with apply-style arguments.
- `save-capable`: can save scenes or assets when `saveScene=true` or equivalent is used.

| Tool | Risk | Notes |
| --- | --- | --- |
| `mcp_diagnose` | read-only | Returns Unity, scene, token, port, and registered tool diagnostics. |
| `echo_test` | read-only | Connection test helper. |
| `get_scene_hierarchy` | read-only | Compact hierarchy inspection. |
| `search_assets` | read-only | Asset search only. |
| `inspect_materials` | read-only | Material and renderer inspection. |
| `inspect_lights` | read-only | Light and RenderSettings inspection. |
| `inspect_audio_assets` | read-only | AudioClip, AudioMixer, and AudioMixerGroup inspection. |
| `inspect_audio_sources` | read-only | Scene AudioSource inspection. |
| `inspect_characters` | read-only | Scene Animator and character asset inspection. |
| `inspect_animation_assets` | read-only | AnimationClip and controller inspection. |
| `modify_scene_object` | dry-run-first, mutating | Creates, updates, or deletes GameObjects when `dryRun=false`. |
| `apply_materials` | dry-run-first, mutating, save-capable | Can assign materials and edit material instances; shared asset mutation requires explicit opt-in. |
| `upsert_light` | dry-run-first, mutating, save-capable | Creates or updates Light objects. |
| `upsert_audio_source` | dry-run-first, mutating, save-capable | Adds or updates AudioSource components. |
| `create_audio_emitter` | dry-run-first, mutating, save-capable | Creates or updates positional 3D sound emitters. |
| `assign_background_music` | dry-run-first, mutating, save-capable | Creates or updates scene BGM AudioSource. |
| `place_character` | dry-run-first, mutating, save-capable | Instantiates character prefab/model and assigns optional controller/material. |
| `create_animator_override` | dry-run-first, mutating | Creates or updates AnimatorOverrideController assets. |
| `spawn_test_cube` | dry-run-first, mutating | Test helper; keep `dryRun=true` unless intentionally testing mutation. |
| `place_prefab_layout` | dry-run-first, mutating, save-capable | Batch places prefabs from a JSON layout. |
| `set_play_mode` | mutating | Changes Unity Editor play/pause state. |

Recommended agent policy:

1. Prefer `mcp_diagnose` first when a connection looks broken.
2. Prefer `inspect_*`, `get_scene_hierarchy`, and `search_assets` before mutation.
3. For `dry-run-first` tools, call with `dryRun=true`, review the plan, then call with `dryRun=false`.
4. Use `saveScene=true` only after the planned changes are confirmed.

# Unity MCP Agent

[English README](README.en.md)

Unity MCP Agent는 Unity Editor를 Grok Build, Codex, Claude Code, Antigravity 같은 로컬 AI 에이전트와 연결하는 MCP 서버입니다.

**Works with Grok (xAI).** Grok Build는 `bridge/index.js`를 로컬 stdio MCP 서버로 실행합니다. 이 저장소는 xAI API를 호출하지 않으며 `XAI_API_KEY`를 사용하지 않습니다.

Unity 안에서는 Editor HTTP 서버가 실행되고, AI 툴 쪽에서는 `bridge/index.js`가 stdio MCP 서버로 동작합니다. AI가 씬 계층 조회, 에셋 검색, 프리팹 배치, 머티리얼/조명/오디오/캐릭터/애니메이션 작업을 Unity Editor에 안전하게 요청할 수 있게 해줍니다.

현재 상태는 **개발자/팀 내부 사용을 위한 beta**입니다. 로컬에서 신뢰하는 AI 에이전트와 함께 쓰는 용도로 설계되어 있습니다.

## 구성

```text
UnityMCP/
  package/      Unity Package Manager로 설치하는 Editor 패키지
  bridge/       AI 클라이언트가 실행하는 Node.js MCP stdio bridge
  docs/         설치, Windows, 안전 정책, AI 클라이언트 설정 문서
  examples/     Grok Build, Claude Code, Antigravity 설정 예시
```

## 요구사항

- Unity 2022.3 이상
- Node.js 18 이상
- MCP stdio 서버를 지원하는 AI 클라이언트
- Unity 패키지 의존성: `com.unity.nuget.newtonsoft-json`

`package/package.json`에 Newtonsoft Json 의존성이 들어 있으므로, Unity Package Manager로 설치하면 자동으로 함께 잡히는 구성을 목표로 합니다.

## 빠른 설치

### 1. Unity 패키지 설치

Git URL로 바로 설치할 수 있습니다.

```text
https://github.com/raindrovvv/UnityMCP.git?path=/package
```

Unity에서 Package Manager를 열고:

```text
Window > Package Manager > + > Add package from git URL...
```

위 URL을 붙여 넣으면 됩니다.

로컬에서 받은 폴더를 설치하려면:

Unity에서 Package Manager를 열고:

```text
Window > Package Manager > + > Add package from disk...
```

그다음 아래 파일을 선택합니다.

```text
/path/to/UnityMCP/package/package.json
```

설치 후 Unity 메뉴에 아래 항목이 생깁니다.

```text
Window > MCP Agent Server
Tools > Unity MCP > Start Agent Server
Tools > Unity MCP > Stop Agent Server
```

### 2. Unity MCP 서버 켜기

Unity에서:

```text
Window > MCP Agent Server
```

창을 연 뒤 `Server Start`를 누릅니다.

서버가 켜지면 Unity 프로젝트 안에 토큰 파일이 생성됩니다.

```text
Library/UnityMcpAgent/token.txt
```

### 3. AI 클라이언트에 bridge 연결

AI 클라이언트의 MCP 설정에 아래처럼 stdio 서버를 등록합니다.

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

중요한 값은 `UNITY_MCP_PROJECT_ROOT`입니다. 여기에 Unity 프로젝트 루트를 넣어야 bridge가 Unity에서 생성한 토큰을 읽을 수 있습니다.

## Codex 설정 예시

Codex에서 MCP stdio 서버를 추가할 때:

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

## Claude Code 설정 예시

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

## Antigravity 설정 예시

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

Grok Build의 MCP 서버 설정은 `~/.grok/config.toml`에 둡니다. Unity 프로젝트 안에서만 쓰려면 그 프로젝트의 `.grok/config.toml`에 둡니다. 그대로 복사할 블록은 [examples/grok.config.example.toml](examples/grok.config.example.toml)에 있습니다. 경로는 절대 경로로 쓰고, `node`가 `PATH`에 있어야 합니다.

셸에서 등록합니다.

```bash
grok mcp add unity \
  -e UNITY_MCP_PROJECT_ROOT=/absolute/path/to/MyUnityProject \
  -e UNITY_MCP_CLIENT_NAME=Grok \
  -- node /absolute/path/to/UnityMCP/bridge/index.js
```

위 명령은 사용자 설정에 기록합니다. 현재 디렉터리의 `.grok/config.toml`에 쓰려면 `--scope project`를 붙입니다. 같은 내용을 직접 넣을 때:

```toml
[mcp_servers.unity]
command = "node"
args = ["/absolute/path/to/UnityMCP/bridge/index.js"]
env = { UNITY_MCP_PROJECT_ROOT = "/absolute/path/to/MyUnityProject", UNITY_MCP_CLIENT_NAME = "Grok" }
```

이 파일에 Unity 토큰이나 API 키를 넣지 않습니다. bridge는 `UNITY_MCP_PROJECT_ROOT` 아래의 `Library/UnityMcpAgent/token.txt`를 읽습니다.

bridge는 MCP `initialize`에 프로토콜 버전 `2024-11-05`로 응답하고, 도구만 제공합니다. 변경 도구의 기본값은 여전히 `dryRun=true`입니다. 적용 전에 `dryRun=true`로 계획을 먼저 보게 하세요. Grok은 MCP 도구 결과 하나를 기본적으로 20,000바이트에서 자릅니다. 씬 도구는 이미 짧은 JSON을 기본으로 반환합니다. 계층이 잘리면 `GROK_MAX_MCP_OUTPUT_BYTES`를 올리거나 `config.toml`의 `[mcp] max_output_bytes`를 바꿉니다.

Cursor처럼 Grok 모델을 쓰는 다른 MCP 클라이언트도 같은 `node` 명령을 등록합니다. Cursor에서는 Claude Code와 같은 JSON 형식에 `UNITY_MCP_CLIENT_NAME`을 `Grok`으로 둡니다.

자세한 내용은 [AI 클라이언트 설정](docs/AI_CLIENTS.md)에 있습니다.

## 연결 테스트

Unity MCP 서버를 켠 뒤 AI에게 아래처럼 요청해보세요.

```text
Unity MCP 도구 목록을 확인하고 echo_test에 "hello unity"를 보내줘.
```

정상 연결되면 Unity MCP Agent Server 창의 `Connected AI Tools` 영역에 클라이언트 이름이 표시됩니다.

## 주요 도구

- `mcp_diagnose`: Unity MCP 연결/환경 진단
- `get_scene_hierarchy`: 현재 씬 계층 조회
- `search_assets`: 프로젝트 에셋 검색
- `modify_scene_object`: GameObject 생성/수정/삭제
- `inspect_materials`, `apply_materials`: 머티리얼 조회/적용
- `inspect_lights`, `upsert_light`: 조명 조회/생성/수정
- `inspect_audio_assets`: AudioClip, AudioMixer, AudioMixerGroup 조회
- `inspect_audio_sources`: 현재 씬의 AudioSource 조회
- `upsert_audio_source`: 특정 GameObject에 AudioSource 추가/수정
- `create_audio_emitter`: 특정 위치에 3D 사운드 emitter 생성/수정
- `assign_background_music`: 씬 BGM AudioSource 생성/수정
- `inspect_characters`, `place_character`: 캐릭터 후보 조회/배치
- `inspect_animation_assets`, `create_animator_override`: 애니메이션 에셋 조회/Override Controller 생성
- `echo_test`: 연결 확인용 테스트

## 오디오 작업 예시

먼저 에셋과 씬 상태를 조회합니다.

```text
Unity MCP로 AudioClip 에셋을 찾아보고, 현재 씬의 AudioSource 목록도 확인해줘.
```

배경음악은 먼저 계획만 확인합니다.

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

3D 효과음은 위치와 거리 감쇠를 함께 지정합니다.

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

## 안전한 사용법

대부분의 변경 도구는 기본값이 `dryRun=true`입니다.

권장 흐름:

1. 조회 도구로 현재 상태를 확인합니다.
2. 변경 도구를 `dryRun=true`로 호출해서 계획만 확인합니다.
3. 결과가 맞으면 같은 요청에 `dryRun=false`를 넣어 적용합니다.
4. 씬 저장이 필요할 때만 `saveScene=true`를 사용합니다.

이 도구는 로컬 개발 자동화 도구입니다. Unity MCP HTTP 서버를 외부 네트워크에 노출하지 마세요.

## Windows에서 서버 시작이 안 될 때

Windows에서 `Access is denied` 또는 URL 권한 오류가 나면 PowerShell을 관리자 권한으로 열고 아래 명령을 한 번 실행하세요.

```powershell
netsh http add urlacl url=http://localhost:24892/ user=%USERNAME%
netsh http add urlacl url=http://127.0.0.1:24892/ user=%USERNAME%
```

그 다음 Unity MCP 서버를 다시 시작하면 됩니다.

포트를 바꿨다면 `24892`를 실제 포트로 바꾸세요.

## 환경 변수

- `UNITY_MCP_PROJECT_ROOT`: Unity 프로젝트 루트. bridge가 패키지 밖에 있을 때 필요합니다.
- `UNITY_MCP_PORT`: Unity HTTP 서버 포트. 기본값은 `24892`.
- `UNITY_MCP_TOKEN`: 토큰 파일 대신 직접 토큰을 지정합니다.
- `UNITY_MCP_TOKEN_FILE`: 토큰 파일 경로를 직접 지정합니다.
- `UNITY_MCP_CLIENT_NAME`: Unity 창에 표시될 클라이언트 이름.
- `UNITY_MCP_TOOLS_TIMEOUT_MS`: 도구 목록 조회 timeout. 기본값은 `1000`.
- `UNITY_MCP_EXECUTE_TIMEOUT_MS`: 도구 실행 timeout. 기본값은 `30000`.

## 자세한 문서

- [설치 가이드](docs/INSTALL.md)
- [AI 클라이언트 설정](docs/AI_CLIENTS.md)
- [도구 위험도 표](docs/TOOLS.md)
- [작업 레시피](docs/RECIPES.md)
- [Windows 가이드](docs/WINDOWS.md)
- [안전 정책](docs/SAFETY.md)

## 라이선스

MIT License. 자세한 내용은 [LICENSE](LICENSE)를 확인하세요.

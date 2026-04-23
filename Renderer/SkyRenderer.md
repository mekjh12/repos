# SkyRenderer

네임스페이스: `Renderer` | 파일: `Renderer/SkyRenderer.cs`

반구형 스카이돔 메시를 생성하고, 하늘 텍스처를 입혀 카메라를 따라 렌더링하는 하늘·구름 렌더러.

---

## 설계 배경

스카이돔은 항상 씬의 가장 먼 배경으로 존재해야 하므로, 일반 오브젝트와 동일한 깊이 판별 로직을 그대로 적용하면 깊이 버퍼 충돌이 발생한다. 이를 피하기 위해 렌더링 시 깊이 쓰기를 비활성화하고 `DepthFunc = Lequal`로 설정해 스카이돔이 항상 배경에 머물도록 한다.

```
일반 오브젝트 렌더 → 깊이 버퍼 기록
스카이돔 렌더 →
  DepthMask = false    (깊이 버퍼에 쓰지 않음)
  DepthFunc = Lequal   (깊이 값 <= 기존 값이면 통과 → 배경 처리)
  모델 위치 = 카메라 Position  (스카이돔이 항상 카메라를 둘러쌈)
  렌더 후 상태 복원
```

텍스처는 외부에서 주입되는 `SkyDomeTexture2dShader`가 관리하며, `SkyRenderer`는 메시 생성과 렌더 상태 관리에만 집중한다.

---

## 사용 방법

- **초기화**: `new SkyRenderer(projectPath, skyDomeTexture2DShader)` — 스카이돔 메시(VAO/VBO) 생성 및 셰이더 초기화, 구름 오프셋 설정까지 한 번에 처리
- **렌더**: 매 프레임 `RenderSkyDome(camera)` 호출 — MVP 행렬과 텍스처를 셰이더에 전달하고 GL 상태를 설정/복원
- **텍스처 의존**: `SkyDomeTexture2dShader.FinalTexture` 및 `SkyTextureId`를 셰이더 유니폼으로 바인딩 — 텍스처 갱신은 외부에서 처리
- **카메라 추적**: `camera.IsCameraFrameMoved`가 true일 때만 스카이돔 모델 행렬의 이동 성분을 갱신해 불필요한 행렬 갱신을 줄임

---

## 핵심 데이터 구성

|필드|타입|용도|
|---|---|---|
|`_skyDomeVAO`|`uint`|스카이돔 메시 VAO 핸들|
|`_skyDomeVertexCount`|`int`|렌더링할 버텍스 총 개수|
|`_skyDomeModelMatrix`|`Matrix4x4f`|스카이돔 모델 행렬 (Scale 5000 + 카메라 이동 갱신)|
|`_skyDomeTexture2DShader`|`SkyDomeTexture2dShader`|하늘 텍스처 소스 (외부 주입)|
|`_skyDomeRenderShader`|`SkyDomeRenderShader`|스카이돔 렌더링 셰이더|
|`_fixedCloudOffset`|`Vertex3f`|구름 UV 오프셋 (세션당 고정값, 현재 `32, 5, 61`)|
|`_random`|`Random`|구름 오프셋 초기 랜덤 생성용|

---

## 내부 구조 / 메시 생성 흐름

### CreateSkyDomeMesh

```
파라미터:
  stacks  = 20   (수직 분할)
  slices  = 40   (수평 분할)
  radius  = 1.0  (나중에 모델 행렬로 5000배 스케일)
  phiStart = -60도, phiEnd = 90도 (수직 범위 150도)

버텍스 수 = stacks × slices × 6 (쿼드 1개 = 삼각형 2개 × 3정점)

각 쿼드 (stack, slice):
  phi1, phi2 = 수직 각도 구간
  theta1, theta2 = 수평 각도 구간

  z = sin(phi), r = cos(phi)  → 구면 좌표 → 직교 좌표
  v1, v2, v3, v4 = 쿼드의 네 꼭짓점

  삼각형1: (v1, v2, v3)
  삼각형2: (v1, v3, v4)

텍스처 좌표:
  u = slice / slices          → 0~1 수평
  v = phi / (π/2)             → 0~1 수직 (phi < 0 이면 v = 0으로 클램프)
  → 지평선 아래(-60도~0도)는 모두 v=0에 매핑

VBO 구성:
  Attribute 0 → 위치 (vec3)
  Attribute 1 → 텍스처 좌표 (vec2)
  StaticDraw (메시는 변경 없음)
```

### RenderSkyDome GL 상태 설정

|설정|값|이유|
|---|---|---|
|`DepthFunc`|`Lequal`|스카이돔이 깊이 버퍼의 far plane(1.0) 값과 같을 때 통과|
|`DepthMask`|`false`|스카이돔이 깊이 버퍼를 오염시키지 않도록|
|`CullFace`|`Disable`|내부에서 바라보므로 컬링 비활성화|
|`FrontFace`|`CW`|스카이돔 안쪽 면을 정면으로 인식|
|렌더 후 복원|`Ccw`, `DepthMask=true`, `Less`|이후 일반 오브젝트 렌더링에 영향 없도록|

---

## 수치 메모

```
메시 버텍스 수 = 20 × 40 × 6 = 4800
위치 버퍼 크기 = 4800 × 3 × 4 bytes = 57.6 KB
텍스처 좌표 버퍼 = 4800 × 2 × 4 bytes = 38.4 KB
스카이돔 실제 반지름 = 1.0 × 5000 = 5000 유닛
수직 범위 = -60도(지평선 아래) ~ 90도(천정) = 150도
```

---

## 메서드 요약 표

|메서드|설명|
|---|---|
|`SkyRenderer(projectPath, skyDomeTexture2DShader)`|메시·셰이더·구름 오프셋 초기화|
|`RenderSkyDome(camera)`|GL 상태 설정 → 셰이더 유니폼 → 메시 드로우 → 상태 복원|
|`CreateSkyDomeMesh()` (private)|반구형 삼각형 메시 계산 후 VAO/VBO GPU 업로드|

---

## 주요 설계 결정 메모

- **`_fixedCloudOffset`의 랜덤 초기화 후 고정값 덮어쓰기**: 코드에 랜덤 생성 코드가 있지만 즉시 `new Vertex3f(32, 5, 61)`로 덮어씀 — "테스트용 고정 값" 주석이 있으므로 추후 랜덤값으로 교체 예정으로 보임 (추론)
- **카메라 이동 성분만 갱신하는 이유**: 모델 행렬 전체를 매 프레임 재계산하지 않고 `[3,0~2]` 이동 열만 덮어써서 5000배 스케일을 유지하면서 카메라를 따라가도록 처리
- **`phi < 0` 구간의 텍스처 v = 0 클램프**: 지평선 아래(-60도~0도)는 텍스처 최하단 색상으로 채워 지평선이 자연스럽게 이어지도록 처리
- **`Gl.Disable(CullFace)` + `FrontFace = CW`**: 스카이돔은 안쪽에서 바라보므로, 컬링을 끄거나 와인딩 방향을 반전해야 면이 보임. 이 코드는 두 가지를 모두 설정 — 컬링을 끄는 것만으로도 충분하지만 명시적 의도 전달 목적으로 보임 (추론)
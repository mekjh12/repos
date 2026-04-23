# SkyDomeTexture2dShader

네임스페이스: `Shader` | 파일: `Shader/SkyDomeTexture2dShader.cs`

하늘색 컴퓨트 셰이더와 체적 구름 셰이더를 조합해 최종 스카이돔 텍스처를 생성·관리하는 셰이더 오케스트레이터.

---

## 설계 배경

스카이돔 텍스처는 두 단계로 합성된다. 1단계에서 대기 산란 기반의 하늘색을 계산하고, 2단계에서 체적 구름을 합성해 최종 이미지를 만든다. 두 연산 모두 컴퓨트 셰이더로 처리되며, 결과는 GPU 텍스처로 유지되어 `SkyRenderer`에 직접 전달된다.

```
GenerateSkyTexture() 호출 흐름:
  1. SkyColorShader.GenerateSkyTexture()
       → 태양 방향 기반 대기 산란 계산
       → _skyTexture (RGBA16F) 에 결과 기록

  2. VolumetricCloudShader.RenderCloudTexture()
       → _skyTexture 를 입력으로 구름 합성
       → _finalTexture (RGBA16F) 에 최종 결과 기록

SkyRenderer는 _finalTexture 와 _skyTexture 를 셰이더 유니폼으로 수신
```

`SkyDomeTexture2dShader`는 텍스처 생성·합성·저장의 책임만 가지고, 메시 및 렌더 상태는 `SkyRenderer`가 관리하는 단일 책임 구조.

---

## 사용 방법

- **초기화**: `new SkyDomeTexture2dShader(projectPath, width, height)` — 두 컴퓨트 셰이더 및 RGBA16F 텍스처 2개 생성 (기본 1024×256)
- **하늘 생성**: `GenerateSkyTexture(cameraPosition, sunDirection, cloudCoverage, baseAlt, topAlt)` — 파라미터 범위 검사 후 내부적으로 2단계 합성 실행, `_finalTexture` ID 반환
- **태양 위치 랜덤 생성**: `GenerateRandomSunPosition()` — 고도각 -10~40도, 방위각 0~360도 범위에서 정규화된 방향 벡터 반환
- **디버깅 저장**: `SaveTextureToBitmap(filename)` — `_skyTexture`를 GPU에서 읽어 HDR→LDR 톤 매핑 후 PNG로 저장
- **해제**: `Dispose()` — GPU 텍스처 삭제 및 셰이더 참조 해제 (셰이더 자체의 `Dispose`는 현재 주석 처리됨)
- **텍스처 참조**: `SkyTextureId`(하늘색만), `FinalTexture`(구름 합성 최종) 프로퍼티로 GPU 텍스처 ID 접근

---

## 핵심 데이터 구성

|필드/프로퍼티|타입|용도|
|---|---|---|
|`_skyColorShader`|`SkyColorShader`|대기 산란 하늘색 컴퓨트 셰이더|
|`_cloudShader`|`VolumetricCloudShader`|체적 구름 합성 컴퓨트 셰이더|
|`_skyTexture`|`uint`|하늘색만 담긴 중간 텍스처 (RGBA16F)|
|`_finalTexture`|`uint`|구름이 합성된 최종 텍스처 (RGBA16F)|
|`_width`, `_height`|`int`|텍스처 해상도 (기본 1024×256)|
|`_fixedCloudOffset`|`Vertex3f`|구름 패턴 오프셋 (현재 고정값 32, 5, 61)|
|`SkyTextureId`|`uint` (프로퍼티)|`_skyTexture` ID 외부 노출|
|`FinalTexture`|`uint` (프로퍼티)|`_finalTexture` ID 외부 노출|
|`SkyColorShader`|`SkyColorShader` (프로퍼티)|셰이더 객체 외부 접근|

---

## 텍스처 포맷

```
포맷: RGBA16F (HDR, float 정밀도)
기본 해상도: 1024 × 256
크기(채널당 2bytes): 1024 × 256 × 4 × 2 = 2 MB × 2장 = 4 MB
WrapMode: ClampToEdge (스카이돔 경계 이음새 방지)
Filter: Linear (확대·축소 모두)
```

---

## 내부 구조 / 주요 흐름

### GenerateSkyTextureWithSunPosition (핵심 합성 메서드)

```
입력:
  sunDirection    - 태양 방향 벡터 (정규화)
  cameraPosition  - 카메라 위치
  cloudCoverage   - [0, 1] 클램프
  cloudBaseAlt    - [0, 1] 클램프
  cloudTopAlt     - [0, 1] 클램프

1. SkyColorShader.GenerateSkyTexture(_skyTexture, sunDirection)
   → 컴퓨트 셰이더가 _skyTexture 에 직접 쓰기

2. VolumetricCloudShader.RenderCloudTexture(
       _skyTexture → input,
       _finalTexture → output,
       sunDirection, cameraPosition,
       cloudCoverage, cloudBaseAlt, cloudTopAlt)

반환: _finalTexture ID
```

### GenerateRandomSunPosition

```
sunAltitude  ∈ [-10°, 40°]  (rad 변환)
sunAzimuth   ∈ [0°, 360°]   (rad 변환)

sunX = cos(altitude) × cos(azimuth)
sunY = cos(altitude) × sin(azimuth)
sunZ = sin(altitude)   ← z축이 상향

→ Normalized 반환
```

### SaveTextureToBitmap (HDR → LDR 변환)

```
Gl.GetTexImage(_skyTexture) → float[] RGBA
per pixel:
  r, g, b, a = Clamp(float, 0, 1)   ← 간단한 선형 톤 매핑
  BGRA byte = value × 255            ← Bitmap의 채널 순서에 맞춤
Marshal.Copy → BitmapData
bitmap.Save(PNG)
```

---

## 메서드 요약 표

|메서드|설명|
|---|---|
|`SkyDomeTexture2dShader(projectPath, width, height)`|셰이더·텍스처 초기화|
|`GenerateSkyTexture(cameraPos, sunDir, coverage, baseAlt, topAlt)`|공개 진입점 — 범위 검사 후 내부 합성 호출|
|`GenerateSkyTextureWithSunPosition(sunDir, cameraPos, ...)`|실제 2단계 합성 수행, `_finalTexture` 반환|
|`GenerateRandomSunPosition()`|구면 좌표계 기반 랜덤 태양 방향 벡터 생성|
|`SaveTextureToBitmap(filename)`|`_skyTexture`를 PNG로 저장 (디버깅용)|
|`Dispose()`|GPU 텍스처 삭제, 셰이더 참조 해제|
|`InitializeTextures()` (private)|`_skyTexture`, `_finalTexture` 생성|
|`CreateTexture(width, height)` (private)|RGBA16F 텍스처 생성 및 파라미터 설정|
|`ClampValue(value, min, max)` (private)|`Math.Max(min, Math.Min(max, value))` 유틸|

---

## 주요 설계 결정 메모

- **`_finalTexture`가 별도 텍스처인 이유**: 구름 합성 과정에서 `_skyTexture`를 읽으면서 동시에 쓰면 GPU 동기화 문제가 발생. 입력(`_skyTexture`)과 출력(`_finalTexture`)을 분리해 안전한 읽기-쓰기 보장 (추론)
- **`_fixedCloudOffset` 랜덤 생성 후 즉시 고정값 덮어쓰기**: `SkyRenderer`와 동일한 패턴 — "테스트용 고정 값" 주석 존재. 구름 패턴이 실행마다 달라지는 문제를 일시적으로 핀 고정한 것으로 보임 (추론)
- **`Dispose()`에서 셰이더 `Dispose` 주석 처리**: 셰이더가 외부 공유 자원일 가능성 또는 소유권 모호함으로 인한 임시 처리로 보임 — 추후 명확한 소유권 정책 필요 (추론)
- **`GenerateSkyTexture`와 `GenerateSkyTextureWithSunPosition`의 분리**: 전자는 파라미터 범위 검사 + 공개 API, 후자는 실제 합성 로직. 검사와 실행을 분리해 테스트 용이성 확보 (추론)
- **`SaveTextureToBitmap`이 `_skyTexture`만 저장**: 구름이 합성된 `_finalTexture`가 아닌 중간 결과만 저장 — 디버깅 목적으로 하늘색 단독 확인용으로 보임. `_finalTexture` 저장이 필요하면 별도 메서드 추가 필요
- **톤 매핑이 단순 Clamp**: RGBA16F의 HDR 값을 `[0, 1]` 클램프만으로 LDR 변환 — Reinhard 등의 정식 톤 매핑 미적용. 저장 이미지가 날아가 보일 수 있음 (추론)
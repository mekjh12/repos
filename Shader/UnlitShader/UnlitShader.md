# UnlitShader

**상속:** `ShaderProgramBase` | **파일:** `Shader/UnlitShader/`

---

## 설계 배경

이름은 Unlit이지만 실제로는 `enableLighting` 플래그로 Lambert 조명을 켜고 끌 수 있다.  
핵심 설계는 **MRT(Multiple Render Targets)** — 한 번의 렌더 패스로 3개의 버퍼를 동시 출력한다.

일반 셰이더는 Color만 출력하지만, 임포스터 아틀라스처럼 Color/Normal/Depth가 모두 필요한 경우  
3번 렌더링할 것을 **1번으로 줄인다.**

---

## 구조

```
C# (UnlitShader)
    ├── LoadTransforms(mvp, mv, model)
    │       mvp          → 클립 공간 변환
    │       mv           → 뷰 공간 변환 (깊이/법선 계산용)
    │       normalMatrix ← mv의 역전치 (비균등 스케일 대응)
    │
    ├── LoadTextureArray(uint[])   최대 32개, MaterialID로 인덱싱
    └── LoadEnableLighting(bool)
            │
            ▼
    unlit.vert
        position  → gl_Position (mvp 변환)
        vViewPos  ← mv * position      (뷰 공간 위치)
        vNormal   ← normalMatrix * normal (뷰 공간 법선)
            │
            ▼
    unlit.frag
        ├── Attachment0: fragColor  ← textures[materialID] (± 조명)
        ├── Attachment1: fragNormal ← normal * 0.5 + 0.5
        └── Attachment2: fragDepth  ← -vViewPos.z / 100.0
```

---

## Fragment 처리 순서

**1. MaterialID 검증**  
범위를 벗어나면 마젠타(1,0,1) 출력 → 디버그 시 즉시 식별 가능

**2. 알파 테스트**  
`alpha < 0.45` → `discard` (투명 영역 제거)

**3. 조명 (enableLighting=1)**  
Lambert 모델. 뒷면(`!gl_FrontFacing`)은 법선 반전 + 밝기 0.7배 감쇠

**4. 깊이 인코딩**  
뷰 공간 Z를 [0, 1]로 정규화. 최대 거리 100 단위  
디코딩: `distance = depth * 100.0`

**5. 법선 인코딩**  
[-1, 1] → [0, 1] 변환하여 텍스처에 저장  
디코딩: `normal = encoded * 2.0 - 1.0`

---

## Attribute / Uniform

|location|Attribute|Uniform||
|---|---|---|---|
|0|position|mvp|Model-View-Projection|
|1|textureCoords|mv|뷰 공간 변환|
|2|normal|normalMatrix|mv의 역전치|
|3|materialID|textures[32]|텍스처 배열|

---

## 메서드

|메서드|설명|
|---|---|
|`LoadTransforms(mvp, mv, model)`|변환 행렬 일괄 설정 _**(권장)**_|
|`LoadEnableLighting(bool)`|조명 on/off|
|`LoadTextureArray(uint[])`|텍스처 배열 바인딩|
|`LoadMVPMatrix` / `LoadModelView` / `LoadNormalMatrix`|레거시|

---

## 주의사항

- MRT 사용 시 `Gl.DrawBuffers([Attachment0, 1, 2])` 호출 필수
- Uniform location은 컴파일 시 캐싱 — 매 프레임 `GetUniformLocation` 호출 금지
# SkyDomeRenderShader

네임스페이스: `Shader` | 파일: `Shader/SkyDomeShader/SkyDomeRenderShader.cs`

스카이돔 메시에 대기 텍스처를 입히는 버텍스/프래그먼트 셰이더 프로그램 래퍼. `ShaderProgramBase`를 상속해 컴파일·유니폼 바인딩을 처리한다.

---

## 설계 배경

`ShaderProgramBase`의 템플릿 메서드 패턴(`BindAttributes` / `GetAllUniformLocations`)을 재정의해, 셰이더별 속성과 유니폼 위치를 서브클래스에서 선언하는 구조다. 유니폼 위치는 생성 시 한 번만 조회해 `loc_*` 필드에 캐싱하고, 이후 `Load*` 메서드에서 캐싱된 위치를 사용해 GL 호출 횟수를 줄인다.

```
생성자 흐름:
  경로 설정 (.vert / .frag)
  → InitCompileShader()          ← 베이스 클래스 컴파일
      → BindAttributes()         ← position(0), texCoord(1) 바인딩
      → GetAllUniformLocations() ← loc_mvp, loc_skyTexture 캐싱
```

---

## 사용 방법

- **초기화**: `new SkyDomeRenderShader(projectPath)` — 경로를 조합해 셰이더 컴파일까지 완료
- **렌더 루프**: `Bind()` → `LoadMVPMatrix(mvp)` → `LoadSkyTexture(textureId)` → 드로우콜 → `Unbind()`
- **텍스처 유닛 지정**: 기본 오버로드 `LoadSkyTexture(textureId)`는 Texture0 사용. 멀티텍스처 시 `LoadSkyTexture(TextureUnit.TextureN, textureId)` 사용

---

## 핵심 데이터 구성

|필드|타입|용도|
|---|---|---|
|`loc_mvp`|`int`|`mvp` 유니폼 위치 캐시|
|`loc_skyTexture`|`int`|`skyTexture` 유니폼 위치 캐시|
|`VERTEX_FILE`|`const string`|`.vert` 셰이더 상대 경로|
|`FRAGMENT_FILE`|`const string`|`.frag` 셰이더 상대 경로|

### 셰이더 파일 경로

```
{projectPath}\Shader\SkyDomeShader\skydome.vert
{projectPath}\Shader\SkyDomeShader\skydome.frag
```

### 버텍스 속성 바인딩

|Location|이름|설명|
|---|---|---|
|0|`position`|버텍스 3D 위치|
|1|`texCoord`|UV 텍스처 좌표|

---

## 메서드 요약 표

|메서드|설명|
|---|---|
|`SkyDomeRenderShader(projectPath)`|셰이더 경로 설정 및 컴파일|
|`BindAttributes()`|`position`(0), `texCoord`(1) 어트리뷰트 바인딩|
|`GetAllUniformLocations()`|`mvp`, `skyTexture` 유니폼 위치 캐싱|
|`LoadMVPMatrix(Matrix4x4f)`|MVP 행렬 유니폼 업로드|
|`LoadSkyTexture(TextureUnit, uint)`|유닛 지정 텍스처 바인딩 + 유니폼 슬롯 설정|
|`LoadSkyTexture(uint)`|Texture0 기본값으로 위임|

---

## 주요 설계 결정 메모

- **`_name = this.GetType().Name` 설정**: 베이스 클래스의 디버그/로그용 셰이더 이름을 리플렉션으로 자동 설정 — 하드코딩 없이 클래스명 일치 보장
- **`LoadSkyTexture`에서 유니폼 값으로 `unit - Texture0` 사용**: GLSL `sampler2D`는 텍스처 유닛 인덱스(0, 1, 2…)를 받으므로, `TextureUnit` 열거형에서 기준값(`Texture0`)을 빼 정수 슬롯 번호로 변환
- **오버로드 2개 제공**: 단일 텍스처 사용 시 Texture0 오버로드로 간결하게, 멀티텍스처 시 유닛을 명시하는 오버로드로 유연하게 대응
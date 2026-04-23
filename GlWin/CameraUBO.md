# CameraUBO

네임스페이스: `Camera3d` | 파일: `Camera3d/CameraUBO.cs`

카메라의 View·Proj·VP 행렬과 카메라 위치를 하나의 Uniform Buffer Object로 묶어, 바인딩 포인트 0에 고정해 모든 셰이더가 공유할 수 있도록 관리하는 UBO 래퍼.

---

## 설계 배경

여러 셰이더 패스(지형, 오브젝트, 스카이돔 등)가 동일한 카메라 행렬을 필요로 할 때, 패스마다 `Gl.UniformMatrix4`를 개별 호출하면 중복 업로드와 셰이더 간 불일치 위험이 생긴다. UBO를 사용하면 한 번의 `BufferSubData`로 모든 셰이더가 동일한 데이터를 참조할 수 있다.

```
GPU 메모리 레이아웃 (std140, 총 208바이트):
  offset   0 ~ 63  : view     (mat4, 64바이트)
  offset  64 ~ 127 : proj     (mat4, 64바이트)
  offset 128 ~ 191 : vp       (mat4, 64바이트)  ← CPU에서 미리 계산
  offset 192 ~ 207 : cameraPos (vec3, 실제 12바이트 / 정렬 16바이트)

바인딩 포인트 0에 고정 → 셰이더에서 layout(binding=0) 으로 접근
```

VP 행렬은 `proj * view`를 CPU에서 계산해 함께 저장함으로써 셰이더 내 행렬 곱 연산을 제거한다.

---

## 사용 방법

- **초기화**: `new CameraUBO()` — UBO 생성, 208바이트 할당, 바인딩 포인트 0 연결까지 한 번에 처리
- **프레임 업데이트**: 매 프레임 `UpdateViewProjMatrices(view, proj, cameraPos)` 1회 호출 — vp 계산 포함 4개 데이터를 단일 버퍼에 기록
- **셰이더 연결**: GLSL 셰이더에서 `layout(std140, binding = 0) uniform CameraBlock { mat4 view; mat4 proj; mat4 vp; vec3 cameraPos; };` 로 선언하면 자동 연결
- **해제**: 프로그램 종료 시 `Dispose()` — GPU 버퍼 삭제

---

## 핵심 데이터 구성

### 버퍼 레이아웃 (std140)

|오프셋|크기|데이터|비고|
|---|---|---|---|
|0|64 bytes|`view` (mat4)||
|64|64 bytes|`proj` (mat4)||
|128|64 bytes|`vp` (mat4)|CPU에서 `proj × view` 계산|
|192|16 bytes|`cameraPos` (vec3)|실제 12바이트, std140 정렬로 16바이트 확보|
|**합계**|**208 bytes**|||

### 상수

|상수|값|설명|
|---|---|---|
|`BINDING_POINT`|0|UBO 바인딩 포인트|
|`MATRIX_SIZE`|64|mat4 크기 (bytes)|
|`VEC3_SIZE`|16|std140 vec3 정렬 크기 (bytes)|
|`BUFFER_SIZE`|208|전체 버퍼 크기 (64×3 + 16)|

---

## 메서드 요약 표

|메서드|설명|
|---|---|
|`CameraUBO()`|UBO 생성·할당·바인딩 포인트 연결|
|`UpdateViewProjMatrices(view, proj, cameraPos)`|4개 데이터를 한 번에 GPU 업로드|
|`Dispose()`|`Gl.DeleteBuffers`로 GPU 버퍼 해제|

---

## 주요 설계 결정 메모

- **`BufferUsage.DynamicDraw`**: 카메라 행렬은 매 프레임 갱신되므로 DynamicDraw로 GPU 드라이버에 빈번한 갱신을 힌트
- **`cameraPos` 업로드 크기를 12바이트로 명시**: 버퍼 공간은 std140 규칙에 따라 16바이트를 확보했지만, 실제 데이터 크기인 12바이트(`sizeof(float) × 3`)만 전송해 패딩 영역을 건드리지 않음
- **`in` 키워드 사용**: `Matrix4x4f`와 `Vertex3f`를 `in` 한정자로 받아 구조체 복사 오버헤드를 줄임
- **VP를 GPU가 아닌 CPU에서 계산**: 모든 버텍스마다 셰이더 내에서 `proj * view`를 계산하는 대신 CPU에서 1회 계산해 UBO에 저장 — 셰이더 연산량 절감
- **`BindBufferBase`로 고정 바인딩**: 렌더 루프에서 별도 바인딩 없이 셰이더가 항상 포인트 0의 UBO를 참조할 수 있어 관리 코드가 단순해짐
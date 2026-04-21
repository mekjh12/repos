# GlControl3

**네임스페이스:** `GlWindow`  
**상속:** `GlControl` (OpenGL WinForms 컨트롤)  
**파일:** `GlWindow/GlControl3.*.cs` (partial class 8개)

OpenGL 렌더링 루프, 카메라, UI2D, 입력을 통합 관리하는 핵심 컨트롤.  
WinForms Form에 붙여 사용하며, 외부에서 이벤트 콜백을 등록해 동작을 정의한다.

---

## 설계 배경

엔진의 모든 기능을 하나의 클래스에 두면 관리가 어려워지므로  
**partial class**로 역할별 파일을 분리했다.

```
GlControl3.cs               빈 파일 (partial class 선언)
GlControl3_core.cs          멤버 변수, 속성, 생성자
GlControl3_initialization.cs 초기화, 렌더 루프
GlControl3_rendering.cs     3D/2D 렌더링
GlControl3_update.cs        매 프레임 업데이트, 키보드
GlControl3_input.cs         마우스 WinAPI 입력
GlControl3_ui.cs            UI2D 컨트롤 추가/조회
GlControlerable.cs          인터페이스 정의
```

---

## 초기화 순서

첫 프레임에 한 번만 실행된다. `Start()` 호출 전 반드시 5개 이벤트를 등록해야 한다.

```
생성자
    멤버 변수 초기화
    OpenGL 설정 (ColorBits, DepthBits 등)
    그리드, FPS캐시 생성

Start()
    필수 이벤트 5개 검증
    (Init, Init3d, Init2d, UpdateFrame, RenderFrame 미등록 시 예외)

첫 프레임 (GlControl3_Render)
    GPU 정보 출력
    InitGlControl()
        → _init(w, h)          사용자 초기화
        → IniFile에서 카메라 복원
        → _init3d(w, h)        3D 리소스 초기화
    GBuffer 초기화 (useGBuffer=true 시)
    _init2d(w, h)              UI2D 초기화
    CameraUBO 생성
```

---

## 렌더 루프 (매 프레임)

```
GlControl3_Render (OpenGL 이벤트)
    │
    ├── GetMouseInputFromWinAPI()    마우스 위치/델타 갱신
    │
    ├── Update(deltaTime)
    │       카메라 업데이트
    │       CameraUBO 갱신 (카메라 이동 시)
    │       _update(dt, w, h, camera)   ← 사용자 Update
    │       그리드 업데이트
    │
    ├── Update2d(deltaTime)          UI2D 마우스/컨트롤 갱신
    │
    ├── Render3d(deltaTime)
    │       [useGBuffer=true]
    │           GBuffer.Bind()
    │           _render(...)           ← 사용자 Render
    │           그리드 렌더
    │           GBuffer.Unbind()
    │           autoBlitToScreen → BlitToScreen()
    │       [useGBuffer=false]
    │           _render(...) 직접 렌더
    │       UI2D 렌더
    │
    └── _blitScreen(dt, camera)      포스트 프로세싱 콜백
```

> `deltaTime > 1000ms` 이면 루프를 건너뛴다 — 첫 프레임 스파이크 방지

---

## GBuffer 연동

`useGBuffer=true`일 때 렌더링은 기본 프레임버퍼가 아닌 **GBuffer FBO**에 기록된다.  
포스트 프로세싱은 `_blitScreen` 콜백에서 GBuffer 텍스처를 읽어 처리한다.

```csharp
// 외부에서 포스트 프로세싱 등록
glControl.BlitToScreen = (dt, camera) => {
    // GBuffer 텍스처로 SSAO, 포그, 아웃라인 등 처리
    glControl.GBuffer.AlbedoTextureId
    glControl.GBuffer.NormalTextureId
    glControl.GBuffer.DepthTextureId
};
```

`autoBlitToScreen=true`면 `_blitScreen` 없이 Attachment0(알베도)을 자동으로 화면에 복사한다.

---

## 기본 단축키

| 키 | 동작 |
|---|---|
| `W/A/S/D` | 카메라 이동 |
| `E/Q` | 카메라 상하 이동 |
| `Tab` | UI2D 모드 전환 |
| `F` | 와이어프레임 토글 |
| `G` | 그리드 토글 |
| `P` | 렌더 루프 일시정지 |
| `0` | 카메라 원점 복귀 |
| `F1` | 전체화면 전환 |
| `F3` | 스크린샷 저장 |
| `Esc` | 종료 확인 (카메라 상태 INI 저장) |

---

## 주요 속성

| 속성 | 설명 |
|---|---|
| `Camera` | 현재 카메라 (OrbitCamera) |
| `GBuffer` | G-Buffer 렌더 타겟 |
| `UseGBuffer` | G-Buffer 사용 여부 |
| `IsUi2dMode` | UI2D 모드 (마우스 활성화 연동) |
| `IsEnableCameraMove` | 카메라 이동 허용 여부 |
| `AutoBlitToScreen` | 알베도 자동 화면 복사 |
| `BlitToScreen` | 포스트 프로세싱 콜백 |
| `PolygonMode` | Fill / Wireframe |
| `BackClearColor` | 배경 클리어 색상 |

---

## 이벤트 등록 (필수)

```csharp
var ctrl = new GlControl3("myApp", rootPath, fontPath, uiPath, useGBuffer: true);

ctrl.Init       = (w, h) => { /* 공통 초기화 */ };
ctrl.Init3d     = (w, h) => { /* 3D 리소스 로드 */ };
ctrl.Init2d     = (w, h) => { /* UI2D 구성 */ };
ctrl.UpdateFrame = (dt, w, h, cam) => { /* 매 프레임 로직 */ };
ctrl.RenderFrame = (dt, w, h, bg, cam) => { /* 드로우콜 */ };

ctrl.Start();  // 5개 미등록 시 예외
```

---

## 파일별 역할 요약

| 파일 | 핵심 내용 |
|---|---|
| `_core` | 멤버변수 전체, 속성, 생성자, OpenGL 기본설정 |
| `_initialization` | Start/Stop, 렌더 루프, InitGlControl, 카메라/해상도 설정 |
| `_rendering` | Render3d, BlitToScreen, 스크린샷 |
| `_update` | Update, Update2d, 키보드 WASD |
| `_input` | WinAPI 마우스 위치/델타 계산 |
| `_ui` | UI2D 컨트롤 추가(Label/CheckBox/ValueBar) 및 조회 |

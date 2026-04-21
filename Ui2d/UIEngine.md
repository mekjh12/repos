# UIEngine

**네임스페이스:** `Ui2d`  
**파일:** `UIEngine.cs`, `UIEngine_*.cs` (partial class)

2D UI 컨트롤 트리를 관리하고 렌더링/업데이트/마우스 입력을 처리하는 엔진.  
여러 UIEngine 인스턴스를 정적으로 관리하며, 컨트롤은 전역 딕셔너리로 이름 조회가 가능하다.

---

## 설계 구조

```
UIEngine (static 관리)
    _uiEngineList["sysInfo"] → UIEngine 인스턴스
    _uiEngineList["mainUI"]  → UIEngine 인스턴스
    _controlList["fps"]      → Control (전역 이름 조회용)

UIEngine 인스턴스
    _rootPannel (Panel)      루트 컨트롤 트리
        ├── Label "fps"
        ├── SimpCheckbox "grid"
        └── ...
    _fontRenderer            텍스트 렌더링 (FontShader)
    _uiShader                UI 쿼드 렌더링 (UIShader)
    _uiColorShader           단색 쿼드 렌더링 (UIColorShader)
    _mouseImage (PictureBox) 소프트웨어 마우스 커서
```

---

## UI 렌더링 셰이더 3종

### UIShader (ui2d.vert / ui2d.frag)
텍스처가 있는 UI 컨트롤(이미지, 버튼 등) 렌더링.

```glsl
// vert: [0,1] 좌표를 NDC로 변환하는 model 행렬 사용
gl_Position = model * vec4(aPos.x, aPos.y, 0, 1);
// horzflip: 텍스처 좌우 반전
TexCoords = horzflip ? vec2(1.0 - u, v) : vec2(u, v);

// frag: 텍스처 + 색상 곱
FragColor = enableTexture ? color * texture(screenTexture, ...) : color;
// texcoordShift/Scale로 UV 오프셋/스케일 조정 가능 (스프라이트 시트 지원)
```

| Uniform | 설명 |
|---|---|
| `model` | [0,1] → NDC 변환 행렬 |
| `color` | 색상 tint (RGBA) |
| `enableTexture` | 텍스처 사용 여부 |
| `horzflip` | 좌우 반전 |
| `texcoordShift` | UV 오프셋 (스프라이트 시트) |
| `texcoordScale` | UV 스케일 (스프라이트 시트) |

### UIColorShader (uiColor2d.vert / uiColor2d.frag)
단색 배경, 테두리 등 텍스처 없는 사각형 렌더링.

```glsl
// vert: model 행렬로 [0,1] → NDC 변환
gl_Position = model * vec4(aPos, 1);
```

`LoadModelMatrix()`가 `x, y, width, height`를 받아 자동으로 행렬을 구성한다.
```csharp
M[0,0] = 2 * width;   M[1,1] = -2 * height;
M[3,0] = -1 + 2*x;   M[3,1] = 1 - 2*y;
```

### FontShader (font.vert / font.frag)
텍스트 렌더링 전용. 폰트 파이프라인 문서 참고.

---

## 모델 행렬 변환 원리

UI는 `[0,1]` 정규화 좌표계를 사용한다.  
셰이더의 `model` 행렬이 이를 NDC `[-1,1]`로 변환한다.

```
[0,1] UI 좌표          NDC 좌표
(0,0) 좌상단    →    (-1, 1)
(1,0) 우상단    →    ( 1, 1)
(0,1) 좌하단    →    (-1,-1)
(1,1) 우하단    →    ( 1,-1)
```

---

## 초기화 순서

```csharp
FontFamilySet.AddFonts(fontListPath);          // 1. 폰트 등록
UIEngine.REOURCES_PATH = uiResourcePath;       // 2. 리소스 경로
UITextureLoader.LoadTexture2d(REOURCES_PATH);  // 3. 텍스처 일괄 로드

UIEngine.Add(new UIEngine("sysInfo", w, h, shaderPath)
    { AlwaysRender = true }, w, h);            // 4. 엔진 추가

UIEngine.DesignInit += (w, h) => {             // 5. 컨트롤 배치
    UIEngine.AddControl("sysInfo", new Label("fps", ...));
};

UIEngine.InitFrame(w, h);   // DesignInit 실행
UIEngine.StartFrame();       // 각 엔진 Start()
```

---

## 렌더 루프

```
매 프레임
    MouseUpdateFrame(ox, oy, w, h, wheel)
        WinAPI GetCursorPos → 정규화 좌표(0~1)
        UpdateInput → 클릭/드래그/호버 이벤트 처리

    UpdateFrame(deltaTime)
        각 UIEngine.Update()
            포커스 컨트롤 KeyDown
            루트부터 자식까지 Update 순회

    RenderFrame(deltaTime)
        각 UIEngine.Render()
            DepthTest 끔 (2D는 깊이 불필요)
            BlendFunc (SrcAlpha, OneMinusSrcAlpha)
            루트부터 자식까지 Render 순회
            마우스 이미지 렌더 (EnableMouse=true 시)
            DepthTest 복원
```

---

## 마우스 좌표계

WinAPI `GetCursorPos`로 절대 픽셀 좌표를 읽어 **정규화 좌표(0~1)** 로 변환한다.

```
fx = (mouseX - windowLeft) / windowWidth
fy = (mouseY - windowTop)  / windowHeight
```

소프트웨어 커서(`_mouseImage`)가 이 좌표를 따라 이동한다.  
`EnableMouse=false`면 커서 렌더링과 마우스 이벤트가 비활성화된다.

---

## FrameBuffer

`Ui2d` 네임스페이스의 `FrameBuffer`는 범용 FBO 유틸리티다.  
용도에 따라 다른 생성 메서드를 호출한다.

| 메서드 | 생성 내용 | 용도 |
|---|---|---|
| `CreateBuffer()` | Color(RGB) + Depth/Stencil RBO | 일반 오프스크린 렌더링 |
| `CreateColorBuffer()` | Color(RGBA) + Depth 텍스처 | 색상/깊이 모두 샘플링 필요 시 |
| `CreateDepthBuffer()` | Depth 텍스처만 | 섀도우 맵 |
| `CreateDepthStencilBuffer()` | Depth24Stencil8 RBO | 스텐실 테스트 전용 |
| `CreateDepthArrayBuffer()` | Depth Texture2DArray | 캐스케이드 섀도우 맵 |
| `CreateCubeMapDepthBuffer()` | Depth CubeMap | 포인트 라이트 섀도우 |

> `Save(filename)`: 깊이 버퍼를 PBO로 읽어 로그 스케일로 보정 후 PNG 저장.  
> 깊이값은 비선형이므로 `log(255 * z)`로 변환해야 시각적으로 의미있다.

---

## 파일별 역할

| 파일 | 내용 |
|---|---|
| `UIEngine.cs` | 인스턴스 관리, Init/Start/Update/Render |
| `UIEngine_Dsgn.cs` | DesignInit 콜백, 루트 패널 초기화 |
| `UIEngine_Mouse.cs` | 마우스 좌표 변환, 커서 이미지 관리 |
| `UIEngine_WinApi.cs` | DllImport (GetCursorPos, GetAsyncKeyState 등) |
| `UIEngine_Event.cs` | 클릭/드래그/호버 이벤트 처리 |
| `UIShader.cs` | 텍스처 UI 쿼드 셰이더 |
| `UIColorShader.cs` | 단색 UI 쿼드 셰이더 |
| `FontShader.cs` | 폰트 렌더링 셰이더 |
| `FrameBuffer.cs` | 범용 FBO 유틸리티 |
| `GPUBuffer.cs` | VAO/VBO 전역 관리 및 해제 |
| `KeyBoard.cs` | 키 상태 추적 (IsKeyPress: 이전 프레임 비교) |
| `RawModel2d.cs` | VAO/VBO/VertexCount 보유 컨테이너 |

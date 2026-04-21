# GBuffer

**네임스페이스:** `GlWindow` | **파일:** `GlWindow/GBuffer.cs`

Deferred Rendering의 1패스에서 기하 정보를 여러 텍스처에 동시 저장하는 MRT 프레임버퍼.  
라이팅 패스에서 이 텍스처들을 읽어 조명을 계산한다.

---

## 설계 배경

Forward Rendering은 오브젝트마다 조명을 계산하므로 `오브젝트 수 × 광원 수`만큼 연산이 필요하다.  
Deferred Rendering은 기하 정보를 먼저 G-Buffer에 저장한 뒤,  
화면 픽셀 단위로 한 번만 조명을 계산하므로 **광원이 많아도 성능이 일정하게 유지된다.**

```
1패스 (Geometry Pass)   오브젝트 렌더링 → G-Buffer에 기하 정보 저장
2패스 (Lighting Pass)   G-Buffer 텍스처를 읽어 픽셀별 조명 계산
3패스 (Post Process)    안개, SSAO, 아웃라인 등
```

---

## 버퍼 구성

| Attachment | 텍스처ID | 포맷 | 채널 | 용도 |
|---|---|---|---|---|
| 0 | `AlbedoTextureId` | RGBA8 | RGB=알베도, A=metallic | 기본 색상 |
| 1 | `PositionTextureId` | RGBA16F | XYZ=위치, W=여분 | 월드 위치 |
| 2 | `NormalTextureId` | RGBA16F | XYZ=법선, W=여분 | 월드 법선 |
| 3 | `DepthTextureId` | R32F | R=깊이 | 선형 깊이 (안개용) |
| 4 | `StructureTextureId` | RGBA16F | R=dz/dx, G=dz/dy, B=h, A=z-h | 지형 구조 |
| - | `_depthRenderbuffer` | Depth24Stencil8 | - | 깊이 테스트 전용 |

**예상 메모리 (1920×1080 기준)**
```
RGBA8(4) + RGBA16F×3(8×3) + R32F(4) + Depth(4) = 36 bytes/pixel
≈ 74 MB
```

---

## 구조

```
Initialize(width, height)
    FBO 생성
    텍스처 5개 생성 (Attachment 0~4)
    Renderbuffer 생성 (Depth+Stencil)
    DrawBuffers([0,1,2,3,4]) 설정
    FBO 완성도 체크

Bind()      → FBO 바인딩 + DrawBuffers 재설정
Unbind()    → Gl.Flush() 후 기본 프레임버퍼 복원
```

> `Unbind()`에서 `Gl.Flush()`를 명시 호출하는 이유:  
> Intel iGPU에서 MRT 쓰기가 완료되기 전에 다음 패스가 시작되는 문제를 방지한다.

---

## 텍스처 파라미터

모든 텍스처에 동일하게 적용된다.

| 파라미터 | 값 | 이유 |
|---|---|---|
| MinFilter / MagFilter | `Nearest` | G-Buffer는 보간 없이 정확한 값을 읽어야 함 |
| WrapS / WrapT | `ClampToEdge` | 경계 밖 샘플링 방지 |

---

## 메서드

| 메서드 | 설명 |
|---|---|
| `Initialize(w, h)` | FBO 및 텍스처 전체 생성 |
| `Bind()` | 렌더링 전 G-Buffer 바인딩 |
| `Unbind()` | 렌더링 후 기본 프레임버퍼 복원 |
| `BlitToScreen(...)` | 특정 Attachment를 화면에 복사 |
| `BlitDebugView(...)` | 4분할 디버그 뷰 (깊이는 히트맵) |
| `Dispose()` | GPU 리소스 해제 |

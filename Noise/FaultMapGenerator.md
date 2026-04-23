# FaultMapGenerator

네임스페이스: `Noise` | 파일: `Noise/FaultMapGenerator.cs`

지형의 지질학적 단층선을 보로노이 다이어그램으로 표현하는 OpenGL 텍스처 생성기.

---

## 설계 배경

지형 셰이더에서 단층, 균열, 암반 경계 등의 지질학적 디테일을 표현하려면 단순 노이즈(Perlin, Simplex)만으로는 선형 경계를 자연스럽게 만들기 어렵다. 이 클래스는 **보로노이 분할(Voronoi Tessellation)** 을 이용해 픽셀마다 "어느 단층점에 가장 가까운가"를 계산하고, 그 결과를 RGB 채널에 인코딩한다.

```
각 픽셀 (x, y) →
  가장 가까운 단층점 closestIdx, 거리 minDist
  두 번째로 가까운 단층점 거리 minDist2
  → R: 변위량, G: 셀 경계 거리, B: 단층 방향
  → Color.FromArgb(255, R, G, B)
```

단순 버전(`Generate`)과 지질학적으로 그럴듯한 버전(`GenerateRealistic`) 두 가지 팩토리 메서드를 제공해 용도에 따라 선택할 수 있다.

---

## 사용 방법

- **기본 텍스처 생성**: `FaultMapGenerator.Generate(512, 512, numFaults: 10, seed: 42)` — 지정 크기와 단층점 수로 보로노이 텍스처를 즉시 반환
- **현실적 단층 생성**: `FaultMapGenerator.GenerateRealistic(512, 512, seed: 0)` — 메인 단층 2~4개 + 보조 단층 10~15개를 자동 배치해 지질학적 계층감 표현
- **셰이더 연결**: 반환된 `Texture`를 유니폼으로 바인딩 후 R/G/B 채널을 각각 변위·경계·방향으로 샘플링
- **디버깅·저장**: `SaveTexture(texture, "output.png", 512, 512)` — GPU 텍스처를 다시 읽어 PNG로 저장, 채널 분리 확인 가능
- **해제**: 반환된 `Texture` 객체는 호출자가 생명주기 관리. 내부 `Bitmap`은 메서드 종료 시 자동 `Dispose()`

---

## 핵심 데이터 구성

### 출력 텍스처 채널 인코딩

|채널|범위|인코딩 식|용도|
|---|---|---|---|
|**R** (변위)|0~255|`(displacement + 1) × 0.5 × 255`|셀 별 수직 변위량 (셰이더에서 높이맵 오프셋)|
|**G** (경계 거리)|0~255|`min((minDist2 - minDist) × 50, 1) × 255`|보로노이 셀 경계까지의 거리 (균열 마스크 사용)|
|**B** (방향)|0~255|`(direction / (π×2)) × 255`|단층 주향 방향 (이방성 노이즈 변형에 활용)|

### FaultPoint 내부 구조 (추론)

|필드|타입|설명|
|---|---|---|
|`Position`|`Vertex2f`|UV 공간 단층점 좌표 (0~1)|
|`Displacement`|`float`|변위량 (-1~1)|
|`Direction`|`float`|단층 주향 (0~2π)|
|`Thickness`|`float`|단층대 폭 (0.03~0.15)|

---

## 내부 구조 / 초기화 흐름

### `Generate(width, height, numFaults, seed)`

```
1. Random(seed) 초기화
2. FaultPoint[numFaults] 생성
   - Position: NextDouble() × UV
   - Displacement: NextDouble() × 2 - 1  [-1, 1]
   - Direction: NextDouble() × π × 2     [0, 2π]
   - Thickness: NextDouble() × 0.15 + 0.05
3. Bitmap(width, height, Format32bppArgb) 생성
4. 각 픽셀 (x, y) 보로노이 계산
   - 가장 가까운 단층점 → closestIdx, minDist
   - 두 번째로 가까운 단층점 → minDist2
   - R/G/B 채널 인코딩 후 SetPixel
5. Texture(bitmap) 생성 (GPU 업로드)
6. GL 파라미터: WrapS/T = REPEAT, GenerateMipmap
7. bitmap.Dispose()
8. Texture 반환
```

### `GenerateRealistic(width, height, seed)`

```
1. 메인 단층 2~4개: 큰 변위(-0.8~0.8), 폭 0.15
   - 지도를 가로지르는 각도(0~π) 기반 위치 설정
2. 보조 단층 10~15개: 작은 변위(-0.3~0.3), 폭 0.03~0.11
   - 랜덤 UV 배치
3. 이후 Generate와 동일한 보로노이 계산 + Texture 생성
```

---

## 설정 파라미터 표

|파라미터|값|이유|
|---|---|---|
|`TextureWrapS/T`|`GL_REPEAT`|타일링 지형에서 끊김 없는 반복|
|`GenerateMipmap`|활성화|원거리 지형의 앨리어싱 방지|
|PixelFormat|`Format32bppArgb`|Alpha 포함 32bit (내부 처리 후 RGB만 사용)|

---

## 메서드 요약 표

|메서드|반환|설명|
|---|---|---|
|`Generate(width, height, numFaults, seed)`|`Texture`|균일 분포 단층점으로 기본 보로노이 텍스처 생성|
|`GenerateRealistic(width, height, seed)`|`Texture`|메인+보조 계층 단층 구조의 현실적 텍스처 생성|
|`SaveTexture(texture, path, width, height)`|`void`|GPU 텍스처를 CPU로 읽어 PNG 파일로 저장|

---

## 주요 설계 결정 메모

- **`SetPixel` 방식 사용**: 성능보다 코드 단순성 우선. 512×512 이상 대형 텍스처에서 병목이 될 수 있으므로, 필요 시 `LockBits` + `unsafe` 포인터 방식으로 교체 권장 (실제 `SaveTexture`에서는 이미 `LockBits` 사용)
- **경계 거리 계수 `× 50`**: `(minDist2 - minDist)`의 원시값은 매우 작은 float이므로 50배 스케일 후 클램프해 선명한 경계선 표현
- **`GenerateRealistic`의 메인 단층 위치**: `cos/sin(angle) × 0.5 + 0.5` 로 원 위의 점을 UV 중심 근방에 배치 — 지도를 가로지르는 긴 단층선처럼 보이는 효과 (추론)
- **Bitmap은 BGRA 순서**: `SaveTexture`에서 `Gl.GetTexImage`로 읽은 RGBA 배열을 B↔R 스왑 후 복사하는 이유
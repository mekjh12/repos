# GpuLoader

**네임스페이스:** `Model3d`  
**파일:** `Model3d/GpuLoader.cs`

CPU 메모리의 데이터를 GPU에 업로드하는 정적 유틸리티 클래스.  
VAO/VBO/EBO 생성 및 바인딩을 담당한다.

---

## 설계 특징

### ① 인터리브 방식 — `LoadData`

position, texcoord 등 여러 속성을 **하나의 배열에 섞어서** 업로드한다.  
`split` 배열로 각 속성의 크기를 알려주면 내부에서 stride/offset을 자동 계산한다.

```
data  = [vx, vy, vz, tu, tv,  vx, vy, vz, tu, tv, ...]
split = [3,            2    ]
         └─ position ─┘ └─ texCoord ─┘
```

**stride/offset 자동 계산 원리**

`split`의 합산이 정점 하나당 float 개수(stride)가 되고,  
각 속성의 시작 위치(offset)는 앞 속성들의 크기를 누적해서 구한다.

```
split = [3, 2]
stride = (3 + 2) * sizeof(float) = 20 bytes

location 0 (position): offset = 0
location 1 (texCoord): offset = 3 * sizeof(float) = 12 bytes
```

GPU는 이 stride/offset으로 하나의 VBO에서 각 속성을 정확히 추출한다.  
버퍼가 1개이므로 **메모리 지역성이 좋고 바인딩 횟수가 줄어든다.**

---

### ② 분리 방식 — `StoreDataInAttributeList`

속성별로 **VBO를 따로** 만들어 업로드한다.  
속성마다 독립적으로 업로드할 수 있어 **부분 업데이트에 유리**하다.

```csharp
Gl.BindVertexArray(vao);  // ← 반드시 외부에서 먼저 바인딩
StoreDataInAttributeList(POSITION, 3, positions);
StoreDataInAttributeList(TEXCOORD, 2, texCoords);
```

> **주의:** VAO가 바인딩된 상태에서 호출해야 한다.  
> VAO 바인딩 없이 호출하면 VBO가 어느 VAO에도 연결되지 않는다.

`float[]`과 `uint[]` 두 오버로드를 제공한다.  
`uint[]`는 bone index처럼 정수형 속성에 사용한다.

---

### ③ BufferUsage 선택 기준

| Usage | 의미 | 사용 상황 |
|---|---|---|
| `StaticDraw` | 한 번 업로드 후 변경 없음 | 정적 메시, 지형 |
| `DynamicDraw` | 자주 변경됨 | 파티클, 스키닝 |
| `StreamDraw` | 매 프레임 새로 업로드 | 즉시 모드 렌더링 |

기본값은 `StaticDraw`이며, 매 프레임 데이터가 바뀌는 경우 `DynamicDraw`로 지정해야 GPU 메모리 배치가 최적화된다.

---

### ④ VAO 바인딩 순서 주의사항

OpenGL에서 VAO는 VBO/EBO의 바인딩 상태를 **기록**한다.  
따라서 반드시 아래 순서를 지켜야 한다.

```
BindVertexArray(vao)          ← VAO 기록 시작
  BindBuffer(ArrayBuffer)     ← VBO 연결 기록
  VertexAttribPointer(...)    ← 속성 레이아웃 기록
  BindBuffer(ElementArray)    ← EBO 연결 기록
BindVertexArray(0)            ← VAO 기록 종료
```

EBO는 VAO 바인딩 중에 연결해야 VAO에 귀속된다.  
VAO 해제 후 EBO를 바인딩하면 VAO와 무관한 상태가 된다.

---

## 두 방식 비교

| | LoadData (인터리브) | StoreDataInAttributeList (분리) |
|---|---|---|
| VBO 수 | 1개 | 속성마다 1개 |
| 메모리 지역성 | 좋음 | 보통 |
| 부분 업데이트 | 불편 | 편리 |
| VAO 바인딩 | 내부에서 처리 | 외부에서 먼저 해야 함 |
| 적합한 용도 | 정적 메시 | 동적 속성 혼합 |

---

## 메서드 목록

| 메서드 | 설명 |
|---|---|
| `BindIndicesBuffer` | EBO 생성 및 인덱스 업로드 |
| `LoadData` | 인터리브 배열을 VAO로 업로드 |
| `StoreDataInAttributeList(float[])` | float 속성 VBO 생성 |
| `StoreDataInAttributeList(uint[])` | uint 속성 VBO 생성 |

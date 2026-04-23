# Polyhedron

네임스페이스: `Geometry` | 파일: `Geometry/Polyhedron.cs`

버텍스·엣지·페이스·평면으로 구성된 닫힌 유향 다양체(Closed Orientable Manifold)를 표현하고, 클리핑·변환·실루엣 탐색 등 충돌/그림자 연산에 필요한 기하 연산을 제공하는 다면체 클래스.

---

## 설계 배경

렌더링 파이프라인에서 섀도우 볼륨, 뷰 프러스텀 컬링, 볼록 충돌 등을 처리하려면 단순한 메시 데이터(정점 배열)만으로는 부족하다. **인접 정보(엣지의 양쪽 면 인덱스)** 가 있어야 실루엣 엣지 탐색이나 평면 클리핑 후 위상 복원이 가능하기 때문이다.

```
Polyhedron의 핵심 위상 구조:
  Vertex  — 3D 좌표
  Edge    — (v0, v1) + (f0, f1) : 양쪽 페이스 인덱스를 함께 저장
  Face    — 이 면을 구성하는 엣지 인덱스 목록
  Plane   — 각 면의 유향 법선 평면 (클리핑·조명 판별에 사용)

Build 흐름:
  BuildEdgeArray  → 반시계 방향 폴리곤에서 유향 엣지 생성 (해시맵 방식)
  BuildFaceArray  → 엣지 인덱스 목록으로 Face 구성 + 법선 계산
  BuildClosedPolyhedron → 위 두 단계를 묶어 한 번에 처리
```

평면 클리핑(`ClipPolyhedron`)은 Eric Lengyel의 방식을 따르며, 4단계(버텍스 분류 → 엣지 수리 → 페이스 재구성 → 클리핑 평면 신규 면 추가)로 위상을 보존하면서 자른다.

---

## 사용 방법

- **프리미티브 생성**: `Cube`, `Sphere`, `Prism`, `Pyramid`, `BiPlane` 등 정적 팩토리 메서드로 바로 생성
- **직접 구성**: 버텍스 배열과 `Polygon[]`을 준비한 뒤 `BuildClosedPolyhedron(vertices, polygons)` 호출 — 엣지·페이스·평면을 자동 생성
- **변환**: `Transform(x, y, z, rotX, rotY, rotZ)` 또는 `Transform(Matrix4x4f)` — 버텍스와 평면 모두 변환 (평면은 역전치 행렬 사용)
- **클리핑**: `ClipPolyhedron(polyhedron, plane, out result)` — 유향 평면 양의 방향 쪽만 남긴 새 Polyhedron 반환
- **실루엣 탐색**: `FindSilhouetteEdges(lightPos, out silhouette)` — 점광원/무한광 기준으로 앞·뒷면 경계 엣지 추출 (섀도우 볼륨용)
- **앞뒤 반전**: `FlipFrontAndBackFace()` — 모든 엣지 방향과 평면 법선을 뒤집음
- **렌더**: `VAO`, `RenderVertexCount`를 GPU에 업로드 후 사용, `BindMatrix`로 셰이더에 모델 행렬 전달

---

## 핵심 데이터 구성

### 내부 필드

|필드|타입|용도|
|---|---|---|
|`_vertices`|`Vertex3f[]`|다면체 꼭짓점 좌표 배열|
|`_edges`|`Edge[]`|유향 엣지 (v0, v1, f0, f1 포함)|
|`_faces`|`Face[]`|각 면의 엣지 인덱스 목록|
|`_planes`|`Plane[]`|각 면의 유향 법선 평면|
|`_vertexCount`|`byte`|현재 유효 버텍스 수|
|`_edgeCount`|`byte`|현재 유효 엣지 수|
|`_faceCount`|`byte`|현재 유효 면 수|
|`_vao`|`uint`|OpenGL VAO 핸들|
|`_verticesCount`|`uint`|GPU 렌더링용 버텍스 수|
|`_position`|`Vertex3f`|모델행렬의 이동 성분 (Column3)|
|`_bindMatrix`|`Matrix4x4f`|셰이더에 전달할 바인드 행렬|
|`_obb`|`OBB`|방향 경계 상자 (null이면 AABB 모드)|

### 용량 상수

```
kCapacity = 2
최대 버텍스 수  = 28 × kCapacity = 56
최대 면 수      = 16 × kCapacity = 32
최대 엣지 수    = (32 - 2) × 3   = 90   (오일러 공식 기반)
최대 면-엣지 수 = 32 - 1         = 31
```

---

## 내부 구조 / 핵심 알고리즘 흐름

### BuildEdgeArray (정적)

```
입력: vertexCount, Polygon[] (반시계 방향 CCW 보장)

1. firstEdge[v] = 0xFFFF 로 초기화 (각 버텍스의 엣지 연결리스트 헤드)
2. 모든 폴리곤 순회 → i1 < i2 조건의 엣지만 추가 (오름차순 방향)
   - edge.v0 = i1, edge.v1 = i2, f0 = f1 = k (아직 한쪽만 설정)
   - nextEdge 배열로 스택형 해시맵 구성
3. 모든 폴리곤 재순회 → i1 > i2 조건 (내림차순, 즉 CW 방향)
   - firstEdge[i2] 체인을 따라가며 vertex1 == i1 이고 f0 == f1 인 엣지 탐색
   - 발견 시 edge.f1 = k 로 오른쪽 페이스 지정 → 엣지 완성
```

### BuildFaceArray

```
1. 각 Polygon의 인접 버텍스 쌍 (i1, i2) 로 edgeArray에서 해당 엣지 인덱스 탐색
   → Face(edgeIndices[]) 생성
2. 각 Polygon의 첫 세 버텍스 (v0, v1, v2) 로 법선 계산
   normal = (v2 - v1) × (v1 - v0)  → Plane(-normal, v0)
```

### ClipPolyhedron (정적, 4단계)

```
(1) 버텍스 분류
    code = 0(음): 클리핑 평면 뒤
    code = 1(경계): 평면 위 ±ε
    code = 2(양): 평면 앞
    edgeCode = code[v0] + code[v1]  → 0,1 제거 / 2이상 유지 / 3은 클리핑

(2) 엣지 수리 (edgeCode >= 2)
    - edgeCode 3: 교점 보간으로 신규 버텍스 생성
    - 이미 리매핑된 버텍스는 중복 생성 안 함 (vertexRemap 테이블)

(3) 페이스 재구성
    - 기존 면의 엣지를 순회하며 클리핑된 엣지에 새 엣지(클리핑 평면 엣지) 삽입
    - planeEdgeTable에 클리핑 평면과 접촉한 엣지 기록

(4) 클리핑 평면 신규 면 생성
    - planeEdgeCount > 2 이면 클리핑 단면을 새 Face로 추가
    - 법선 = -plane.Normal (내부를 향하도록)
```

### FindSilhouetteEdges

```
1. 모든 면(Plane)에 대해: distance = plane · lightPos
   distance >= 0 → 앞면(true), < 0 → 뒷면(false)  → classificationList[faceIdx]

2. 모든 엣지 순회:
   f0, f1의 분류가 XOR → 실루엣 엣지 (한쪽은 앞면, 반대쪽은 뒷면)
```

---

## 메서드 요약 표

### 인스턴스 메서드

|메서드|설명|
|---|---|
|`BuildClosedPolyhedron(vertices, polygons)`|버텍스+폴리곤으로 엣지·페이스·평면을 한 번에 빌드|
|`BuildFaceArray(polygons, edges, out faces, out planes)`|페이스 배열과 법선 평면 배열 생성|
|`Transform(x, y, z, rotX, rotY, rotZ)`|오일러 각도+이동으로 다면체 변환 (X→Y→Z→T 순)|
|`Transform(Matrix4x4f)`|임의 모델 행렬로 버텍스·평면 변환|
|`FlipFrontAndBackFace()`|모든 엣지 방향 및 평면 법선 반전|
|`FindSilhouetteEdges(lightPos, out silhouette)`|광원 기준 실루엣 엣지 추출|
|`SetVertex / SetEdge / SetFace / SetPlane`|각 구성요소를 개별 설정|
|`SetVertices(view, max, min)`|View 행렬 변환된 AABB 큐브로 재설정|

### 정적 메서드

|메서드|설명|
|---|---|
|`BuildEdgeArray(vertexCount, polygons, out edges)`|CCW 폴리곤에서 유향 엣지 배열 생성|
|`ClipPolygon(vertices, plane, out location, out result)`|단일 볼록 다각형을 평면으로 클리핑|
|`ClipPolyhedron(polyhedron, plane, out result)`|다면체를 유향 평면으로 클리핑, 위상 보존|
|`Cube(model, max, min)`|모델 행렬 적용된 AABB 큐브 생성|
|`Sphere(n, radius)`|n분할 구 생성|
|`Prism(n, lowerR, upperR, height)`|n각 기둥(사다리꼴 단면 포함) 생성|
|`Pyramid(n, radius, height)`|n각 피라미드 생성|
|`BiPlane(vertices, polygon)`|앞뒤 양면 다면체 생성|

---

## 주요 설계 결정 메모

- **엣지에 f0, f1을 저장하는 이유**: 실루엣 탐색 시 각 엣지마다 인접 두 면의 광원 방향 부호를 XOR 비교하기 위함. 별도의 인접 테이블 없이 O(E) 탐색 가능
- **`BuildEdgeArray`에서 i1 < i2 조건으로만 엣지를 먼저 삽입하는 이유**: 중복 엣지 방지. 이후 CW 방향(i1 > i2) 순회에서 f1만 보완하는 2-패스 구조
- **`Transform`의 평면 변환에 역전치 행렬 사용**: 평면의 법선은 점과 다르게 역전치 행렬(Inverse Transposed)로 변환해야 올바른 월드 법선이 유지됨 (참조: stackoverflow 7685495)
- **행렬 곱 순서 X→Y→Z→T**: `Translated * RotatedZ * RotatedY * RotatedX` — 오른쪽부터 적용되므로 실제 변환 순서는 X회전 → Y회전 → Z회전 → 이동
- **`ClipPolyhedron`의 `vertexRemap[v] == 0xFF` 체크**: 동일 버텍스가 여러 엣지에서 반복 참조되므로, 한 번만 결과 배열에 추가하고 이후엔 리매핑 인덱스 재사용
- **`byte` 타입으로 카운터 선언**: 최대 용량(56버텍스, 90엣지, 32면)이 모두 255 이하이므로 byte로 충분. 클리핑 루프에서 배열 인덱스로 직접 사용
- **`IsOBB` 프로퍼티가 `_obb == null`을 반환**: 이름과 로직이 반대로 읽힐 수 있음 — `_obb`가 null이면 OBB가 아직 없다는 의미로, `HasOBB`가 더 직관적일 수 있음 (추론)
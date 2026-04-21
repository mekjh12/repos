# ObjLoaderEx

**네임스페이스:** `Model3d`

OBJ 파일의 여러 서브메시를 **하나의 VAO로 통합**해 GPU에 업로드하는 로더.  
드로우콜을 1회로 줄이는 것이 핵심 목적이다.

---

## 설계 배경

일반적인 OBJ 파일은 재질(Material)별로 서브메시가 분리되어 있다.  
단순하게 로드하면 서브메시마다 드로우콜이 발생하지만,  
이 클래스는 모든 서브메시를 **하나의 버퍼**로 합쳐 드로우콜을 1번으로 줄인다.

텍스처가 여러 개인 문제는 `Texture2DArray`로 해결한다.  
각 정점에 `MaterialID`(float)를 부여해 셰이더에서 어느 레이어를 샘플링할지 결정한다.

```glsl
// 셰이더 측
float layer = materialID;
vec4 color = texture(textureArray, vec3(uv, layer));
```

---

## 처리 흐름

```
OBJ 파일
    │
    ▼ Assimp (Triangulate + FlipUVs)
노드 트리 순회 (Stack 방식)
    │
    ▼ CollectMeshData
List<MeshData>   ← 서브메시별 positions/normals/uvs/indices
    │
    ▼ 텍스처 중복 제거
textureIndexMap  ← "tex.png" → MaterialID(0, 1, 2...)
    │
    ▼ MergeIntoSingleMesh
단일 float[] 버퍼로 병합
인덱스에 vertexOffset 보정
    │
    ▼ CreateVAO
GPU 업로드 완료
```

---

## 버퍼 구조

병합 후 GPU에 올라가는 버퍼 구성이다.

| location | 데이터 | 타입 | 비고 |
|---|---|---|---|
| 0 | position | vec3 | xyz |
| 1 | texCoord | vec2 | uv |
| 2 | normal | vec3 | xyz |
| 3 | materialID | float | Texture2DArray 레이어 인덱스 |

---

## 핵심 주의사항

**인덱스 오프셋 보정**  
각 서브메시의 인덱스는 독립적으로 0부터 시작한다.  
병합 시 앞 메시들의 정점 수(`vertexOffset`)를 더하지 않으면 잘못된 정점을 참조한다.

```csharp
allIndices[indexOffset + i] = (uint)(meshData.Indices[i] + vertexOffset);
```

**Texture2DArray 제약**  
모든 텍스처가 **동일한 해상도**여야 한다.  
해상도가 다른 텍스처가 섞이면 배열 생성 단계에서 문제가 발생한다.

---

## 메서드 목록

| 메서드 | 접근 | 설명 |
|---|---|---|
| `LoadObjUnified` | public | 진입점. OBJ 로드 전체 흐름 제어 |
| `CollectMeshData` | private | 노드 트리 순회하며 MeshData 수집 |
| `ExtractMeshData` | private | 단일 메시에서 버텍스/인덱스 추출 |
| `MergeIntoSingleMesh` | private | 전체 버퍼 병합 및 VAO 생성 |
| `CreateVAO` | private | VAO/VBO/EBO 생성 및 바인딩 |
| `StoreAttribute` | private | 단일 VBO 생성 및 attribute 설정 |
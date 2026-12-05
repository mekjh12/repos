# ColorShader

**네임스페이스:** `Shader`  
**상속:** `ShaderProgram<ColorShader.UNIFORM_NAME>`  
**파일:** `Shader/ColorShader/`

단색(color) 렌더링을 위한 가장 단순한 셰이더.  
MVP 행렬과 색상 하나만 받아서 단일 컬러로 메시를 그린다.

---

## 셰이더 파일

| 종류 | 경로 |
|---|---|
| Vertex | `\Shader\ColorShader\color.vert` |
| Fragment | `\Shader\ColorShader\color.frag` |

---

## Uniform

```csharp
public enum UNIFORM_NAME
{
    mvp,    // 모델-뷰-프로젝션 행렬
    color,  // 렌더링 색상
    Count
}
```

---

## Attribute

| location | 이름 | 설명 |
|---|---|---|
| 0 | `position` | 정점 위치 |

---

## 사용 예

```csharp
var shader = new ColorShader(rootPath);
shader.Start();
shader.LoadUniform(ColorShader.UNIFORM_NAME.mvp, mvpMatrix);
shader.LoadUniform(ColorShader.UNIFORM_NAME.color, new Vertex4f(1, 0, 0, 1)); // 빨강
// draw call
shader.Stop();
```

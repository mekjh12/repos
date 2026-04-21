# Ui2d — 폰트 렌더링 파이프라인

**네임스페이스:** `Ui2d`

BitmapFont(.fnt + .png) 방식으로 텍스트를 렌더링하는 파이프라인.  
텍스처 아틀라스에서 글자별 UV를 읽어 쿼드 메시를 생성하고 GPU에 올린다.

---

## 전체 구조

```
FontFamilySet (전역 폰트 레지스트리)
    │ AddFonts(listFile)   CSV 파일로 폰트 일괄 등록
    ▼
FontFamily (폰트 1개)
    ├── TextureAtlas (uint)     PNG → GPU 텍스처 (LoaderFont)
    └── TextMeshCreator
            └── MetaFile        .fnt 파싱 → Character 딕셔너리
                    Character   UV 좌표, 크기, 오프셋, Advance

Text (렌더링 단위)
    └── SetText(txt, lineSpacing, maxWidth)
            ▼ TextMeshCreator.CreateTextMesh()
            1. CreateStructure()     문자열 → Word → Line 분리
            2. CreateQuadVertices()  Line → NDC 쿼드 버텍스 생성
            ▼
        TextMesh    positions[], texcoords[], Width, Height
            ▼
        TextVAO     VAO + VBO (인터리브: xy + uv, stride=4)

FontRenderer
    └── Render(fontFamily, text, position)
            Blend 활성화 → FontShader 바인딩
            텍스처 아틀라스 바인딩 → DrawArrays(Triangles)
```

---

## 셰이더 파이프라인 (FontShader)

**font.vert**
```glsl
// TextMeshCreator가 이미 NDC 좌표로 생성하므로
// translation만 더해서 위치 조정
gl_Position = vec4(position + translation * vec2(2.0, -2.0), 0.0, 1.0);
```

**font.frag**
```glsl
// 폰트 아틀라스의 알파값만 사용 — 텍스처 색상 무시
// 글자 색상은 uniform colour로 전달
out_colour = vec4(colour.xyz, colour.a * color.a);
```

> 글자 색상은 텍스처가 아닌 `colour` uniform으로 결정된다.  
> 아틀라스의 알파값만 마스크로 사용하기 때문에 하나의 아틀라스로 모든 색상 표현이 가능하다.

| Attribute | location | 설명 |
|---|---|---|
| `position` | 0 | NDC 정점 좌표 (xy) |
| `textureCoords` | 1 | 아틀라스 UV |

| Uniform | 설명 |
|---|---|
| `colour` | 글자 색상 (RGBA) |
| `translation` | 화면 내 위치 오프셋 |
| `fontAtlas` | 폰트 텍스처 아틀라스 |

---

## 텍스트 레이아웃 처리

줄바꿈은 `<br>` 태그로 처리한다.  
단어 단위로 줄에 추가를 시도하고 넘치면 다음 줄로 이동한다.

```
문자열 파싱
    공백(' ') 만남 → Word를 Line에 AttemptToAddWord()
        → 넘치면 새 Line 생성
    "<br>" 단어 → 강제 줄바꿈

각 글자의 쿼드 좌표 계산
    x = cursorX + character.OffsetX * fontSize
    y = cursorY + character.OffsetY * fontSize
    NDC 변환: properX = 2*x - 1, properY = -2*y + 1
    cursorX += character.Advance * fontSize
    줄 끝: cursorY += lineSpacing * LINE_HEIGHT * fontSize
```

---

## VAO 레이아웃

위치(xy)와 UV(uv)를 **인터리브**로 하나의 VBO에 저장한다.

| offset | 데이터 | 설명 |
|---|---|---|
| 0 | position.x | NDC x |
| 1 | position.y | NDC y |
| 2 | texcoord.u | 아틀라스 u |
| 3 | texcoord.v | 아틀라스 v |

stride = 4 × sizeof(float) = 16 bytes

글자 하나당 삼각형 2개(6 버텍스)로 쿼드를 구성한다.

---

## 폰트 등록 방법

폰트 목록 파일(csv) 형식:
```
// name, png파일, fnt파일, aspectRatio
yeonsung, yeonsung.png, yeonsung.fnt, 1.0
d2coding,  d2coding.png,  d2coding.fnt,  0.5
```

```csharp
FontFamilySet.AddFonts(fontListFilePath);

// 이후 접근
FontFamily font = FontFamilySet.연성체;
FontFamily font = FontFamilySet.Font("d2coding");
```

`aspectRatio`는 폰트 가로/세로 비율 보정값이다.  
`horizontalPerPixelSize = verticalPerPixelSize / aspectRatio` 로 사용된다.

---

## 클래스 역할 요약

| 클래스 | 역할 |
|---|---|
| `FontFamilySet` | 폰트 전역 레지스트리 (이름 → FontFamily) |
| `FontFamily` | 텍스처 아틀라스 ID + TextMeshCreator 보유 |
| `MetaFile` | .fnt 파일 파싱 → Character 딕셔너리, 패딩/스케일 처리 |
| `Character` | 글자 1개의 UV, 크기, 오프셋, Advance |
| `Word` | 연속된 Character 묶음, 픽셀 너비 계산 |
| `Line` | Word 목록, 최대 너비 초과 여부 판단 |
| `TextMeshCreator` | Line 구조 → NDC 쿼드 버텍스 배열 생성 |
| `TextMesh` | 생성된 positions[], texcoords[], Width/Height (AABB 기반) |
| `Text` | 렌더링 단위. SetText()로 VAO 갱신, 이전 VAO 삭제 |
| `TextVAO` | VAO + VBO + 버텍스 수 |
| `FontRenderer` | FontShader로 Text를 실제 렌더링 |
| `FontShader` | font.vert/frag — colour uniform으로 색상 지정 |
| `LoaderFont` | PNG → GPU 텍스처 업로드 (Linear 필터링) |

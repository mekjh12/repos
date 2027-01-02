using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Structures
{
    /// <summary>기둥 모양으로 보여 줄 자리 하나 (나무를 심을 자리, 벨 나무)</summary>
    public struct PostMarker
    {
        public float X;             // 중심 X (월드)
        public float Y;             // 중심 Y (월드)
        public float BaseZ;         // 밑 높이 (월드)
        public float Radius;        // 가운데에서 옆면까지 (m)
        public float Height;        // 높이 (m)
        public Vertex3f Color;      // 색
    }

    /// <summary>땅 위에 보여 줄 선 하나 (닦을 터의 말뚝과 줄)</summary>
    public struct MarkerLine
    {
        public Vertex3f From;       // 한쪽 끝 (월드)
        public Vertex3f To;         // 다른 쪽 끝 (월드)
        public Vertex3f Color;      // 색
    }

    /// <summary>
    /// # 구조물 렌더러 (StructureRenderer)
    /// 저장소의 조각을 한꺼번에 G-버퍼에 그린다. 조각이 몇 개이든 그리기 호출은 한 번이다
    ///
    /// ## 매 프레임
    /// 1. 바뀐 존의 조각을 GPU 버퍼에 올린다 (`StructureInstanceBuffer`)
    /// 2. 존마다 행렬과 프러스텀 평면을 올린다. 그리는 거리 밖의 존은 끈다
    /// 3. 컴퓨트 셰이더가 보이는 조각을 고르고(거리, 프러스텀, HiZ) LOD 를 정해 간접 명령을 채운다 (`StructureCullShader`)
    /// 4. `MultiDrawElementsIndirect` 한 번으로 그린다. 명령은 부재 종류마다 LOD 수만큼과, 기초 상자 하나이다
    /// 5. 놓일 자리 미리보기와 모서리는 유니폼으로 따로 그린다 (`StructureShader`)
    ///
    /// > 이보다 먼저, 카메라 둘레의 조각만 같은 방법으로 골라 HiZ 에 깊이를 그린다 (`RenderDepth`, `StructureOccluders`)
    /// > 섀도맵에도 캐스케이드마다 같은 방법으로 그린다. 광원 상자로 거르고, 화면보다 낮은 LOD 를 쓴다 (`RenderShadow`)
    ///
    /// ## LOD
    /// 뺄 세부가 화면에서 `LodPixels` 보다 작아지는 거리에서 바꾼다. 화면이 높거나 시야각이 좁으면 저절로 더 멀어진다
    /// | LOD | 빼는 것 | 크기 | 바뀌는 거리 (세로 1080, 시야각 45도) |
    /// |---|---|---|---|
    /// | 0 -> 1 | 수키와의 높이, 서까래 | 0.06 m | 약 52 m |
    /// | 1 -> 2 | 처마 밑, 주춧돌 | 0.18 m | 약 156 m |
    /// | 1 -> 2 (벽, 창호문, 대문) | 벽의 나무 뼈대 | 0.4 m (`PieceLook.GetLodDetail`) | 약 350 m |
    /// | 2 -> 3 | 처마 두께, 용마루의 줄 | 1 m | 약 870 m |
    ///
    /// - 집이 아니라 부재마다 고른다. 낱개 조각과 건물이 같은 길로 간다
    /// - 저장소에 없는 먼 존(약 900 m 밖)은 나란한 부재를 이어 붙인 것을 그린다 (`Streamer`, `StructureFarStreamer`)
    ///
    /// ## 먼 땅
    /// 지형이 거친 높이로 그려지는 곳에서는 집도 그 높이로 옮긴다 (`Ground`, `StructureGround`)
    /// 카메라를 멀리 빼면 중거리 지형은 다른 클립으로 그려진다. 그 위의 존은 같은 클립의 행렬로 그린다
    ///
    /// ---
    /// > 바위(`PieceKind.IsRock`)도 함께 그린다. 바위만 크기가 조각마다 다르고, 화면에서 몇 픽셀이 안 되는 바위는 그리지 않는다
    /// > 모든 종류의 메시를 버퍼 하나에 이어 담는다
    /// > 존 원점 기준 좌표로 그린다. 월드 원점에서 멀어도 꼭짓점이 떨리지 않는다
    /// ! 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다
    /// </summary>
    public sealed class StructureRenderer : IDisposable
    {
        private const string TEXTURE_FOLDER = @"Res\Structure";   // 재질 텍스처 폴더 (프로젝트 폴더 기준)
        private const float PREVIEW_EDGE_RADIUS = 0.015f;   // 미리보기 모서리 막대의 굵기 절반 (m)
        private const float LINE_RADIUS = 0.03f;             // 땅 위에 보여 주는 선의 굵기 절반 (m)
        private const float PREVIEW_TINT = 0.55f;           // 미리보기와 지울 조각의 메시에 색을 섞는 비율
        private const int FOUNDATION_COMMANDS = 2;          // 기초의 명령 수 (상자, 원기둥). 명령의 맨 뒤에 둔다
        private const int COMMAND_UINTS = 5;                // 간접 명령 하나의 uint 수 (count, instanceCount, firstIndex, baseVertex, baseInstance)
        private const int ZONE_FLOATS = 36;                 // 존 하나의 float 수 (행렬 16, 평면 4 x 4, 카메라 자리 4)
        private const int MODEL_FLOATS = 20;                // 모델 하나의 float 수

        /// <summary>인덱스 버퍼에서 메시 하나가 차지하는 구간</summary>
        private struct MeshRange
        {
            public int First;   // 첫 인덱스의 자리
            public int Count;   // 인덱스 수
        }

        private readonly StructureShader _shader;                       // 미리보기 셰이더
        private readonly StructureInstancedShader _instancedShader;     // 놓인 조각 셰이더
        private readonly StructureCullShader _cullShader;               // 그릴 조각 고르기
        private readonly StructureDepthShader _depthShader;             // 깊이만 그리는 셰이더 (HiZ)
        private readonly StructureDepthShader _shadowShader;            // 깊이만 그리는 셰이더 (섀도맵)
        private readonly StructureTextureArray _textures;               // 재질 텍스처
        private readonly StructureInstanceBuffer _instances;            // 놓인 조각
        private readonly MeshRange[] _meshes;                           // 모델마다의 메시 구간 (LOD0, 미리보기용)
        private readonly MeshRange _cube;                               // -1 ~ 1 상자 (기초, 미리보기 모서리)
        private readonly MeshRange _cylinder;                           // -1 ~ 1 높이의 원기둥 (둥근 부재의 기초)
        private readonly uint _vao;                                     // 모든 메시의 VAO
        private readonly uint _vbo;                                     // 꼭짓점
        private readonly uint _ibo;                                     // 인덱스
        private readonly uint _visibleBuffer;                           // 그릴 조각 번호 (모델마다 구간 하나)
        private readonly uint _commandBuffer;                           // 간접 명령
        private readonly uint _zoneBuffer;                              // 존마다의 행렬과 평면
        private readonly uint _modelBuffer;                             // 모델 크기
        private readonly uint[] _commands;                              // 간접 명령의 처음 값 (instanceCount = 0). 매 프레임 이것으로 되돌린다
        private float[] _zones = new float[ZONE_FLOATS * 16];           // 올릴 존 자료 (재사용)
        private readonly List<StructureFarZone> _farZones = new List<StructureFarZone>();   // 이번에 그릴 먼 존 (재사용)

        private uint _hiZTexture;                                       // 이번 프레임의 HiZ (SetHiZ)
        private Vertex2f _clipDepth;                                    // 이번에 그리는 클립의 `Camera.ClipDepth` (미리보기용)
        private int _hiZLevels;                                         // HiZ 의 밉 수. 0 이면 HiZ 가 없다

        /// <summary>카메라에서 이 거리(m)보다 먼 조각은 그리지 않는다. 기본 5000. 먼 존을 읽는 거리(타일 7x7)보다 멀리는 그릴 것이 없다</summary>
        public float RenderDistance { get; set; } = 5000.0f;

        /// <summary>먼 존을 읽어 둔 것. null 이면 저장소에 있는 것만 그린다</summary>
        public StructureStreamer Streamer { get; set; }

        /// <summary>화면에 그려지는 땅. null 이면 언제나 실제 높이에 그린다</summary>
        public StructureGround Ground { get; set; }

        /// <summary>그리는 조각이 바뀔 때마다(스트리밍, 문) 늘어나는 값. 그려 둔 그림자를 다시 그릴지 정한다</summary>
        public int ContentVersion { get; private set; }

        /// <summary>화면의 세로 픽셀 수. LOD 를 바꾸는 거리를 정하는 데 쓴다. 기본 1080.</summary>
        public int ViewHeight { get; set; } = 1080;

        /// <summary>세부가 화면에서 이 픽셀 수보다 작아지면 다음 LOD 로 바꾼다. 크게 하면 빨라지고 거칠어진다. 기본 1.5.</summary>
        public float LodPixels { get; set; } = 1.5f;

        /// <summary>지형과 건물에 가려진 조각을 HiZ 로 거르는가. `SetHiZ` 로 HiZ 를 넘겨야 거른다</summary>
        public bool IsHiZCulled { get; set; } = true;

        /// <summary>LOD 마다 색을 입혀 보여 주는가 (확인용). 0 초록, 1 노랑, 2 빨강, 3 보라, 기초 파랑</summary>
        public bool IsLodColorShown { get; set; }

        /// <summary>모든 조각을 이 LOD 로 그린다 (확인용). -1 이면 거리로 고른다</summary>
        public int ForcedLod { get; set; } = -1;

        /// <summary>가까운 면에 시차를 쓰는 세기. 0 이면 끈다. 기본 2 (1 = `PieceMesher.ParallaxMaterials` 의 깊이)</summary>
        public float Parallax { get; set; } = 2.0f;

        /// <summary>기둥 모양으로 보여 줄 자리. 없으면 null</summary>
        public PostMarker? Marker { get; set; }

        /// <summary>땅 위에 보여 줄 선들. 없으면 null</summary>
        public IReadOnlyList<MarkerLine> Lines { get; set; }

        /// <summary>
        /// 생성자 (GL 4.3 컨텍스트 필요). 재질 텍스처를 읽고 모든 종류의 메시를 만든다.
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="rockTexture">바위의 그림 (전체 경로). 테마가 정한다. 없으면 회색으로 그린다</param>
        /// <param name="builder">부재의 모양을 만드는 것. 게임이 준다. 새로 만든 것이어야 한다</param>
        public StructureRenderer(string projectPath, string rockTexture, PieceMesher builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            _shader = new StructureShader(projectPath);
            _instancedShader = new StructureInstancedShader(projectPath);
            _cullShader = new StructureCullShader(projectPath);
            _depthShader = new StructureDepthShader(projectPath, false);
            _shadowShader = new StructureDepthShader(projectPath, true);
            _textures = new StructureTextureArray(Path.Combine(projectPath, TEXTURE_FOLDER), builder.Materials, builder.ParallaxMaterials,
                new Dictionary<string, string> { { PieceMesher.ROCK_MATERIAL, rockTexture } });
            _instances = new StructureInstanceBuffer();

            // 메시: 모델마다 LOD 순서로, 마지막에 기초로 쓰는 상자와 원기둥
            int modelCount = PieceModel.Count;
            if (modelCount > StructureInstanceBuffer.MAX_MODELS) throw new InvalidOperationException($"모델이 너무 많습니다 ({modelCount} / {StructureInstanceBuffer.MAX_MODELS})");
            float[] models = new float[modelCount * MODEL_FLOATS];
            _meshes = new MeshRange[modelCount];
            _commands = new uint[(modelCount * PieceMesher.LOD_COUNT + FOUNDATION_COMMANDS) * COMMAND_UINTS];

            for (int i = 0; i < modelCount; i++)
            {
                PieceKind kind = PieceModel.GetKind(i);
                int firstVertex = builder.VertexCount;
                for (int lod = 0; lod < PieceMesher.LOD_COUNT; lod++)
                {
                    int firstIndex = builder.IndexCount;
                    builder.Append(kind, lod, PieceModel.GetOpenEnds(i));
                    MeshRange mesh = new MeshRange { First = firstIndex, Count = builder.IndexCount - firstIndex };
                    SetCommandMesh(i * PieceMesher.LOD_COUNT + lod, mesh);
                    if (lod == 0) _meshes[i] = mesh;
                }

                int k = i * MODEL_FLOATS;
                models[k] = kind.Width * 0.5f;
                models[k + 1] = kind.Depth * 0.5f;
                models[k + 2] = kind.Thickness;
                models[k + 3] = kind.Look.FoundationLayer;
                models[k + 4] = Math.Max(kind.Radius, builder.GetRadius(firstVertex));
                models[k + 5] = kind.Look.IsTextureWorldAligned ? 1.0f : 0.0f;
                models[k + 6] = kind.Look.GetLodDetail(2);
                models[k + 7] = kind.IsRock ? 1.0f : 0.0f;
                models[k + 8] = kind.Look.GetLodDetail(0);
                models[k + 9] = kind.Look.GetLodDetail(1);
                models[k + 10] = PieceMesher.GetDepthOrder(kind, true);
                models[k + 11] = PieceMesher.GetDepthOrder(kind, false);
                builder.GetBounds(firstVertex, out Vertex3f min, out Vertex3f max);
                models[k + 12] = min.x;
                models[k + 13] = min.y;
                models[k + 14] = min.z;
                models[k + 15] = kind.Role == PieceRole.Post ? Math.Max(kind.Width, kind.Depth) : 0.0f;
                models[k + 16] = max.x;
                models[k + 17] = max.y;
                models[k + 18] = max.z;
                models[k + 19] = kind.Look.IsRound ? 1.0f : 0.0f;
            }
            int firstCubeIndex = builder.IndexCount;
            builder.AppendUnitCube();
            _cube = new MeshRange { First = firstCubeIndex, Count = builder.IndexCount - firstCubeIndex };
            SetCommandMesh(modelCount * PieceMesher.LOD_COUNT, _cube);
            int firstCylinderIndex = builder.IndexCount;
            builder.AppendUnitCylinder();
            _cylinder = new MeshRange { First = firstCylinderIndex, Count = builder.IndexCount - firstCylinderIndex };
            SetCommandMesh(modelCount * PieceMesher.LOD_COUNT + 1, _cylinder);

            _visibleBuffer = Gl.GenBuffer();
            _commandBuffer = Gl.GenBuffer();
            _zoneBuffer = Gl.GenBuffer();
            _modelBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _modelBuffer);
            StructureInstanceBuffer.SetData(BufferTarget.ShaderStorageBuffer, models, models.Length * sizeof(float), BufferUsage.StaticDraw);
            // DynamicCopy: GPU 가 쓰고 GPU 가 읽는다. 다른 값이면 AMD 드라이버가 시스템 메모리에 두어 느리다 (TreeForestRenderer 참고)
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            StructureInstanceBuffer.SetData(BufferTarget.ShaderStorageBuffer, _commands, _commands.Length * sizeof(uint), BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, sizeof(uint), IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            float[] vertices = builder.ToVertexArray();
            uint[] indices = builder.ToIndexArray();
            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            _ibo = Gl.GenBuffer();
            CreateVertexArray(vertices, indices);
        }

        /// <summary>
        /// 카메라 둘레의 조각과 미리보기를 그린다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="preview">놓일 자리 미리보기. 없으면 null</param>
        /// <param name="previewBuilding">건물을 놓을 자리 미리보기. 없으면 null</param>
        /// <param name="previewColor">미리보기 색</param>
        /// <param name="marked">색을 입혀 보여 줄, 저장소에 있는 조각 (지울 조각). 없으면 null</param>
        /// <param name="markedBuilding">색을 입혀 보여 줄, 저장소에 있는 건물 (지우거나 풀 건물). 없으면 null</param>
        /// <param name="markColor">그 색</param>
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬. 가까운 지형과 같은 클립이어야 한다</param>
        /// <param name="farViewProj">먼 지형과 같은 클립의 행렬. 화면의 땅이 거친 지형인 존을 그린다. 클립이 같으면 viewProj 를 그대로 준다</param>
        /// <param name="clipDepth">viewProj 의 클립의 `Camera.ClipDepth`</param>
        /// <param name="farClipDepth">farViewProj 의 클립의 `Camera.ClipDepth`</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(StructureStore store, Piece preview, Building previewBuilding, Vertex3f previewColor,
            Piece marked, Building markedBuilding, Vertex3f markColor,
            Matrix4x4f viewProj, Matrix4x4f farViewProj, Vertex2f clipDepth, Vertex2f farClipDepth, Vertex3f eye)
        {
            _clipDepth = clipDepth;
            Gl.Disable(EnableCap.CullFace);
            _shader.BindTextures(_textures);

            SyncInstances(store);
            if (_instances.Count > 0)
            {
                LoadZones(store.ZoneSize, viewProj, farViewProj, eye, RenderDistance, clipDepth, farClipDepth);
                Cull(GetPixelsPerMeter(viewProj), eye, RenderDistance, IsHiZCulled ? _hiZLevels : 0, 0);
                DrawInstances(marked, markedBuilding, markColor, eye);
            }

            bool hasLines = Lines != null && Lines.Count > 0;
            if (preview != null || previewBuilding != null || marked != null || Marker.HasValue || hasLines)
            {
                _shader.Bind();
                _shader.LoadParallax(Parallax);
                Gl.BindVertexArray(_vao);
                if (preview != null)
                {
                    LoadZone(viewProj, eye, preview.ZoneX * store.ZoneSize, preview.ZoneY * store.ZoneSize);
                    DrawPiece(preview, PieceModel.Of(preview.Kind), previewColor);
                    DrawEdges(preview, previewColor);
                }
                if (previewBuilding != null)
                {
                    LoadZone(viewProj, eye, previewBuilding.ZoneX * store.ZoneSize, previewBuilding.ZoneY * store.ZoneSize);
                    for (int i = 0; i < previewBuilding.Blueprint.Pieces.Count; i++)
                    {
                        int model = previewBuilding.Blueprint.GetModel(i, out bool isTurned);
                        DrawPiece(previewBuilding.ToPiece(i), model, previewColor, isTurned);
                    }
                }
                if (marked != null)
                {
                    LoadZone(viewProj, eye, marked.ZoneX * store.ZoneSize, marked.ZoneY * store.ZoneSize);
                    DrawEdges(marked, markColor);
                }
                if (Marker.HasValue) DrawMarker(Marker.Value, viewProj, eye, store.ZoneSize);
                if (hasLines) DrawLines(viewProj, eye, store.ZoneSize);
                Gl.BindVertexArray(0);
                _shader.Unbind();
            }
        }

        /// <summary>
        /// 카메라 둘레의 조각을 깊이만 그린다 (HiZ). 묶여 있는 프레임버퍼에 이어 그리고, 색은 쓰지 않는다.
        /// 끝나면 면 제거는 꺼져 있다.
        /// `Render` 와 같은 메시와 LOD 를 고른다. 그러려면 `ViewHeight` 와 `Ground` 가 이번 프레임의 값이어야 한다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬. HiZ 의 지형과 같은 카메라여야 한다</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="distance">카메라에서 이 거리(수평, m) 안의 조각만 그린다</param>
        public void RenderDepth(StructureStore store, Matrix4x4f viewProj, Vertex3f eye, float distance)
        {
            SyncInstances(store);
            if (_instances.Count == 0) return;

            LoadZones(store.ZoneSize, viewProj, viewProj, eye, distance);
            Cull(GetPixelsPerMeter(viewProj), eye, distance, 0, 0);     // HiZ 를 만드는 중이므로 HiZ 로 거를 수 없다

            Gl.Disable(EnableCap.CullFace);     // 부재의 면은 감는 방향이 맞춰져 있지 않다
            _depthShader.Bind();
            _depthShader.LoadGround(Ground, eye);
            DrawVisible();
            _depthShader.Unbind();
        }

        /// <summary>
        /// 광원에서 본 조각의 깊이를 섀도맵에 그린다. 캐스케이드마다 부른다. 묶여 있는 프레임버퍼에 이어 그린다.
        /// - 카메라에 보이지 않는 집도 그림자를 드리우므로 카메라 프러스텀과 HiZ 로 거르지 않는다
        /// - LOD 는 카메라에서 잰 거리로 고른 것에 lodBias 를 더한다
        /// ! 면 제거를 끈 상태로 부른다. 부재의 면은 감는 방향이 맞춰져 있지 않다
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="lightViewProj">월드 좌표 기준의 광원 투영 x 뷰 행렬 (직교)</param>
        /// <param name="viewProj">화면의 투영 x 뷰 행렬. LOD 를 바꾸는 거리를 정하는 데만 쓴다</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="distance">카메라에서 이 거리(수평, m) 안의 조각만 그린다</param>
        /// <param name="lodBias">화면의 LOD 보다 몇 단계 낮은 메시를 쓰는가</param>
        public void RenderShadow(StructureStore store, Matrix4x4f lightViewProj, Matrix4x4f viewProj, Vertex3f eye, float distance, int lodBias)
        {
            SyncInstances(store);
            if (_instances.Count == 0) return;

            LoadZones(store.ZoneSize, lightViewProj, lightViewProj, eye, distance);
            Cull(GetPixelsPerMeter(viewProj), eye, distance, 0, lodBias);

            _shadowShader.Bind();
            _shadowShader.LoadGround(Ground, eye);
            DrawVisible();
            _shadowShader.Unbind();
        }

        /// <summary>
        /// 이번 프레임의 HiZ 를 넘긴다. `Render` 와 같은 카메라로 만든 것이어야 한다. 창 크기가 바뀌면 텍스처도 바뀌므로 매 프레임 부른다.
        /// </summary>
        /// <param name="texture">밉마다 가장 먼 깊이를 담은 텍스처 하나 (`HierarchyZBuffer.MipChain`)</param>
        /// <param name="levels">밉의 수</param>
        public void SetHiZ(uint texture, int levels)
        {
            _hiZTexture = texture;
            _hiZLevels = texture != 0 ? levels : 0;
        }

        /// <summary>문 하나를 열린 만큼 그린다. 여닫는 동안 매 프레임 부른다 (`StructureDoors`). 아직 올라가지 않은 문이면 아무것도 하지 않는다.</summary>
        /// <param name="door">문</param>
        /// <param name="open">열린 정도 (0 = 닫힘, 1 = 활짝)</param>
        public void SetDoorOpen(StructureDoor door, float open)
        {
            int index = door.Building == null ? _instances.FindIndex(door.Piece) : _instances.FindIndex(door.Building);
            if (index < 0) return;

            _instances.SetDoorOpen(door.Building == null ? index : index + door.Building.Blueprint.Doors[door.Index], open);
            ContentVersion++;
        }

        /// <summary>재질 텍스처를 유닛 0, 1 에 붙인다. 바위의 재질을 함께 쓰는 절벽(`CliffRenderer`)이 부른다.</summary>
        internal void BindMaterials() => _textures.Bind(0);

        /// <summary>
        /// 마지막으로 그린 조각과 삼각형의 수를 GPU 에서 읽는다 (확인용). `Render`, `RenderDepth`, `RenderShadow` 바로 뒤에 부른다.
        /// ! GPU 가 끝나기를 기다린다. 매 프레임 부르지 않는다
        /// </summary>
        public void ReadDrawnCounts(out int pieces, out long triangles)
        {
            uint[] commands = new uint[_commands.Length];
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            StructureInstanceBuffer.GetData(BufferTarget.ShaderStorageBuffer, commands, commands.Length * sizeof(uint));
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            pieces = 0;
            triangles = 0;
            for (int i = 0; i < commands.Length; i += COMMAND_UINTS)
            {
                bool isFoundation = i + FOUNDATION_COMMANDS * COMMAND_UINTS >= commands.Length;     // 마지막 명령들은 기초이다. 몸체를 이미 세었다
                if (!isFoundation) pieces += (int)commands[i + 1];
                triangles += (long)commands[i] / 3 * commands[i + 1];
            }
        }

        /// <summary>
        /// GL 자원을 해제한다.
        /// </summary>
        public void Dispose()
        {
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_vbo, _ibo, _visibleBuffer, _commandBuffer, _zoneBuffer, _modelBuffer);
            _shader.Dispose();
            _instancedShader.Dispose();
            _cullShader.Dispose();
            _depthShader.Dispose();
            _shadowShader.Dispose();
            _textures.Dispose();
            _instances.Dispose();
        }

        /// <summary>바뀐 존의 조각을 GPU 버퍼에 올린다. 한 프레임에 두 번 불러도 바뀐 것이 없으면 올리지 않는다.</summary>
        private void SyncInstances(StructureStore store)
        {
            _farZones.Clear();
            Streamer?.CollectFarZones(_farZones);
            if (!_instances.Sync(store, _farZones, Ground)) return;

            ContentVersion++;
            UpdateCommands();
        }

        private void SetCommandMesh(int command, MeshRange mesh)
        {
            _commands[command * COMMAND_UINTS] = (uint)mesh.Count;
            _commands[command * COMMAND_UINTS + 2] = (uint)mesh.First;
        }

        /// <summary>꼭짓점, 인덱스, 그릴 조각 번호를 VAO 하나에 묶는다.</summary>
        private void CreateVertexArray(float[] vertices, uint[] indices)
        {
            int stride = PieceMesher.FLOATS_PER_VERTEX * sizeof(float);
            int[] sizes = { 3, 3, 3, 3, 3, 3 };   // 위치, 색, 법선, 접선, 재질, 돌쩌귀

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, vertices, vertices.Length * sizeof(float), BufferUsage.StaticDraw);
            for (int i = 0, offset = 0; i < sizes.Length; offset += sizes[i], i++)
            {
                uint location = i < 5 ? (uint)i : StructureInstancedShader.HINGE_LOCATION;     // 5 번은 그릴 조각 번호가 쓴다
                Gl.VertexAttribPointer(location, sizes[i], VertexAttribType.Float, false, stride, (IntPtr)(offset * sizeof(float)));
                Gl.EnableVertexAttribArray(location);
            }

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);     // VAO 에 기록된다
            StructureInstanceBuffer.SetData(BufferTarget.ElementArrayBuffer, indices, indices.Length * sizeof(uint), BufferUsage.StaticDraw);

            // 그릴 조각 번호. 간접 명령의 baseInstance 가 모델 구간의 시작 자리가 된다
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _visibleBuffer);
            Gl.EnableVertexAttribArray(StructureInstancedShader.VISIBLE_LOCATION);
            Gl.VertexAttribIPointer(StructureInstancedShader.VISIBLE_LOCATION, 1, VertexAttribType.UnsignedInt, sizeof(uint), IntPtr.Zero);
            Gl.VertexAttribDivisor(StructureInstancedShader.VISIBLE_LOCATION, 1);

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        }

        /// <summary>조각 수가 바뀌었으므로 메시마다의 구간을 다시 나눈다. 모두 한 LOD 로 보여도 넘치지 않는 크기로 잡는다.</summary>
        private void UpdateCommands()
        {
            uint first = 0;
            int foundation = _instances.Counts.Count * PieceMesher.LOD_COUNT;
            for (int i = 0; i < foundation; i++)
            {
                _commands[i * COMMAND_UINTS + 4] = first;
                first += (uint)_instances.Counts[i / PieceMesher.LOD_COUNT];
            }
            _commands[foundation * COMMAND_UINTS + 4] = first;     // 기초: 모든 조각에 하나씩 있을 수 있다
            first += (uint)_instances.Count;
            _commands[(foundation + 1) * COMMAND_UINTS + 4] = first;     // 둥근 기초: 둥근 부재에만 있다
            for (int i = 0; i < _instances.Counts.Count; i++)
                if (PieceModel.GetKind(i).Look.IsRound) first += (uint)_instances.Counts[i];

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, Math.Max(1, first) * sizeof(uint), IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>존마다의 행렬, 프러스텀 평면, 카메라 자리를 올린다. distance (m) 밖의 존은 끈다. 화면에 그릴 때만 `Camera.ClipDepth` 두 값을 준다.</summary>
        private void LoadZones(int zoneSize, Matrix4x4f viewProj, Matrix4x4f farViewProj, Vertex3f eye, float distance, Vertex2f clipDepth = default(Vertex2f), Vertex2f farClipDepth = default(Vertex2f))
        {
            IReadOnlyList<IStructureContent> slots = _instances.Slots;
            if (_zones.Length < slots.Count * ZONE_FLOATS) _zones = new float[slots.Count * 2 * ZONE_FLOATS];

            for (int i = 0; i < slots.Count; i++)
            {
                int k = i * ZONE_FLOATS;
                Array.Clear(_zones, k, ZONE_FLOATS);
                if (slots[i] == null) continue;     // 마지막 값이 0 이면 그 존의 조각을 그리지 않는다

                float originX = slots[i].ZoneX * zoneSize;
                float originY = slots[i].ZoneY * zoneSize;
                if (IsZoneTooFar(eye.x - originX, eye.y - originY, zoneSize, distance)) continue;

                // 깊이를 비교할 수 있게, 그 자리의 지형을 그린 것과 같은 클립을 쓴다
                bool isNearGround = Ground == null || Ground.IsHighDrawn(slots[i].ZoneX, slots[i].ZoneY, zoneSize);
                WriteZoneMatrix(isNearGround ? viewProj : farViewProj, isNearGround ? clipDepth : farClipDepth, originX, originY, _zones, k);
                WritePlanes(_zones, k, k + 16);
                _zones[k + 32] = eye.x - originX;
                _zones[k + 33] = eye.y - originY;
                _zones[k + 34] = eye.z;
                _zones[k + 35] = 1.0f + (Ground != null ? Ground.GetZoneBlend(slots[i].ZoneX, slots[i].ZoneY) : 1.0f);
            }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _zoneBuffer);
            StructureInstanceBuffer.SetData(BufferTarget.ShaderStorageBuffer, _zones, slots.Count * ZONE_FLOATS * sizeof(float), BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>1 m 떨어진 1 m 가 화면에서 몇 픽셀인가. 투영 x 뷰 행렬에서 세로 배율(cot(시야각 / 2))을 되찾아 구한다.</summary>
        private float GetPixelsPerMeter(Matrix4x4f viewProj)
        {
            float scale = (float)Math.Sqrt(viewProj[0, 1] * viewProj[0, 1] + viewProj[1, 1] * viewProj[1, 1] + viewProj[2, 1] * viewProj[2, 1]);
            return scale * ViewHeight * 0.5f;
        }

        /// <summary>distance (수평, m) 안에서 `LoadZones` 의 행렬에 들어오는 조각을 골라 간접 명령을 채운다.</summary>
        /// <param name="pixelsPerMeter">1 m 떨어진 1 m 의 픽셀 수. LOD 를 바꾸는 거리를 정한다</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="distance">그리는 거리 (수평, m)</param>
        /// <param name="hiZLevels">HiZ 의 밉 수. 0 이면 HiZ 로 거르지 않는다</param>
        /// <param name="lodBias">고른 LOD 에 더하는 값</param>
        private void Cull(float pixelsPerMeter, Vertex3f eye, float distance, int hiZLevels, int lodBias)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            StructureInstanceBuffer.SetSubData(BufferTarget.ShaderStorageBuffer, _commands, _commands.Length * sizeof(uint), 0);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_INSTANCES, _instances.Buffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_VISIBLE, _visibleBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_ZONES, _zoneBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_MODELS, _modelBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_COMMANDS, _commandBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_DOORS, _instances.DoorBuffer);

            _cullShader.Bind();
            _cullShader.LoadInstanceCount(_instances.End);
            _cullShader.LoadFoundationCommand(_instances.Counts.Count * PieceMesher.LOD_COUNT);
            _cullShader.LoadRenderDistance(distance);
            _cullShader.LoadGround(Ground, eye);
            _cullShader.LoadLod(pixelsPerMeter / LodPixels, ForcedLod, lodBias);
            _cullShader.LoadHiZ(_hiZTexture, hiZLevels);
            Gl.DispatchCompute(StructureCullShader.GetGroupCount(_instances.End), 1, 1);
            _cullShader.Unbind();

            // 결과를 간접 명령과 정점 속성으로 읽고, 다음 프레임에 명령을 되돌린다
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.VertexAttribArrayBarrierBit
                | MemoryBarrierMask.BufferUpdateBarrierBit);
        }

        private void DrawInstances(Piece marked, Building markedBuilding, Vertex3f markColor, Vertex3f eye)
        {
            _instancedShader.Bind();
            _instancedShader.LoadShowLod(IsLodColorShown);
            _instancedShader.LoadParallax(Parallax);
            _instancedShader.LoadGround(Ground, eye);
            if (markedBuilding != null) _instancedShader.LoadMarked(_instances.FindIndex(markedBuilding), markedBuilding.Blueprint.Pieces.Count, markColor, PREVIEW_TINT);
            else _instancedShader.LoadMarked(_instances.FindIndex(marked), 1, markColor, PREVIEW_TINT);

            DrawVisible();
            _instancedShader.Unbind();
        }

        /// <summary>Cull 이 고른 조각을 지금 묶인 셰이더로 그린다.</summary>
        private void DrawVisible()
        {
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, IntPtr.Zero,
                _commands.Length / COMMAND_UINTS, COMMAND_UINTS * sizeof(uint));
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);
        }

        /// <summary>존 전체가 distance 밖에 있는가. (x, y) 는 존 원점에서 잰 카메라 자리이다</summary>
        private static bool IsZoneTooFar(float x, float y, float zoneSize, float distance)
        {
            const float MARGIN = Blueprint.MAX_RADIUS;      // 건물은 존 밖으로 이만큼 나갈 수 있다
            float dx = Math.Max(0.0f, Math.Max(-x, x - zoneSize) - MARGIN);
            float dy = Math.Max(0.0f, Math.Max(-y, y - zoneSize) - MARGIN);
            return dx * dx + dy * dy > distance * distance;
        }

        /// <summary>미리보기 셰이더에 존 원점 기준의 행렬과 카메라 자리를 올린다.</summary>
        private void LoadZone(Matrix4x4f viewProj, Vertex3f eye, float originX, float originY)
        {
            _shader.LoadViewProj(GetZoneMatrix(viewProj, _clipDepth, originX, originY));
            _shader.LoadEye(new Vertex3f(eye.x - originX, eye.y - originY, eye.z));
        }

        /// <summary>미리보기 조각의 메시와, 있으면 기초를 그린다.</summary>
        private void DrawPiece(Piece piece, int model, Vertex3f tint, bool isTurned = false)
        {
            _shader.LoadTint(tint, PREVIEW_TINT);
            _shader.LoadDoorOpen(piece.Kind.IsDoor && piece.IsDoorOpen ? 1.0f : 0.0f);
            float turn = isTurned ? -1.0f : 1.0f;     // 가로와 세로를 함께 뒤집으면 180도 돌린 것과 같다
            Draw(_meshes[model], piece, 0.0f, 0.0f, piece.TopZ, turn * piece.Scale, turn * piece.Scale, piece.Scale, PieceMesher.NO_LAYER);

            float bodyBottom = piece.TopZ - piece.Thickness;
            if (piece.BottomZ >= bodyBottom - PieceMesher.MIN_FOUNDATION) return;

            Draw(piece.Kind.Look.IsRound ? _cylinder : _cube, piece, 0.0f, 0.0f, (piece.BottomZ + bodyBottom) * 0.5f,
                piece.Kind.Width * 0.5f, piece.Kind.Depth * 0.5f, (bodyBottom - piece.BottomZ) * 0.5f,
                piece.Kind.Look.FoundationLayer);
        }

        /// <summary>기둥 모양의 자리를 모서리 12개로 그린다.</summary>
        private void DrawMarker(PostMarker marker, Matrix4x4f viewProj, Vertex3f eye, int zoneSize)
        {
            const float R = PREVIEW_EDGE_RADIUS;
            float originX = (float)Math.Floor(marker.X / zoneSize) * zoneSize, originY = (float)Math.Floor(marker.Y / zoneSize) * zoneSize;
            float x = marker.X - originX, y = marker.Y - originY, half = marker.Height * 0.5f, z = marker.BaseZ + half;

            LoadZone(viewProj, eye, originX, originY);
            _shader.LoadTint(marker.Color, 1.0f);
            for (int i = 0; i < 4; i++)
            {
                float a = (i & 1) == 0 ? -1.0f : 1.0f;
                float b = (i & 2) == 0 ? -1.0f : 1.0f;
                DrawBox(x, y + a * marker.Radius, z + b * half, marker.Radius + R, R, R);
                DrawBox(x + a * marker.Radius, y, z + b * half, R, marker.Radius + R, R);
                DrawBox(x + a * marker.Radius, y + b * marker.Radius, z, R, R, half + R);
            }
        }

        /// <summary>땅 위의 선들을 가는 막대로 그린다. 모두 첫 선이 있는 존의 원점에서 잰다.</summary>
        private void DrawLines(Matrix4x4f viewProj, Vertex3f eye, int zoneSize)
        {
            float originX = (float)Math.Floor(Lines[0].From.x / zoneSize) * zoneSize, originY = (float)Math.Floor(Lines[0].From.y / zoneSize) * zoneSize;
            LoadZone(viewProj, eye, originX, originY);
            for (int i = 0; i < Lines.Count; i++)
            {
                MarkerLine line = Lines[i];
                Vertex3f half = (line.To - line.From) * 0.5f;
                float flat = (float)Math.Sqrt(half.x * half.x + half.y * half.y), length = (float)Math.Sqrt(flat * flat + half.z * half.z);
                if (length < 1.0e-4f) continue;

                // 막대의 세 축: 선의 방향, 수평으로 직각인 방향, 그 둘에 직각인 방향
                Vertex3f axis = half * (1.0f / length);
                Vertex3f side = flat > 1.0e-4f ? new Vertex3f(-half.y / flat, half.x / flat, 0.0f) : new Vertex3f(1.0f, 0.0f, 0.0f);
                Vertex3f up = new Vertex3f(axis.y * side.z - axis.z * side.y, axis.z * side.x - axis.x * side.z, axis.x * side.y - axis.y * side.x);

                Matrix4x4f model = Matrix4x4f.Identity;
                SetColumn(ref model, 0, axis * (length + LINE_RADIUS));
                SetColumn(ref model, 1, side * LINE_RADIUS);
                SetColumn(ref model, 2, up * LINE_RADIUS);
                SetColumn(ref model, 3, new Vertex3f(line.From.x - originX + half.x, line.From.y - originY + half.y, line.From.z + half.z));
                _shader.LoadTint(line.Color, 1.0f);
                DrawCube(model);
            }
        }

        /// <summary>존 원점 기준의 상자 하나를 그린다. (크기는 절반)</summary>
        private void DrawBox(float x, float y, float z, float halfX, float halfY, float halfZ)
        {
            Matrix4x4f model = Matrix4x4f.Identity;
            model[0, 0] = halfX;
            model[1, 1] = halfY;
            model[2, 2] = halfZ;
            model[3, 0] = x;
            model[3, 1] = y;
            model[3, 2] = z;
            DrawCube(model);
        }

        /// <summary>단위 상자를 재질 없이 그린다.</summary>
        private void DrawCube(Matrix4x4f model)
        {
            _shader.LoadModel(model);
            _shader.LoadTextureSpace(1.0f, 1.0f, 1.0f, 0.0f);
            _shader.LoadLayerOverride(PieceMesher.NO_LAYER);
            Gl.DrawElements(PrimitiveType.Triangles, _cube.Count, DrawElementsType.UnsignedInt, (IntPtr)(_cube.First * sizeof(uint)));
        }

        /// <summary>조각의 바깥 크기를 모서리 12개로 그린다. (미리보기)</summary>
        private void DrawEdges(Piece piece, Vertex3f color)
        {
            const float R = PREVIEW_EDGE_RADIUS;
            float halfX = piece.Width * 0.5f;
            float halfY = piece.Depth * 0.5f;
            float halfZ = (piece.TopZ - piece.BottomZ) * 0.5f;
            float centerZ = (piece.TopZ + piece.BottomZ) * 0.5f;

            _shader.LoadTint(color, 1.0f);
            for (int i = 0; i < 4; i++)
            {
                float a = (i & 1) == 0 ? -1.0f : 1.0f;
                float b = (i & 2) == 0 ? -1.0f : 1.0f;

                Draw(_cube, piece, 0.0f, a * halfY, centerZ + b * halfZ, halfX + R, R, R, PieceMesher.NO_LAYER);
                Draw(_cube, piece, a * halfX, 0.0f, centerZ + b * halfZ, R, halfY + R, R, PieceMesher.NO_LAYER);
                Draw(_cube, piece, a * halfX, b * halfY, centerZ, R, R, halfZ + R, PieceMesher.NO_LAYER);
            }
        }

        /// <summary>메시 하나를 조각과 같은 방향으로 그린다.</summary>
        /// <param name="mesh">그릴 메시 구간</param>
        /// <param name="piece">자리와 방향을 정하는 조각</param>
        /// <param name="offsetX">조각 중심에서 메시 원점까지 (조각의 가로 방향)</param>
        /// <param name="offsetY">조각 중심에서 메시 원점까지 (조각의 세로 방향)</param>
        /// <param name="z">메시 원점의 높이 (월드)</param>
        /// <param name="scaleX">가로 배율</param>
        /// <param name="scaleY">세로 배율</param>
        /// <param name="scaleZ">높이 배율</param>
        /// <param name="layer">메시의 재질 번호 대신 쓸 번호. 음수이면 메시의 것을 쓴다</param>
        private void Draw(MeshRange mesh, Piece piece, float offsetX, float offsetY, float z,
            float scaleX, float scaleY, float scaleZ, float layer)
        {
            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);

            // 이동 x 회전(위에서 볼 때 반시계) x 크기. 행렬 인덱스는 [열, 행]. 충돌(StructureStore)과 같은 회전 방향이어야 한다
            Matrix4x4f model = Matrix4x4f.Identity;
            model[0, 0] = cos * scaleX;
            model[0, 1] = sin * scaleX;
            model[1, 0] = -sin * scaleY;
            model[1, 1] = cos * scaleY;
            model[0, 2] = piece.TiltX * model[0, 0] + piece.TiltY * model[0, 1];     // 기운 바위
            model[1, 2] = piece.TiltX * model[1, 0] + piece.TiltY * model[1, 1];
            model[2, 2] = scaleZ;
            model[3, 0] = piece.LocalX + offsetX * cos - offsetY * sin;
            model[3, 1] = piece.LocalY + offsetX * sin + offsetY * cos;
            model[3, 2] = z;

            float textureHeight = piece.Kind.Look.IsTextureWorldAligned ? z : z - piece.TopZ;

            _shader.LoadModel(model);
            _shader.LoadTextureSpace(scaleX, scaleY, scaleZ, textureHeight);
            _shader.LoadLayerOverride(layer);
            Gl.DrawElements(PrimitiveType.Triangles, mesh.Count, DrawElementsType.UnsignedInt, (IntPtr)(mesh.First * sizeof(uint)));
        }

        private static void SetColumn(ref Matrix4x4f matrix, uint column, Vertex3f value)
        {
            matrix[column, 0] = value.x;
            matrix[column, 1] = value.y;
            matrix[column, 2] = value.z;
        }

        /// <summary>존 원점 기준 좌표를 쓰도록 투영 x 뷰 행렬에 존 원점 이동을 곱하고, 깊이를 지형과 같은 식으로 맞춘다. 성벽(`RampartRenderer`)도 쓴다</summary>
        /// <param name="clipDepth">`Camera.ClipDepth`. 0 이면 행렬의 깊이를 그대로 쓴다 (광원, HiZ)</param>
        internal static Matrix4x4f GetZoneMatrix(Matrix4x4f viewProj, Vertex2f clipDepth, float originX, float originY)
        {
            Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
            zoneToWorld.Translate(originX, originY, 0.0f);
            Matrix4x4f matrix = viewProj * zoneToWorld;
            if (clipDepth.y == 0.0f) return matrix;
            for (uint column = 0; column < 4; column++) matrix[column, 2] = clipDepth.x * matrix[column, 3] + (column == 3 ? clipDepth.y : 0.0f);
            return matrix;
        }

        /// <summary>`GetZoneMatrix` 와 같은 행렬을 배열에 바로 적는다. 존이 수백 개이므로 행렬 객체를 만들지 않는다.</summary>
        /// <param name="clipDepth">`Camera.ClipDepth`. 0 이면 행렬의 깊이를 그대로 쓴다 (광원, HiZ)</param>
        private static void WriteZoneMatrix(Matrix4x4f viewProj, Vertex2f clipDepth, float originX, float originY, float[] output, int offset)
        {
            for (uint row = 0; row < 4; row++)
            {
                float x = viewProj[0, row];
                float y = viewProj[1, row];
                output[offset + row] = x;
                output[offset + 4 + row] = y;
                output[offset + 8 + row] = viewProj[2, row];
                output[offset + 12 + row] = (float)((double)x * originX + (double)y * originY + viewProj[3, row]);
            }
            if (clipDepth.y == 0.0f) return;

            // 깊이의 줄을 w 의 줄에서 다시 구한다. 월드 좌표에서 생긴 오차가 깊이와 w 에 따로 실리면, 카메라를 돌릴 때마다 땅과의 앞뒤가 바뀐다
            for (int column = 0; column < 4; column++) output[offset + column * 4 + 2] = clipDepth.x * output[offset + column * 4 + 3];
            output[offset + 14] += clipDepth.y;
        }

        /// <summary>열 우선으로 적힌 행렬에서 프러스텀의 옆면 4개(좌, 우, 하, 상)를 뽑아 길이를 1 로 맞춰 적는다.</summary>
        private static void WritePlanes(float[] values, int matrix, int offset)
        {
            for (int i = 0; i < 4; i++)
            {
                int axis = i / 2;
                float sign = i % 2 == 0 ? 1.0f : -1.0f;
                float x = values[matrix + 3] + sign * values[matrix + axis];
                float y = values[matrix + 7] + sign * values[matrix + 4 + axis];
                float z = values[matrix + 11] + sign * values[matrix + 8 + axis];
                float w = values[matrix + 15] + sign * values[matrix + 12 + axis];
                float length = (float)Math.Sqrt(x * x + y * y + z * z);
                float scale = length > 1.0e-12f ? 1.0f / length : 1.0f;

                values[offset + i * 4] = x * scale;
                values[offset + i * 4 + 1] = y * scale;
                values[offset + i * 4 + 2] = z * scale;
                values[offset + i * 4 + 3] = w * scale;
            }
        }
    }
}
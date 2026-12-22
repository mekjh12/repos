using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Structures;

namespace csgl3d
{
    /// <summary>
    /// # 구조물 렌더러 (StructureRenderer)
    /// 저장소의 조각을 종류별 메시로 G-버퍼에 그린다. 땅에 닿은 조각은 몸체 밑에 기초 상자를 더 그린다
    /// - 놓일 자리 미리보기는 메시에 색을 섞고 모서리를 덧그린다
    ///
    /// > 모든 종류의 메시를 정점 버퍼 하나에 이어 담고, 종류마다 자기 구간만 그린다
    /// > 존 원점 기준 좌표로 그린다. 월드 원점에서 멀어도 꼭짓점이 떨리지 않는다
    /// ! 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다
    /// TODO: 인스턴싱, 시야 밖 거르기, 그림자
    /// </summary>
    public sealed class StructureRenderer : IDisposable
    {
        private const float PREVIEW_EDGE_RADIUS = 0.015f;   // 미리보기 모서리 막대의 굵기 절반 (m)
        private const float PREVIEW_TINT = 0.55f;           // 미리보기 메시에 색을 섞는 비율

        /// <summary>정점 버퍼에서 메시 하나가 차지하는 구간</summary>
        private struct MeshRange
        {
            public int First;   // 첫 꼭짓점 번호
            public int Count;   // 꼭짓점 수
        }

        private readonly StructureShader _shader = new StructureShader();       // 꼭짓점 색과 재질 텍스처 셰이더
        private readonly StructureTextureArray _textures;                       // 재질 텍스처
        private readonly Dictionary<StructureKind, MeshRange> _meshes
            = new Dictionary<StructureKind, MeshRange>();                       // 종류별 메시 구간
        private readonly MeshRange _cube;                                       // -1 ~ 1 상자 (기초, 미리보기 모서리)
        private readonly uint _vao;                                             // 모든 메시의 VAO
        private readonly uint _vbo;                                             // 모든 메시의 VBO

        /// <summary>카메라에서 이 거리(m)보다 먼 조각은 그리지 않는다. 기본 300.</summary>
        public float RenderDistance { get; set; } = 300.0f;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요). 재질 텍스처를 읽고 모든 종류의 메시를 만든다.
        /// </summary>
        /// <param name="textureFolder">재질 텍스처 폴더</param>
        public StructureRenderer(string textureFolder)
        {
            _textures = new StructureTextureArray(textureFolder, StructureMeshBuilder.MATERIALS);

            StructureMeshBuilder builder = new StructureMeshBuilder();

            builder.AppendUnitCube();
            _cube = new MeshRange { First = 0, Count = builder.VertexCount };

            for (int i = 0; i < StructureKind.All.Count; i++)
            {
                int first = builder.VertexCount;
                builder.Append(StructureKind.All[i]);
                _meshes.Add(StructureKind.All[i], new MeshRange { First = first, Count = builder.VertexCount - first });
            }

            float[] vertices = builder.ToArray();
            int stride = StructureMeshBuilder.FLOATS_PER_VERTEX * sizeof(float);
            int[] sizes = { 3, 3, 3, 3, 3 };   // 위치, 색, 법선, 접선, 재질

            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);
            for (int i = 0, offset = 0; i < sizes.Length; offset += sizes[i], i++)
            {
                Gl.VertexAttribPointer((uint)i, sizes[i], VertexAttribType.Float, false, stride, (IntPtr)(offset * sizeof(float)));
                Gl.EnableVertexAttribArray((uint)i);
            }
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>
        /// 카메라 둘레의 조각과 미리보기를 그린다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="preview">놓일 자리 미리보기. 없으면 null</param>
        /// <param name="previewColor">미리보기 색</param>
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(StructureStore store, StructurePiece preview, Vertex3f previewColor, Matrix4x4f viewProj, Vertex3f eye)
        {
            Gl.Disable(EnableCap.CullFace);
            _shader.Bind();
            _shader.BindTextures(_textures);
            Gl.BindVertexArray(_vao);

            foreach (StructureZone zone in store.Zones)
            {
                if (zone.Pieces.Count == 0) continue;   // 이웃 존 조각의 참조만 있는 존

                float originX = zone.ZoneX * store.ZoneSize;
                float originY = zone.ZoneY * store.ZoneSize;

                LoadZoneOrigin(viewProj, originX, originY);

                for (int i = 0; i < zone.Pieces.Count; i++)
                {
                    StructurePiece piece = zone.Pieces[i];

                    float dx = originX + piece.LocalX - eye.x;
                    float dy = originY + piece.LocalY - eye.y;
                    if (dx * dx + dy * dy > RenderDistance * RenderDistance) continue;

                    DrawPiece(piece, Vertex3f.Zero, 0.0f);
                }
            }

            if (preview != null)
            {
                LoadZoneOrigin(viewProj, preview.ZoneX * store.ZoneSize, preview.ZoneY * store.ZoneSize);
                DrawPiece(preview, previewColor, PREVIEW_TINT);
                DrawEdges(preview, previewColor);
            }

            Gl.BindVertexArray(0);
            _shader.Unbind();
        }

        /// <summary>
        /// GL 자원을 해제한다.
        /// </summary>
        public void Dispose()
        {
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_vbo);
            _shader.Dispose();
            _textures.Dispose();
        }

        /// <summary>존 원점 기준 좌표를 쓰도록 투영 x 뷰 행렬에 존 원점 이동을 곱해 올린다.</summary>
        private void LoadZoneOrigin(Matrix4x4f viewProj, float originX, float originY)
        {
            Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
            zoneToWorld.Translate(originX, originY, 0.0f);
            _shader.LoadViewProj(viewProj * zoneToWorld);
        }

        /// <summary>조각의 메시와, 있으면 기초를 그린다.</summary>
        /// <param name="tint">섞을 색</param>
        /// <param name="tintAmount">섞는 비율 (0 = 원래 색)</param>
        private void DrawPiece(StructurePiece piece, Vertex3f tint, float tintAmount)
        {
            _shader.LoadTint(tint, tintAmount);
            Draw(_meshes[piece.Kind], piece, 0.0f, 0.0f, piece.TopZ, 1.0f, 1.0f, 1.0f, StructureMeshBuilder.NO_LAYER);

            float bodyBottom = piece.TopZ - piece.Kind.Thickness;
            if (piece.BottomZ >= bodyBottom) return;

            Draw(_cube, piece, 0.0f, 0.0f, (piece.BottomZ + bodyBottom) * 0.5f,
                piece.Kind.Width * 0.5f, piece.Kind.Depth * 0.5f, (bodyBottom - piece.BottomZ) * 0.5f,
                StructureMeshBuilder.GetFoundationLayer(piece.Kind));
        }

        /// <summary>조각의 바깥 크기를 모서리 12개로 그린다. (미리보기)</summary>
        private void DrawEdges(StructurePiece piece, Vertex3f color)
        {
            const float R = PREVIEW_EDGE_RADIUS;
            float halfX = piece.Kind.Width * 0.5f;
            float halfY = piece.Kind.Depth * 0.5f;
            float halfZ = (piece.TopZ - piece.BottomZ) * 0.5f;
            float centerZ = (piece.TopZ + piece.BottomZ) * 0.5f;

            _shader.LoadTint(color, 1.0f);
            for (int i = 0; i < 4; i++)
            {
                float a = (i & 1) == 0 ? -1.0f : 1.0f;
                float b = (i & 2) == 0 ? -1.0f : 1.0f;

                Draw(_cube, piece, 0.0f, a * halfY, centerZ + b * halfZ, halfX + R, R, R, StructureMeshBuilder.NO_LAYER);
                Draw(_cube, piece, a * halfX, 0.0f, centerZ + b * halfZ, R, halfY + R, R, StructureMeshBuilder.NO_LAYER);
                Draw(_cube, piece, a * halfX, b * halfY, centerZ, R, R, halfZ + R, StructureMeshBuilder.NO_LAYER);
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
        private void Draw(MeshRange mesh, StructurePiece piece, float offsetX, float offsetY, float z,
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
            model[2, 2] = scaleZ;
            model[3, 0] = piece.LocalX + offsetX * cos - offsetY * sin;
            model[3, 1] = piece.LocalY + offsetX * sin + offsetY * cos;
            model[3, 2] = z;

            float textureHeight = StructureMeshBuilder.IsTextureWorldAligned(piece.Kind) ? z : z - piece.TopZ;

            _shader.LoadModel(model);
            _shader.LoadTextureSpace(scaleX, scaleY, scaleZ, textureHeight);
            _shader.LoadLayerOverride(layer);
            Gl.DrawArrays(PrimitiveType.Triangles, mesh.First, mesh.Count);
        }
    }
}
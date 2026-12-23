using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 구조물 렌더러 (StructureRenderer)
    /// 저장소의 조각을 한꺼번에 G-버퍼에 그린다. 조각이 몇 개이든 그리기 호출은 한 번이다
    ///
    /// ## 매 프레임
    /// 1. 바뀐 존의 조각을 GPU 버퍼에 올린다 (`StructureInstanceBuffer`)
    /// 2. 존마다 행렬과 프러스텀 평면을 올린다. 그리는 거리 밖의 존은 끈다
    /// 3. 컴퓨트 셰이더가 보이는 조각을 골라 간접 명령을 채운다 (`StructureCullShader`)
    /// 4. `MultiDrawElementsIndirect` 한 번으로 그린다. 명령은 부재 종류마다 하나와, 기초 상자 하나이다
    /// 5. 놓일 자리 미리보기와 모서리는 유니폼으로 따로 그린다 (`StructureShader`)
    ///
    /// ---
    /// > 모든 종류의 메시를 버퍼 하나에 이어 담는다
    /// > 존 원점 기준 좌표로 그린다. 월드 원점에서 멀어도 꼭짓점이 떨리지 않는다
    /// ! 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다
    /// TODO: LOD, Hi-Z 로 가려진 것 거르기, 그림자
    /// </summary>
    public sealed class StructureRenderer : IDisposable
    {
        private const string TEXTURE_FOLDER = @"Res\Structure";   // 재질 텍스처 폴더 (프로젝트 폴더 기준)
        private const float PREVIEW_EDGE_RADIUS = 0.015f;   // 미리보기 모서리 막대의 굵기 절반 (m)
        private const float PREVIEW_TINT = 0.55f;           // 미리보기와 지울 조각의 메시에 색을 섞는 비율
        private const int COMMAND_UINTS = 5;                // 간접 명령 하나의 uint 수 (count, instanceCount, firstIndex, baseVertex, baseInstance)
        private const int ZONE_FLOATS = 36;                 // 존 하나의 float 수 (행렬 16, 평면 4 x 4, 카메라 자리 4)
        private const int MODEL_FLOATS = 8;                 // 모델 하나의 float 수

        /// <summary>인덱스 버퍼에서 메시 하나가 차지하는 구간</summary>
        private struct MeshRange
        {
            public int First;   // 첫 인덱스의 자리
            public int Count;   // 인덱스 수
        }

        private readonly StructureShader _shader;                       // 미리보기 셰이더
        private readonly StructureInstancedShader _instancedShader;     // 놓인 조각 셰이더
        private readonly StructureCullShader _cullShader;               // 그릴 조각 고르기
        private readonly StructureTextureArray _textures;               // 재질 텍스처
        private readonly StructureInstanceBuffer _instances;            // 놓인 조각
        private readonly Dictionary<PieceKind, MeshRange> _meshes
            = new Dictionary<PieceKind, MeshRange>();                   // 종류별 메시 구간
        private readonly MeshRange _cube;                               // -1 ~ 1 상자 (기초, 미리보기 모서리)
        private readonly uint _vao;                                     // 모든 메시의 VAO
        private readonly uint _vbo;                                     // 꼭짓점
        private readonly uint _ibo;                                     // 인덱스
        private readonly uint _visibleBuffer;                           // 그릴 조각 번호 (모델마다 구간 하나)
        private readonly uint _commandBuffer;                           // 간접 명령
        private readonly uint _zoneBuffer;                              // 존마다의 행렬과 평면
        private readonly uint _modelBuffer;                             // 모델 크기
        private readonly uint[] _commands;                              // 간접 명령의 처음 값 (instanceCount = 0). 매 프레임 이것으로 되돌린다
        private float[] _zones = new float[ZONE_FLOATS * 16];           // 올릴 존 자료 (재사용)

        /// <summary>카메라에서 이 거리(m)보다 먼 조각은 그리지 않는다. 기본 300.</summary>
        public float RenderDistance { get; set; } = 300.0f;

        /// <summary>
        /// 생성자 (GL 4.3 컨텍스트 필요). 재질 텍스처를 읽고 모든 종류의 메시를 만든다.
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public StructureRenderer(string projectPath)
        {
            _shader = new StructureShader(projectPath);
            _instancedShader = new StructureInstancedShader(projectPath);
            _cullShader = new StructureCullShader(projectPath);
            _textures = new StructureTextureArray(Path.Combine(projectPath, TEXTURE_FOLDER), PieceMeshBuilder.MATERIALS);
            _instances = new StructureInstanceBuffer();

            // 메시: 종류마다 하나, 마지막에 상자
            PieceMeshBuilder builder = new PieceMeshBuilder();
            int kindCount = PieceKind.All.Count;
            float[] models = new float[kindCount * MODEL_FLOATS];
            _commands = new uint[(kindCount + 1) * COMMAND_UINTS];

            for (int i = 0; i < kindCount; i++)
            {
                PieceKind kind = PieceKind.All[i];
                int firstVertex = builder.VertexCount;
                int firstIndex = builder.IndexCount;
                builder.Append(kind);
                _meshes.Add(kind, new MeshRange { First = firstIndex, Count = builder.IndexCount - firstIndex });
                SetCommandMesh(i, _meshes[kind]);

                int k = i * MODEL_FLOATS;
                models[k] = kind.Width * 0.5f;
                models[k + 1] = kind.Depth * 0.5f;
                models[k + 2] = kind.Thickness;
                models[k + 3] = PieceMeshBuilder.GetFoundationLayer(kind);
                models[k + 4] = Math.Max(kind.Radius, builder.GetRadius(firstVertex));
                models[k + 5] = PieceMeshBuilder.IsTextureWorldAligned(kind) ? 1.0f : 0.0f;
            }
            int firstCubeIndex = builder.IndexCount;
            builder.AppendUnitCube();
            _cube = new MeshRange { First = firstCubeIndex, Count = builder.IndexCount - firstCubeIndex };
            SetCommandMesh(kindCount, _cube);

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
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(StructureStore store, Piece preview, Building previewBuilding, Vertex3f previewColor,
            Piece marked, Building markedBuilding, Vertex3f markColor, Matrix4x4f viewProj, Vertex3f eye)
        {
            Gl.Disable(EnableCap.CullFace);
            _shader.BindTextures(_textures);

            if (_instances.Sync(store)) UpdateCommands();
            if (_instances.Count > 0)
            {
                LoadZones(store.ZoneSize, viewProj, eye);
                Cull();
                DrawInstances(marked, markedBuilding, markColor);
            }

            if (preview != null || previewBuilding != null || marked != null)
            {
                _shader.Bind();
                Gl.BindVertexArray(_vao);
                if (preview != null)
                {
                    _shader.LoadViewProj(GetZoneMatrix(viewProj, preview.ZoneX * store.ZoneSize, preview.ZoneY * store.ZoneSize));
                    DrawPiece(preview, previewColor);
                    DrawEdges(preview, previewColor);
                }
                if (previewBuilding != null)
                {
                    _shader.LoadViewProj(GetZoneMatrix(viewProj, previewBuilding.ZoneX * store.ZoneSize, previewBuilding.ZoneY * store.ZoneSize));
                    for (int i = 0; i < previewBuilding.Blueprint.Pieces.Count; i++) DrawPiece(previewBuilding.ToPiece(i), previewColor);
                }
                if (marked != null)
                {
                    _shader.LoadViewProj(GetZoneMatrix(viewProj, marked.ZoneX * store.ZoneSize, marked.ZoneY * store.ZoneSize));
                    DrawEdges(marked, markColor);
                }
                Gl.BindVertexArray(0);
                _shader.Unbind();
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
            _textures.Dispose();
            _instances.Dispose();
        }

        private void SetCommandMesh(int command, MeshRange mesh)
        {
            _commands[command * COMMAND_UINTS] = (uint)mesh.Count;
            _commands[command * COMMAND_UINTS + 2] = (uint)mesh.First;
        }

        /// <summary>꼭짓점, 인덱스, 그릴 조각 번호를 VAO 하나에 묶는다.</summary>
        private void CreateVertexArray(float[] vertices, uint[] indices)
        {
            int stride = PieceMeshBuilder.FLOATS_PER_VERTEX * sizeof(float);
            int[] sizes = { 3, 3, 3, 3, 3 };   // 위치, 색, 법선, 접선, 재질

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, vertices, vertices.Length * sizeof(float), BufferUsage.StaticDraw);
            for (int i = 0, offset = 0; i < sizes.Length; offset += sizes[i], i++)
            {
                Gl.VertexAttribPointer((uint)i, sizes[i], VertexAttribType.Float, false, stride, (IntPtr)(offset * sizeof(float)));
                Gl.EnableVertexAttribArray((uint)i);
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

        /// <summary>조각 수가 바뀌었으므로 모델마다의 구간을 다시 나눈다. 모두 보여도 넘치지 않는 크기로 잡는다.</summary>
        private void UpdateCommands()
        {
            uint first = 0;
            for (int i = 0; i < _instances.Counts.Count; i++)
            {
                _commands[i * COMMAND_UINTS + 4] = first;
                first += (uint)_instances.Counts[i];
            }
            _commands[_instances.Counts.Count * COMMAND_UINTS + 4] = first;     // 기초: 모든 조각에 하나씩 있을 수 있다
            first += (uint)_instances.Count;

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, Math.Max(1, first) * sizeof(uint), IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>존마다의 행렬, 프러스텀 평면, 카메라 자리를 올린다.</summary>
        private void LoadZones(int zoneSize, Matrix4x4f viewProj, Vertex3f eye)
        {
            IReadOnlyList<StructureZone> slots = _instances.Slots;
            if (_zones.Length < slots.Count * ZONE_FLOATS) _zones = new float[slots.Count * 2 * ZONE_FLOATS];

            for (int i = 0; i < slots.Count; i++)
            {
                int k = i * ZONE_FLOATS;
                Array.Clear(_zones, k, ZONE_FLOATS);
                if (slots[i] == null) continue;     // 마지막 값이 0 이면 그 존의 조각을 그리지 않는다

                float originX = slots[i].ZoneX * zoneSize;
                float originY = slots[i].ZoneY * zoneSize;
                float margin = slots[i].Buildings.Count > 0 ? Blueprint.MAX_RADIUS : 0.0f;     // 건물은 존 밖으로 나갈 수 있다
                if (IsZoneTooFar(eye.x - originX, eye.y - originY, zoneSize, margin)) continue;

                Matrix4x4f matrix = GetZoneMatrix(viewProj, originX, originY);
                for (uint column = 0; column < 4; column++)
                    for (uint row = 0; row < 4; row++) _zones[k + column * 4 + row] = matrix[column, row];
                WritePlanes(matrix, _zones, k + 16);
                _zones[k + 32] = eye.x - originX;
                _zones[k + 33] = eye.y - originY;
                _zones[k + 34] = eye.z;
                _zones[k + 35] = 1.0f;
            }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _zoneBuffer);
            StructureInstanceBuffer.SetData(BufferTarget.ShaderStorageBuffer, _zones, slots.Count * ZONE_FLOATS * sizeof(float), BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>보이는 조각을 골라 간접 명령을 채운다.</summary>
        private void Cull()
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            StructureInstanceBuffer.SetSubData(BufferTarget.ShaderStorageBuffer, _commands, _commands.Length * sizeof(uint), 0);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_INSTANCES, _instances.Buffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_VISIBLE, _visibleBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_ZONES, _zoneBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_MODELS, _modelBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, StructureCullShader.BINDING_COMMANDS, _commandBuffer);

            _cullShader.Bind();
            _cullShader.LoadInstanceCount(_instances.End);
            _cullShader.LoadFoundationCommand(_instances.Counts.Count);
            _cullShader.LoadRenderDistance(RenderDistance);
            Gl.DispatchCompute(StructureCullShader.GetGroupCount(_instances.End), 1, 1);
            _cullShader.Unbind();

            // 결과를 간접 명령과 정점 속성으로 읽고, 다음 프레임에 명령을 되돌린다
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.VertexAttribArrayBarrierBit
                | MemoryBarrierMask.BufferUpdateBarrierBit);
        }

        private void DrawInstances(Piece marked, Building markedBuilding, Vertex3f markColor)
        {
            _instancedShader.Bind();
            if (markedBuilding != null) _instancedShader.LoadMarked(_instances.FindIndex(markedBuilding), markedBuilding.Blueprint.Pieces.Count, markColor, PREVIEW_TINT);
            else _instancedShader.LoadMarked(_instances.FindIndex(marked), 1, markColor, PREVIEW_TINT);

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, IntPtr.Zero,
                _commands.Length / COMMAND_UINTS, COMMAND_UINTS * sizeof(uint));
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);
            _instancedShader.Unbind();
        }

        /// <summary>존 전체가 그리는 거리 밖에 있는가. (x, y) 는 존 원점에서 잰 카메라 자리, margin 은 존을 벗어날 수 있는 거리이다</summary>
        private bool IsZoneTooFar(float x, float y, float zoneSize, float margin)
        {
            float dx = Math.Max(0.0f, Math.Max(-x, x - zoneSize) - margin);
            float dy = Math.Max(0.0f, Math.Max(-y, y - zoneSize) - margin);
            return dx * dx + dy * dy > RenderDistance * RenderDistance;
        }

        /// <summary>미리보기 조각의 메시와, 있으면 기초를 그린다.</summary>
        private void DrawPiece(Piece piece, Vertex3f tint)
        {
            _shader.LoadTint(tint, PREVIEW_TINT);
            Draw(_meshes[piece.Kind], piece, 0.0f, 0.0f, piece.TopZ, 1.0f, 1.0f, 1.0f, PieceMeshBuilder.NO_LAYER);

            float bodyBottom = piece.TopZ - piece.Kind.Thickness;
            if (piece.BottomZ >= bodyBottom) return;

            Draw(_cube, piece, 0.0f, 0.0f, (piece.BottomZ + bodyBottom) * 0.5f,
                piece.Kind.Width * 0.5f, piece.Kind.Depth * 0.5f, (bodyBottom - piece.BottomZ) * 0.5f,
                PieceMeshBuilder.GetFoundationLayer(piece.Kind));
        }

        /// <summary>조각의 바깥 크기를 모서리 12개로 그린다. (미리보기)</summary>
        private void DrawEdges(Piece piece, Vertex3f color)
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

                Draw(_cube, piece, 0.0f, a * halfY, centerZ + b * halfZ, halfX + R, R, R, PieceMeshBuilder.NO_LAYER);
                Draw(_cube, piece, a * halfX, 0.0f, centerZ + b * halfZ, R, halfY + R, R, PieceMeshBuilder.NO_LAYER);
                Draw(_cube, piece, a * halfX, b * halfY, centerZ, R, R, halfZ + R, PieceMeshBuilder.NO_LAYER);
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
            model[2, 2] = scaleZ;
            model[3, 0] = piece.LocalX + offsetX * cos - offsetY * sin;
            model[3, 1] = piece.LocalY + offsetX * sin + offsetY * cos;
            model[3, 2] = z;

            float textureHeight = PieceMeshBuilder.IsTextureWorldAligned(piece.Kind) ? z : z - piece.TopZ;

            _shader.LoadModel(model);
            _shader.LoadTextureSpace(scaleX, scaleY, scaleZ, textureHeight);
            _shader.LoadLayerOverride(layer);
            Gl.DrawElements(PrimitiveType.Triangles, mesh.Count, DrawElementsType.UnsignedInt, (IntPtr)(mesh.First * sizeof(uint)));
        }

        /// <summary>존 원점 기준 좌표를 쓰도록 투영 x 뷰 행렬에 존 원점 이동을 곱한다.</summary>
        private static Matrix4x4f GetZoneMatrix(Matrix4x4f viewProj, float originX, float originY)
        {
            Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
            zoneToWorld.Translate(originX, originY, 0.0f);
            return viewProj * zoneToWorld;
        }

        /// <summary>행렬에서 프러스텀의 옆면 4개(좌, 우, 하, 상)를 뽑아 길이를 1 로 맞춰 적는다.</summary>
        private static void WritePlanes(Matrix4x4f matrix, float[] output, int offset)
        {
            for (int i = 0; i < 4; i++)
            {
                uint axis = (uint)(i / 2);
                float sign = i % 2 == 0 ? 1.0f : -1.0f;
                float x = matrix[0, 3] + sign * matrix[0, axis];
                float y = matrix[1, 3] + sign * matrix[1, axis];
                float z = matrix[2, 3] + sign * matrix[2, axis];
                float w = matrix[3, 3] + sign * matrix[3, axis];
                float length = (float)Math.Sqrt(x * x + y * y + z * z);
                float scale = length > 1.0e-12f ? 1.0f / length : 1.0f;

                output[offset + i * 4] = x * scale;
                output[offset + i * 4 + 1] = y * scale;
                output[offset + i * 4 + 2] = z * scale;
                output[offset + i * 4 + 3] = w * scale;
            }
        }
    }
}
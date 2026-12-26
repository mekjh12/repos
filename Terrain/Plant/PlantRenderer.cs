using Camera3d;
using Common;
using Common.Abstractions;
using Occlusion;
using OpenGL;
using System;
using Terrain.Streamer;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 그리기 (PlantRenderer)
    /// 심은 포기(`PlantField`) 가운데 보이는 것을 GPU 에서 골라 한 번에 그린다. 지금은 억새 한 종이다
    ///
    /// ## 한 프레임
    /// 1. 새로 들어온 셀과 땅이 바뀐 셀에 심는다. 대개 심을 것이 없다
    /// 2. 컴퓨트가 셀을 거리, 화면, HiZ 로 거르고, 남은 셀의 포기를 LOD 와 모양마다 나누어 담는다
    /// 3. `MultiDrawElementsIndirect` 한 번으로 그린다. 명령은 LOD 3 x 모양 3 개이고, 가까운 LOD 가 앞이다
    /// 4. 바람(`Wind`)과 밟힌 자리(`PlantTrample`)는 정점 셰이더가 그릴 때마다 눕힌다. 심은 것은 바뀌지 않는다
    ///
    /// ## 거리
    /// - 80 m 부터 가라앉아 100 m 에서 사라진다 (캐릭터에서)
    /// - 45 m 부터 솎아 90 m 에서 반이 남고, 남은 것이 그만큼 넓어진다 (카메라에서)
    /// ! G-버퍼가 묶여 있고 카메라 UBO 가 근거리 클립으로 올라가 있을 때 부른다
    /// </summary>
    public sealed class PlantRenderer : IDisposable
    {
        private const uint BINDING_COMMANDS = 14;       // 간접 명령 (SSBO)
        private const uint BINDING_VISIBLE = 15;        // 고른 포기 번호 (SSBO)
        private const uint BINDING_PRESSES = 14;        // 그릴 때의 눌린 자리 (SSBO). 고를 때의 간접 명령과 번갈아 쓴다
        private const int COMMAND_UINTS = 5;            // 간접 명령 하나의 uint 수
        private const int COMMAND_COUNT = PlantMeshBuilder.LOD_COUNT * PlantMeshBuilder.VARIANT_COUNT;      // 간접 명령 수
        private const int COMMAND_CAPACITY = 8192;      // 명령 하나가 그릴 수 있는 포기 수

        private readonly PlantField _field;             // 심은 포기
        private readonly PlantCullShader _cullShader;   // 고르는 셰이더
        private readonly PlantDrawShader _drawShader;   // 그리는 셰이더
        private readonly PlantTrample _trample = new PlantTrample();     // 밟힌 자리
        private readonly HierarchyZBuffer _hiZ;         // 가려진 것을 거를 HiZ
        private readonly uint[] _commands = new uint[COMMAND_COUNT * COMMAND_UINTS];     // 수를 0 으로 되돌린 명령
        private uint _vao;                              // 메시와 포기 번호를 묶은 것
        private uint _vertexBuffer;                     // 메시의 정점
        private uint _indexBuffer;                      // 메시의 인덱스
        private uint _visibleBuffer;                    // 고른 포기 번호
        private uint _commandBuffer;                    // 간접 명령

        /// <summary>그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>가려진 셀을 HiZ 로 거르는가</summary>
        public bool IsHiZCulled { get; set; } = true;

        /// <summary>LOD 1 이 시작하는 거리 (m)</summary>
        public float Lod1Distance { get; set; } = 12.0f;

        /// <summary>LOD 2 가 시작하는 거리 (m)</summary>
        public float Lod2Distance { get; set; } = 35.0f;

        /// <summary>가라앉기 시작하는 거리와 사라지는 거리 (캐릭터에서), 솎기 시작하는 거리와 끝나는 거리 (카메라에서) (m)</summary>
        public Vertex4f Fade { get; set; } = new Vertex4f(80.0f, 100.0f, 45.0f, 90.0f);

        /// <summary>솎기가 끝난 곳에 남는 비율 (1 = 솎지 않는다)</summary>
        public float Thin { get; set; } = 0.5f;

        /// <summary>바람. null 이면 움직이지 않는다</summary>
        public Wind Wind { get; set; }

        /// <summary>캐릭터가 밟은 자리. 프레임마다 `Update` 와 `Press` 를 부른다</summary>
        public PlantTrample Trample => _trample;

        /// <summary>집과 담이 덮은 자리를 알려 주는 것. null 이면 비우지 않는다</summary>
        public IGroundCover GroundCover
        {
            get => _field.GroundCover;
            set => _field.GroundCover = value;
        }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="streamer">지형 스트리머</param>
        /// <param name="hiZ">HiZ. null 이면 거르지 않는다</param>
        public PlantRenderer(TerrainStreamingManager2 streamer, HierarchyZBuffer hiZ)
        {
            _hiZ = hiZ;
            _field = new PlantField(streamer);
            _cullShader = new PlantCullShader(StrRes.PROJECT_PATH);
            _drawShader = new PlantDrawShader(StrRes.PROJECT_PATH);

            CreateMesh(new PlantMeshBuilder());
        }

        /// <summary>그리기를 켜고 끈다. 켜졌으면 true.</summary>
        public bool ToggleEnabled() => IsEnabled = !IsEnabled;

        /// <summary>심고, 고르고, 그린다. 프레임에 한 번 부른다.</summary>
        /// <param name="camera">카메라. 피봇이 캐릭터이다</param>
        public void Render(Camera camera)
        {
            if (!IsEnabled) return;

            Vertex3f center = camera.PivotPosition;
            _field.Update(center);
            _field.Bind();
            Cull(center);
            Draw(center);
        }

        public void Dispose()
        {
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
            if (_vertexBuffer != 0) Gl.DeleteBuffers(_vertexBuffer);
            if (_indexBuffer != 0) Gl.DeleteBuffers(_indexBuffer);
            if (_visibleBuffer != 0) Gl.DeleteBuffers(_visibleBuffer);
            if (_commandBuffer != 0) Gl.DeleteBuffers(_commandBuffer);
            _vao = _vertexBuffer = _indexBuffer = _visibleBuffer = _commandBuffer = 0;
            _field.Dispose();
            _trample.Dispose();
            _cullShader.Dispose();
            _drawShader.Dispose();
        }

        /// <summary>보이는 포기를 골라 간접 명령을 채운다.</summary>
        private void Cull(Vertex3f center)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, (uint)(_commands.Length * sizeof(uint)), _commands);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_COMMANDS, _commandBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE, _visibleBuffer);

            _cullShader.Bind();
            _cullShader.LoadCommands(PlantMeshBuilder.VARIANT_COUNT, COMMAND_CAPACITY);
            _cullShader.LoadDistance(center, Lod1Distance, Lod2Distance, Fade, Thin);
            if (_hiZ != null && IsHiZCulled) _cullShader.LoadHiZ(_hiZ.MipChain, _hiZ.Levels);
            else _cullShader.LoadHiZ(0, 0);
            Gl.DispatchCompute(PlantField.CELL_COUNT, 1, 1);
            _cullShader.Unbind();

            // 결과를 간접 명령과 정점 속성으로 읽고, 다음 프레임에 명령을 되돌린다
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.VertexAttribArrayBarrierBit
                | MemoryBarrierMask.BufferUpdateBarrierBit);
        }

        /// <summary>고른 포기를 한 번에 그린다.</summary>
        private void Draw(Vertex3f center)
        {
            Gl.Disable(EnableCap.CullFace);     // 잎은 양면이다
            Gl.Disable(EnableCap.Blend);

            _drawShader.Bind();
            _drawShader.LoadDistance(center, Fade, Thin);
            _drawShader.LoadMotion(Wind != null ? Wind.Flow : new Vertex4f(1.0f, 0.0f, 0.0f, 0.0f), Wind != null ? Wind.PlantStrength : 0.0f, _trample.Upload(BINDING_PRESSES));
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, IntPtr.Zero,
                COMMAND_COUNT, COMMAND_UINTS * sizeof(uint));
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);
            _drawShader.Unbind();

            Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>메시를 올리고, 명령마다 메시의 자리와 포기 번호의 구간을 정한다.</summary>
        private void CreateMesh(PlantMeshBuilder mesh)
        {
            float[] vertices = mesh.GetVertices();
            uint[] indices = mesh.GetIndices();
            int stride = PlantMeshBuilder.FLOATS_PER_VERTEX * sizeof(float);
            int[] sizes = { 3, 3, 4 };      // 위치, 법선, 값

            _vao = Gl.GenVertexArray();
            _vertexBuffer = Gl.GenBuffer();
            _indexBuffer = Gl.GenBuffer();
            _visibleBuffer = Gl.GenBuffer();
            _commandBuffer = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vertexBuffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);
            for (int i = 0, offset = 0; i < sizes.Length; offset += sizes[i], i++)
            {
                Gl.VertexAttribPointer((uint)i, sizes[i], VertexAttribType.Float, false, stride, (IntPtr)(offset * sizeof(float)));
                Gl.EnableVertexAttribArray((uint)i);
            }

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _indexBuffer);       // VAO 에 기록된다
            Gl.BufferData(BufferTarget.ElementArrayBuffer, (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            // 고른 포기 번호. 간접 명령의 baseInstance 가 구간의 시작이 된다
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _visibleBuffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(COMMAND_COUNT * COMMAND_CAPACITY * sizeof(uint)), IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.VertexAttribIPointer(PlantDrawShader.VISIBLE_LOCATION, 1, VertexAttribType.UnsignedInt, sizeof(uint), IntPtr.Zero);
            Gl.EnableVertexAttribArray(PlantDrawShader.VISIBLE_LOCATION);
            Gl.VertexAttribDivisor(PlantDrawShader.VISIBLE_LOCATION, 1);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);

            for (int lod = 0; lod < PlantMeshBuilder.LOD_COUNT; lod++)
            {
                for (int variant = 0; variant < PlantMeshBuilder.VARIANT_COUNT; variant++)
                {
                    int command = lod * PlantMeshBuilder.VARIANT_COUNT + variant;
                    PlantMeshBuilder.MeshRange range = mesh.GetRange(lod, variant);
                    _commands[command * COMMAND_UINTS] = (uint)range.Count;
                    _commands[command * COMMAND_UINTS + 2] = (uint)range.First;
                    _commands[command * COMMAND_UINTS + 4] = (uint)(command * COMMAND_CAPACITY);
                }
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.BufferData(BufferTarget.DrawIndirectBuffer, (uint)(_commands.Length * sizeof(uint)), _commands, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
        }
    }
}
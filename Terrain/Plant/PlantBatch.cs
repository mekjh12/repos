using Occlusion;
using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 한 층의 묶음 (PlantBatch)
    /// 한 층(`PlantLayer`)의 메시와 간접 명령을 갖고, 보이는 포기를 골라 한 번에 그린다
    /// 명령은 LOD 3 x 모양 수(`PlantLayer.VariantCount`) 개이고, 가까운 LOD 가 앞이다
    /// ! 심은 포기(`PlantField.Bind`)가 묶여 있어야 한다
    /// </summary>
    public sealed class PlantBatch : IDisposable
    {
        private const uint BINDING_COMMANDS = 14;       // 간접 명령 (SSBO)
        private const uint BINDING_VISIBLE = 15;        // 고른 포기 번호 (SSBO)
        private const int COMMAND_UINTS = 5;            // 간접 명령 하나의 uint 수

        private readonly PlantLayer _layer;             // 풀의 층
        private readonly int _commandCount;             // 간접 명령 수
        private readonly uint[] _commands;              // 수를 0 으로 되돌린 명령
        private uint _vao;                              // 메시와 포기 번호를 묶은 것
        private uint _vertexBuffer;                     // 메시의 정점
        private uint _indexBuffer;                      // 메시의 인덱스
        private uint _visibleBuffer;                    // 고른 포기 번호
        private uint _commandBuffer;                    // 간접 명령

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="layer">풀의 층</param>
        public PlantBatch(PlantLayer layer)
        {
            _layer = layer;
            _commandCount = PlantMeshBuilder.LOD_COUNT * layer.VariantCount;
            _commands = new uint[_commandCount * COMMAND_UINTS];
            CreateMesh(new PlantMeshBuilder(layer));
        }

        /// <summary>보이는 포기를 골라 간접 명령을 채운다.</summary>
        /// <param name="shader">고르는 셰이더</param>
        /// <param name="center">캐릭터 (월드)</param>
        /// <param name="hiZ">HiZ. null 이면 가려진 것을 거르지 않는다</param>
        public void Cull(PlantCullShader shader, Vertex3f center, HierarchyZBuffer hiZ)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, (uint)(_commands.Length * sizeof(uint)), _commands);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_COMMANDS, _commandBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE, _visibleBuffer);

            shader.Bind();
            shader.LoadLayer(_layer, center);
            if (hiZ != null) shader.LoadHiZ(hiZ.MipChain, hiZ.Levels);
            else shader.LoadHiZ(0, 0);
            Gl.DispatchCompute((uint)_layer.CellCount, 1, 1);
            shader.Unbind();

            // 결과를 간접 명령과 정점 속성으로 읽고, 다음 프레임에 명령을 되돌린다
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.VertexAttribArrayBarrierBit
                | MemoryBarrierMask.BufferUpdateBarrierBit);
        }

        /// <summary>고른 포기를 한 번에 그린다. 그리는 셰이더가 묶여 있고 값이 올라가 있어야 한다.</summary>
        public void Draw()
        {
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, IntPtr.Zero,
                _commandCount, COMMAND_UINTS * sizeof(uint));
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);
        }

        public void Dispose()
        {
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
            if (_vertexBuffer != 0) Gl.DeleteBuffers(_vertexBuffer);
            if (_indexBuffer != 0) Gl.DeleteBuffers(_indexBuffer);
            if (_visibleBuffer != 0) Gl.DeleteBuffers(_visibleBuffer);
            if (_commandBuffer != 0) Gl.DeleteBuffers(_commandBuffer);
            _vao = _vertexBuffer = _indexBuffer = _visibleBuffer = _commandBuffer = 0;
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
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(_commandCount * _layer.CommandCapacity * sizeof(uint)), IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.VertexAttribIPointer(PlantDrawShader.VISIBLE_LOCATION, 1, VertexAttribType.UnsignedInt, sizeof(uint), IntPtr.Zero);
            Gl.EnableVertexAttribArray(PlantDrawShader.VISIBLE_LOCATION);
            Gl.VertexAttribDivisor(PlantDrawShader.VISIBLE_LOCATION, 1);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);

            for (int lod = 0; lod < PlantMeshBuilder.LOD_COUNT; lod++)
            {
                for (int variant = 0; variant < _layer.VariantCount; variant++)
                {
                    int command = lod * _layer.VariantCount + variant;
                    PlantMeshBuilder.MeshRange range = mesh.GetRange(lod, variant);
                    _commands[command * COMMAND_UINTS] = (uint)range.Count;
                    _commands[command * COMMAND_UINTS + 2] = (uint)range.First;
                    _commands[command * COMMAND_UINTS + 4] = (uint)(command * _layer.CommandCapacity);
                }
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);
            Gl.BufferData(BufferTarget.DrawIndirectBuffer, (uint)(_commands.Length * sizeof(uint)), _commands, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
        }
    }
}
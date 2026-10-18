using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    /// <summary>
    /// 지형 공통 파라미터 UBO (binding 3)
    /// 씬/설정 변경 시 1회 업로드. 프레임마다 업로드 불필요.
    /// std140 레이아웃 64바이트.
    /// </summary>
    public class TerrainParamBlock : IDisposable
    {
        private const int BINDING_POINT = UboBindings.Terrain;

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct Data
        {
            [FieldOffset(0)] public float Height0;
            [FieldOffset(4)] public float Height1;
            [FieldOffset(8)] public float Height2;
            [FieldOffset(12)] public float Height3;
            [FieldOffset(16)] public float Height4;
            [FieldOffset(20)] public float ColorTexcoordScaling;
            [FieldOffset(24)] public float SlopeBlendEdge0;
            [FieldOffset(28)] public float SlopeBlendEdge1;
            [FieldOffset(32)] public float FaultMapScale;
            [FieldOffset(36)] public float FaultDisplacementScale;
            [FieldOffset(40)] public float FaultZoneWidth;
            [FieldOffset(44)] public float FaultZoneIntensity;
            [FieldOffset(48)] public float WaterNormalStrength;
            [FieldOffset(52)] public int IsDetailMap;
            [FieldOffset(56)] public int DebugMode;
            [FieldOffset(60)] public int ShowGridLines;
        }

        private uint _uboHandle;
        private Data _data;
        private bool _isDirty = true;

        public TerrainParamBlock()
        {
            // 기본값 설정
            _data = new Data
            {
                Height0 = 100.0f,
                Height1 = 300.0f,
                Height2 = 500.0f,
                Height3 = 800.0f,
                Height4 = 1200.0f,
                ColorTexcoordScaling = 800.0f,
                SlopeBlendEdge0 = 0.35f,
                SlopeBlendEdge1 = 0.60f,
                FaultMapScale = 0.0001f,
                FaultDisplacementScale = 80.0f,
                FaultZoneWidth = 0.05f,
                FaultZoneIntensity = 0.7f,
                WaterNormalStrength = 0.04f,
                IsDetailMap = 1,
                DebugMode = 7,
                ShowGridLines = 0,
            };

            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferData(BufferTarget.UniformBuffer, 64, IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        public void Rebind()
            => Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);

        /// <summary>변경 사항이 있을 때만 GPU에 업로드한다.</summary>
        public void Upload()
        {
            if (!_isDirty) return;

            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            unsafe
            {
                fixed (Data* ptr = &_data)
                    Gl.BufferSubData(BufferTarget.UniformBuffer,
                        IntPtr.Zero, 64, new IntPtr(ptr));
            }
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
            _isDirty = false;
        }

        // ── Setter ───────────────────────────────────────────────

        public void SetHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            _data.Height0 = h0; _data.Height1 = h1; _data.Height2 = h2;
            _data.Height3 = h3; _data.Height4 = h4;
            _isDirty = true;
        }

        public void SetColorTexcoordScaling(float v)
        { _data.ColorTexcoordScaling = v; _isDirty = true; }

        public void SetSlopeBlendEdges(float e0, float e1)
        { _data.SlopeBlendEdge0 = e0; _data.SlopeBlendEdge1 = e1; _isDirty = true; }

        public void SetFaultParams(float scale, float disp, float width, float intensity)
        {
            _data.FaultMapScale = scale;
            _data.FaultDisplacementScale = disp;
            _data.FaultZoneWidth = width;
            _data.FaultZoneIntensity = intensity;
            _isDirty = true;
        }

        public void SetWaterNormalStrength(float v)
        { _data.WaterNormalStrength = v; _isDirty = true; }

        public void SetIsDetailMap(bool v)
        { _data.IsDetailMap = v ? 1 : 0; _isDirty = true; }

        public void SetDebugMode(int mode)
        { _data.DebugMode = mode; _isDirty = true; }

        public void SetShowGridLines(bool v)
        { _data.ShowGridLines = v ? 1 : 0; _isDirty = true; }

        public void Dispose()
        {
            if (_uboHandle != 0)
            {
                Gl.DeleteBuffers(_uboHandle);
                _uboHandle = 0;
            }
        }
    }
}
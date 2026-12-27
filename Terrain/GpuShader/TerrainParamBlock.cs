using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    /// <summary>
    /// 지형 공통 파라미터 UBO (binding 3)
    /// 씬/설정 변경 시 1회 업로드. 프레임마다 업로드 불필요.
    /// std140 레이아웃 80바이트.
    /// </summary>
    public class TerrainParamBlock : IDisposable
    {
        private const int BINDING_POINT = UboBindings.Terrain;

        // std140 float는 4바이트 정렬, int도 4바이트 → 순서대로 빈틈 없이 배치
        // float 16개(0~60) + int 4개(64~76) = 80바이트
        [StructLayout(LayoutKind.Explicit, Size = 80)]
        private struct Data
        {
            // ── 높이 구간 경계 ────────────────────────────────────
            [FieldOffset(0)] public float Height0;                // 텍스처 구간 0 최저 고도(m)
            [FieldOffset(4)] public float Height1;
            [FieldOffset(8)] public float Height2;
            [FieldOffset(12)] public float Height3;
            [FieldOffset(16)] public float Height4;                // 텍스처 구간 4 최고 고도(m)

            // ── 텍스처 UV 스케일 ─────────────────────────────────
            [FieldOffset(20)] public float ColorTexcoordScaling;   // 색상 텍스처 UV 스케일

            // ── 경사 블렌딩 ──────────────────────────────────────
            [FieldOffset(24)] public float SlopeBlendEdge0;        // 경사 블렌딩 시작 (rad)
            [FieldOffset(28)] public float SlopeBlendEdge1;        // 경사 블렌딩 종료 (rad)

            // ── 단층 파라미터 ─────────────────────────────────────
            [FieldOffset(32)] public float FaultMapScale;          // 단층 텍스처 UV 스케일
            [FieldOffset(36)] public float FaultDisplacementScale; // 단층 수직 변위 최대값(m)
            [FieldOffset(40)] public float FaultZoneWidth;         // 단층 영향 구역 폭(m)
            [FieldOffset(44)] public float FaultZoneIntensity;     // 단층 구역 효과 강도 승수

            // ── 법선 강도 ─────────────────────────────────────────
            [FieldOffset(48)] public float WaterNormalStrength;    // 수면 노멀 파형 강도
            [FieldOffset(52)] public float NearNormalStrength;     // near 타일 노멀맵 XY 강도
            [FieldOffset(56)] public float MidNormalStrength;      // mid 노멀맵 XY 강도
            [FieldOffset(60)] public float FarNormalStrength;      // far 노멀맵 XY 강도

            // ── 플래그 / 모드 ─────────────────────────────────────
            [FieldOffset(64)] public int IsDetailMap;              // 디테일맵 활성 (0/1)
            [FieldOffset(68)] public int DebugMode;                // 디버그 렌더 모드 (MODE_*)
            [FieldOffset(72)] public int ShowGridLines;            // 격자선 오버레이 (0/1)
            [FieldOffset(76)] public float StrataStrength;         // 바위의 지층 줄무늬 세기 (0 = 없음)
        }

        private uint _uboHandle;
        private Data _data;
        private bool _isDirty = true;

        public TerrainParamBlock()
        {
            _data = new Data
            {
                Height0 = 100.0f,
                Height1 = 300.0f,
                Height2 = 1000.0f,
                Height3 = 1700.0f,
                Height4 = 2600.0f,
                ColorTexcoordScaling = 800.0f,
                SlopeBlendEdge0 = 0.35f,
                SlopeBlendEdge1 = 0.60f,
                FaultMapScale = 0.0001f,
                FaultDisplacementScale = 80.0f,
                FaultZoneWidth = 0.05f,
                FaultZoneIntensity = 0.7f,
                WaterNormalStrength = 0.04f,
                NearNormalStrength = 1f,   // near: 타일 노멀맵 기본 강도
                MidNormalStrength = 2f,   // mid: 약간 강조
                FarNormalStrength = 2f,   // far: 원거리 노멀 강조 (기존 uFarNormalStrength 기본값)
                IsDetailMap = 1,
                DebugMode = 7,       // MODE_NORMAL
                ShowGridLines = 0,
                StrataStrength = 1.0f,
            };

            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferData(BufferTarget.UniformBuffer, 80, IntPtr.Zero, BufferUsage.DynamicDraw);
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
                        IntPtr.Zero, 80, new IntPtr(ptr));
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

        /// <summary>near / mid / far 노멀맵 XY 강도를 한 번에 설정한다.</summary>
        public void SetNormalStrengths(float near, float mid, float far)
        {
            _data.NearNormalStrength = near;
            _data.MidNormalStrength = mid;
            _data.FarNormalStrength = far;
            _isDirty = true;
        }

        public void SetIsDetailMap(bool v)
        { _data.IsDetailMap = v ? 1 : 0; _isDirty = true; }

        public void SetDebugMode(int mode)
        { _data.DebugMode = mode; _isDirty = true; }

        public void SetShowGridLines(bool v)
        { _data.ShowGridLines = v ? 1 : 0; _isDirty = true; }

        /// <summary>바위의 지층 줄무늬 세기 (0 ~ 1). 쌓인 바위(퇴적암)는 1, 화강암은 0 이다.</summary>
        public void SetStrataStrength(float v)
        { _data.StrataStrength = v; _isDirty = true; }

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
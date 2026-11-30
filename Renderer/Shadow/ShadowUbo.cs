using Common;
using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// 디퍼드 셰이더의 캐스케이드 선택과 섀도맵 좌표 계산용 UBO.
    /// </summary>
    // Binding Point: UboBindings.Shadow (UboBindings 에 상수를 추가해야 한다)
    // std140 배치 (vec4 19개 = 304바이트). GLSL 의 ShadowBlock 과 1:1 이다.
    //
    //   슬롯  0.. 2  coord0[3]   캐스케이드 0 의 섀도맵 좌표 = (dot(xyz, p_rel) + w) 를 x, y, z 순서로
    //   슬롯  3.. 6  cscale[4]   캐스케이드 k 의 좌표 = coord0 * cscale[k].xyz + coffset[k].xyz   (식 8.83)
    //   슬롯  7..10  coffset[4]
    //   슬롯 11..14  cblend[4]   블렌드 평면 f_k (식 8.75). u_k = dot(xyz, p_rel) + w
    //   슬롯 15      ctexel      각 캐스케이드의 텍셀 크기 T_k (m)
    //   슬롯 16      czrange     각 캐스케이드의 깊이 범위 (m)
    //   슬롯 17      sparams0    x = 그림자 켜짐(0/1), y = 캐스케이드 수, z = 원거리 페이드 시작, w = 끝 (뷰 깊이 m)
    //   슬롯 18      sparams1    x = 법선 오프셋(텍셀), y = 깊이 바이어스(텍셀), z = 1 / 해상도
    //
    // p_rel 은 카메라 상대 월드 위치다. 광원 공간 상수항은 double 로 계산해 float 로 내리므로
    // 월드 좌표가 커도 정밀도가 유지된다.
    public sealed class ShadowUbo : IDisposable
    {
        private const int BINDING_POINT = UboBindings.Shadow;
        private const int SLOT_COUNT = 19;
        private const int FLOAT_COUNT = SLOT_COUNT * 4;
        private const int BUFFER_SIZE = FLOAT_COUNT * sizeof(float);

        private const int SLOT_COORD0 = 0;
        private const int SLOT_SCALE = 3;
        private const int SLOT_OFFSET = 7;
        private const int SLOT_BLEND = 11;
        private const int SLOT_TEXEL = 15;
        private const int SLOT_ZRANGE = 16;
        private const int SLOT_PARAMS0 = 17;
        private const int SLOT_PARAMS1 = 18;

        /// <summary>마지막 캐스케이드의 이 비율 지점부터 그림자를 서서히 지운다.</summary>
        private const float FAR_FADE_START = 0.9f;

        private readonly float[] _data = new float[FLOAT_COUNT];
        private uint _handle;

        /// <summary>
        /// 생성자
        /// </summary>
        public ShadowUbo()
        {
            // 버퍼를 생성하고 바인딩 포인트에 연결한다. 초기값은 모두 0으로 한다.
            _handle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _handle);
            Gl.BufferData(BufferTarget.UniformBuffer, BUFFER_SIZE, IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _handle);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);

            // 초기값을 올린다. null 을 전달하면 Enabled 가 false 인 것으로 간주한다.
            Update(null, null);   // 꺼진 상태로 초기화
        }

        /// <summary>
        /// 이번 프레임의 캐스케이드 결과를 올린다. set 이 null 이거나 Enabled 가 false 이면 "꺼짐"으로 올린다.
        /// 프레임당 한 번, 캐스케이드 계산 직후에 호출한다.
        /// </summary>
        // 값이 같아도 매 프레임 올린다. 304바이트라 비용이 미미하고, 변경 검사용 캐시를 두면
        // 상태만 늘고 GPU 내용과 어긋날 위험이 생긴다.
        public void Update(ShadowCascadeSet set, ShadowSettings settings)
        {
            Array.Clear(_data, 0, _data.Length);

            if (set != null && settings != null && set.Enabled && set.Count > 0)
            {
                Pack(set, settings);
            }

            Gl.BindBuffer(BufferTarget.UniformBuffer, _handle);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (uint)BUFFER_SIZE, _data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>바인딩 포인트에 다시 연결한다.</summary>
        // 값을 바꾸지 않고도 바인딩 포인트를 다시 연결할 수 있다.
        // 프레임당 한 번, 디퍼드 셰이더를 사용하기 직전에 호출한다.
        public void Rebind()
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _handle);
        }

        private void Pack(ShadowCascadeSet set, ShadowSettings settings)
        {
            int count = set.Count;
            ShadowCascade c0 = set.Cascades[0];

            // ── 캐스케이드 0 의 카메라 상대 → 섀도맵 좌표 (x, y, z 각 한 행) ──
            double camAx = Dot(set.AxisX, set.CameraPosition);
            double camAy = Dot(set.AxisY, set.CameraPosition);
            double camAz = Dot(set.AxisZ, set.CameraPosition);

            double d0 = c0.Diameter;
            double zr0 = c0.ZRange;

            SetVec(SLOT_COORD0 + 0, (float)(set.AxisX.x / d0), (float)(set.AxisX.y / d0), (float)(set.AxisX.z / d0),
                   (float)((camAx - c0.LightX) / d0 + 0.5));
            SetVec(SLOT_COORD0 + 1, (float)(set.AxisY.x / d0), (float)(set.AxisY.y / d0), (float)(set.AxisY.z / d0),
                   (float)((camAy - c0.LightY) / d0 + 0.5));
            SetVec(SLOT_COORD0 + 2, (float)(set.AxisZ.x / zr0), (float)(set.AxisZ.y / zr0), (float)(set.AxisZ.z / zr0),
                   (float)((camAz - c0.LightZMin) / zr0));

            // ── 캐스케이드별 값 ──
            for (int k = 0; k < ShadowSettings.MaxCascades; k++)
            {
                if (k < count)
                {
                    ShadowCascade c = set.Cascades[k];
                    Vertex3f scale = c.CoordScale, offset = c.CoordOffset;
                    SetVec(SLOT_SCALE + k, scale.x, scale.y, scale.z, 0f);
                    SetVec(SLOT_OFFSET + k, offset.x, offset.y, offset.z, 0f);

                    Vertex4f plane = c.BlendPlane;
                    SetVec(SLOT_BLEND + k, plane.x, plane.y, plane.z, plane.w);

                    _data[SLOT_TEXEL * 4 + k] = set.Cascades[k].TexelSize;
                    _data[SLOT_ZRANGE * 4 + k] = set.Cascades[k].ZRange;
                }
                else
                {
                    SetVec(SLOT_SCALE + k, 1f, 1f, 1f, 0f);
                    _data[SLOT_TEXEL * 4 + k] = 1f;
                    _data[SLOT_ZRANGE * 4 + k] = 1f;
                }
            }

            // ── 전역 값 ──
            float far = set.Cascades[count - 1].Far;
            SetVec(SLOT_PARAMS0, 1f, count, far * FAR_FADE_START, far);
            SetVec(SLOT_PARAMS1, settings.NormalOffsetTexels, settings.DepthBiasTexels, 1f / settings.Resolution, 0f);
        }

        private static double Dot(Vertex3f a, Vertex3f b)
            => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

        private void SetVec(int slot, float x, float y, float z, float w)
        {
            int i = slot * 4;
            _data[i] = x;
            _data[i + 1] = y;
            _data[i + 2] = z;
            _data[i + 3] = w;
        }

        public void Dispose()
        {
            if (_handle != 0)
            {
                Gl.DeleteBuffers(_handle);
                _handle = 0;
            }
        }
    }
}
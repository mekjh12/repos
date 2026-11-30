using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 한 프레임의 캐스케이드 전체 결과. 
    /// <see cref="ShadowCascadeCalculator"/> 가 소유하며 매 프레임 갱신한다.
    /// </summary>
    public sealed class ShadowCascadeSet
    {
        /// <summary>이번 프레임에 유효한 캐스케이드 수 (<see cref="Cascades"/> 의 앞 Count 개).</summary>
        public int Count { get; internal set; }

        /// <summary>그림자를 그릴 수 있는 상태인지. false 면 이번 프레임은 그림자를 건너뛴다.</summary>
        // 태양이 너무 낮을 때 등
        public bool Enabled { get; internal set; }

        /// <summary> 캐스케이드 배열. <see cref="Count"/> 개만 유효하다.</summary>
        public ShadowCascade[] Cascades { get; }

        /// <summary>광원 공간 x 축 (월드 기준 단위벡터).</summary>
        public Vertex3f AxisX { get; internal set; }

        /// <summary>광원 공간 y 축.</summary>
        public Vertex3f AxisY { get; internal set; }

        /// <summary>광원 공간 z 축 = 빛이 나아가는 방향 (태양 → 장면).</summary>
        public Vertex3f AxisZ { get; internal set; }

        /// <summary>계산에 쓴 카메라 위치 (월드). 카메라 상대 좌표 변환의 기준.</summary>
        public Vertex3f CameraPosition { get; internal set; }

        public ShadowCascadeSet()
        {
            // 캐스케이드 MaxCascades 개를 번호(Index)와 함께 미리 만들어 둔다.
            // 생성 시 한 번만 만들고 이후 재사용하므로 매 프레임 할당이 없다.
            Cascades = new ShadowCascade[ShadowSettings.MaxCascades];
            for (int i = 0; i < Cascades.Length; i++)
                Cascades[i] = new ShadowCascade { Index = i };
        }

        /// <summary>캐스케이드 k 의 광원 view / 직교 proj. 월드 좌표를 그대로 넣어 쓴다 (깊이 패스용).</summary>
        // 결과 좌표는 셰이더가 쓰는 섀도맵 좌표와 일치한다.
        //   x, y : ndc = 2 (광원공간 - sₖ) / dₖ,  텍스처 좌표 = ndc * 0.5 + 0.5
        //   깊이 : (광원공간 z - LightZMin) / ZRange   (정사영이라 선형, GL 기본 깊이 범위 0~1)
        // (AxisX, AxisY, AxisZ) 가 왼손계라서 view 의 y 를 -AxisY 로 두고 proj 의 bottom/top 을 뒤집어 보정했다.
        // 삼각형 감김이 바뀌므로 깊이 패스는 면 컬링을 꺼야 한다.
        public void GetLightMatrices(int k, out Matrix4x4f view, out Matrix4x4f proj)
        {
            ShadowCascade c = Cascades[k];

            // sₖ(world) = AxisX * LightX + AxisY * LightY + AxisZ * LightZMin  (double 로 합친 뒤 내린다)
            double ex = AxisX.x * c.LightX + AxisY.x * c.LightY + AxisZ.x * c.LightZMin;
            double ey = AxisX.y * c.LightX + AxisY.y * c.LightY + AxisZ.y * c.LightZMin;
            double ez = AxisX.z * c.LightX + AxisY.z * c.LightY + AxisZ.z * c.LightZMin;
            var eye = new Vertex3f((float)ex, (float)ey, (float)ez);

            view = Matrix4x4f.LookAt(eye, eye + AxisZ, -AxisY);

            float h = c.Diameter * 0.5f;
            proj = Matrix4x4f.Ortho(-h, h, h, -h, 0f, c.ZRange);
        }

        /// <summary>캐스케이드 k 의 컬링 평면 6개 (월드). xyz = 안쪽 법선, w = 오프셋.</summary>
        // 안쪽 조건: dot(n, p) + w ≥ 0
        // 순서: 0,1 = x 의 min/max,  2,3 = y 의 min/max,  4 = z near (태양 쪽),  5 = z far
        // 태양 쪽(near) 평면은 사실상 열어 둔다 (LightZMin - 100000). 상자 앞의 산이 만드는 그림자를 놓치지 않기 위해서다.
        // 지형 TCS 의 셀 컬링은 광원 near 평면을 그대로 쓰므로 CasterExtension 으로 near 를 충분히 당겨야 한다.
        public void GetCullPlanes(int k, Vertex4f[] planes)
        {
            ShadowCascade c = Cascades[k];
            double h = c.Diameter * 0.5;
            Vertex3f ax = AxisX, ay = AxisY, az = AxisZ;

            planes[0] = new Vertex4f(ax.x, ax.y, ax.z, (float)(-(c.LightX - h)));
            planes[1] = new Vertex4f(-ax.x, -ax.y, -ax.z, (float)(c.LightX + h));
            planes[2] = new Vertex4f(ay.x, ay.y, ay.z, (float)(-(c.LightY - h)));
            planes[3] = new Vertex4f(-ay.x, -ay.y, -ay.z, (float)(c.LightY + h));
            planes[4] = new Vertex4f(az.x, az.y, az.z, (float)(-(c.LightZMin - 100000.0)));
            planes[5] = new Vertex4f(-az.x, -az.y, -az.z, (float)(c.LightZMin + c.ZRange));
        }

        /// <summary>캐스케이드 0 의 섀도맵 좌표를 캐스케이드 k 의 좌표로 바꾸는 스케일·오프셋 (식 8.83). k = 0 이면 항등.</summary>
        // 셰이더: coordₖ = coord₀ * scale + offset
        //   scale.xy  = d₀ / dₖ
        //   scale.z   = zr₀ / zrₖ
        //   offset.xy = (s₀ - sₖ) / dₖ - d₀ / (2 dₖ) + 0.5     (x, y 각각)
        //   offset.z  = (z_min₀ - z_minₖ) / zrₖ
        // 유도: coordₖ = (X - sₖ) / dₖ + 0.5 에 X = (coord₀ - 0.5) d₀ + s₀ 를 대입.
        public void GetScaleOffset(int k, out Vertex3f scale, out Vertex3f offset)
        {
            if (k == 0)
            {
                scale = new Vertex3f(1f, 1f, 1f);
                offset = new Vertex3f(0f, 0f, 0f);
                return;
            }

            ShadowCascade c0 = Cascades[0];
            ShadowCascade ck = Cascades[k];
            double d0 = c0.Diameter, dk = ck.Diameter;
            double zr0 = c0.ZRange, zrk = ck.ZRange;

            scale = new Vertex3f(
                (float)(d0 / dk),
                (float)(d0 / dk),
                (float)(zr0 / zrk));

            offset = new Vertex3f(
                (float)((c0.LightX - ck.LightX) / dk - d0 / (2.0 * dk) + 0.5),
                (float)((c0.LightY - ck.LightY) / dk - d0 / (2.0 * dk) + 0.5),
                (float)((c0.LightZMin - ck.LightZMin) / zrk));
        }
    }
}
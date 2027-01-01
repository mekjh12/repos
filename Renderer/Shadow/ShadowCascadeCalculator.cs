using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// 카메라 절두체를 시선 방향으로 나누어 캐스케이드별 직교 투영 상자를 만든다.
    /// 입력 광선 방향은 "빛이 나아가는 방향"(태양 → 장면) 이다.
    /// </summary>
    // Foundations of Game Engine Development Vol.2, 8.3.3 (식 8.62 ~ 8.83) 를 따른다.
    //
    // 처리 순서 (캐스케이드마다)
    //  1. 절두체 조각의 8꼭짓점을 구한다 (8.63, 8.64).
    //  2. 광원 공간으로 변환해 최소 상자를 구한다 (8.65).
    //  3. 상자 한 변 dₖ 를 카메라 방향과 무관한 상수로 고정한다 (8.71: 대각선 길이를 올림).
    //  4. 텍셀 크기 Tₖ = dₖ / n 의 정수배로 섀도맵 카메라 위치를 스냅한다 (8.73).
    //  5. 겹침 구간 블렌딩용 평면을 만든다 (8.75).
    //  6. 깊이 패스용 광원 view / proj 와 컬링 평면 6개를 만든다.
    //  7. (모든 캐스케이드를 채운 뒤) 캐스케이드 0 좌표를 각 캐스케이드 좌표로 바꾸는 스케일·오프셋을 만든다 (8.83).
    //
    // 섀도맵 다시 쓰기 (ShadowSettings.HoldFrames)
    //  - 먼 캐스케이드는 상자를 조금 넓게 맞춰 두고, 보이는 범위가 그 안에 있는 동안 상자를 옮기지 않는다 -> 3, 4, 6번을 건너뛴다.
    //  - 상자는 월드에 고정된 것이라 카메라가 움직여도 그려 둔 그림자가 그대로 맞는다.
    //  - 모든 캐스케이드가 같은 광원 축을 써야 하므로(8.83), 해가 SunHoldDegrees 넘게 움직이면 모두 다시 맞춘다.
    //
    // 해가 움직일 때의 텍셀 격자 (하루의 흐름)
    //  - 4번의 격자를 월드 원점에 맞추면, 광원 축이 조금만 돌아도 몇천 m 떨어진 카메라 둘레의 격자는 몇 m 씩 밀린다.
    //    해가 움직일 때마다 그림자의 둘레가 텍셀의 다른 자리에서 잘려 한꺼번에 깜빡인다.
    //  - 그래서 축이 돈 만큼 격자도 카메라를 중심으로 돌린다 (_gridX, _gridY). 카메라 둘레의 격자는 거의 그대로 남는다.
    //
    // 내부 계산은 모두 double 이고 결과만 float 로 내린다.
    // 결과 객체를 재사용하므로 매 프레임 할당이 없고, 스레드 안전하지 않다.
    public sealed class ShadowCascadeCalculator
    {
        private readonly ShadowSettings _settings;
        private readonly ShadowCascadeSet _result = new ShadowCascadeSet();

        // 근평면 꼭짓점의 (x, y) 부호. v0 과 v2 가 대각 방향이라 v0–v6 이 절두체 조각의 내부 대각선이 된다.
        private static readonly double[] SignX = { +1, -1, -1, +1 };
        private static readonly double[] SignY = { +1, +1, -1, -1 };

        // 캐스케이드 구간 [aₖ, bₖ] 재사용 버퍼.
        private readonly double[] _near = new double[ShadowSettings.MaxCascades];
        private readonly double[] _far = new double[ShadowSettings.MaxCascades];

        // 카메라 공간 꼭짓점 (0~3 = 근평면, 4~7 = 원평면) 재사용 버퍼.
        private readonly double[] _vx = new double[8];
        private readonly double[] _vy = new double[8];
        private readonly double[] _vz = new double[8];

        private Vertex3f _light;            // 지금 쓰는 빛의 방향. 해가 조금 움직이는 동안은 그대로 둔다
        private readonly double[] _gridAxes = new double[6];    // 격자를 마지막으로 옮길 때의 광원 축 X, Y
        private double _gridX;              // 텍셀 격자를 광원 공간에서 옆으로 민 거리 X (m)
        private double _gridY;              // 텍셀 격자를 광원 공간에서 옆으로 민 거리 Y (m)
        private bool _hasGrid;              // _gridAxes 를 채웠는가
        private bool _isValid;              // 맞춰 둔 상자를 다시 써도 되는가. 껐다 켜거나 처음이면 아니다

        public ShadowCascadeSet Result => _result;
        public ShadowSettings Settings => _settings;
        public void Disable()
        {
            _result.Enabled = false;
            _isValid = false;
        }

        /// <summary>다음 Update 에서 모든 캐스케이드를 다시 맞추고 다시 그리게 한다.</summary>
        public void Invalidate() => _isValid = false;

        public ShadowCascadeCalculator(ShadowSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _settings.Validate();
            BuildRanges();
        }

        /// <summary>설정의 Splits / Overlap 을 바꾼 뒤 호출해 구간을 다시 만든다.</summary>
        public void Rebuild()
        {
            _settings.Validate();
            BuildRanges();
            _isValid = false;
        }

        // 캐스케이드 c 의 광원 view / 직교 proj. 월드 좌표를 그대로 넣어 쓴다 (깊이 패스용).
        // 결과 좌표는 셰이더가 쓰는 섀도맵 좌표와 일치한다.
        //   x, y : ndc = 2 (광원공간 - sₖ) / dₖ,  텍스처 좌표 = ndc * 0.5 + 0.5
        //   깊이 : (광원공간 z - LightZMin) / ZRange   (정사영이라 선형, GL 기본 깊이 범위 0~1)
        // (AxisX, AxisY, AxisZ) 가 왼손계라서 view 의 y 를 -AxisY 로 두고 proj 의 bottom/top 을 뒤집어 보정했다.
        private static void BuildLightTransform(ShadowCascadeSet set, ShadowCascade c)
        {
            Vertex3f ax = set.AxisX, ay = set.AxisY, az = set.AxisZ;

            // view 의 세 행 = AxisX, -AxisY, -AxisZ.  섀도맵 카메라가 sₖ 에 있으므로 이동은 (-LightX, LightY, LightZMin) 이다.
            // LookAt(eye, eye + az) 로 만들지 않는다. 좌표가 몇천 m 이면 eye + az 가 float 로 반올림되어 방향이 틀어지고,
            // 카메라가 1 km 뒤에 있어서 그림자가 최대 약 30 cm 옆으로 어긋난다.
            c.LightView = new Matrix4x4f(
                ax.x, -ay.x, -az.x, 0f,
                ax.y, -ay.y, -az.y, 0f,
                ax.z, -ay.z, -az.z, 0f,
                (float)-c.LightX, (float)c.LightY, (float)c.LightZMin, 1f);

            float h = c.Diameter * 0.5f;
            c.LightProj = Matrix4x4f.Ortho(-h, h, h, -h, 0f, c.ZRange);
        }

        // 캐스케이드 c 의 컬링 평면 6개 (월드).
        // 태양 쪽(near) 평면은 사실상 열어 둔다 (LightZMin - 100000). 상자 앞의 산이 만드는 그림자를 놓치지 않기 위해서다.
        // 지형 TCS 의 셀 컬링은 광원 near 평면을 그대로 쓰므로 CasterExtension 으로 near 를 충분히 당겨야 한다.
        private static void BuildCullPlanes(ShadowCascadeSet set, ShadowCascade c)
        {
            Vertex3f ax = set.AxisX, ay = set.AxisY, az = set.AxisZ;
            double h = c.Diameter * 0.5;
            Vertex4f[] planes = c.CullPlanes;

            planes[0] = new Vertex4f(ax.x, ax.y, ax.z, (float)(-(c.LightX - h)));
            planes[1] = new Vertex4f(-ax.x, -ax.y, -ax.z, (float)(c.LightX + h));
            planes[2] = new Vertex4f(ay.x, ay.y, ay.z, (float)(-(c.LightY - h)));
            planes[3] = new Vertex4f(-ay.x, -ay.y, -ay.z, (float)(c.LightY + h));
            planes[4] = new Vertex4f(az.x, az.y, az.z, (float)(-(c.LightZMin - 100000.0)));
            planes[5] = new Vertex4f(-az.x, -az.y, -az.z, (float)(c.LightZMin + c.ZRange));
        }

        // 캐스케이드 0 의 섀도맵 좌표를 캐스케이드 k 의 좌표로 바꾸는 스케일·오프셋 (식 8.83).
        //   coordₖ = coord₀ * scale + offset
        //   scale.xy  = d₀ / dₖ
        //   scale.z   = zr₀ / zrₖ
        //   offset.xy = (s₀ - sₖ) / dₖ - d₀ / (2 dₖ) + 0.5     (x, y 각각)
        //   offset.z  = (z_min₀ - z_minₖ) / zrₖ
        // 유도: coordₖ = (X - sₖ) / dₖ + 0.5 에 X = (coord₀ - 0.5) d₀ + s₀ 를 대입.
        private static void BuildCoordTransform(ShadowCascadeSet set)
        {
            ShadowCascade c0 = set.Cascades[0];
            c0.CoordScale = new Vertex3f(1f, 1f, 1f);
            c0.CoordOffset = new Vertex3f(0f, 0f, 0f);

            double d0 = c0.Diameter, zr0 = c0.ZRange;
            for (int k = 1; k < set.Count; k++)
            {
                ShadowCascade ck = set.Cascades[k];
                double dk = ck.Diameter, zrk = ck.ZRange;

                ck.CoordScale = new Vertex3f(
                    (float)(d0 / dk),
                    (float)(d0 / dk),
                    (float)(zr0 / zrk));

                ck.CoordOffset = new Vertex3f(
                    (float)((c0.LightX - ck.LightX) / dk - d0 / (2.0 * dk) + 0.5),
                    (float)((c0.LightY - ck.LightY) / dk - d0 / (2.0 * dk) + 0.5),
                    (float)((c0.LightZMin - ck.LightZMin) / zrk));
            }
        }

        private void BuildRanges()
        {
            float[] splits = _settings.Splits;
            double overlap = _settings.Overlap;

            for (int k = 0; k < splits.Length; k++)
            {
                double prevFar = k > 0 ? splits[k - 1] : 0.0;
                double prevPrevFar = k > 1 ? splits[k - 2] : 0.0;

                // bₖ = Splits[k]
                // a₀ = 0,  aₖ = bₖ₋₁ - Overlap * (bₖ₋₁ - bₖ₋₂)
                // aₖ > bₖ₋₂ 이므로 한 점에서 최대 2개 캐스케이드만 겹친다.
                _far[k] = splits[k];
                _near[k] = k == 0 ? 0.0 : prevFar - overlap * (prevFar - prevPrevFar);
            }
        }

        /// <summary>캐스케이드를 다시 계산한다. 그림자를 그릴 수 있으면 true (<see cref="Result"/> 의 Enabled 와 같다).</summary>
        /// <param name="camera">카메라 정보 (월드, Z-up)</param>
        /// <param name="lightRayDirection">빛이 나아가는 방향 (태양 → 장면). 정규화되어 있지 않아도 된다.</param>
        public bool Update(in CameraFrustum camera, Vertex3f lightRayDirection)
        {
            ShadowCascadeSet set = _result;
            set.Count = _settings.CascadeCount;
            set.Enabled = false;

            // 해가 조금 움직이는 동안은 전의 방향을 쓴다
            bool isLightHeld = _isValid && GetDistance(lightRayDirection, _light) <= Math.Sin(_settings.SunHoldDegrees * Math.PI / 180.0);
            if (isLightHeld) lightRayDirection = _light;
            else _light = lightRayDirection;
            _isValid = false;       // 끝까지 가면 다시 켠다
            bool wasRefitted = false;       // 먼 캐스케이드 가운데 이번 프레임에 다시 맞춘 것이 있는가

            // ── 광원 공간 축 ──────────────────────────────────────
            double zx = lightRayDirection.x, zy = lightRayDirection.y, zz = lightRayDirection.z;
            double len = Math.Sqrt(zx * zx + zy * zy + zz * zz);
            if (len < 1e-9) return false;
            zx /= len; zy /= len; zz /= len;

            // 빛이 위로 향하거나(태양이 지평선 아래) 너무 낮으면 그림자를 끈다
            // 조건: Z.z > -sin(MinSunElevation)
            double minSin = Math.Sin(_settings.MinSunElevationDegrees * Math.PI / 180.0);
            if (zz > -minSin) return false;

            // 기준 up(Z-up). 빛이 거의 수직(|Z.z| > 0.999)이면 y 축을 쓴다.
            double rx = 0, ry = 0, rz = 1;
            if (Math.Abs(zz) > 0.999) { rx = 0; ry = 1; rz = 0; }

            // X = normalize(ref × Z),  Y = Z × X  →  X × Y = Z (오른손 좌표계)
            double xx = ry * zz - rz * zy;
            double xy = rz * zx - rx * zz;
            double xz = rx * zy - ry * zx;
            double xl = Math.Sqrt(xx * xx + xy * xy + xz * xz);
            xx /= xl; xy /= xl; xz /= xl;

            double yx = zy * xz - zz * xy;
            double yy = zz * xx - zx * xz;
            double yz = zx * xy - zy * xx;

            set.AxisX = new Vertex3f((float)xx, (float)xy, (float)xz);
            set.AxisY = new Vertex3f((float)yx, (float)yy, (float)yz);
            set.AxisZ = new Vertex3f((float)zx, (float)zy, (float)zz);
            set.CameraPosition = camera.Position;

            // ── 카메라 기저 ──────────────────────────────────────
            double cx = camera.Position.x, cy = camera.Position.y, cz = camera.Position.z;
            double rtx = camera.Right.x, rty = camera.Right.y, rtz = camera.Right.z;
            double upx = camera.Up.x, upy = camera.Up.y, upz = camera.Up.z;
            double fx = camera.Forward.x, fy = camera.Forward.y, fz = camera.Forward.z;

            TurnGrid(xx, xy, xz, yx, yy, yz, cx, cy, cz);

            // 거리 1 에서 절반 너비 = s / g,  절반 높이 = 1 / g   (s = Aspect, g = FocalLength)
            double halfW = camera.Aspect / camera.FocalLength;
            double halfH = 1.0 / camera.FocalLength;

            // 여유 텍셀만큼 상자를 키우는 배율: n / (n - 2 * border)
            int n = _settings.Resolution;
            int border = _settings.BorderTexels;
            double fit = (double)n / (n - 2.0 * border);

            for (int k = 0; k < set.Count; k++)
            {
                double a = _near[k], b = _far[k];

                // 1) 카메라 공간 꼭짓점 (8.63, 8.64): (±u·s/g, ±u/g, u),  u = aₖ 또는 bₖ
                for (int i = 0; i < 4; i++)
                {
                    _vx[i] = SignX[i] * a * halfW; _vy[i] = SignY[i] * a * halfH; _vz[i] = a;
                    _vx[4 + i] = SignX[i] * b * halfW; _vy[4 + i] = SignY[i] * b * halfH; _vz[4 + i] = b;
                }

                // 3) 상자 한 변 dₖ (8.71)
                //    dₖ = ceil( max(|v₀v₆|, |v₄v₆|) * n / (n - 2 * border) )
                //    카메라 공간 위치로 계산해야 카메라가 움직여도 값이 변하지 않는다.
                //    정수여야 Tₖ = dₖ / n 이 float 로 정확하다 (n 은 2의 거듭제곱).
                //    섀도맵을 다시 쓰는 캐스케이드는 카메라가 움직일 여유만큼 더 넓힌다.
                int holdFrames = k < _settings.HoldFrames.Length ? _settings.HoldFrames[k] : 1;
                double margin = k < _settings.HoldMargins.Length ? _settings.HoldMargins[k] : 0.0;
                double diag = Math.Max(Dist(0, 6), Dist(4, 6));
                double d = Math.Ceiling(diag * (1.0 + margin) * fit);
                double texel = d / n;

                // 2) 광원 공간 최소 상자 (8.65)
                double xmin = double.MaxValue, xmax = double.MinValue;
                double ymin = double.MaxValue, ymax = double.MinValue;
                double zmin = double.MaxValue, zmax = double.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    double wx = cx + rtx * _vx[i] + upx * _vy[i] + fx * _vz[i];
                    double wy = cy + rty * _vx[i] + upy * _vy[i] + fy * _vz[i];
                    double wz = cz + rtz * _vx[i] + upz * _vy[i] + fz * _vz[i];

                    double lx = xx * wx + xy * wy + xz * wz;
                    double ly = yx * wx + yy * wy + yz * wz;
                    double lz = zx * wx + zy * wy + zz * wz;

                    if (lx < xmin) xmin = lx; if (lx > xmax) xmax = lx;
                    if (ly < ymin) ymin = ly; if (ly > ymax) ymax = ly;
                    if (lz < zmin) zmin = lz; if (lz > zmax) zmax = lz;
                }

                // 그려 둔 섀도맵을 다시 쓸 수 있는가: 같은 방향의 빛이고, 지금 보이는 범위가 맞춰 둔 상자 안에 있다
                ShadowCascade c = set.Cascades[k];
                bool canHold = isLightHeld && holdFrames > 1 && c.Diameter == (float)d && IsInside(c, border * texel, xmin, xmax, ymin, ymax, zmin, zmax);
                bool isOld = c.Age + 1 >= holdFrames;
                bool isHeld = canHold && (!isOld || wasRefitted);       // 오래됐을 뿐이면 한 프레임에 하나씩 다시 그린다
                c.Age = isHeld ? c.Age + 1 : 0;
                if (!isHeld)
                {
                    c.IsRenderNeeded = true;
                    if (holdFrames > 1) wasRefitted = true;
                }

                // 4) 텍셀 격자에 스냅 (8.73). z 는 스냅하지 않는다.
                //    sx = floor(((xmax + xmin) / 2 - g) / Tₖ) * Tₖ + g,  sy 도 같은 식.  g = 격자를 민 거리 (_gridX, _gridY)
                //    g 도 1 / n m 의 배수로 맞춘다. 그래야 sx 가 float 로 정확하다.
                //    sz = zmin - CasterExtension  (절두체 밖 캐스터를 위해 태양 쪽으로 늘림)
                //    ZRange = max(zmax - sz, 1e-3)
                double gridX = Math.Round(_gridX * n) / n, gridY = Math.Round(_gridY * n) / n;
                double sx = Math.Floor(((xmax + xmin) * 0.5 - gridX) / texel) * texel + gridX;
                double sy = Math.Floor(((ymax + ymin) * 0.5 - gridY) / texel) * texel + gridY;
                double spare = diag * margin * 0.5;     // 깊이 쪽의 여유. 옆으로 넓힌 만큼이다
                double sz = zmin - spare - _settings.CasterExtension;
                double zRange = Math.Max(zmax + spare - sz, 1e-3);
                if (isHeld)
                {
                    sx = c.LightX;
                    sy = c.LightY;
                    sz = c.LightZMin;
                    zRange = c.ZRange;
                }

                // sₖ 월드 위치(광원 공간 → 월드)에서 카메라를 뺀다
                // o = X * sx + Y * sy + Z * sz - camera
                double ox = xx * sx + yx * sy + zx * sz - cx;
                double oy = xy * sx + yy * sy + zy * sz - cy;
                double oz = xz * sx + yz * sy + zz * sz - cz;

                // 5) 블렌드 평면 (8.75), 카메라 상대 위치용
                //    f = [F | -aₖ] / (bₖ₋₁ - aₖ),  F = 카메라 앞 방향
                //    uₖ = dot(f.xyz, p_rel) + f.w = (시선 깊이 - aₖ) / (bₖ₋₁ - aₖ)
                Vertex4f plane = new Vertex4f(0f, 0f, 0f, 0f);
                if (k > 0)
                {
                    double inv = 1.0 / (_far[k - 1] - a);
                    plane = new Vertex4f((float)(fx * inv), (float)(fy * inv), (float)(fz * inv), (float)(-a * inv));
                }

                c.Index = k;
                c.Near = (float)a;
                c.Far = (float)b;
                c.Diameter = (float)d;
                c.TexelSize = (float)texel;
                c.ZRange = (float)zRange;
                c.LightX = sx;
                c.LightY = sy;
                c.LightZMin = sz;
                c.OriginFromCamera = new Vertex3f((float)ox, (float)oy, (float)oz);
                c.BlendPlane = plane;

                if (isHeld) continue;

                BuildLightTransform(set, c);
                BuildCullPlanes(set, c);
            }

            // 7) 캐스케이드 0 의 값이 필요하므로 루프가 끝난 뒤에 만든다.
            BuildCoordTransform(set);

            set.Enabled = true;
            _isValid = true;
            return true;

            double Dist(int i, int j)
            {
                double dx = _vx[i] - _vx[j], dy = _vy[i] - _vy[j], dz = _vz[i] - _vz[j];
                return Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
        }

        /// <summary>광원 축이 돌았으면 텍셀 격자도 카메라(cx, cy, cz)를 중심으로 함께 돌린다. 축이 그대로이면 바뀌는 것이 없다.</summary>
        private void TurnGrid(double xx, double xy, double xz, double yx, double yy, double yz, double cx, double cy, double cz)
        {
            double[] old = _gridAxes;
            if (_hasGrid)
            {
                _gridX += (xx - old[0]) * cx + (xy - old[1]) * cy + (xz - old[2]) * cz;
                _gridY += (yx - old[3]) * cx + (yy - old[4]) * cy + (yz - old[5]) * cz;
            }
            _hasGrid = true;
            old[0] = xx; old[1] = xy; old[2] = xz;
            old[3] = yx; old[4] = yy; old[5] = yz;
        }

        /// <summary>광원 공간의 범위가 맞춰 둔 상자 안에 드는가. border = 가장자리에 남길 여유 (m)</summary>
        private static bool IsInside(ShadowCascade c, double border, double xmin, double xmax, double ymin, double ymax, double zmin, double zmax)
        {
            double half = c.Diameter * 0.5 - border;
            return xmin >= c.LightX - half && xmax <= c.LightX + half
                && ymin >= c.LightY - half && ymax <= c.LightY + half
                && zmin >= c.LightZMin && zmax <= c.LightZMin + c.ZRange;
        }

        private static double GetDistance(Vertex3f a, Vertex3f b)
        {
            double x = (double)a.x - b.x, y = (double)a.y - b.y, z = (double)a.z - b.z;
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
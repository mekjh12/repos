using Common;
using OpenGL;
using Renderer;
using System;

namespace Light
{
    /// <summary>
    /// 대기 산란 모델에서 지면 조명 값(태양 투과율, 하늘 앰비언트)을 뽑는다.
    ///
    /// SkyLut.comp 의 ComputeAtmosphereHDR 과 같은 단일 산란 수식을 CPU 로 옮긴 것이라,
    /// 하늘과 지면이 같은 대기 상수(<see cref="AtmosphereData"/>)에서 나온다.
    /// 태양 고도가 바뀔 때만 호출하므로 (한 번에 약 1,500 샘플) 프레임 비용은 거의 없다.
    ///
    /// ※ SkyLut.comp 의 수식(특히 atmo_scale_n 다항식, SAMPLES)을 바꾸면 여기도 같이 고친다.
    /// 복사휘도 단위는 LUT 와 같다: 지면 반사 = 알베도 / π × ESun × 투과율 × cosθ.
    /// </summary>
    public sealed class AtmosphereLighting
    {
        // ── 적분 설정 ────────────────────────────────────────
        private const int SAMPLES = 16;           // SkyLut.comp 의 SAMPLES 와 같다
        private const int AMBIENT_THETA = 8;      // 앰비언트 적분: 천정각 분할 수
        private const int AMBIENT_PHI = 12;       // 방위각 분할 수 (태양 기준 0~π, 좌우 대칭이라 반쪽만)

        // 앰비언트용 미 위상함수 비대칭 계수. 하늘 렌더의 g=-0.99 는 태양 근처에서 너무 뾰족해서
        // 거친 적분에서는 태양이 움직일 때 값이 깜빡인다. 완만한 값으로 후광 에너지만 가져온다.
        private const double AMBIENT_MIE_G = -0.76;

        private readonly double[] _invWl = new double[3];
        private readonly double _inner;
        private readonly double _outer;
        private readonly double _kr4PI;
        private readonly double _km4PI;
        private readonly double _krESun;
        private readonly double _kmESun;
        private readonly double _scaleDepth;
        private readonly double _eSun;

        // 샘플 버퍼 (할당 없이 재사용)
        private readonly double[] _front = new double[3];
        private readonly double[] _rgb = new double[3];

        /// <summary>태양 복사조도 ESun (AtmosphereData 의 KrESun / Kr).</summary>
        public double ESun { get { return _eSun; } }

        /// <summary>대기 상수에 들어 있는 기준 노출.</summary>
        public float BaseExposure { get; private set; }

        public AtmosphereLighting(AtmosphereData d)
        {
            _invWl[0] = d.InvWavelength.x;
            _invWl[1] = d.InvWavelength.y;
            _invWl[2] = d.InvWavelength.z;
            _inner = d.InnerRadius;
            _outer = d.OuterRadius;
            _kr4PI = d.Kr4PI;
            _km4PI = d.Km4PI;
            _krESun = d.KrESun;
            _kmESun = d.KmESun;
            _scaleDepth = d.ScaleDepth;

            // KrESun = Kr * ESun, Kr4PI = Kr * 4π  →  ESun = KrESun * 4π / Kr4PI
            _eSun = d.Kr4PI > 0f ? d.KrESun * 4.0 * Math.PI / d.Kr4PI : 15.0;
            BaseExposure = d.Exposure;
        }

        // ════════════════════════════════════════════════════
        //  태양 투과율
        // ════════════════════════════════════════════════════

        /// <summary>
        /// 카메라 높이에서 본 태양빛의 투과율 (RGB, 0~1).
        /// 태양이 지평선 아래면 0° 값으로 고정한다 (가려지는 것은 호출 측의 페이드가 맡는다).
        /// </summary>
        /// <param name="elevationDeg">태양 고도 (도)</param>
        /// <param name="altitude">카메라 고도 (m, 지표 기준)</param>
        /// <param name="t">출력 RGB (길이 3)</param>
        public void SunTransmittance(double elevationDeg, double altitude, double[] t)
        {
            double sinE = Math.Sin(Math.Max(elevationDeg, 0.0) * Math.PI / 180.0);

            double invInner = 1.0 / _inner;
            double camH = 1.0 + Math.Max(altitude, 1.0) * invInner;
            double nScale = 1.0 / (_outer * invInner - 1.0);
            double nScaleOverSD = nScale / _scaleDepth;

            double depth = Clamp(Math.Exp(Clamp(nScaleOverSD * (1.0 - camH), -20.0, 20.0)), 0.0, 1.0);
            double tau = depth * ScaleN(sinE, _scaleDepth);

            for (int c = 0; c < 3; c++)
                t[c] = Math.Exp(-tau * (_invWl[c] * _kr4PI + _km4PI));
        }

        // ════════════════════════════════════════════════════
        //  하늘 앰비언트
        // ════════════════════════════════════════════════════

        /// <summary>
        /// 위를 향한 면이 받는 하늘빛 = 윗 반구 복사휘도의 코사인 가중 평균 (= E_sky / π).
        /// 알베도를 곱하면 그대로 반사 복사휘도가 된다. 태양 방위와 무관하고 고도에만 의존한다.
        /// </summary>
        /// <param name="elevationDeg">태양 고도 (도)</param>
        /// <param name="altitude">카메라 고도 (m, 지표 기준)</param>
        /// <param name="result">출력 RGB (길이 3)</param>
        public void SkyAmbient(double elevationDeg, double altitude, double[] result)
        {
            double e = elevationDeg * Math.PI / 180.0;
            double sx = Math.Cos(e);
            double sy = 0.0;
            double sz = Math.Sin(e);

            double a0 = 0.0, a1 = 0.0, a2 = 0.0, wsum = 0.0;

            for (int i = 0; i < AMBIENT_THETA; i++)
            {
                double theta = (i + 0.5) / AMBIENT_THETA * (Math.PI * 0.5);   // 천정각
                double el = Math.PI * 0.5 - theta;
                double cosEl = Math.Cos(el);
                double sinEl = Math.Sin(el);
                double wTheta = Math.Cos(theta) * Math.Sin(theta);            // 코사인 가중 × 입체각

                for (int j = 0; j < AMBIENT_PHI; j++)
                {
                    double phi = (j + 0.5) / AMBIENT_PHI * Math.PI;           // 태양 기준 방위각
                    SkyRadiance(cosEl * Math.Cos(phi), cosEl * Math.Sin(phi), sinEl,
                                sx, sy, sz, altitude, AMBIENT_MIE_G, _rgb);

                    a0 += _rgb[0] * wTheta;
                    a1 += _rgb[1] * wTheta;
                    a2 += _rgb[2] * wTheta;
                    wsum += wTheta;
                }
            }

            result[0] = a0 / wsum;
            result[1] = a1 / wsum;
            result[2] = a2 / wsum;
        }

        // ════════════════════════════════════════════════════
        //  단일 산란 (SkyLut.comp ComputeAtmosphereHDR 과 같은 수식)
        // ════════════════════════════════════════════════════

        /// <summary>
        /// 시선 방향 (rx, ry, rz) 의 하늘 복사휘도 (선형 HDR). 방향과 태양은 정규화된 월드 벡터 (Z-up).
        /// 카메라는 (0, 0, 1 + 고도/지구반지름) 에 있다고 본다.
        /// </summary>
        private void SkyRadiance(double rx, double ry, double rz,
                                 double sx, double sy, double sz,
                                 double altitude, double mieG, double[] rgb)
        {
            rgb[0] = 0.0; rgb[1] = 0.0; rgb[2] = 0.0;

            double invInner = 1.0 / _inner;
            double camH = 1.0 + Math.Max(altitude, 1.0) * invInner;
            double nOuter = _outer * invInner;
            double nScale = 1.0 / (nOuter - 1.0);
            double nScaleOverSD = nScale / _scaleDepth;

            // 외곽 구와 교차 (카메라는 대기 안에 있으므로 far 쪽 교점이 광선의 끝)
            double outerNear, outerFar;
            if (!RaySphere(camH, rz, nOuter, out outerNear, out outerFar)) return;
            if (outerFar <= 0.0) return;

            double far = outerFar;

            // 지표와 교차하면 거기서 끝
            double innerNear, innerFar;
            if (RaySphere(camH, rz, 1.0, out innerNear, out innerFar) && innerNear > 0.0)
                far = Math.Min(far, innerNear);
            if (far <= 0.0) return;

            double depth = Clamp(Math.Exp(Clamp(nScaleOverSD * (1.0 - camH), -20.0, 20.0)), 0.0, 1.0);
            double startAngle = rz;                                    // dot(ray, start) / camH = rz
            double startOffset = depth * ScaleN(startAngle, _scaleDepth);

            double sampleLength = far / SAMPLES;
            double scaledLength = sampleLength * nScale;
            double stepX = rx * sampleLength;
            double stepY = ry * sampleLength;
            double stepZ = rz * sampleLength;

            double px = stepX * 0.5;
            double py = stepY * 0.5;
            double pz = camH + stepZ * 0.5;

            _front[0] = 0.0; _front[1] = 0.0; _front[2] = 0.0;

            for (int i = 0; i < SAMPLES; i++)
            {
                double h = Math.Sqrt(px * px + py * py + pz * pz);
                double sampleDepth = Clamp(Math.Exp(Clamp(nScaleOverSD * (1.0 - h), -20.0, 20.0)), 0.0, 1.0);

                double lightAngle = (sx * px + sy * py + sz * pz) / h;
                double cameraAngle = (rx * px + ry * py + rz * pz) / h;

                double scatter = startOffset
                    + sampleDepth * (ScaleN(lightAngle, _scaleDepth) - ScaleN(cameraAngle, _scaleDepth));

                double w = sampleDepth * scaledLength;
                for (int c = 0; c < 3; c++)
                {
                    double att = Math.Exp(Clamp(-scatter * (_invWl[c] * _kr4PI + _km4PI), -20.0, 0.0));
                    _front[c] += att * w;
                }

                px += stepX; py += stepY; pz += stepZ;
            }

            double fCos = -(sx * rx + sy * ry + sz * rz);              // dot(-lightDir, rayDir)
            double fCos2 = fCos * fCos;
            double rayleighPhase = 0.75 * (1.0 + fCos2);

            double g2 = mieG * mieG;
            double denom = Math.Max(0.001, 1.0 + g2 - 2.0 * mieG * fCos);
            double miePhase = 1.5 * ((1.0 - g2) / (2.0 + g2)) * (1.0 + fCos2) / (denom * Math.Sqrt(denom));

            for (int c = 0; c < 3; c++)
            {
                double rayleigh = _front[c] * (_invWl[c] * _krESun);
                double mie = _front[c] * _kmESun;
                rgb[c] = rayleighPhase * rayleigh + miePhase * mie;
            }
        }

        /// <summary>
        /// 시작점 (0, 0, originZ) 에서 방향 z 성분이 dirZ 인 광선과 원점 중심 구(반지름 radius)의 교차.
        /// 광선 방향이 단위벡터라 b = dirZ * originZ 만 필요하다. 교차하지 않으면 false.
        /// </summary>
        private static bool RaySphere(double originZ, double dirZ, double radius, out double t0, out double t1)
        {
            double b = dirZ * originZ;
            double c = originZ * originZ - radius * radius;
            double h = b * b - c;
            if (h < 0.0)
            {
                t0 = 1e10;
                t1 = -1e10;
                return false;
            }
            double s = Math.Sqrt(h);
            t0 = -b - s;
            t1 = -b + s;
            return true;
        }

        /// <summary>O'Neil 의 광학 깊이 다항식 (SkyLut.comp 의 atmo_scale_n).</summary>
        private static double ScaleN(double fCos, double scaleDepth)
        {
            double x = 1.0 - Clamp(fCos, -1.0, 1.0);
            double val = -0.00287 + x * (0.459 + x * (3.83 + x * (-6.80 + x * 5.25)));
            return scaleDepth * Math.Exp(Clamp(val, -20.0, 20.0));
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
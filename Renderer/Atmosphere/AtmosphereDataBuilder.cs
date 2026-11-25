using Common;
using OpenGL;
using System;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// 대기 산란 상수(<see cref="AtmosphereData"/>)를 만드는 빌더.
    /// 속성에 물리·연출 파라미터를 지정하고 <see cref="Build"/> 로 셰이더 UBO 용 구조체를 얻는다.
    /// 파생값(Scale, Kr4PI, G2 등)은 Build 때 계산하므로 호출자가 신경 쓸 필요가 없다.
    /// 기본값은 O'Neil 원본 파장에 지구 크기, 포화를 줄이도록 조정한 ESun / Exposure 이다.
    /// </summary>
    public sealed class AtmosphereDataBuilder
    {
        // ── 행성 ────────────────────────────────────────────────

        /// <summary>지구 반지름 (m).</summary>
        public float EarthRadius { get; set; } = 6_356_000f;

        /// <summary>
        /// 대기 두께 / 지구 반지름. 0.025 면 약 158.9km.
        /// O'Neil 다항식은 outer = inner × 1.025 를 전제로 하므로 바꾸면 산란 결과가 어긋날 수 있다.
        /// </summary>
        public float AtmosphereRatio { get; set; } = 0.025f;

        // ── 산란 ────────────────────────────────────────────────

        /// <summary>레일리 산란 상수 Kr.</summary>
        public float Kr { get; set; } = 0.0025f;

        /// <summary>미(Mie) 산란 상수 Km.</summary>
        public float Km { get; set; } = 0.0010f;

        /// <summary>태양 밝기 ESun (20 → 15: 포화 완화).</summary>
        public float ESun { get; set; } = 15.0f;

        /// <summary>대기 밀도 평균 높이 비율.</summary>
        public float ScaleDepth { get; set; } = 0.25f;

        /// <summary>미 산란 위상함수 비대칭 계수 g (-1 ~ 1).</summary>
        public float G { get; set; } = -0.990f;

        // ── 연출·품질 ───────────────────────────────────────────

        /// <summary>톤매핑 노출값 (3.0 → 2.0: 채널 포화 완화).</summary>
        public float Exposure { get; set; } = 2.0f;

        /// <summary>광선 적분 샘플 수.</summary>
        public int Samples { get; set; } = 10;

        /// <summary>RGB 파장 (μm). 기본은 O'Neil 원본 (0.650, 0.570, 0.475).</summary>
        public Vertex3f Wavelength { get; set; } = new Vertex3f(0.650f, 0.570f, 0.475f);

        /// <summary>기본값으로 만든 대기 상수.</summary>
        public static AtmosphereData CreateDefault() => new AtmosphereDataBuilder().Build();

        /// <summary>현재 속성으로 <see cref="AtmosphereData"/> 를 만든다.</summary>
        public AtmosphereData Build()
        {
            if (Samples < 1) throw new InvalidOperationException("Samples 는 1 이상이어야 합니다.");
            if (ScaleDepth <= 0f) throw new InvalidOperationException("ScaleDepth 는 0 보다 커야 합니다.");

            float innerR = EarthRadius;
            float outerR = EarthRadius + EarthRadius * AtmosphereRatio;
            float scale = 1.0f / (outerR - innerR);

            // 1/λ⁴
            var iw = new Vertex3f(
                (float)Math.Pow(1.0 / Wavelength.x, 4),
                (float)Math.Pow(1.0 / Wavelength.y, 4),
                (float)Math.Pow(1.0 / Wavelength.z, 4));

            return new AtmosphereData
            {
                InvWavelength = new Vertex4f(iw.x, iw.y, iw.z, 0f),
                EarthCenter = new Vertex4f(0f, 0f, -EarthRadius, 0f),
                InnerRadius = innerR,
                OuterRadius = outerR,
                KrESun = Kr * ESun,
                KmESun = Km * ESun,
                Kr4PI = Kr * 4f * MathF.PI,
                Km4PI = Km * 4f * MathF.PI,
                Scale = scale,
                ScaleDepth = ScaleDepth,
                ScaleOverScaleDepth = scale / ScaleDepth,
                SamplesF = Samples,
                G = G,
                G2 = G * G,
                Exposure = Exposure,
            };
        }
    }
}
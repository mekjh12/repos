using System;

namespace BillBoard
{
    /// <summary>
    /// 임포스터 굽기 설정.
    ///
    /// 아틀라스 = 수평 방향 YawCount × 수직 방향 PitchCount 개의 칸 (칸 한 변 = FrameSize px).
    ///   가로 = 수평 각도 (0° ~ 360°, 등간격, 끝은 처음과 이어짐)
    ///   세로 = 수직 각도 (PitchMinDeg ~ PitchMaxDeg, 양 끝 포함 등간격)
    ///   칸 (h, v) 의 왼쪽 아래 = (h × FrameSize, v × FrameSize)  ← GL 텍스처 좌표 (아래가 0)
    ///
    /// 칸 계산 공식은 ImpostorLayout (C#) 과 Shader/ImpostorCommon.glsl 이 같아야 한다.
    /// </summary>
    public sealed class ImpostorSettings
    {
        /// <summary>칸 한 변 [px]. 2의 거듭제곱 (밉맵이 칸 경계를 넘지 않게).</summary>
        public int FrameSize = 128;
        /// <summary>수평 방향 수 (가로 칸 수).</summary>
        public int YawCount = 16;
        /// <summary>수직 방향 수 (세로 칸 수).</summary>
        public int PitchCount = 16;
        /// <summary>가장 낮은 시선 각도 [deg]. 0 = 수평, 음수 = 아래에서 올려다봄.</summary>
        public float PitchMinDeg = -10f;
        /// <summary>가장 높은 시선 각도 [deg]. 90 미만 (LookAt 의 위쪽 벡터 Z 와 평행해지지 않게).</summary>
        public float PitchMaxDeg = 89f;
        /// <summary>슈퍼샘플 배수. 칸을 FrameSize × 이 값으로 그린 뒤 줄인다 (가장자리 계단 감소).</summary>
        public int Supersample = 2;
        /// <summary>바운딩 구 여유 비율 (칸 가장자리에 잘리지 않게).</summary>
        public float Padding = 0.02f;

        // ── 파생 값 ──────────────────────────────────────────────────
        public int AtlasWidth => FrameSize * YawCount;
        public int AtlasHeight => FrameSize * PitchCount;
        public int FrameCount => YawCount * PitchCount;
        /// <summary>굽기 FBO 한 변 [px].</summary>
        public int BakeSize => FrameSize * Supersample;
        /// <summary>밉맵 단계 수: 칸이 1px 이 될 때까지 (그 아래는 칸끼리 섞이므로 만들지 않음).</summary>
        public int MipLevels
        {
            get
            {
                int levels = 1;
                for (int s = FrameSize; s > 1; s >>= 1) levels++;
                return levels;
            }
        }

        /// <summary>나무용 기본값: 128px × 16 × 16 = 2048², 수직 -10° ~ 89°, 2배 슈퍼샘플.</summary>
        public static ImpostorSettings Tree() => new ImpostorSettings();

        /// <summary>메모리 절약형: 64px × 16 × 16 = 1024².</summary>
        public static ImpostorSettings TreeLow() => new ImpostorSettings { FrameSize = 64 };

        /// <summary>값이 올바른지 확인. 잘못되면 ArgumentException.</summary>
        public void Validate()
        {
            if (FrameSize < 8 || (FrameSize & (FrameSize - 1)) != 0)
                throw new ArgumentException($"FrameSize 는 8 이상의 2의 거듭제곱이어야 합니다: {FrameSize}");
            if (YawCount < 1 || PitchCount < 1)
                throw new ArgumentException($"YawCount/PitchCount 는 1 이상이어야 합니다: {YawCount}x{PitchCount}");
            if (PitchMinDeg <= -90f || PitchMaxDeg >= 90f || PitchMinDeg > PitchMaxDeg)
                throw new ArgumentException($"수직 각도는 -90 < 최소 ≤ 최대 < 90 이어야 합니다: {PitchMinDeg} ~ {PitchMaxDeg}");
            if (Supersample < 1 || Supersample > 4)
                throw new ArgumentException($"Supersample 은 1 ~ 4 입니다: {Supersample}");
            if (Padding < 0f)
                throw new ArgumentException($"Padding 은 0 이상입니다: {Padding}");
        }

        /// <summary>아틀라스 배치가 같은지 (캐시 재사용 판단용). 슈퍼샘플·여백까지 비교한다.</summary>
        public bool SameLayout(ImpostorSettings other)
        {
            return other != null
                && FrameSize == other.FrameSize
                && YawCount == other.YawCount
                && PitchCount == other.PitchCount
                && PitchMinDeg == other.PitchMinDeg
                && PitchMaxDeg == other.PitchMaxDeg
                && Supersample == other.Supersample
                && Padding == other.Padding;
        }

        public ImpostorSettings Clone() => (ImpostorSettings)MemberwiseClone();

        public override string ToString()
            => $"{FrameSize}px {YawCount}x{PitchCount} ({AtlasWidth}x{AtlasHeight}) " +
               $"pitch {PitchMinDeg:0.##}~{PitchMaxDeg:0.##} ss{Supersample} pad{Padding:0.###}";
    }
}

using System.IO;

namespace Foliage
{
    /// <summary>
    /// 이 장면에서 쓰는 수종 카탈로그와 숲 리소스 경로.
    /// 수종을 추가·변경하려면 이 파일만 고친다.
    /// </summary>
    public static class ForestCatalog
    {
        /// <summary>수종 카탈로그. 순서 = 카탈로그 번호.</summary>
        public static readonly ForestSpeciesEntry[] Species =
        {
            new ForestSpeciesEntry("Ginkgo_g2_s33740.ftree",
                optionsScale: 0.05f,
                scaleMin: 1.8f,
                scaleMax: 3.2f),

            new ForestSpeciesEntry("WeepingWillow_g4_s85346.ftree",
                optionsScale: 0.05f,
                scaleMin: 3.6f,
                scaleMax: 4.2f),

            new ForestSpeciesEntry("RedPine_g4_s11.ftree",
                optionsScale: 0.05f,
                scaleMin: 1.5f,
                scaleMax: 2.4f),

            new ForestSpeciesEntry("Zelkova_g4_s5.ftree",
                optionsScale: 0.05f,
                scaleMin: 2.2f,
                scaleMax: 3.2f),

            new ForestSpeciesEntry("BambooClump_g2_s1.ftree",
                optionsScale: 0.05f,
                scaleMin: 0.8f,
                scaleMax: 1.15f),

            new ForestSpeciesEntry("Persimmon_g4_s5.ftree",
                optionsScale: 0.05f,
                scaleMin: 1.0f,
                scaleMax: 1.5f),

            new ForestSpeciesEntry("Maehwa_g4_s4.ftree",
                optionsScale: 0.05f,
                scaleMin: 0.8f,
                scaleMax: 1.2f),
        };

        /// <summary>
        /// 타일 레코드 수종 번호(u8) → 카탈로그 번호. [데이터 번호] = 카탈로그 번호.
        /// 표 밖의 번호는 (번호 % 표 길이) 로 접힌다. 지금 굽기 데이터(숲)는 0~3 만 쓴다.
        /// 4 부터는 손으로 심는 나무에만 쓴다: 4 = 소나무, 5 = 느티나무, 6 = 대나무, 7 = 감나무, 8 = 매화
        /// </summary>
        public static readonly int[] DataSpeciesToCatalog = { 0, 1, 0, 1, 2, 3, 4, 5, 6 };

        /// <summary>.ftree · 텍스처가 있는 폴더 (실행 파일 폴더 기준).</summary>
        public static string FoliageDir(string exeDir) => Path.Combine(exeDir, @"Res\Foliage");

        /// <summary>임포스터 굽기 결과 폴더 (실행 파일 폴더 기준).</summary>
        public static string ImpostorDir(string exeDir) => Path.Combine(exeDir, @"Res\Impostor");
    }
}
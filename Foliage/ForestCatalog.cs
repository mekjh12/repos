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
            new ForestSpeciesEntry("KoreanPine_g3_s33740_lod2.ftree", 
                optionsScale: 0.05f, 
                scaleMin: 1.8f, 
                scaleMax: 3.2f),

            new ForestSpeciesEntry("WeepingWillow_g3_s85346_lod2.ftree", 
                optionsScale: 0.05f, 
                scaleMin: 3.6f, 
                scaleMax: 4.2f),

        };

        /// <summary>
        /// 타일 레코드 수종 번호(u8) → 카탈로그 번호. [데이터 번호] = 카탈로그 번호.
        /// 표 밖의 번호는 (번호 % 표 길이) 로 접힌다. 지금 굽기 데이터는 0~3.
        /// </summary>
        public static readonly int[] DataSpeciesToCatalog = { 0, 1, 0, 1 };

        /// <summary>.ftree · 텍스처가 있는 폴더 (실행 파일 폴더 기준).</summary>
        public static string FoliageDir(string exeDir) => Path.Combine(exeDir, @"Res\Foliage");

        /// <summary>임포스터 굽기 결과 폴더 (실행 파일 폴더 기준).</summary>
        public static string ImpostorDir(string exeDir) => Path.Combine(exeDir, @"Res\Impostor");
    }
}
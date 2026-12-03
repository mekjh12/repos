namespace Foliage
{
    /// <summary>
    /// 숲 수종 카탈로그 한 줄: .ftree 파일 + 기본 텍스처 + 크기.
    /// 텍스처는 .ftree 에 내장된 것이 있으면 그것을 쓰고, 없을 때만 여기 경로를 쓴다.
    /// </summary>
    public sealed class ForestSpeciesEntry
    {
        /// <summary>.ftree 파일 이름 (Res\Foliage 기준) 또는 전체 경로</summary>
        public readonly string FtreeFile;
        /// <summary>내장 줄기 텍스처가 없을 때 쓸 파일 (Res\Foliage 기준) 또는 전체 경로</summary>
        public readonly string BarkFile;
        /// <summary>내장 잎 텍스처가 없을 때 쓸 파일 (Res\Foliage 기준) 또는 전체 경로</summary>
        public readonly string LeafFile;
        /// <summary>TreePresets.Options 스케일 (메시 자체 크기)</summary>
        public readonly float OptionsScale;
        /// <summary>인스턴스 스케일 범위 (레코드 scale 0~255 → ScaleMin~ScaleMax)</summary>
        public readonly float ScaleMin, ScaleMax;

        public ForestSpeciesEntry(string ftreeFile, string barkFile = "", string leafFile = "",
            float optionsScale = 0.05f, float scaleMin = 0.8f, float scaleMax = 1.2f)
        {
            FtreeFile = ftreeFile;
            BarkFile = barkFile;
            LeafFile = leafFile;
            OptionsScale = optionsScale;
            ScaleMin = scaleMin;
            ScaleMax = scaleMax;
        }
    }
}
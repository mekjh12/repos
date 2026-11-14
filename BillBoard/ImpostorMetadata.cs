using System;

namespace BillBoard
{
    /// <summary>캐시 JSON. 픽셀은 PNG 두 장에 따로 저장한다.</summary>
    public sealed class ImpostorMetadata
    {
        /// <summary>형식이 바뀌면 올린다. 다르면 캐시를 버리고 다시 굽는다.</summary>
        public const int CURRENT_VERSION = 1;

        public int Version { get; set; } = CURRENT_VERSION;
        public string Key { get; set; }
        public string SourceName { get; set; }
        public DateTime GeneratedAt { get; set; }

        // ── 설정 ─────────────────────────────────────────────────────
        public int FrameSize { get; set; }
        public int YawCount { get; set; }
        public int PitchCount { get; set; }
        public float PitchMinDeg { get; set; }
        public float PitchMaxDeg { get; set; }
        public int Supersample { get; set; }
        public float Padding { get; set; }

        // ── 바운딩 구 · 크기 ─────────────────────────────────────────
        public float CenterX { get; set; }
        public float CenterY { get; set; }
        public float CenterZ { get; set; }
        public float Radius { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public static ImpostorMetadata From(ImpostorData d) => new ImpostorMetadata
        {
            Key = d.Key,
            SourceName = d.SourceName,
            GeneratedAt = DateTime.Now,
            FrameSize = d.Settings.FrameSize,
            YawCount = d.Settings.YawCount,
            PitchCount = d.Settings.PitchCount,
            PitchMinDeg = d.Settings.PitchMinDeg,
            PitchMaxDeg = d.Settings.PitchMaxDeg,
            Supersample = d.Settings.Supersample,
            Padding = d.Settings.Padding,
            CenterX = d.CenterX,
            CenterY = d.CenterY,
            CenterZ = d.CenterZ,
            Radius = d.Radius,
            Width = d.Width,
            Height = d.Height,
        };

        public ImpostorSettings ToSettings() => new ImpostorSettings
        {
            FrameSize = FrameSize,
            YawCount = YawCount,
            PitchCount = PitchCount,
            PitchMinDeg = PitchMinDeg,
            PitchMaxDeg = PitchMaxDeg,
            Supersample = Supersample,
            Padding = Padding,
        };
    }
}

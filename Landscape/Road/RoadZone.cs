using Common.Abstractions;
using System;

namespace Landscape
{
    /// <summary>
    /// # 네모 하나에 닿는 새 길과 지운 자리 (RoadZone)
    /// 존의 땅 그림과 중간 거리의 타일을 고칠 때, 숲과 바위가 길을 비울 때 읽는다. 만든 뒤에는 바뀌지 않는다
    /// </summary>
    public sealed class RoadZone : IReservedArea
    {
        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>닿는 새 길의 토막</summary>
        public RoadSegment[] Segments { get; }

        /// <summary>닿는 지운 자리</summary>
        public RoadEraser[] Erasers { get; }

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadZone(RoadSegment[] segments, RoadEraser[] erasers)
        {
            Segments = segments;
            Erasers = erasers;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>새 길 위이거나 길가에서 margin 안인가</summary>
        public bool IsNear(double worldX, double worldY, float margin)
        {
            foreach (RoadSegment segment in Segments)
            {
                double reach = segment.Half + margin;
                if (worldX < Math.Min(segment.X0, segment.X1) - reach || worldX > Math.Max(segment.X0, segment.X1) + reach) continue;
                if (worldY < Math.Min(segment.Y0, segment.Y1) - reach || worldY > Math.Max(segment.Y0, segment.Y1) + reach) continue;
                if (segment.GetDistance(worldX, worldY) < reach) return true;
            }
            return false;
        }

        /// <summary>새 길의 토막이 같으면 같은 값</summary>
        public long GetShapeHash()
        {
            unchecked
            {
                long hash = Segments.Length == 0 ? 0 : 17;
                foreach (RoadSegment segment in Segments)
                {
                    hash = hash * 31 + (long)(segment.X0 * 16.0);
                    hash = hash * 31 + (long)(segment.Y0 * 16.0);
                    hash = hash * 31 + (long)(segment.X1 * 16.0);
                    hash = hash * 31 + (long)(segment.Y1 * 16.0);
                    hash = hash * 31 + (long)(segment.Half * 16.0f);
                }
                return hash;
            }
        }
    }
}

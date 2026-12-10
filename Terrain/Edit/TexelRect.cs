using System;

namespace Terrain.Edit
{
    /// <summary>
    /// 존 텍셀 좌표 사각형 (양 끝 포함, inclusive).
    /// dirty 영역 누적, 법선 재계산 범위, 부분 업로드 범위에 쓴다.
    /// </summary>
    public struct TexelRect
    {
        // ── 멤버 ─────────────────────────────────────────────────────

        public int MinX;    // 왼쪽 텍셀 (포함)
        public int MinY;    // 위쪽 텍셀 (포함)
        public int MaxX;    // 오른쪽 텍셀 (포함)
        public int MaxY;    // 아래쪽 텍셀 (포함)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>비어 있는 사각형 (Min &gt; Max).</summary>
        public static TexelRect Empty => new TexelRect(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

        /// <summary>비어 있는지 여부.</summary>
        public bool IsEmpty => MinX > MaxX || MinY > MaxY;

        /// <summary>가로 텍셀 수. 비어 있으면 0.</summary>
        public int Width => IsEmpty ? 0 : MaxX - MinX + 1;

        /// <summary>세로 텍셀 수. 비어 있으면 0.</summary>
        public int Height => IsEmpty ? 0 : MaxY - MinY + 1;

        // ── 생성자 ───────────────────────────────────────────────────

        public TexelRect(int minX, int minY, int maxX, int maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>두 사각형을 모두 포함하는 사각형을 반환한다.</summary>
        public TexelRect Union(TexelRect other)
        {
            // 한쪽이 비어 있으면 다른 쪽을 그대로 반환 (Empty 의 극값이 결과를 오염시키지 않게)
            if (IsEmpty) return other;
            if (other.IsEmpty) return this;

            return new TexelRect(
                Math.Min(MinX, other.MinX),
                Math.Min(MinY, other.MinY),
                Math.Max(MaxX, other.MaxX),
                Math.Max(MaxY, other.MaxY));
        }

        /// <summary>사방으로 amount 텍셀 넓힌 사각형을 반환한다. 비어 있으면 그대로 반환.</summary>
        public TexelRect Expand(int amount)
        {
            if (IsEmpty) return this;

            return new TexelRect(
                MinX - amount,
                MinY - amount,
                MaxX + amount,
                MaxY + amount);
        }

        /// <summary>[0, size-1] 범위로 자른 사각형을 반환한다. 겹치는 영역이 없으면 Empty.</summary>
        public TexelRect Clamp(int size)
        {
            if (IsEmpty || size <= 0) return Empty;

            int last = size - 1;
            var r = new TexelRect(
                Math.Max(MinX, 0),
                Math.Max(MinY, 0),
                Math.Min(MaxX, last),
                Math.Min(MaxY, last));

            return r.IsEmpty ? Empty : r;
        }
    }
}
using System;
using Terrain.Edit;

namespace Terrain.Streamer
{
    /// <summary>
    /// 나무 1그루 디코드 결과. Z-up 기준 평면 좌표(WorldX, WorldY).
    /// 높이(z)는 렌더 시 지형 높이맵에서 샘플링하고, 물리는 Critical 존의 CPU 고도로 구한다.
    /// </summary>
    public struct TreeInstance
    {
        public float WorldX;
        public float WorldY;
        /// <summary>회전 (라디안, 0 ~ 2π).</summary>
        public float Yaw;
        /// <summary>정규화 스케일 (0 ~ 1). 런타임 수종 표의 min~max 로 매핑한다.</summary>
        public float Scale01;
        public byte Species;
        public byte Reserved;
    }

    /// <summary>
    /// near_{tx}_{ty}_trees 타일 1개의 나무 데이터 (CPU 보관용).
    ///
    /// ┌ 타일 포맷 (pack v2 항목 1개) ─────────────────────────────┐
    /// │ Header  8B : u16 version · u16 flags · u32 count          │
    /// │ Record  8B : u16 x · u16 y · u8 yaw · u8 scale            │
    /// │              · u8 species · u8 reserved   (× count)       │
    /// │ x,y : 타일 로컬 (남서 원점, x=동, y=북)                   │
    /// │       월드 = 타일원점 + q / 65536 × worldTileSize         │
    /// └───────────────────────────────────────────────────────────┘
    ///
    /// Records 는 헤더를 뺀 레코드 바이트를 그대로 보관한다.
    /// 나중에 GPU 단계에서는 이 바이트를 SSBO 슬롯에 그대로 복사하면 된다.
    /// </summary>
    public sealed class TreeTile : IFadableTile
    {
        // ── 포맷 상수 ────────────────────────────────────────────────
        public const int FORMAT_VERSION = 1;
        public const int HEADER_BYTES = 8;
        public const int RECORD_BYTES = 8;
        /// <summary>GPU 슬롯 용량과 동일한 그루 수 상한.</summary>
        public const int SLOT_CAPACITY = 3072;
        /// <summary>기록의 마지막 바이트(reserved)가 이 값이면 사용자가 심은 나무이다. 원본은 0 이다.</summary>
        public const byte PLANTED = 0xA5;
        /// <summary>기록의 마지막 바이트의 위 4비트가 이 값이면 마을 만들기가 심은 나무이다. 아래 4비트는 둘레에서 숲의 나무를 숨길 거리 (m) 이다.</summary>
        public const byte GENERATED = 0xB0;
        /// <summary>마을 나무가 둘레의 숲 나무를 숨길 수 있는 가장 먼 거리 (m).</summary>
        public const int MAX_CLEARING = 15;

        private const float TWO_PI = (float)(Math.PI * 2.0);

        // ── 데이터 ───────────────────────────────────────────────────
        public readonly int Tx;
        public readonly int Ty;
        public readonly int Count;
        public readonly ushort Flags;
        /// <summary>레코드 바이트 (Count × 8). 헤더 제외.</summary>
        public readonly byte[] Records;

        private readonly float _originX;
        private readonly float _originY;
        private readonly float _qToWorld;

        public float OriginX => _originX;
        public float OriginY => _originY;

        /// <summary>충돌 색인. 스트리머가 백그라운드에서 만들어 붙인다 (없으면 null = 충돌 없음).</summary>
        public TreeCellGrid Collision { get; set; }

        /// <summary>심고 베기 전의 타일. 고친 적이 없는 타일과, 원본에 나무가 없던 타일은 null.</summary>
        public TreeTile Original { get; private set; }

        /// <summary>심은 것과 벤 것을 합쳐 만든 타일인가</summary>
        public bool IsMerged { get; private set; }

        // ── IFadableTile ─────────────────────────────────────────────
        public float BlendFactor { get; set; } = 0f;
        public float FadeSpeed { get; } = 2.0f;

        private TreeTile(int tx, int ty, int count, ushort flags, byte[] records, float worldTileSize)
        {
            Tx = tx;
            Ty = ty;
            Count = count;
            Flags = flags;
            Records = records;
            _originX = tx * worldTileSize;
            _originY = ty * worldTileSize;
            _qToWorld = worldTileSize / 65536f;
        }

        // ── 파싱 ─────────────────────────────────────────────────────

        /// <summary>
        /// pack 에서 읽은 바이트를 검증·파싱한다. 백그라운드 스레드에서 호출해도 안전하다.
        /// buf 는 ArrayPool 버퍼일 수 있으므로 필요한 부분만 새 배열로 복사한다.
        /// </summary>
        public static bool TryParse(int tx, int ty, byte[] buf, int length, float worldTileSize,
                                    out TreeTile tile, out string error)
        {
            tile = null;
            error = null;

            if (buf == null || length < HEADER_BYTES)
            {
                error = $"길이 부족 ({length}B)";
                return false;
            }

            int version = buf[0] | (buf[1] << 8);
            ushort flags = (ushort)(buf[2] | (buf[3] << 8));
            int count = buf[4] | (buf[5] << 8) | (buf[6] << 16) | (buf[7] << 24);

            if (version != FORMAT_VERSION)
            {
                error = $"지원하지 않는 버전 {version}";
                return false;
            }
            if (count < 0 || count > SLOT_CAPACITY)
            {
                error = $"그루 수 이상 {count} (상한 {SLOT_CAPACITY})";
                return false;
            }
            int expected = HEADER_BYTES + count * RECORD_BYTES;
            if (length != expected)
            {
                error = $"크기 불일치 {length}B (기대 {expected}B, count={count})";
                return false;
            }

            byte[] records = new byte[count * RECORD_BYTES];
            Buffer.BlockCopy(buf, HEADER_BYTES, records, 0, records.Length);

            tile = new TreeTile(tx, ty, count, flags, records, worldTileSize);
            return true;
        }

        // ── 합치기 ───────────────────────────────────────────────────

        /// <summary>
        /// 원본에서 벤 나무를 빼고 심은 나무를 뒤에 더한 새 타일을 만든다. 상한을 넘으면 원본의 뒤쪽 나무부터 뺀다.
        /// 마을이 심은 나무 둘레의 숲 나무도 뺀다 (GENERATED 의 거리). 같은 타일 안의 것만 본다.
        /// </summary>
        /// <param name="original">원본 타일. 원본에 나무가 없는 존이면 null</param>
        /// <param name="edit">심은 것과 벤 것</param>
        public static TreeTile Merge(int tx, int ty, TreeTile original, TreeZoneEdit edit, float worldTileSize)
        {
            int originalCount = original?.Count ?? 0;
            byte[] records = new byte[Math.Min(SLOT_CAPACITY, originalCount + edit.Planted.Count) * RECORD_BYTES];
            int originalEnd = records.Length - Math.Min(SLOT_CAPACITY, edit.Planted.Count) * RECORD_BYTES;     // 심은 나무의 자리를 남긴다
            float metersToRecord = 65536f / worldTileSize;
            int length = 0;
            for (int i = 0; i < originalCount && length < originalEnd; i++)
            {
                int o = i * RECORD_BYTES;
                byte[] r = original.Records;
                int qx = r[o] | (r[o + 1] << 8), qy = r[o + 2] | (r[o + 3] << 8);
                if (edit.IsFelled(qx, qy) || edit.IsInClearing(qx, qy, metersToRecord)) continue;
                Buffer.BlockCopy(r, o, records, length, RECORD_BYTES);
                length += RECORD_BYTES;
            }
            for (int i = 0; i < edit.Planted.Count && length < records.Length; i++)
            {
                ulong record = edit.Planted[i];
                for (int k = 0; k < RECORD_BYTES; k++) records[length++] = (byte)(record >> (k * 8));
            }

            Array.Resize(ref records, length);
            return new TreeTile(tx, ty, length / RECORD_BYTES, original?.Flags ?? 0, records, worldTileSize) { Original = original, IsMerged = true };
        }

        /// <summary>기록의 마지막 바이트를 보고, 마을 만들기가 심은 나무인가</summary>
        public static bool IsGenerated(byte reserved) => (reserved & 0xF0) == GENERATED;

        // ── 디코드 ───────────────────────────────────────────────────

        /// <summary>i 번째 나무를 디코드한다.</summary>
        public TreeInstance GetInstance(int i)
        {
            if ((uint)i >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(i));
            int o = i * RECORD_BYTES;
            byte[] r = Records;

            int qx = r[o] | (r[o + 1] << 8);
            int qy = r[o + 2] | (r[o + 3] << 8);

            TreeInstance t;
            t.WorldX = _originX + qx * _qToWorld;
            t.WorldY = _originY + qy * _qToWorld;
            t.Yaw = r[o + 4] * (TWO_PI / 256f);
            t.Scale01 = r[o + 5] / 255f;
            t.Species = r[o + 6];
            t.Reserved = r[o + 7];
            return t;
        }

        /// <summary>i 번째 나무의 타일 로컬 좌표 (0 ~ worldTileSize).</summary>
        public void GetLocal(int i, out float localX, out float localY)
        {
            int o = i * RECORD_BYTES;
            localX = (Records[o] | (Records[o + 1] << 8)) * _qToWorld;
            localY = (Records[o + 2] | (Records[o + 3] << 8)) * _qToWorld;
        }

        public override string ToString() => $"TreeTile({Tx},{Ty}) {Count}그루";
    }
}
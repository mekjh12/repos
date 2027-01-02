using Common;
using Structures;
using System;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>
    /// # 가파른 산길의 돌계단 (RoadSteps)
    /// 산길이 `STEEP` 보다 가파른 곳에 납작한 돌을 한 단씩 놓는다. 바위처럼 저장하지 않고 길에서 다시 구한다 (`RockField`)
    /// </summary>
    public sealed class RoadSteps
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float STEEP = 0.28f;                  // 돌계단을 놓기 시작하는 기울기
        private const float RISE = 0.22f;                   // 한 단의 높이 (m)
        private const float TREAD_MIN = 0.36f;              // 가장 좁은 디딤판 (m)
        private const float LIFT = 0.07f;                   // 돌의 윗면이 땅보다 올라온 높이 (m)
        private const uint ID_BASE = 0x40000000;            // 바위의 번호와 겹치지 않게 하는 값

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadStore _store;                  // 놓은 길
        private readonly PieceKind _stone;                  // 디딤돌. 가로가 길을 가로지른다

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadSteps(RoadStore store, PieceKind stone)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _stone = stone ?? throw new ArgumentNullException(nameof(stone));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>존의 돌계단을 더한다. 가운데가 존 안인 돌만 넣는다</summary>
        /// <param name="removed">지운 돌의 번호</param>
        public void Add(StructureZone zone, int zoneSize, ICollection<uint> removed)
        {
            RoadZone road = _store.FindZone(zone.ZoneX, zone.ZoneY);
            if (road == null) return;

            HashSet<uint> used = new HashSet<uint>();
            foreach (RoadSegment segment in road.Segments)
            {
                if (segment.Kind != RoadKind.Trail || float.IsNaN(segment.Z0) || float.IsNaN(segment.Z1)) continue;

                double dx = segment.X1 - segment.X0, dy = segment.Y1 - segment.Y0, length = Math.Sqrt(dx * dx + dy * dy);
                float climb = segment.Z1 - segment.Z0;
                if (length < 0.1 || Math.Abs(climb) < length * STEEP) continue;

                int count = Math.Max(1, Math.Min((int)Math.Ceiling(Math.Abs(climb) / RISE), (int)(length / TREAD_MIN)));
                float yaw = (float)(Math.Atan2(dy, dx) + Math.PI * 0.5);
                for (int i = 0; i < count; i++)
                {
                    double t = (i + 0.5) / count;
                    float localX = (float)(segment.X0 + dx * t - zone.ZoneX * (double)zoneSize);
                    float localY = (float)(segment.Y0 + dy * t - zone.ZoneY * (double)zoneSize);
                    if (localX < 0.0f || localY < 0.0f || localX >= zoneSize || localY >= zoneSize) continue;

                    uint id = ID_BASE + (uint)(localX * 4.0f) + ((uint)(localY * 4.0f) << 11);
                    if (removed.Contains(id) || !used.Add(id)) continue;

                    float top = segment.Z0 + climb * (float)t + LIFT;
                    zone.Add(new Piece(_stone, zone.ZoneX, zone.ZoneY, localX, localY, top, top - _stone.Thickness, yaw, true)
                    {
                        Id = id,
                        IsWild = true
                    });
                }
            }
        }
    }
}

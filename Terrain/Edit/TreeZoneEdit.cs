using System;
using System.Collections.Generic;
using System.IO;
using Terrain.Streamer;

namespace Terrain.Edit
{
    /// <summary>
    /// # 존 하나의 나무 편집 (TreeZoneEdit)
    /// 심은 나무와, 벤 원본 나무의 자리를 담는다. 원본 pack 은 고치지 않는다
    ///
    /// - 심은 나무는 손으로 심은 것(`TreeTile.PLANTED`)과 마을이 심은 것(`TreeTile.GENERATED`)이 있다. `RemoveGenerated` 는 마을이 심은 것만 지운다
    ///
    /// ## 파일 (little-endian)
    /// | 순서 | 내용 |
    /// |---|---|
    /// | 머리말 24 바이트 | 매직 `ZTRE`, 버전, 존 X, 존 Y, 심은 수, 벤 수 |
    /// | 심은 나무 | 8 바이트 × 수. 원본의 기록(`TreeTile`)과 같은 형식이다 |
    /// | 벤 나무 | 4 바이트 × 수. 원본 기록의 x, y (u16 × 2) |
    ///
    /// ## 버전
    /// - 1: 은행나무와 수양버들이 숲의 자리 번호(0 ~ 3)를 함께 썼다. 읽을 때 새 번호로 바꾸고, 다음에 저장할 때 2 로 적는다
    /// - 2: 심은 나무는 모두 제 번호(4 ~)를 쓴다
    ///
    /// > 벤 나무는 원본의 자리로 찾는다. 나무 pack 을 다시 구우면 같은 자리에 나무가 없을 수 있고, 그때는 아무 일도 없다
    /// </summary>
    public sealed class TreeZoneEdit
    {
        private const uint MAGIC = 0x4552545A;      // "ZTRE"
        private const int VERSION = 2;              // 파일 형식의 버전
        private const int SHARED_NUMBER_VERSION = 1;    // 은행나무와 수양버들이 숲의 번호를 쓰던 버전
        private const int HEADER_BYTES = 24;        // 머리말의 크기
        private const byte OLD_GINKGO = 14;         // 버전 1 의 0, 2 번을 옮길 번호 (은행나무)
        private const byte OLD_WILLOW = 15;         // 버전 1 의 1, 3 번을 옮길 번호 (수양버들)

        private readonly List<ulong> _planted = new List<ulong>();          // 심은 나무의 기록 (8 바이트를 그대로 담는다)
        private readonly HashSet<uint> _felled = new HashSet<uint>();       // 벤 원본 나무의 자리 (x + y × 65536)

        /// <summary>심은 나무의 기록</summary>
        public IReadOnlyList<ulong> Planted => _planted;

        /// <summary>벤 나무의 수</summary>
        public int FelledCount => _felled.Count;

        /// <summary>아무것도 고치지 않았는가</summary>
        public bool IsEmpty => _planted.Count == 0 && _felled.Count == 0;

        /// <summary>나무를 심는다.</summary>
        /// <param name="mark">누가 심었는가. 손으로 심었으면 `TreeTile.PLANTED`, 마을이 심었으면 `TreeTile.GENERATED` + 숲을 비울 거리</param>
        public void Plant(int qx, int qy, byte yaw, byte scale, byte species, byte mark = TreeTile.PLANTED)
        {
            _planted.Add((uint)(qx & 0xFFFF) | ((ulong)(uint)(qy & 0xFFFF) << 16) | ((ulong)yaw << 32) | ((ulong)scale << 40)
                | ((ulong)species << 48) | ((ulong)mark << 56));
        }

        /// <summary>마을이 심은 나무를 모두 지우고 그 수를 돌려준다.</summary>
        public int RemoveGenerated()
        {
            return _planted.RemoveAll(record => TreeTile.IsGenerated((byte)(record >> 56)));
        }

        /// <summary>먼저 심은 나무 가운데 하나가 distance 안에 있는가</summary>
        /// <param name="qx">기록의 x</param>
        /// <param name="qy">기록의 y</param>
        /// <param name="distance">거리 (기록의 단위)</param>
        /// <param name="count">앞에서부터 살펴볼 나무의 수</param>
        public bool HasPlantedNear(int qx, int qy, float distance, int count)
        {
            for (int i = 0; i < count; i++)
                if (GetDistanceSquared(_planted[i], qx, qy) < (double)distance * distance) return true;
            return false;
        }

        /// <summary>마을이 심은 나무의 둘레라 숲의 나무를 숨겨야 하는 자리인가</summary>
        /// <param name="qx">기록의 x</param>
        /// <param name="qy">기록의 y</param>
        /// <param name="metersToRecord">1 m 의 기록 단위</param>
        public bool IsInClearing(int qx, int qy, float metersToRecord)
        {
            for (int i = 0; i < _planted.Count; i++)
            {
                byte mark = (byte)(_planted[i] >> 56);
                if (!TreeTile.IsGenerated(mark)) continue;

                double reach = (mark & 0x0F) * metersToRecord;
                if (GetDistanceSquared(_planted[i], qx, qy) < reach * reach) return true;
            }
            return false;
        }

        /// <summary>그 자리의 나무를 벤다. 심은 나무면 심은 기록을 없애고 true, 원본 나무면 벤 것으로 적고 false.</summary>
        public bool Fell(int qx, int qy)
        {
            uint place = PackPlace(qx, qy);
            int index = _planted.FindIndex(record => (uint)record == place);
            if (index < 0)
            {
                _felled.Add(place);
                return false;
            }
            _planted.RemoveAt(index);
            return true;
        }

        /// <summary>그 자리의 원본 나무를 베었는가</summary>
        public bool IsFelled(int qx, int qy)
        {
            return _felled.Contains(PackPlace(qx, qy));
        }

        /// <summary>파일 내용으로 바꾼다.</summary>
        public byte[] Encode(int zoneX, int zoneY)
        {
            using (MemoryStream stream = new MemoryStream(HEADER_BYTES + _planted.Count * 8 + _felled.Count * 4))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(MAGIC);
                writer.Write(VERSION);
                writer.Write(zoneX);
                writer.Write(zoneY);
                writer.Write(_planted.Count);
                writer.Write(_felled.Count);
                for (int i = 0; i < _planted.Count; i++) writer.Write(_planted[i]);
                foreach (uint place in _felled) writer.Write(place);
                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>파일 내용에서 읽는다. 내용이 맞지 않으면 null 이고 error 에 까닭을 담는다.</summary>
        public static TreeZoneEdit Decode(byte[] bytes, int zoneX, int zoneY, out string error)
        {
            error = null;
            if (bytes.Length < HEADER_BYTES) error = "너무 짧음";
            else if (BitConverter.ToUInt32(bytes, 0) != MAGIC) error = "나무 편집 파일이 아님";
            else if (BitConverter.ToInt32(bytes, 4) != VERSION && BitConverter.ToInt32(bytes, 4) != SHARED_NUMBER_VERSION) error = $"모르는 버전 {BitConverter.ToInt32(bytes, 4)}";
            else if (BitConverter.ToInt32(bytes, 8) != zoneX || BitConverter.ToInt32(bytes, 12) != zoneY) error = "존 번호가 파일 이름과 다름";
            if (error != null) return null;

            int planted = BitConverter.ToInt32(bytes, 16), felled = BitConverter.ToInt32(bytes, 20);
            if (planted < 0 || felled < 0 || planted > TreeTile.SLOT_CAPACITY || HEADER_BYTES + planted * 8L + felled * 4L != bytes.Length)
            {
                error = "크기가 맞지 않음";
                return null;
            }

            TreeZoneEdit edit = new TreeZoneEdit();
            bool isShared = BitConverter.ToInt32(bytes, 4) == SHARED_NUMBER_VERSION;
            for (int i = 0; i < planted; i++)
            {
                ulong record = BitConverter.ToUInt64(bytes, HEADER_BYTES + i * 8);
                edit._planted.Add(isShared ? SeparateNumber(record) : record);
            }
            for (int i = 0; i < felled; i++) edit._felled.Add(BitConverter.ToUInt32(bytes, HEADER_BYTES + planted * 8 + i * 4));
            return edit;
        }

        /// <summary>숲의 자리 번호로 심은 나무를 은행나무(0, 2)와 수양버들(1, 3)의 번호로 바꾼다.</summary>
        private static ulong SeparateNumber(ulong record)
        {
            int number = (int)(record >> 48) & 0xFF;
            if (number > 3) return record;
            byte species = (number & 1) == 0 ? OLD_GINKGO : OLD_WILLOW;
            return (record & ~(0xFFul << 48)) | ((ulong)species << 48);
        }

        private static double GetDistanceSquared(ulong record, int qx, int qy)
        {
            double dx = (int)(record & 0xFFFF) - qx, dy = (int)((record >> 16) & 0xFFFF) - qy;
            return dx * dx + dy * dy;
        }

        private static uint PackPlace(int qx, int qy)
        {
            return (uint)(qx & 0xFFFF) | ((uint)(qy & 0xFFFF) << 16);
        }
    }
}
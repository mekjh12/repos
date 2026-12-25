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
    /// ## 파일 (little-endian)
    /// | 순서 | 내용 |
    /// |---|---|
    /// | 머리말 24 바이트 | 매직 `ZTRE`, 버전, 존 X, 존 Y, 심은 수, 벤 수 |
    /// | 심은 나무 | 8 바이트 × 수. 원본의 기록(`TreeTile`)과 같은 형식이다 |
    /// | 벤 나무 | 4 바이트 × 수. 원본 기록의 x, y (u16 × 2) |
    ///
    /// > 벤 나무는 원본의 자리로 찾는다. 나무 pack 을 다시 구우면 같은 자리에 나무가 없을 수 있고, 그때는 아무 일도 없다
    /// </summary>
    public sealed class TreeZoneEdit
    {
        private const uint MAGIC = 0x4552545A;      // "ZTRE"
        private const int VERSION = 1;              // 파일 형식의 버전
        private const int HEADER_BYTES = 24;        // 머리말의 크기

        private readonly List<ulong> _planted = new List<ulong>();          // 심은 나무의 기록 (8 바이트를 그대로 담는다)
        private readonly HashSet<uint> _felled = new HashSet<uint>();       // 벤 원본 나무의 자리 (x + y × 65536)

        /// <summary>심은 나무의 기록</summary>
        public IReadOnlyList<ulong> Planted => _planted;

        /// <summary>벤 나무의 수</summary>
        public int FelledCount => _felled.Count;

        /// <summary>아무것도 고치지 않았는가</summary>
        public bool IsEmpty => _planted.Count == 0 && _felled.Count == 0;

        /// <summary>나무를 심는다.</summary>
        public void Plant(int qx, int qy, byte yaw, byte scale, byte species)
        {
            _planted.Add((uint)(qx & 0xFFFF) | ((ulong)(uint)(qy & 0xFFFF) << 16) | ((ulong)yaw << 32) | ((ulong)scale << 40)
                | ((ulong)species << 48) | ((ulong)TreeTile.PLANTED << 56));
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
            else if (BitConverter.ToInt32(bytes, 4) != VERSION) error = $"모르는 버전 {BitConverter.ToInt32(bytes, 4)}";
            else if (BitConverter.ToInt32(bytes, 8) != zoneX || BitConverter.ToInt32(bytes, 12) != zoneY) error = "존 번호가 파일 이름과 다름";
            if (error != null) return null;

            int planted = BitConverter.ToInt32(bytes, 16), felled = BitConverter.ToInt32(bytes, 20);
            if (planted < 0 || felled < 0 || planted > TreeTile.SLOT_CAPACITY || HEADER_BYTES + planted * 8L + felled * 4L != bytes.Length)
            {
                error = "크기가 맞지 않음";
                return null;
            }

            TreeZoneEdit edit = new TreeZoneEdit();
            for (int i = 0; i < planted; i++) edit._planted.Add(BitConverter.ToUInt64(bytes, HEADER_BYTES + i * 8));
            for (int i = 0; i < felled; i++) edit._felled.Add(BitConverter.ToUInt32(bytes, HEADER_BYTES + planted * 8 + i * 4));
            return edit;
        }

        private static uint PackPlace(int qx, int qy)
        {
            return (uint)(qx & 0xFFFF) | ((uint)(qy & 0xFFFF) << 16);
        }
    }
}
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Structures
{
    /// <summary>
    /// # 구조물 인스턴스 버퍼 (StructureInstanceBuffer)
    /// 저장소에 올라온 모든 조각을 GPU 버퍼 하나에 담는다. 바뀐 존만 다시 올린다
    /// 건물은 부재로 펼쳐서 담는다. 존의 구간에서 조각이 앞, 건물의 부재가 뒤이다
    ///
    /// ## 자리
    /// - 존마다 이어진 구간 하나를 가진다. 조금 넉넉하게 잡아 조각을 더 놓아도 그 자리에서 고친다
    /// - 존이 내려가면 구간을 비우고(모델 번호 -1) 다음 존이 다시 쓴다
    /// - 뒤에 자리가 없으면 모든 존을 앞에서부터 다시 채운다 (`Repack`)
    ///
    /// ## 조각 하나 (float 8개, 셰이더의 `PieceInstance`)
    /// LocalX, LocalY, TopZ, BottomZ, cos, sin, 모델 번호, 존 자리 번호
    ///
    /// > 모델 번호는 `PieceKind.All` 의 순서이다. 존 자리 번호는 렌더러가 존마다의 행렬을 두는 자리이다
    /// </summary>
    internal sealed class StructureInstanceBuffer : IDisposable
    {
        public const int FLOATS_PER_PIECE = 8;          // 조각 하나의 float 수

        private const int RANGE_STEP = 64;              // 구간 크기의 단위 (조각 수)
        private const int SPARE = 16;                   // 새 구간에 더 잡아 두는 여유 (조각 수)
        private const int MIN_CAPACITY = 1024;          // 버퍼의 최소 크기 (조각 수)
        private const float EMPTY = -1.0f;              // 빈 자리의 모델 번호

        /// <summary>존 하나가 쓰는 구간</summary>
        private sealed class Range
        {
            public StructureZone Zone;                  // 존
            public int Version;                         // 올릴 때의 존 버전
            public int First;                           // 첫 자리
            public int Capacity;                        // 자리 수
            public int Slot;                            // 존 자리 번호
            public int Mark;                            // 마지막으로 본 `Sync` 번호
            public readonly int[] Counts = new int[PieceKind.All.Count];    // 모델마다의 조각 수
        }

        private readonly Dictionary<PieceKind, int> _models = new Dictionary<PieceKind, int>();     // 종류 -> 모델 번호
        private readonly Dictionary<(int, int), Range> _ranges = new Dictionary<(int, int), Range>();   // 존마다의 구간
        private readonly List<(int first, int capacity)> _holes = new List<(int, int)>();           // 비어 있는 구간
        private readonly List<(int, int)> _keys = new List<(int, int)>();   // 뺄 존 (재사용)
        private readonly List<StructureZone> _slots = new List<StructureZone>();    // 존 자리 번호 -> 존 (빈 자리는 null)
        private readonly int[] _counts = new int[PieceKind.All.Count];      // 모델마다의 전체 조각 수
        private float[] _scratch = new float[RANGE_STEP * FLOATS_PER_PIECE];    // 올릴 내용을 만드는 배열 (재사용)
        private uint _buffer;                                               // SSBO
        private int _capacity;                                              // 버퍼의 자리 수
        private int _mark;                                                  // `Sync` 를 부른 횟수

        /// <summary>SSBO 의 id</summary>
        public uint Buffer => _buffer;

        /// <summary>살필 자리 수 (중간의 빈 자리 포함)</summary>
        public int End { get; private set; }

        /// <summary>올라가 있는 조각 수</summary>
        public int Count { get; private set; }

        /// <summary>모델마다의 조각 수</summary>
        public IReadOnlyList<int> Counts => _counts;

        /// <summary>존 자리 번호 -> 존. 빈 자리는 null</summary>
        public IReadOnlyList<StructureZone> Slots => _slots;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public StructureInstanceBuffer()
        {
            for (int i = 0; i < PieceKind.All.Count; i++) _models.Add(PieceKind.All[i], i);
            _buffer = Gl.GenBuffer();
        }

        /// <summary>저장소와 맞춘다. 바뀐 존만 올린다. 하나라도 바뀌었으면 true.</summary>
        public bool Sync(StructureStore store)
        {
            bool isChanged = false;
            _mark++;

            foreach (StructureZone zone in store.Zones)
            {
                _ranges.TryGetValue((zone.ZoneX, zone.ZoneY), out Range range);
                if (range != null && range.Zone == zone && range.Version == zone.Version)
                {
                    range.Mark = _mark;
                    continue;
                }

                isChanged = true;
                if (range == null) range = AddRange(zone);
                range.Mark = _mark;
                range.Zone = zone;
                _slots[range.Slot] = zone;
                if (range.Capacity < zone.DrawCount) Place(range);
                Upload(range);
            }

            _keys.Clear();
            foreach (KeyValuePair<(int, int), Range> pair in _ranges)
            {
                if (pair.Value.Mark != _mark) _keys.Add(pair.Key);
            }
            foreach ((int, int) key in _keys)
            {
                isChanged = true;
                RemoveRange(key);
            }
            return isChanged;
        }

        /// <summary>조각이 있는 자리의 번호. 올라가 있지 않으면 -1.</summary>
        public int FindIndex(Piece piece)
        {
            if (piece == null || !_ranges.TryGetValue((piece.ZoneX, piece.ZoneY), out Range range)) return -1;

            for (int i = 0; i < range.Zone.Pieces.Count; i++)
                if (range.Zone.Pieces[i] == piece) return range.First + i;
            return -1;
        }

        /// <summary>건물의 부재가 이어져 있는 구간의 첫 번호. 올라가 있지 않으면 -1. 길이는 도면의 부재 수이다.</summary>
        public int FindIndex(Building building)
        {
            if (building == null || !_ranges.TryGetValue((building.ZoneX, building.ZoneY), out Range range)) return -1;

            int index = range.First + range.Zone.Pieces.Count;
            for (int i = 0; i < range.Zone.Buildings.Count; i++)
            {
                if (range.Zone.Buildings[i] == building) return index;
                index += range.Zone.Buildings[i].Blueprint.Pieces.Count;
            }
            return -1;
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            _buffer = 0;
        }

        /// <summary>현재 묶인 버퍼에 배열을 통째로 올린다. (버퍼를 새로 잡는다)</summary>
        public static void SetData(BufferTarget target, Array data, int bytes, BufferUsage usage)
        {
            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { Gl.BufferData(target, (uint)bytes, handle.AddrOfPinnedObject(), usage); }
            finally { handle.Free(); }
        }

        /// <summary>현재 묶인 버퍼의 일부를 고친다.</summary>
        public static void SetSubData(BufferTarget target, Array data, int bytes, int offset)
        {
            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { Gl.BufferSubData(target, new IntPtr(offset), (uint)bytes, handle.AddrOfPinnedObject()); }
            finally { handle.Free(); }
        }

        private Range AddRange(StructureZone zone)
        {
            Range range = new Range { Zone = zone, Slot = _slots.IndexOf(null) };
            if (range.Slot < 0)
            {
                range.Slot = _slots.Count;
                _slots.Add(null);
            }
            _ranges.Add((zone.ZoneX, zone.ZoneY), range);
            return range;
        }

        private void RemoveRange((int, int) key)
        {
            Range range = _ranges[key];
            AddCounts(range, -1);
            Array.Clear(range.Counts, 0, range.Counts.Length);
            Release(range);

            _slots[range.Slot] = null;
            _ranges.Remove(key);
        }

        /// <summary>구간을 비우고 다시 쓸 수 있게 내놓는다.</summary>
        private void Release(Range range)
        {
            if (range.Capacity == 0) return;

            WriteEmpty(0, range.Capacity);
            Write(range.First, range.Capacity);
            _holes.Add((range.First, range.Capacity));
            range.Capacity = 0;
        }

        /// <summary>존이 들어갈 구간을 새로 잡는다. 빈 구간, 버퍼의 뒤, 전체 다시 채우기 순으로 찾는다.</summary>
        private void Place(Range range)
        {
            Release(range);
            int need = GetCapacity(range.Zone);

            for (int i = 0; i < _holes.Count; i++)
            {
                if (_holes[i].capacity < need) continue;
                range.First = _holes[i].first;
                range.Capacity = _holes[i].capacity;
                _holes.RemoveAt(i);
                return;
            }

            if (End + need > _capacity)
            {
                Repack(range);
                return;
            }
            range.First = End;
            range.Capacity = need;
            End += need;
        }

        /// <summary>모든 존을 앞에서부터 다시 채운다. 모자라면 버퍼를 키운다.</summary>
        private void Repack(Range added)
        {
            _holes.Clear();
            End = 0;
            foreach (Range range in _ranges.Values)
            {
                // 이번에 자리를 구하는 존(added)과, 이미 자리가 있던 존만 넣는다
                if (range != added && range.Capacity == 0) continue;
                range.First = End;
                range.Capacity = GetCapacity(range.Zone);
                End += range.Capacity;
            }

            if (End > _capacity / 4 * 3)
            {
                _capacity = Math.Max(MIN_CAPACITY, End * 2);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _buffer);
                // StaticDraw: 매 프레임 GPU 가 읽고 CPU 는 가끔 고친다. DynamicDraw 이면 AMD 드라이버가 시스템 메모리에 둔다 (TreeForestRenderer 참고)
                Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(_capacity * FLOATS_PER_PIECE * sizeof(float)), IntPtr.Zero, BufferUsage.StaticDraw);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            }

            foreach (Range range in _ranges.Values)
            {
                if (range != added && range.Capacity > 0) Upload(range);
            }
        }

        /// <summary>존의 조각을 제 구간에 올린다. 남는 자리는 비운다.</summary>
        private void Upload(Range range)
        {
            AddCounts(range, -1);
            Array.Clear(range.Counts, 0, range.Counts.Length);

            IReadOnlyList<Piece> pieces = range.Zone.Pieces;
            IReadOnlyList<Building> buildings = range.Zone.Buildings;
            WriteEmpty(range.Zone.DrawCount, range.Capacity);
            int next = 0;
            for (int i = 0; i < pieces.Count; i++) WritePiece(next++, pieces[i], range);
            for (int i = 0; i < buildings.Count; i++)
                for (int k = 0; k < buildings[i].Blueprint.Pieces.Count; k++) WritePiece(next++, buildings[i].ToPiece(k), range);
            Write(range.First, range.Capacity);

            AddCounts(range, 1);
            range.Version = range.Zone.Version;
        }

        /// <summary>올릴 배열의 index 번째 자리에 조각 하나를 적는다.</summary>
        private void WritePiece(int index, Piece piece, Range range)
        {
            int model = _models[piece.Kind];
            int k = index * FLOATS_PER_PIECE;
            _scratch[k] = piece.LocalX;
            _scratch[k + 1] = piece.LocalY;
            _scratch[k + 2] = piece.TopZ;
            _scratch[k + 3] = piece.BottomZ;
            _scratch[k + 4] = (float)Math.Cos(piece.Yaw);
            _scratch[k + 5] = (float)Math.Sin(piece.Yaw);
            _scratch[k + 6] = model;
            _scratch[k + 7] = range.Slot;
            range.Counts[model]++;
        }

        private void AddCounts(Range range, int sign)
        {
            for (int i = 0; i < _counts.Length; i++)
            {
                _counts[i] += sign * range.Counts[i];
                Count += sign * range.Counts[i];
            }
        }

        /// <summary>올릴 배열의 [first, end) 를 빈 자리로 채운다. 모자라면 배열을 키운다.</summary>
        private void WriteEmpty(int first, int end)
        {
            if (_scratch.Length < end * FLOATS_PER_PIECE) _scratch = new float[end * FLOATS_PER_PIECE];

            Array.Clear(_scratch, first * FLOATS_PER_PIECE, (end - first) * FLOATS_PER_PIECE);
            for (int i = first; i < end; i++) _scratch[i * FLOATS_PER_PIECE + 6] = EMPTY;
        }

        private void Write(int first, int count)
        {
            if (count == 0) return;

            const int BYTES = FLOATS_PER_PIECE * sizeof(float);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _buffer);
            SetSubData(BufferTarget.ShaderStorageBuffer, _scratch, count * BYTES, first * BYTES);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        private static int GetCapacity(StructureZone zone)
        {
            return (zone.DrawCount + SPARE + RANGE_STEP - 1) / RANGE_STEP * RANGE_STEP;
        }
    }
}
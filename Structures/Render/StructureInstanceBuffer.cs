using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Structures
{
    /// <summary>
    /// # 구조물 인스턴스 버퍼 (StructureInstanceBuffer)
    /// 저장소에 올라온 모든 조각과 먼 존의 이어 붙인 부재를 GPU 버퍼 하나에 담는다. 바뀐 존만 다시 올린다
    /// 건물은 부재로 펼쳐서 담는다. 존의 구간에서 조각이 앞, 건물의 부재가 뒤이다. 저절로 난 바위(`StructureStore.Wild`)는 존마다 구간을 따로 가진다
    ///
    /// ## 자리
    /// - 존마다 이어진 구간 하나를 가진다. 조금 넉넉하게 잡아 조각을 더 놓아도 그 자리에서 고친다
    /// - 존이 내려가면 구간을 비우고(모델 번호 -1) 다음 존이 다시 쓴다
    /// - 뒤에 자리가 없으면 모든 존을 앞에서부터 다시 채운다 (`Repack`)
    ///
    /// ## 조각 하나 (float 12개, 셰이더의 `PieceInstance`)
    /// | 자리 | 내용 |
    /// |---|---|
    /// | 0 ~ 3 | LocalX, LocalY, TopZ, BottomZ |
    /// | 4 ~ 7 | cos, sin, 모델 번호와 이은 수(`PackModel`), 존 자리 번호와 겉모습(`PackSlot`) |
    /// | 8 ~ 11 | 거친 땅까지 옮기는 거리, 묶음의 자리 X, Y (바위는 기울기 X, Y), 거친 땅에서 기초를 더 내리는 깊이 (`StructureGround`) |
    ///
    /// ## 문이 열린 정도
    /// 조각마다 float 하나를 다른 버퍼(`DoorBuffer`)에 둔다. 문을 여닫는 동안에는 이것만 고친다 (`SetDoorOpen`). 존은 다시 올리지 않는다
    ///
    /// > 모델 번호는 `PieceModel` 이 정한다. 지붕은 옆에 이어진 지붕에 따라 모델이 다르다. 존 자리 번호는 렌더러가 존마다의 행렬을 두는 자리이다
    /// </summary>
    internal sealed class StructureInstanceBuffer : IDisposable
    {
        public const int FLOATS_PER_PIECE = 12;         // 조각 하나의 float 수

        private const int RANGE_STEP = 64;              // 구간 크기의 단위 (조각 수)
        private const int SPARE = 16;                   // 새 구간에 더 잡아 두는 여유 (조각 수)
        private const int MIN_CAPACITY = 1024;          // 버퍼의 최소 크기 (조각 수)
        private const float LOW_FOUNDATION = 1.0f;      // 거친 땅에 앉힐 때 기초를 더 내리는 깊이. 땅의 높낮이에 더한다 (m)
        internal const int MAX_MODELS = 128;            // 모델의 최대 수 (`PackModel` 의 7비트). 이은 수 9비트와 8비트까지 24비트라 float 에 꼭 맞는다
        private const int MAX_SLOTS = 4096;             // 존 자리의 최대 수 (`PackSlot` 의 12비트)
        private const float EMPTY = -1.0f;              // 빈 자리의 모델 번호

        /// <summary>존 하나가 쓰는 구간</summary>
        private sealed class Range
        {
            public IStructureContent Content;           // 존의 내용
            public int Version;                         // 올릴 때의 버전
            public int Ground;                          // 올릴 때 읽을 수 있던 땅의 높이 (`StructureGround.GetState`)
            public int First;                           // 첫 자리
            public int Capacity;                        // 자리 수
            public int Slot;                            // 존 자리 번호
            public int Mark;                            // 마지막으로 본 `Sync` 번호
            public bool HasLooseRoof;                   // 낱개로 놓은 지붕이 있는가. 있으면 이웃 존이 바뀔 때도 다시 올린다
            public int NeighborVersion;                 // 올릴 때의 이웃 존 버전 (`HasLooseRoof` 일 때만)
            public readonly int[] Counts = new int[PieceModel.Count];    // 모델마다의 조각 수
        }

        private readonly List<Piece> _near = new List<Piece>();     // 지붕 둘레의 조각 (재사용)
        private readonly Dictionary<(int, int, bool), Range> _ranges = new Dictionary<(int, int, bool), Range>();   // 존마다의 구간 (존 X, 존 Y, 저절로 난 바위인가)
        private readonly List<(int first, int capacity)> _holes = new List<(int, int)>();           // 비어 있는 구간
        private readonly List<(int, int, bool)> _keys = new List<(int, int, bool)>();   // 뺄 존 (재사용)
        private readonly List<IStructureContent> _slots = new List<IStructureContent>();    // 존 자리 번호 -> 존의 내용 (빈 자리는 null)
        private readonly int[] _counts = new int[PieceModel.Count];         // 모델마다의 전체 조각 수
        private float[] _scratch = new float[RANGE_STEP * FLOATS_PER_PIECE];    // 올릴 내용을 만드는 배열 (재사용)
        private float[] _doorScratch = new float[RANGE_STEP];               // 올릴 문의 열린 정도를 만드는 배열 (재사용)
        private readonly float[] _doorValue = new float[1];                 // 문 하나만 고칠 때 올릴 값 (재사용)
        private uint _buffer;                                               // SSBO
        private uint _doorBuffer;                                           // 문이 열린 정도의 SSBO. 자리는 `_buffer` 와 같다
        private int _capacity;                                              // 버퍼의 자리 수
        private int _mark;                                                  // `Sync` 를 부른 횟수
        private StructureGround _ground;                                    // 화면에 그려지는 땅 (null = 옮기지 않는다)
        private StructureStore _store;                                      // 지금 맞추는 저장소
        private int _zoneSize;                                              // 존 한 변 (m)

        /// <summary>SSBO 의 id</summary>
        public uint Buffer => _buffer;

        /// <summary>문이 열린 정도(0 = 닫힘, 1 = 활짝)를 담은 SSBO 의 id. 자리 번호는 `Buffer` 와 같다</summary>
        public uint DoorBuffer => _doorBuffer;

        /// <summary>살필 자리 수 (중간의 빈 자리 포함)</summary>
        public int End { get; private set; }

        /// <summary>올라가 있는 조각 수</summary>
        public int Count { get; private set; }

        /// <summary>모델마다의 조각 수</summary>
        public IReadOnlyList<int> Counts => _counts;

        /// <summary>존 자리 번호 -> 존의 내용. 빈 자리는 null</summary>
        public IReadOnlyList<IStructureContent> Slots => _slots;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public StructureInstanceBuffer()
        {
            _buffer = Gl.GenBuffer();
            _doorBuffer = Gl.GenBuffer();
        }

        /// <summary>그릴 존들과 맞춘다. 바뀐 존만 올린다. 하나라도 바뀌었으면 true.</summary>
        /// <param name="store">저장소</param>
        /// <param name="farZones">저장소에 없는 먼 존</param>
        /// <param name="ground">화면에 그려지는 땅. null 이면 옮기지 않는다</param>
        public bool Sync(StructureStore store, IReadOnlyList<StructureFarZone> farZones, StructureGround ground)
        {
            bool isChanged = false;
            _mark++;
            _ground = ground;
            _zoneSize = store.ZoneSize;
            _store = store;

            foreach (StructureZone zone in store.Zones) isChanged |= SyncZone(zone, false);
            for (int i = 0; i < farZones.Count; i++) isChanged |= SyncZone(farZones[i], false);
            if (store.Wild != null)
                foreach (StructureZone zone in store.Wild.Zones) isChanged |= SyncZone(zone, true);

            _keys.Clear();
            foreach (KeyValuePair<(int, int, bool), Range> pair in _ranges)
            {
                if (pair.Value.Mark != _mark) _keys.Add(pair.Key);
            }
            foreach ((int, int, bool) key in _keys)
            {
                isChanged = true;
                RemoveRange(key);
            }
            return isChanged;
        }

        /// <summary>조각이 있는 자리의 번호. 올라가 있지 않으면 -1.</summary>
        public int FindIndex(Piece piece)
        {
            if (piece == null || !_ranges.TryGetValue((piece.ZoneX, piece.ZoneY, piece.IsWild), out Range range)) return -1;

            if (!(range.Content is StructureZone zone)) return -1;

            for (int i = 0; i < zone.Pieces.Count; i++)
                if (zone.Pieces[i] == piece) return range.First + i;
            return -1;
        }

        /// <summary>건물의 부재가 이어져 있는 구간의 첫 번호. 올라가 있지 않으면 -1. 길이는 도면의 부재 수이다.</summary>
        public int FindIndex(Building building)
        {
            if (building == null || !_ranges.TryGetValue((building.ZoneX, building.ZoneY, false), out Range range)) return -1;

            if (!(range.Content is StructureZone zone)) return -1;

            int index = range.First + zone.Pieces.Count;
            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                if (zone.Buildings[i] == building) return index;
                index += zone.Buildings[i].Blueprint.Pieces.Count;
            }
            return -1;
        }

        /// <summary>조각 하나의 문이 열린 정도만 고친다.</summary>
        /// <param name="index">자리 번호 (`FindIndex`)</param>
        /// <param name="open">0 = 닫힘, 1 = 활짝</param>
        public void SetDoorOpen(int index, float open)
        {
            _doorValue[0] = open;
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _doorBuffer);
            SetSubData(BufferTarget.ShaderStorageBuffer, _doorValue, sizeof(float), index * sizeof(float));
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_buffer != 0) Gl.DeleteBuffers(_buffer, _doorBuffer);
            _buffer = 0;
            _doorBuffer = 0;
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

        /// <summary>현재 묶인 버퍼의 앞에서부터 읽는다. GPU 가 끝나기를 기다린다.</summary>
        public static void GetData(BufferTarget target, Array data, int bytes)
        {
            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { Gl.GetBufferSubData(target, IntPtr.Zero, (uint)bytes, handle.AddrOfPinnedObject()); }
            finally { handle.Free(); }
        }

        /// <summary>
        /// 모델 번호와 이은 수를 float 하나에 담는다: 모델 번호 6비트, 가로로 이은 수 - 1 이 9비트, 세로로 이은 수 - 1.
        /// 이은 수가 1 이면 모델 번호 그대로이다. 2^24 까지는 float 에 정확히 담긴다
        /// </summary>
        private static float PackModel(int model, int countX, int countY)
        {
            return model + (Math.Min(countX, 512) - 1) * MAX_MODELS + (Math.Min(countY, 256) - 1) * (MAX_MODELS * 512);
        }

        /// <summary>존 자리 번호(12비트)와 건물의 겉모습(`Building.Look`, 12비트)을 float 하나에 담는다. 바위는 겉모습 대신 크기(%)를 담는다.</summary>
        private static float PackSlot(int slot, int look)
        {
            return slot + look * MAX_SLOTS;
        }

        /// <summary>존 하나를 맞춘다. 다시 올렸으면 true.</summary>
        private bool SyncZone(IStructureContent content, bool isWild)
        {
            _ranges.TryGetValue((content.ZoneX, content.ZoneY, isWild), out Range range);
            bool isSame = range != null && range.Content == content && range.Version == content.Version
                && (!range.HasLooseRoof || range.NeighborVersion == GetNeighborVersion(content));
            // 필요한 높이를 다 읽고 올린 존은 땅을 다시 묻지 않는다. 먼 존은 묶음마다 땅의 높이가 있어 거친 높이만 있으면 된다
            int needed = _ground == null ? 0 : content is StructureZone ? StructureGround.HAS_LOW | StructureGround.HAS_HIGH : StructureGround.HAS_LOW;
            bool isSettled = isSame && (range.Ground & needed) == needed;
            int state = isSettled || needed == 0 ? 0 : _ground.GetState(content.ZoneX, content.ZoneY, _zoneSize) & needed;
            if (isSettled || (isSame && (state & ~range.Ground) == 0))
            {
                range.Mark = _mark;
                return false;
            }

            if (range == null) range = AddRange(content, isWild);
            range.Mark = _mark;
            range.Content = content;
            range.Ground = state;
            _slots[range.Slot] = content;
            if (range.Capacity < content.DrawCount) Place(range);
            Upload(range);
            return true;
        }

        private Range AddRange(IStructureContent content, bool isWild)
        {
            Range range = new Range { Content = content, Slot = _slots.IndexOf(null) };
            if (range.Slot < 0)
            {
                if (_slots.Count >= MAX_SLOTS) throw new InvalidOperationException("그릴 존이 너무 많습니다.");
                range.Slot = _slots.Count;
                _slots.Add(null);
            }
            _ranges.Add((content.ZoneX, content.ZoneY, isWild), range);
            return range;
        }

        private void RemoveRange((int, int, bool) key)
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
            int need = GetCapacity(range.Content);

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
                range.Capacity = GetCapacity(range.Content);
                End += range.Capacity;
            }

            if (End > _capacity / 4 * 3)
            {
                _capacity = Math.Max(MIN_CAPACITY, End * 2);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _buffer);
                // StaticDraw: 매 프레임 GPU 가 읽고 CPU 는 가끔 고친다. DynamicDraw 이면 AMD 드라이버가 시스템 메모리에 둔다 (TreeForestRenderer 참고)
                Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(_capacity * FLOATS_PER_PIECE * sizeof(float)), IntPtr.Zero, BufferUsage.StaticDraw);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _doorBuffer);
                Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(_capacity * sizeof(float)), IntPtr.Zero, BufferUsage.StaticDraw);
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

            WriteEmpty(range.Content.DrawCount, range.Capacity);
            range.HasLooseRoof = false;
            if (range.Content is StructureZone zone) WriteZone(zone, range);
            else WriteFarZone((StructureFarZone)range.Content, range);
            Write(range.First, range.Capacity);

            AddCounts(range, 1);
            range.Version = range.Content.Version;
            if (range.HasLooseRoof) range.NeighborVersion = GetNeighborVersion(range.Content);
        }

        /// <summary>저장소의 존: 낱개 조각이 앞, 건물의 부재가 뒤</summary>
        private void WriteZone(StructureZone zone, Range range)
        {
            int next = 0;
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Piece piece = zone.Pieces[i];
                int model = PieceModel.Of(piece.Kind);
                bool isTurned = false;
                if (PieceModel.HasOpenEnds(piece.Kind))
                {
                    float reach = piece.Kind.Radius;
                    _store.CollectNear(zone.ZoneX * (double)_zoneSize + piece.LocalX, zone.ZoneY * (double)_zoneSize + piece.LocalY, reach, reach, _near);
                    model = PieceModel.Of(piece, _near, _zoneSize, out isTurned);
                    range.HasLooseRoof = true;
                }
                if (piece.Kind.IsDoor && piece.IsDoorOpen) _doorScratch[next] = 1.0f;
                WritePiece(next++, range, piece, model, isTurned, piece.Kind.IsRock ? piece.ScalePercent : 0, GetPieceLift(zone, piece));
            }
            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                Building building = zone.Buildings[i];
                Footprint area = new Footprint(building.LocalX, building.LocalY, building.Blueprint.Width, building.Blueprint.Depth, building.Yaw);
                Vertex4f lift = GetGroupLift(zone, area, building.BaseZ, false);
                for (int k = 0; k < building.Blueprint.Pieces.Count; k++)
                {
                    int model = building.Blueprint.GetModel(k, out bool isTurned);
                    WritePiece(next++, range, building.ToPiece(k), model, isTurned, building.Look, lift);
                }
                for (int k = 0; k < building.Blueprint.Doors.Count; k++)
                    if (building.IsDoorOpen(k)) _doorScratch[next - building.Blueprint.Pieces.Count + building.Blueprint.Doors[k]] = 1.0f;
            }
        }

        /// <summary>먼 존: 이어 붙인 부재</summary>
        private void WriteFarZone(StructureFarZone zone, Range range)
        {
            Vertex4f[] lifts = new Vertex4f[zone.Groups.Count];
            for (int i = 0; i < lifts.Length; i++) lifts[i] = GetGroupLift(zone, zone.Groups[i].Area, zone.Groups[i].GroundZ, zone.Groups[i].IsFence);

            for (int i = 0; i < zone.Runs.Count; i++)
            {
                PieceRun run = zone.Runs[i];
                if (run.Kind.IsOpenAtFirst) _doorScratch[i] = 1.0f;     // 먼 문은 처음 모습으로 그린다
                WriteInstance(i, range, PieceModel.Of(run.Kind), run.LocalX, run.LocalY, run.TopZ, run.BottomZ, run.Yaw, run.CountX, run.CountY,
                    zone.Groups[run.Group].Look, lifts[run.Group]);
            }
        }

        /// <summary>조각 하나를 적는다. 뒤집어 그릴 모델이면 180도 돌린다.</summary>
        private void WritePiece(int index, Range range, Piece piece, int model, bool isTurned, int look, Vertex4f lift)
        {
            float yaw = isTurned ? piece.Yaw + (float)Math.PI : piece.Yaw;
            WriteInstance(index, range, model, piece.LocalX, piece.LocalY, piece.TopZ, piece.BottomZ, yaw, 1, 1, look, lift);
        }

        /// <summary>이웃 여덟 존의 버전을 섞은 값</summary>
        private int GetNeighborVersion(IStructureContent content)
        {
            int version = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    StructureZone zone = _store.FindZone(content.ZoneX + dx, content.ZoneY + dy);
                    unchecked { version = version * 31 + (zone != null ? zone.Version : 0); }
                }
            }
            return version;
        }

        /// <summary>올릴 배열의 index 번째 자리에 조각 하나를 적는다.</summary>
        private void WriteInstance(int index, Range range, int model, float x, float y, float topZ, float bottomZ, float yaw,
            int countX, int countY, int look, Vertex4f lift)
        {
            int k = index * FLOATS_PER_PIECE;
            _scratch[k] = x;
            _scratch[k + 1] = y;
            _scratch[k + 2] = topZ;
            _scratch[k + 3] = bottomZ;
            _scratch[k + 4] = (float)Math.Cos(yaw);
            _scratch[k + 5] = (float)Math.Sin(yaw);
            _scratch[k + 6] = PackModel(model, countX, countY);
            _scratch[k + 7] = PackSlot(range.Slot, look);
            _scratch[k + 8] = lift.x;
            _scratch[k + 9] = lift.y;
            _scratch[k + 10] = lift.z;
            _scratch[k + 11] = lift.w;
            range.Counts[model]++;
        }

        /// <summary>묶음을 거친 땅에 앉히는 값. 중앙과 네 모퉁이에서 가장 높은 땅에 맞춘다. 담장은 가운데 땅에 맞춘다.</summary>
        private Vertex4f GetGroupLift(IStructureContent zone, Footprint area, float groundZ, bool isFence)
        {
            Vertex4f lift = new Vertex4f(0.0f, (float)area.X, (float)area.Y, 0.0f);
            if (_ground == null) return lift;

            float cos = (float)Math.Cos(area.Yaw);
            float sin = (float)Math.Sin(area.Yaw);
            float center = 0.0f;
            float lowest = float.MaxValue;
            float highest = float.MinValue;
            for (int i = 0; i < 5; i++)
            {
                // 0 은 중앙, 1~4 는 네 모퉁이
                float x = i == 0 ? 0.0f : ((i & 1) == 0 ? -area.HalfX : area.HalfX);
                float y = i == 0 ? 0.0f : (i <= 2 ? -area.HalfY : area.HalfY);
                float? height = _ground.GetLow(zone.ZoneX * _zoneSize + (float)area.X + x * cos - y * sin, zone.ZoneY * _zoneSize + (float)area.Y + x * sin + y * cos);
                if (!height.HasValue) return lift;

                if (i == 0) center = height.Value;
                lowest = Math.Min(lowest, height.Value);
                highest = Math.Max(highest, height.Value);
            }
            lift.x = (isFence ? center : highest) - groundZ;
            lift.w = (isFence ? center : highest) - lowest + LOW_FOUNDATION;
            return lift;
        }

        /// <summary>낱개 조각을 거친 땅에 앉히는 값. 그 자리의 두 높이 차이만큼 옮긴다.</summary>
        private Vertex4f GetPieceLift(IStructureContent zone, Piece piece)
        {
            bool isRock = piece.Kind.IsRock;
            Vertex4f lift = new Vertex4f(0.0f, isRock ? piece.TiltX : piece.LocalX, isRock ? piece.TiltY : piece.LocalY, LOW_FOUNDATION);
            if (_ground == null) return lift;

            float x = zone.ZoneX * _zoneSize + piece.LocalX;
            float y = zone.ZoneY * _zoneSize + piece.LocalY;
            float? low = _ground.GetLow(x, y);
            if (!low.HasValue) return lift;

            // 정밀한 높이를 아직 읽지 못했으면 조각에서 어림한다. 읽고 나면 다시 올린다 (`SyncZone`)
            float high = _ground.GetHigh(x, y) ?? (piece.IsGrounded && !piece.Kind.IsRock ? piece.BottomZ + PiecePlacer.FOUNDATION_DEPTH : piece.TopZ - piece.Rise);
            lift.x = low.Value - high;
            return lift;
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
            if (_doorScratch.Length < end) _doorScratch = new float[end];
            Array.Clear(_doorScratch, 0, end);

            Array.Clear(_scratch, first * FLOATS_PER_PIECE, (end - first) * FLOATS_PER_PIECE);
            for (int i = first; i < end; i++) _scratch[i * FLOATS_PER_PIECE + 6] = EMPTY;
        }

        private void Write(int first, int count)
        {
            if (count == 0) return;

            const int BYTES = FLOATS_PER_PIECE * sizeof(float);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _buffer);
            SetSubData(BufferTarget.ShaderStorageBuffer, _scratch, count * BYTES, first * BYTES);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _doorBuffer);
            SetSubData(BufferTarget.ShaderStorageBuffer, _doorScratch, count * sizeof(float), first * sizeof(float));
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        private static int GetCapacity(IStructureContent content)
        {
            return (content.DrawCount + SPARE + RANGE_STEP - 1) / RANGE_STEP * RANGE_STEP;
        }
    }
}
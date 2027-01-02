using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Terrain.Plant
{
    /// <summary>
    /// # 심은 포기 (PlantField)
    /// 한 층(`PlantLayer`)의 포기를 캐릭터 둘레의 셀(16 m)마다 심어 GPU 에 둔다. **셀마다 한 번만 심고**, 걸어가면 새로 들어온 셀만 심는다
    ///
    /// ## 다시 심는 때
    /// - 캐릭터가 셀을 넘어 새 셀이 들어올 때
    /// - 땅을 파거나 터를 닦고 잠시 뒤
    /// - 집, 담, 마을을 놓거나 지워 흙바닥이 다시 그려진 뒤
    /// - 논밭을 만들거나 지운 뒤
    /// - 존의 그림이 새로 올라왔을 때
    ///
    /// ## 자리
    /// 셀 좌표를 한 변의 셀 수(`PlantLayer.CellSide`)로 나눈 나머지가 자리 번호이다 -> 걸어가도 남아 있는 셀은 자리가 바뀌지 않는다
    /// > 존이 나타나는 중(페이드)이면 다 나타난 뒤에 심는다. 땅의 높이가 아직 움직이기 때문이다
    /// </summary>
    public sealed class PlantField : IDisposable
    {
        public const int CELL_SIZE = 16;                            // 셀 한 변 (m). inc_plant.glsl 과 같게
        public const uint BINDING_PLANTS = 12;                      // 포기 버퍼 (SSBO)
        public const uint BINDING_CELLS = 13;                       // 셀 버퍼 (SSBO)

        private const uint BINDING_CLEARS = 14;                     // 구조물 자리 (SSBO). inc_grass_ground.glsl 과 같게
        private const int PLANT_BYTES = 16;                         // 포기 하나 (B)
        private const int CELL_BYTES = 32;                          // 셀 하나 (B)
        private const int CLEAR_FLOATS = 8;                         // 구조물 자리 하나의 float 수
        private const int PLACES_PER_FRAME = 16;                    // 한 프레임에 심는 셀 수
        private const int CELLS_PER_ZONE = Constants.TERRAIN_ZONE_SIZE / CELL_SIZE;     // 존 한 변의 셀 수

        private const int ZONE_SIDE = 2;                            // 셀 전체(240 m)가 한 방향으로 걸칠 수 있는 존 수

        /// <summary>자리 하나에 든 셀</summary>
        private struct Slot
        {
            public int X;               // 셀 X (월드 / 16 m)
            public int Y;               // 셀 Y
            public bool IsUsed;         // 셀이 정해졌는가
            public bool IsPlanted;      // 심었는가
            public int Version;         // 심을 때의 땅의 버전
        }

        /// <summary>이번 프레임의 존 하나</summary>
        private struct ZoneState
        {
            public bool IsReady;        // 고도가 올라와 다 나타났는가
            public int Version;         // 땅의 버전
        }

        private readonly TerrainStreamingManager2 _streamer;        // 지형 스트리머
        private readonly PlantPlaceShader _shader;                  // 심는 셰이더 (층이 함께 쓴다)
        private readonly PlantLayer _layer;                         // 풀의 층
        private readonly int _side;                                 // 한 변의 셀 수
        private readonly Slot[] _slots;                             // 자리마다의 셀
        private readonly ZoneState[] _zones = new ZoneState[ZONE_SIDE * ZONE_SIDE];     // 셀이 걸친 존. 프레임마다 새로 채운다
        private readonly int[] _order;                              // 가까운 것부터의 셀 차례 (자리의 dx, dy 를 묶은 번호)
        private readonly List<GroundRect> _clears = new List<GroundRect>();     // 셀에 닿는 구조물 자리 (재사용)
        private readonly float[] _emptyCell = new float[CELL_BYTES / sizeof(float)];    // 비운 셀
        private float[] _clearData = new float[CLEAR_FLOATS * 32];  // 올릴 구조물 자리 (재사용)
        private uint _plantBuffer;                                  // 포기
        private uint _cellBuffer;                                   // 셀
        private uint _clearBuffer;                                  // 구조물 자리

        /// <summary>집과 담이 덮은 자리를 알려 주는 것. null 이면 비우지 않는다</summary>
        public IGroundCover GroundCover { get; set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="streamer">지형 스트리머</param>
        /// <param name="shader">층에 맞는 심는 셰이더. 없애는 것은 부른 쪽이 한다</param>
        /// <param name="layer">풀의 층</param>
        public PlantField(TerrainStreamingManager2 streamer, PlantPlaceShader shader, PlantLayer layer)
        {
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _shader = shader;
            _layer = layer;
            _side = layer.CellSide;
            _slots = new Slot[layer.CellCount];
            _order = new int[layer.CellCount];

            _plantBuffer = CreateBuffer(_slots.Length * _layer.CellCapacity * PLANT_BYTES, null);
            _cellBuffer = CreateBuffer(_slots.Length * CELL_BYTES, new float[_slots.Length * CELL_BYTES / sizeof(float)]);     // 0 = 심은 것이 없다
            _clearBuffer = Gl.GenBuffer();

            for (int i = 0; i < _slots.Length; i++) _order[i] = i;
            Array.Sort(_order, (a, b) => GetOrderDistance(a).CompareTo(GetOrderDistance(b)));
        }

        /// <summary>
        /// 셀을 캐릭터에 맞추고, 심을 것이 있으면 가까운 것부터 몇 개 심는다. 프레임에 한 번 부른다.
        /// ! 풀의 밀도 UBO(`GrassGround.Bind`)와 지형 파라미터 UBO 가 묶여 있어야 한다
        /// </summary>
        /// <param name="center">캐릭터 (월드)</param>
        public void Update(Vertex3f center)
        {
            int centerX = (int)Math.Floor(center.x / CELL_SIZE);
            int centerY = (int)Math.Floor(center.y / CELL_SIZE);

            int firstZoneX = FloorDivide(centerX - _layer.CellReach, CELLS_PER_ZONE);
            int firstZoneY = FloorDivide(centerY - _layer.CellReach, CELLS_PER_ZONE);
            for (int i = 0; i < _zones.Length; i++) _zones[i] = GetZoneState(firstZoneX + i % ZONE_SIDE, firstZoneY + i / ZONE_SIDE);

            int left = PLACES_PER_FRAME;
            for (int i = 0; i < _slots.Length; i++)
            {
                int x = centerX + _order[i] % _side - _layer.CellReach;
                int y = centerY + _order[i] / _side - _layer.CellReach;
                int slot = PositiveMod(y, _side) * _side + PositiveMod(x, _side);
                if (!_slots[slot].IsUsed || _slots[slot].X != x || _slots[slot].Y != y) AssignSlot(slot, x, y);

                if (left == 0) continue;
                int zoneX = FloorDivide(x, CELLS_PER_ZONE);
                int zoneY = FloorDivide(y, CELLS_PER_ZONE);
                ZoneState zone = _zones[(zoneY - firstZoneY) * ZONE_SIDE + zoneX - firstZoneX];
                if (!zone.IsReady || (_slots[slot].IsPlanted && _slots[slot].Version == zone.Version)) continue;

                if (left == PLACES_PER_FRAME) BeginPlace();
                Place(slot, x, y, zoneX, zoneY);
                _slots[slot].IsPlanted = true;
                _slots[slot].Version = zone.Version;
                left--;
            }
            if (left < PLACES_PER_FRAME) EndPlace();
        }

        /// <summary>고르거나 그릴 때 쓰도록 포기와 셀을 묶는다.</summary>
        public void Bind()
        {
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PLANTS, _plantBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CELLS, _cellBuffer);
        }

        public void Dispose()
        {
            if (_plantBuffer != 0) Gl.DeleteBuffers(_plantBuffer);
            if (_cellBuffer != 0) Gl.DeleteBuffers(_cellBuffer);
            if (_clearBuffer != 0) Gl.DeleteBuffers(_clearBuffer);
            _plantBuffer = _cellBuffer = _clearBuffer = 0;
        }

        /// <summary>자리를 새 셀에 주고 앞 셀의 포기를 지운다.</summary>
        private void AssignSlot(int slot, int x, int y)
        {
            if (_slots[slot].IsPlanted)
            {
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cellBuffer);
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, (IntPtr)(slot * CELL_BYTES), (uint)CELL_BYTES, _emptyCell);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            }
            _slots[slot] = new Slot { X = x, Y = y, IsUsed = true };
        }

        /// <summary>존에 심을 수 있는가와, 땅이 바뀔 때마다 달라지는 값. 그림이 새로 올라오거나, 땅을 고치거나, 흙바닥을 다시 그리거나, 바위가 새로 깔리면 달라진다.</summary>
        private ZoneState GetZoneState(int zoneX, int zoneY)
        {
            ZoneStreamer zones = _streamer.NearZoneStreamer;
            ulong height = _streamer.GetZoneElevHandle(zoneX, zoneY);
            unchecked
            {
                int version = zones.GetEditVersion(zoneX, zoneY);
                version = version * 31 + zones.GetYardVersion(zoneX, zoneY);
                version = version * 31 + zones.GetLandVersion(zoneX, zoneY);
                version = version * 31 + zones.GetRoadVersion(zoneX, zoneY);
                version = version * 31 + (GroundCover?.GetWildRockVersion(zoneX, zoneY) ?? 0);
                version = version * 31 + height.GetHashCode();
                version = version * 31 + _streamer.GetZoneNormalHandle(zoneX, zoneY).GetHashCode();
                version = version * 31 + zones.GetFeatureHandle(zoneX, zoneY).GetHashCode();
                return new ZoneState { IsReady = height != 0 && _streamer.GetZoneBlendFactor(zoneX, zoneY) >= 1.0f, Version = version };
            }
        }

        private void BeginPlace()
        {
            Bind();
            _shader.Bind();
            _shader.LoadLayer(_layer);
        }

        private void Place(int slot, int x, int y, int zoneX, int zoneY)
        {
            ZoneStreamer zones = _streamer.NearZoneStreamer;
            _shader.LoadZone(_streamer.GetZoneElevHandle(zoneX, zoneY), _streamer.GetZoneNormalHandle(zoneX, zoneY),
                zones.GetFeatureHandle(zoneX, zoneY), zones.GetEditMaskHandle(zoneX, zoneY), zones.GetYardMaskHandle(zoneX, zoneY),
                zones.GetLandHandle(zoneX, zoneY));
            _shader.LoadCell(x, y, (uint)slot);
            _shader.LoadClearCount(UploadClears(x, y));
            Gl.DispatchCompute(1, 1, 1);
        }

        private void EndPlace()
        {
            _shader.Unbind();
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
        }

        /// <summary>셀의 풀에 영향을 주는 구조물과 바위의 자리를 올리고 그 수를 돌려준다.</summary>
        private int UploadClears(int x, int y)
        {
            const float HALF = CELL_SIZE * 0.5f;

            _clears.Clear();
            GroundCover?.CollectBases(x * CELL_SIZE + HALF, y * CELL_SIZE + HALF, HALF + _layer.StructureReach, _clears);
            GroundCover?.CollectWildRocks(x * CELL_SIZE + HALF, y * CELL_SIZE + HALF, HALF, _clears);

            int count = 0;
            if (_clearData.Length < _clears.Count * CLEAR_FLOATS) _clearData = new float[_clears.Count * 2 * CLEAR_FLOATS];
            for (int i = 0; i < _clears.Count; i++)
            {
                GroundRect rect = _clears[i];
                float reach = rect.HalfX + rect.HalfY + HALF + (rect.IsRock ? 0.0f : _layer.StructureReach);
                if (Math.Abs(rect.X - x * CELL_SIZE - HALF) > reach || Math.Abs(rect.Y - y * CELL_SIZE - HALF) > reach) continue;

                int k = count++ * CLEAR_FLOATS;
                _clearData[k] = rect.X;
                _clearData[k + 1] = rect.Y;
                _clearData[k + 2] = rect.Cos;
                _clearData[k + 3] = rect.Sin;
                _clearData[k + 4] = rect.HalfX;
                _clearData[k + 5] = rect.HalfY;
                _clearData[k + 6] = rect.IsRock ? 1.0f : 0.0f;
            }

            // 비어 있어도 버퍼는 묶어 둔다 (셰이더가 선언한 버퍼이므로)
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _clearBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(Math.Max(count, 1) * CLEAR_FLOATS * sizeof(float)), _clearData, BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CLEARS, _clearBuffer);
            return count;
        }

        /// <summary>가운데 셀에서의 거리 (제곱, 셀)</summary>
        private int GetOrderDistance(int index)
        {
            int dx = index % _side - _layer.CellReach;
            int dy = index / _side - _layer.CellReach;
            return dx * dx + dy * dy;
        }

        private static uint CreateBuffer(int bytes, float[] data)
        {
            uint buffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, buffer);
            if (data != null) Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)bytes, data, BufferUsage.DynamicCopy);
            else Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)bytes, IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            return buffer;
        }

        private static int PositiveMod(int value, int size) => (value % size + size) % size;

        private static int FloorDivide(int value, int size) => value >= 0 ? value / size : (value - size + 1) / size;
    }
}
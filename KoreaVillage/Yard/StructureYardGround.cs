using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마당과 고샅의 흙바닥 (StructureYardGround)
    /// 사람이 밟아 다져진 땅을 존마다 1 m 간격의 그림으로 만든다. 놓인 것에서 구하므로 따로 저장하지 않는다
    ///
    /// | 무엇 | 흙이 되는 곳 |
    /// |---|---|
    /// | 담장으로 막힌 마당 | 담장 안 전부 |
    /// | 트인 집 | 집 둘레 `HOUSE_MARGIN` |
    /// | 담장 | 둘레 `FENCE_MARGIN` |
    /// | 궁의 다진 마당 | 덮은 자리와 둘레 `YARD_MARGIN` |
    /// | 고샅 | 집터와 집터 사이의 틈이 `ALLEY_REACH` 의 두 배보다 좁은 곳 |
    /// | 대문 | 앞뒤로 `GATE_REACH` |
    /// | 마당 살림, 돌계단 | 둘레 `PROP_MARGIN`. 우물은 `WELL_MARGIN` |
    ///
    /// ## 막힌 마당 찾기
    /// 1. 담장이 지나는 칸을 막는다. 대문도 막는다
    /// 2. 집의 가운데에서 빈칸으로 번져 간다
    /// 3. `MAX_YARD` 칸을 넘거나 살피는 범위의 끝에 닿으면 트인 집이다. 그 전에 더 갈 곳이 없으면 막힌 마당이다
    ///
    /// ## 고샅 찾기
    /// 집터를 `ALLEY_REACH` 만큼 부풀렸다가 그만큼 다시 줄인다. 넓은 땅은 제자리로 돌아가고 좁은 틈만 메워진 채 남는다
    ///
    /// ---
    /// > 저장소에 올라와 있는 것만 본다. 이웃 존의 것도 `MARGIN` 만큼 살피므로 존 경계에서 이어진다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureYardGround : IYardPainter
    {
        private const int MARGIN = 48;                  // 존 밖으로 더 살피는 거리 (m). 가장 큰 마당보다 커야 한다
        private const int MAX_YARD = 2500;              // 막힌 마당의 최대 넓이 (칸 = 1 m²)
        private const float HOUSE_MARGIN = 3.0f;        // 트인 집 둘레의 흙 (m)
        private const float YARD_MARGIN = 0.6f;         // 궁의 다진 마당 둘레의 흙 (m)
        private const float FENCE_MARGIN = 1.8f;        // 담장 둘레의 흙 (m)
        private const float GATE_REACH = 5.0f;          // 대문 앞뒤의 흙 (m)
        private const float PROP_MARGIN = 0.9f;         // 마당 살림 둘레의 흙 (m)
        private const float WELL_MARGIN = 2.8f;         // 우물 둘레의 흙 (m)
        private const float ALLEY_REACH = 4.0f;         // 고샅 폭의 절반의 최대 (m)
        private const int ALLEY_BORDER = 14;            // 고샅을 찾을 때 존 밖으로 더 훑는 칸. `ALLEY_REACH` 의 세 배보다 커야 존 경계에서 이어진다
        private const float SOFT = 2.4f;                // 흙이 옅어지는 가장자리의 폭 (m)
        private const float FENCE_STEP = 0.25f;         // 담장이 지나는 칸을 찾는 간격 (m)
        private const float FENCE_JOIN = 0.6f;          // 담장의 모퉁이에 틈이 없게 양 끝을 늘이는 길이 (m)

        private const byte FREE = 0;                    // 빈칸
        private const byte WALL = 1;                    // 담장이 지나는 칸
        private const byte OPEN = 2;                    // 트인 곳
        private const byte YARD = 3;                    // 막힌 마당

        private readonly StructureStore _store;                                 // 구조물 저장소
        private readonly List<Piece> _pieces = new List<Piece>();               // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly List<int> _flood = new List<int>(MAX_YARD + 8);        // 번져 간 칸 (재사용)
        private byte[] _cells = new byte[0];            // 살피는 범위의 칸 (FREE, WALL, OPEN, YARD)
        private float[] _distances = new float[0];      // 집터까지의 거리, 부풀린 자리의 끝까지의 거리 (칸)
        private int _side;                              // 살피는 범위 한 변의 칸 수
        private double _originX;                        // 살피는 범위의 왼쪽 끝 (월드 X)
        private double _originY;                        // 살피는 범위의 아래 끝 (월드 Y)
        private byte[] _mask;                           // 채우는 그림
        private int _pixels;                            // 그림 한 변의 텍셀 수

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public StructureYardGround(StructureStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>존의 흙바닥을 그린다. 흙이 하나도 없으면 false.</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="mask">채울 그림 (0 = 흙 없음, 255 = 흙). 텍셀 i 의 자리는 존 원점 + i × 존 크기 / (pixels - 1) 이다</param>
        /// <param name="pixels">그림 한 변의 텍셀 수 (존 한 변의 m + 1)</param>
        public bool Fill(int zoneX, int zoneY, byte[] mask, int pixels)
        {
            Array.Clear(mask, 0, pixels * pixels);
            float reach = _store.ZoneSize * 0.5f + MARGIN;
            double centerX = (zoneX + 0.5) * _store.ZoneSize, centerY = (zoneY + 0.5) * _store.ZoneSize;
            _store.CollectNear(centerX, centerY, reach, reach, _pieces);
            _store.CollectBuildingsNear(centerX, centerY, reach, reach, _buildings);
            if (_pieces.Count == 0 && _buildings.Count == 0) return false;

            _mask = mask;
            _pixels = pixels;
            _side = _store.ZoneSize + 1 + 2 * MARGIN;
            _originX = zoneX * (double)_store.ZoneSize - MARGIN;
            _originY = zoneY * (double)_store.ZoneSize - MARGIN;
            if (_cells.Length != _side * _side)
            {
                _cells = new byte[_side * _side];
                _distances = new float[_side * _side];
            }
            else Array.Clear(_cells, 0, _cells.Length);

            for (int i = 0; i < _pieces.Count; i++) if (IsWall(_pieces[i].Kind)) MarkWall(Footprint.Of(_pieces[i], _store.ZoneSize));
            for (int i = 0; i < _buildings.Count; i++) AddHouse(Footprint.Of(_buildings[i], _store.ZoneSize));
            for (int i = 0; i < _pieces.Count; i++) if (_pieces[i].IsGrounded) AddPiece(_pieces[i]);
            PaintAlleys();
            _mask = null;
            return true;
        }

        /// <summary>낱개 조각 하나의 둘레를 칠한다.</summary>
        private void AddPiece(Piece piece)
        {
            PieceKind kind = piece.Kind;
            Footprint area = Footprint.Of(piece, _store.ZoneSize);
            if (kind == PalaceGroundPieces.PackedYard) Paint(area, YARD_MARGIN);
            else if (IsWall(kind))
            {
                Paint(area, FENCE_MARGIN);
                if (kind.OpeningWidth > 0.0f) Paint(new Footprint(area.X, area.Y, kind.OpeningWidth, GATE_REACH * 2.0f, area.Yaw), 0.8f);
            }
            else if (kind.Role == PieceRole.Floor) AddHouse(area);
            else if (kind.Role == PieceRole.Prop || kind.Role == PieceRole.Stair) Paint(area, kind == KoreaPieces.Well ? WELL_MARGIN : PROP_MARGIN);
        }

        /// <summary>집(이나 낱개 기단)의 둘레를 칠하고, 담장으로 막혀 있으면 마당 전체를 칠한다.</summary>
        private void AddHouse(Footprint area)
        {
            Paint(area, HOUSE_MARGIN);

            int x = (int)Math.Round(area.X - _originX), y = (int)Math.Round(area.Y - _originY);
            if (x <= 0 || y <= 0 || x >= _side - 1 || y >= _side - 1 || _cells[y * _side + x] != FREE) return;

            byte result = Flood(y * _side + x) ? YARD : OPEN;
            for (int i = 0; i < _flood.Count; i++)
            {
                _cells[_flood[i]] = result;
                if (result == YARD) PaintYardCell(_flood[i] % _side - MARGIN, _flood[i] / _side - MARGIN);
            }
        }

        /// <summary>한 칸에서 빈칸으로 번져 간다. 지나간 칸은 `_flood` 에 남는다. 막힌 마당이면 true.</summary>
        private bool Flood(int start)
        {
            _flood.Clear();
            _flood.Add(start);
            _cells[start] = YARD;       // 지나간 칸이라는 표시. 결과는 부른 쪽이 다시 적는다
            for (int i = 0; i < _flood.Count; i++)
            {
                if (_flood.Count > MAX_YARD) return false;

                int cell = _flood[i], x = cell % _side, y = cell / _side;
                if (x == 0 || y == 0 || x == _side - 1 || y == _side - 1) return false;
                if (!Step(cell - 1) || !Step(cell + 1) || !Step(cell - _side) || !Step(cell + _side)) return false;
            }
            return true;
        }

        /// <summary>빈칸이면 번져 갈 곳에 넣는다. 이미 트인 곳으로 밝혀진 칸이면 false.</summary>
        private bool Step(int cell)
        {
            if (_cells[cell] == OPEN) return false;
            if (_cells[cell] != FREE) return true;

            _cells[cell] = YARD;
            _flood.Add(cell);
            return true;
        }

        /// <summary>마당의 한 칸과 바로 둘레를 칠한다. 담장 밑까지 이어지게 한 칸 넓힌다.</summary>
        private void PaintYardCell(int x, int y)
        {
            for (int j = Math.Max(0, y - 1); j <= Math.Min(_pixels - 1, y + 1); j++)
                for (int i = Math.Max(0, x - 1); i <= Math.Min(_pixels - 1, x + 1); i++) _mask[j * _pixels + i] = 255;
        }

        /// <summary>집터 사이의 좁은 틈을 칠한다.</summary>
        private void PaintAlleys()
        {
            const float FAR = 1.0e6f;

            // 집터: 담장이 지나는 칸, 막힌 마당, 트인 집이 덮은 칸
            for (int i = 0; i < _cells.Length; i++) _distances[i] = _cells[i] == WALL || _cells[i] == YARD ? 0.0f : FAR;
            for (int i = 0; i < _buildings.Count; i++) ClearDistance(Footprint.Of(_buildings[i], _store.ZoneSize));
            for (int i = 0; i < _pieces.Count; i++)
                if (_pieces[i].IsGrounded && _pieces[i].Kind.Role == PieceRole.Floor) ClearDistance(Footprint.Of(_pieces[i], _store.ZoneSize));
            SpreadDistances();

            // 부풀린 자리의 끝까지의 거리가 부풀린 만큼보다 멀면, 다시 줄여도 남는 곳이다
            for (int i = 0; i < _distances.Length; i++) _distances[i] = _distances[i] > ALLEY_REACH ? 0.0f : FAR;
            SpreadDistances();
            for (int y = 0; y < _pixels; y++)
                for (int x = 0; x < _pixels; x++)
                {
                    float weight = (_distances[(y + MARGIN) * _side + x + MARGIN] - ALLEY_REACH) / SOFT;
                    if (weight <= 0.0f) continue;

                    byte value = (byte)(Math.Min(1.0f, weight) * 255.0f);
                    int index = y * _pixels + x;
                    if (value > _mask[index]) _mask[index] = value;
                }
        }

        /// <summary>사각형이 덮은 칸의 거리를 0 으로 한다.</summary>
        private void ClearDistance(Footprint area)
        {
            area.GetExtent(out float extentX, out float extentY);
            double centerX = area.X - _originX, centerY = area.Y - _originY;
            float cos = (float)Math.Cos(area.Yaw), sin = (float)Math.Sin(area.Yaw);
            for (int y = Math.Max(0, (int)(centerY - extentY)); y <= Math.Min(_side - 1, (int)(centerY + extentY) + 1); y++)
                for (int x = Math.Max(0, (int)(centerX - extentX)); x <= Math.Min(_side - 1, (int)(centerX + extentX) + 1); x++)
                {
                    float dx = (float)(x - centerX), dy = (float)(y - centerY);
                    if (Math.Abs(dx * cos + dy * sin) <= area.HalfX && Math.Abs(-dx * sin + dy * cos) <= area.HalfY) _distances[y * _side + x] = 0.0f;
                }
        }

        /// <summary>0 인 칸까지의 거리를 퍼뜨린다. 앞에서 뒤로, 뒤에서 앞으로 한 번씩 훑는다. 존과 `ALLEY_BORDER` 안만 본다.</summary>
        private void SpreadDistances()
        {
            const float DIAGONAL = 1.4142f;
            const int FIRST = MARGIN - ALLEY_BORDER;
            float[] d = _distances;
            int last = _side - 1 - FIRST;
            for (int y = FIRST; y <= last; y++)
                for (int x = FIRST, i = y * _side + x; x <= last; x++, i++)
                {
                    float nearest = d[i];
                    if (nearest == 0.0f) continue;
                    if (d[i - 1] + 1.0f < nearest) nearest = d[i - 1] + 1.0f;
                    if (d[i - _side] + 1.0f < nearest) nearest = d[i - _side] + 1.0f;
                    if (d[i - _side - 1] + DIAGONAL < nearest) nearest = d[i - _side - 1] + DIAGONAL;
                    if (d[i - _side + 1] + DIAGONAL < nearest) nearest = d[i - _side + 1] + DIAGONAL;
                    d[i] = nearest;
                }
            for (int y = last; y >= FIRST; y--)
                for (int x = last, i = y * _side + x; x >= FIRST; x--, i--)
                {
                    float nearest = d[i];
                    if (nearest == 0.0f) continue;
                    if (d[i + 1] + 1.0f < nearest) nearest = d[i + 1] + 1.0f;
                    if (d[i + _side] + 1.0f < nearest) nearest = d[i + _side] + 1.0f;
                    if (d[i + _side + 1] + DIAGONAL < nearest) nearest = d[i + _side + 1] + DIAGONAL;
                    if (d[i + _side - 1] + DIAGONAL < nearest) nearest = d[i + _side - 1] + DIAGONAL;
                    d[i] = nearest;
                }
        }

        /// <summary>담장이 지나는 칸을 막는다. 네 방향으로만 번지므로 비스듬한 담장도 새지 않는다.</summary>
        private void MarkWall(Footprint area)
        {
            double cos = Math.Cos(area.Yaw), sin = Math.Sin(area.Yaw);
            float half = area.HalfX + FENCE_JOIN;
            for (float u = -half; u <= half; u += FENCE_STEP)
            {
                int x = (int)Math.Round(area.X + u * cos - _originX), y = (int)Math.Round(area.Y + u * sin - _originY);
                if (x >= 0 && y >= 0 && x < _side && y < _side) _cells[y * _side + x] = WALL;
            }
        }

        /// <summary>사각형의 둘레를 margin 만큼 칠한다. 가장자리는 옅어진다. 이미 더 짙으면 그대로 둔다.</summary>
        private void Paint(Footprint area, float margin)
        {
            area.GetExtent(out float extentX, out float extentY);
            float reach = margin + SOFT * 0.5f;
            double left = area.X - _originX - MARGIN, bottom = area.Y - _originY - MARGIN;      // 존 원점 기준
            int minX = Math.Max(0, (int)Math.Ceiling(left - extentX - reach)), maxX = Math.Min(_pixels - 1, (int)Math.Floor(left + extentX + reach));
            int minY = Math.Max(0, (int)Math.Ceiling(bottom - extentY - reach)), maxY = Math.Min(_pixels - 1, (int)Math.Floor(bottom + extentY + reach));
            float cos = (float)Math.Cos(area.Yaw), sin = (float)Math.Sin(area.Yaw);

            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = (float)(x - left), dy = (float)(y - bottom);
                    float outX = Math.Max(0.0f, Math.Abs(dx * cos + dy * sin) - area.HalfX);
                    float outY = Math.Max(0.0f, Math.Abs(-dx * sin + dy * cos) - area.HalfY);
                    float weight = (reach - (float)Math.Sqrt(outX * outX + outY * outY)) / SOFT;
                    if (weight <= 0.0f) continue;

                    byte value = (byte)(Math.Min(1.0f, weight) * 255.0f);
                    int index = y * _pixels + x;
                    if (value > _mask[index]) _mask[index] = value;
                }
        }

        /// <summary>마당을 두르는 것인가. 홍살문은 길에 홀로 서 있으므로 뺀다</summary>
        private static bool IsWall(PieceKind kind)
        {
            return kind.IsFence && kind.Role != PieceRole.Floor && kind != KoreaPieces.RedGate;   // 박석 마당은 담이 아니다
        }
    }
}
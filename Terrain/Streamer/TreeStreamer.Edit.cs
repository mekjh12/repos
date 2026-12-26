using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Edit;

namespace Terrain.Streamer
{
    /// <summary>겨눈 나무 하나</summary>
    public struct TreePick
    {
        public int TileX;           // 타일 X (존과 같다)
        public int TileY;           // 타일 Y
        public int Qx;              // 기록의 x (타일을 65536 등분)
        public int Qy;              // 기록의 y
        public byte Species;        // 데이터 수종 번호
        public float X;             // 줄기 중심 X (월드, m)
        public float Y;             // 줄기 중심 Y (월드, m)
        public float BaseZ;         // 밑동 높이 (월드, m)
        public float Radius;        // 줄기 반지름 (m)
        public float Height;        // 나무 높이 (m)
        public float Distance;      // 눈에서 줄기까지 (m)
    }

    /// <summary>
    /// # 나무 심기와 베기 (TreeStreamer.Edit)
    /// 원본 타일에서 벤 것을 빼고 심은 것을 더한 새 타일을 만들어 캐시의 것과 바꾼다
    ///
    /// - 타일이 바뀌면 `ForestTileBinder` 가 새 타일로 보고 다시 굽는다. 그래서 그리기, LOD, 그림자, 충돌이 모두 따라온다
    /// - 고친 내용은 `TreeEditStore` 가 존마다 저장하고, 타일을 읽을 때마다 다시 합친다
    /// - 원본 pack 에 나무가 없는 존에도 심을 수 있다. 빈 타일을 만들어 심는다
    ///
    /// ## 마을 나무
    /// 마을 만들기가 한꺼번에 심고(`PlantGenerated`) 한꺼번에 지운다(`RemoveGenerated`). 올라오지 않은 먼 존에도 된다
    /// - 올라와 있는 타일은 프레임마다 `REFRESH_PER_FRAME` 개씩 바꾼다. 한꺼번에 바꾸면 숲이 깜빡인다
    /// - 지우기는 프레임마다 존 `REMOVE_PER_FRAME` 개의 파일을 본다
    ///
    /// > `OpenEdits` 를 부르기 전에는 고칠 수 없다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed partial class TreeStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float PICK_MIN_RADIUS = 0.35f;    // 겨눌 때 줄기를 이보다 가늘게 보지 않는다 (m). 가는 나무도 쉽게 겨누게 한다
        private const float GENERATED_GAP = 2.5f;       // 마을 나무가 먼저 심은 나무와 띄우는 거리 (m). 이보다 가까우면 심지 않는다
        private const int REFRESH_PER_FRAME = 2;        // 마을 나무가 바뀐 타일을 프레임마다 바꾸는 수. 숲이 한 프레임에 굽는 수와 같다
        private const int REMOVE_PER_FRAME = 16;        // 마을 나무를 지울 때 프레임마다 보는 존의 수

        // ── 멤버변수 ─────────────────────────────────────────────────
        private TreeEditStore _edits;                   // 심은 것과 벤 것 (null = 고칠 수 없음)
        private readonly Queue<(int, int)> _refreshes = new Queue<(int, int)>();        // 편집이 바뀌어 다시 만들 타일
        private readonly HashSet<(int, int)> _removals = new HashSet<(int, int)>();     // 마을 나무를 지울 존
        private readonly List<(int, int)> _zones = new List<(int, int)>();              // 존을 모을 때 쓰는 목록 (재사용)

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>나무 편집을 연다. 이미 올라온 타일에도 바로 적용한다.</summary>
        /// <param name="folder">저장 폴더. 없으면 처음 저장할 때 만든다</param>
        public void OpenEdits(string folder)
        {
            _edits = new TreeEditStore(folder);
            _tmpKeys.Clear();
            _tmpKeys.AddRange(_cache.Keys);
            for (int i = 0; i < _tmpKeys.Count; i++) _cache[_tmpKeys[i]] = ApplyEdits(_cache[_tmpKeys[i]]);
        }

        /// <summary>바뀐 것을 기다리지 않고 저장한다. 지우던 마을 나무도 마저 지운다. 창을 닫을 때 부른다.</summary>
        public void SaveEdits()
        {
            if (_edits == null) return;

            RemovePending(int.MaxValue);
            _edits.SaveChanged(true);
        }

        /// <summary>나무를 심는다. 심을 수 없으면 false 이고 problem 에 까닭을 담는다.</summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        /// <param name="species">데이터 수종 번호</param>
        /// <param name="yaw">방향 (0 ~ 255 = 한 바퀴)</param>
        /// <param name="scale">크기 (0 ~ 255 = 그 수종의 가장 작은 것 ~ 가장 큰 것)</param>
        /// <param name="problem">심을 수 없는 까닭</param>
        public bool TryPlant(float worldX, float worldY, byte species, byte yaw, byte scale, out string problem)
        {
            problem = GetPlantProblem(worldX, worldY);
            if (problem != null) return false;

            GetTileCoord(worldX, worldY, out int tx, out int ty);
            int qx = ToRecord(worldX - tx * _worldTileSizeF), qy = ToRecord(worldY - ty * _worldTileSizeF);
            _edits.GetOrAdd(tx, ty).Plant(qx, qy, yaw, scale, species);
            ReplaceTile(tx, ty);
            return true;
        }

        /// <summary>그 자리에 나무를 심을 수 없는 까닭. 심을 수 있으면 null.</summary>
        public string GetPlantProblem(float worldX, float worldY)
        {
            if (_edits == null) return "나무를 고칠 수 없음";

            GetTileCoord(worldX, worldY, out int tx, out int ty);
            if (_cache.TryGetValue((tx, ty), out TreeTile tile)) return tile.Count >= TreeTile.SLOT_CAPACITY ? "이 존에는 나무가 가득 참" : null;
            if (!IsInRange((tx, ty)) || _pendingLoads.Contains((tx, ty))) return "나무를 읽는 중";
            return _failedKeys.Contains((tx, ty)) ? "이 존의 나무를 읽지 못함" : null;
        }

        /// <summary>마을이 심을 나무를 모두 심고 심은 수를 돌려준다. 먼저 심은 나무와 가까운 것은 뺀다.</summary>
        /// <param name="trees">심을 나무. 올라오지 않은 존에 있어도 된다</param>
        public int PlantGenerated(IReadOnlyList<GeneratedTree> trees)
        {
            if (_edits == null) return 0;

            int planted = 0;
            Dictionary<(int, int), int> before = new Dictionary<(int, int), int>();     // 존마다 이번에 심기 전의 나무 수
            for (int i = 0; i < trees.Count; i++)
            {
                GeneratedTree tree = trees[i];
                (int x, int y) key = ((int)Math.Floor(tree.X / _worldTileSizeF), (int)Math.Floor(tree.Y / _worldTileSizeF));
                TreeZoneEdit edit = _edits.GetOrAdd(key.x, key.y);
                if (!before.TryGetValue(key, out int count))
                {
                    if (_removals.Remove(key)) edit.RemoveGenerated();      // 지우려던 옛 마을의 나무. 새로 심은 것까지 지우지 않게 먼저 지운다
                    before.Add(key, count = edit.Planted.Count);
                }

                int qx = ToRecord((float)(tree.X - key.x * (double)_worldTileSizeF)), qy = ToRecord((float)(tree.Y - key.y * (double)_worldTileSizeF));
                if (edit.Planted.Count >= TreeTile.SLOT_CAPACITY || edit.HasPlantedNear(qx, qy, GENERATED_GAP / _worldTileSizeF * 65536f, count)) continue;

                byte mark = (byte)(TreeTile.GENERATED + Math.Min(tree.Clearing, (byte)TreeTile.MAX_CLEARING));
                edit.Plant(qx, qy, tree.Yaw, tree.Scale, (byte)tree.Species, mark);
                planted++;
            }
            foreach ((int x, int y) key in before.Keys) RequestRefresh(key);
            return planted;
        }

        /// <summary>손이나 마을이 심은 나무의 자리(월드)를 모두 담는다. 월드 전체의 편집 파일을 읽는다.</summary>
        public void CollectPlanted(List<(double x, double y)> output)
        {
            if (_edits == null) return;

            _zones.Clear();
            _edits.CollectZones(_zones);
            for (int i = 0; i < _zones.Count; i++)
            {
                TreeZoneEdit edit = _edits.Find(_zones[i].Item1, _zones[i].Item2);
                if (edit == null) continue;
                foreach (ulong record in edit.Planted)
                    output.Add(((_zones[i].Item1 + (record & 0xFFFF) / 65536.0) * _worldTileSizeF, (_zones[i].Item2 + ((record >> 16) & 0xFFFF) / 65536.0) * _worldTileSizeF));
            }
        }

        /// <summary>마을이 심은 나무를 지우기 시작한다. 여러 프레임에 나눠 지운다. 손으로 심은 나무는 남는다.</summary>
        /// <param name="isTarget">그 존의 것을 지울 것인가. null 이면 월드의 모든 존</param>
        public void RemoveGenerated(Func<int, int, bool> isTarget)
        {
            if (_edits == null) return;

            _zones.Clear();
            _edits.CollectZones(_zones);
            for (int i = 0; i < _zones.Count; i++)
                if (isTarget == null || isTarget(_zones[i].Item1, _zones[i].Item2)) _removals.Add(_zones[i]);
        }

        /// <summary>겨눈 나무를 벤다. 심은 나무면 true, 원래 있던 나무면 false.</summary>
        public bool Fell(TreePick pick)
        {
            bool wasPlanted = _edits.GetOrAdd(pick.TileX, pick.TileY).Fell(pick.Qx, pick.Qy);
            ReplaceTile(pick.TileX, pick.TileY);
            return wasPlanted;
        }

        /// <summary>네모 안의 나무를 모두 베고 벤 수를 돌려준다. 심은 나무도 벤다. 터를 닦을 때 쓴다.</summary>
        /// <param name="area">자리 (월드)</param>
        public int FellInside(GroundRect area)
        {
            if (_edits == null) return 0;

            float reach = (float)Math.Sqrt(area.HalfX * area.HalfX + area.HalfY * area.HalfY);
            GetTileCoord(area.X - reach, area.Y - reach, out int tx0, out int ty0);
            GetTileCoord(area.X + reach, area.Y + reach, out int tx1, out int ty1);

            int felled = 0;
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    if (!_cache.TryGetValue((tx, ty), out TreeTile tile)) continue;

                    int before = felled;
                    for (int i = 0; i < tile.Count; i++)
                    {
                        TreeInstance tree = tile.GetInstance(i);
                        if (!area.Contains(tree.WorldX, tree.WorldY)) continue;

                        int o = i * TreeTile.RECORD_BYTES;
                        _edits.GetOrAdd(tx, ty).Fell(tile.Records[o] | (tile.Records[o + 1] << 8), tile.Records[o + 2] | (tile.Records[o + 3] << 8));
                        felled++;
                    }
                    if (felled > before) ReplaceTile(tx, ty);
                }
            return felled;
        }

        /// <summary>눈에서 겨눈 쪽의 가장 가까운 나무를 찾는다. 화면에 보이는 나무만 본다. 없으면 false.</summary>
        /// <param name="origin">시작 자리 (월드)</param>
        /// <param name="direction">방향 (길이 1)</param>
        /// <param name="maxDistance">찾는 거리 (m)</param>
        /// <param name="pick">찾은 나무</param>
        public bool TryPick(Vertex3f origin, Vertex3f direction, float maxDistance, out TreePick pick)
        {
            pick = new TreePick { Distance = maxDistance };
            TreeCollisionSpecies species = _collisionSpecies;
            if (_edits == null || species == null) return false;

            float reach = Math.Max(species.MaxTreeRadius, PICK_MIN_RADIUS);
            float endX = origin.x + direction.x * maxDistance, endY = origin.y + direction.y * maxDistance;
            float minX = Math.Min(origin.x, endX) - reach, maxX = Math.Max(origin.x, endX) + reach;
            float minY = Math.Min(origin.y, endY) - reach, maxY = Math.Max(origin.y, endY) + reach;
            GetTileCoord(minX, minY, out int tx0, out int ty0);
            GetTileCoord(maxX, maxY, out int tx1, out int ty1);

            bool isFound = false;
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    if (!_cache.TryGetValue((tx, ty), out TreeTile tile) || tile.Collision == null || !tile.Collision.Ready) continue;

                    TreeCellGrid grid = tile.Collision;
                    int cx0 = grid.CellCoord(minX - tile.OriginX), cx1 = grid.CellCoord(maxX - tile.OriginX);
                    int cy0 = grid.CellCoord(minY - tile.OriginY), cy1 = grid.CellCoord(maxY - tile.OriginY);
                    for (int cy = cy0; cy <= cy1; cy++)
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int cell = cy * TreeCellGrid.CELLS_PER_SIDE + cx;
                            for (int p = grid.CellStart[cell]; p < grid.CellStart[cell + 1]; p++)
                                if (TryHit(species, tile, grid, p, origin, direction, ref pick)) isFound = true;
                        }
                }
            return isFound;
        }

        /// <summary>그 자리에서 distance 안에 나무 줄기가 있는가</summary>
        public bool HasTreeNear(float worldX, float worldY, float distance)
        {
            GetTileCoord(worldX - distance, worldY - distance, out int tx0, out int ty0);
            GetTileCoord(worldX + distance, worldY + distance, out int tx1, out int ty1);
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    if (!_cache.TryGetValue((tx, ty), out TreeTile tile) || tile.Collision == null) continue;

                    TreeCellGrid grid = tile.Collision;
                    float x = worldX - tile.OriginX, y = worldY - tile.OriginY;
                    for (int cy = grid.CellCoord(y - distance); cy <= grid.CellCoord(y + distance); cy++)
                        for (int cx = grid.CellCoord(x - distance); cx <= grid.CellCoord(x + distance); cx++)
                        {
                            int cell = cy * TreeCellGrid.CELLS_PER_SIDE + cx;
                            for (int p = grid.CellStart[cell]; p < grid.CellStart[cell + 1]; p++)
                            {
                                if (grid.Ready && float.IsNaN(grid.BaseZ[p])) continue;     // 구조물 자리라 보이지 않는 나무
                                float dx = grid.LocalX[p] - x, dy = grid.LocalY[p] - y;
                                if (dx * dx + dy * dy < distance * distance) return true;
                            }
                        }
                }
            return false;
        }

        /// <summary>그 수종과 크기의 줄기 반지름과 높이 (m). 수종 표가 없으면 false.</summary>
        public bool TryGetSize(byte species, byte scale, out float radius, out float height)
        {
            radius = 0f;
            height = 0f;
            if (_collisionSpecies == null) return false;

            int r = _collisionSpecies.DataToRenderer[species];
            float size = _collisionSpecies.ScaleOf(r, scale / 255f);
            radius = _collisionSpecies.TrunkRadius[r] * size;
            height = _collisionSpecies.TreeHeight[r] * size;
            return true;
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>마을 나무를 조금 지우고, 바뀐 타일을 조금 바꾼다. 프레임에 한 번 부른다.</summary>
        private void UpdateGenerated()
        {
            RemovePending(REMOVE_PER_FRAME);
            for (int i = 0; i < REFRESH_PER_FRAME && _refreshes.Count > 0;)
            {
                (int x, int y) key = _refreshes.Dequeue();
                if (_cache.ContainsKey(key))
                {
                    ReplaceTile(key.x, key.y);
                    i++;
                }
                else if (IsInRange(key) && !_pendingLoads.Contains(key) && !_failedKeys.Contains(key)
                    && (_packReader == null || !_packReader.HasTile(key.x, key.y))) TryAddPlantedTile(key.x, key.y);
            }
        }

        /// <summary>마을 나무를 지울 존을 많아야 count 개 처리한다.</summary>
        private void RemovePending(int count)
        {
            if (_removals.Count == 0) return;

            _zones.Clear();
            foreach ((int, int) key in _removals)
            {
                if (_zones.Count >= count) break;
                _zones.Add(key);
            }
            foreach ((int x, int y) key in _zones)
            {
                _removals.Remove(key);
                TreeZoneEdit edit = _edits.Find(key.x, key.y);
                if (edit != null && edit.RemoveGenerated() > 0) RequestRefresh(key);
            }
        }

        /// <summary>편집이 바뀐 존을 저장하고, 그 타일을 다시 만들게 한다.</summary>
        private void RequestRefresh((int x, int y) key)
        {
            _edits.MarkChanged(key.x, key.y);
            _retiring.Remove(key);      // 곧 버릴 옛 타일이 되살아나지 않게 한다. 다시 오면 파일에서 새로 읽어 합친다
            if (!_refreshes.Contains(key)) _refreshes.Enqueue(key);
        }

        /// <summary>고친 존의 타일을 새로 만들어 바꾸고, 저장을 예약한다.</summary>
        private void ReplaceTile(int tx, int ty)
        {
            _cache.TryGetValue((tx, ty), out TreeTile tile);
            TreeTile original = tile != null && tile.IsMerged ? tile.Original : tile;       // 원본에 나무가 없던 존은 null 이다
            TreeTile replaced = TreeTile.Merge(tx, ty, original, _edits.GetOrAdd(tx, ty), _worldTileSizeF);
            replaced.BlendFactor = 1f;      // 이미 보이던 곳이므로 서서히 나타나지 않는다
            replaced.Collision = TreeCellGrid.Build(replaced, _worldTileSizeF);
            _cache[(tx, ty)] = replaced;
            _edits.MarkChanged(tx, ty);
        }

        /// <summary>읽은 타일에 저장된 편집을 합친다. 고친 적이 없으면 그대로 돌려준다.</summary>
        private TreeTile ApplyEdits(TreeTile tile)
        {
            TreeZoneEdit edit = _edits?.Find(tile.Tx, tile.Ty);
            if (edit == null || edit.IsEmpty) return tile;

            TreeTile merged = TreeTile.Merge(tile.Tx, tile.Ty, tile, edit, _worldTileSizeF);
            merged.Collision = TreeCellGrid.Build(merged, _worldTileSizeF);
            return merged;
        }

        /// <summary>원본에 나무가 없는 존에 심은 것이 있으면 그 타일을 만들어 캐시에 넣고 true.</summary>
        private bool TryAddPlantedTile(int tx, int ty)
        {
            TreeZoneEdit edit = _edits?.Find(tx, ty);
            if (edit == null || edit.Planted.Count == 0) return false;

            TreeTile tile = TreeTile.Merge(tx, ty, null, edit, _worldTileSizeF);
            tile.Collision = TreeCellGrid.Build(tile, _worldTileSizeF);
            _cache[(tx, ty)] = tile;
            return true;
        }

        /// <summary>줄기(세운 원기둥)와 선이 만나고 pick 보다 가까우면 pick 을 바꾸고 true.</summary>
        private bool TryHit(TreeCollisionSpecies species, TreeTile tile, TreeCellGrid grid, int p, Vertex3f origin, Vertex3f direction, ref TreePick pick)
        {
            float baseZ = grid.BaseZ[p];
            if (float.IsNaN(baseZ)) return false;       // 구조물 자리라 보이지 않는 나무

            int r = species.DataToRenderer[grid.Species[p]];
            float scale = species.ScaleOf(r, grid.ScaleByte[p] / 255f);
            float yaw = grid.YawByte[p] * TWO_PI_OVER_256;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
            float x = tile.OriginX + grid.LocalX[p] + (species.TrunkOffsetX[r] * cos - species.TrunkOffsetY[r] * sin) * scale;
            float y = tile.OriginY + grid.LocalY[p] + (species.TrunkOffsetX[r] * sin + species.TrunkOffsetY[r] * cos) * scale;
            float radius = Math.Max(species.TrunkRadius[r] * scale, PICK_MIN_RADIUS);

            // 위에서 본 원과 선이 처음 만나는 거리
            float dx = origin.x - x, dy = origin.y - y;
            float a = direction.x * direction.x + direction.y * direction.y;
            float b = dx * direction.x + dy * direction.y;
            float c = dx * dx + dy * dy - radius * radius;
            float distance = 0f;
            if (c > 0f)
            {
                float d = b * b - a * c;
                if (a < 1e-6f || d < 0f) return false;
                distance = (-b - (float)Math.Sqrt(d)) / a;
                if (distance < 0f) return false;
            }
            float height = species.TreeHeight[r] * scale;
            float z = origin.z + direction.z * distance;
            if (distance >= pick.Distance || z < baseZ || z > baseZ + height) return false;

            pick = new TreePick
            {
                TileX = tile.Tx,
                TileY = tile.Ty,
                Qx = ToRecord(grid.LocalX[p]),
                Qy = ToRecord(grid.LocalY[p]),
                Species = grid.Species[p],
                X = x,
                Y = y,
                BaseZ = baseZ,
                Radius = species.TrunkRadius[r] * scale,
                Height = height,
                Distance = distance
            };
            return true;
        }

        /// <summary>타일 안의 자리를 기록의 값(0 ~ 65535)으로 바꾼다.</summary>
        private int ToRecord(float local)
        {
            return Math.Max(0, Math.Min(65535, (int)Math.Round(local / _worldTileSizeF * 65536f)));
        }
    }
}
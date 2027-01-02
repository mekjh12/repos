using Common;
using Common.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 놓은 길의 저장과 찾기 (RoadStore)
    /// 월드의 길을 파일 한 장에 둔다. 길은 존을 넘나들므로 존마다 나누지 않는다
    ///
    /// ## 파일
    /// ```
    /// road 종류 폭 x y x y ...
    /// high z z z ...
    /// auto
    /// city
    /// erase 갈래 x y x y ...
    /// ```
    /// - `road` = 새 길, `high` = 바로 위의 길의 2 m 토막마다의 높이, `auto` = 바로 위의 길은 저절로 이은 것, `city` = 바로 위의 길은 도성의 길(높이를 정하지 않는다), `erase` = 원래 길에서 지운 구간
    ///
    /// > 존과 중간 거리의 타일마다 닿는 토막은 길이 바뀔 때 한 번에 다시 나눈다. 숲과 절벽의 스레드도 읽으므로 표를 통째로 바꿔 끼운다
    /// ! 길을 바꾸는 함수는 메인 스레드에서만 부른다
    /// </summary>
    public sealed class RoadStore : IReservedLand
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float ZONE_MARGIN = 12.0f;    // 존 밖에서도 그 존의 그림과 땅에 닿는 거리 (m)
        private const float TILE_MARGIN = FeatureSdfStreamer.SDF_RANGE + 4.0f;      // 타일 밖에서도 그 타일의 거리 그림에 닿는 거리 (m)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>월드를 나눈 네모마다 닿는 길</summary>
        private sealed class Map
        {
            public readonly double Size;            // 네모 한 변의 길이 (m)
            public readonly float Margin;           // 네모 밖에서도 닿는 거리 (m)
            public readonly ConcurrentDictionary<(int, int), int> Versions = new ConcurrentDictionary<(int, int), int>();     // 네모 → 버전. 길을 지워도 남는다
            public volatile Dictionary<(int, int), RoadZone[]> Zones = new Dictionary<(int, int), RoadZone[]>();              // 네모 → 닿는 길

            public Map(double size, float margin)
            {
                Size = size;
                Margin = margin;
            }

            /// <summary>네모가 덮는 칸을 모은다 (여유 포함)</summary>
            public void Collect(double x0, double y0, double x1, double y1, double reach, ICollection<(int, int)> output)
            {
                reach += Margin;
                int left = (int)Math.Floor((Math.Min(x0, x1) - reach) / Size), right = (int)Math.Floor((Math.Max(x0, x1) + reach) / Size);
                int bottom = (int)Math.Floor((Math.Min(y0, y1) - reach) / Size), top = (int)Math.Floor((Math.Max(y0, y1) + reach) / Size);
                for (int y = bottom; y <= top; y++)
                    for (int x = left; x <= right; x++)
                        if (!output.Contains((x, y))) output.Add((x, y));
            }

            public RoadZone Find(int x, int y)
            {
                return Zones.TryGetValue((x, y), out RoadZone[] zone) ? zone[0] : null;
            }

            public int GetVersion(int x, int y)
            {
                return Versions.TryGetValue((x, y), out int version) ? version : 0;
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly string _path;                                          // 저장 파일
        private readonly List<Road> _roads = new List<Road>();                  // 놓은 길
        private readonly List<RoadEraser> _erasers = new List<RoadEraser>();    // 지운 자리
        private readonly Map _zones = new Map(Constants.TERRAIN_ZONE_SIZE, ZONE_MARGIN);        // 존마다 닿는 길
        private readonly Map _tiles = new Map(OriginalRoads.TILE, TILE_MARGIN);                 // 중간 거리의 타일마다 닿는 길
        private readonly RoadProfiler _profiler;                                // 길 높이를 정하는 것 (null = 정하지 않는다)
        private int _version;                                                   // 길이 바뀐 횟수

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>놓은 길</summary>
        public IReadOnlyList<Road> Roads => _roads;

        /// <summary>길이나 지운 자리가 바뀔 때마다 커지는 값</summary>
        public int Version => _version;

        /// <summary>원래 길에서 지운 자리</summary>
        public IReadOnlyList<RoadEraser> Erasers => _erasers;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>파일이 있으면 읽는다. 높이가 없는 길은 여기서 정한다</summary>
        public RoadStore(string path, RoadProfiler profiler)
        {
            _path = path;
            _profiler = profiler;
            Load();
            foreach (Road road in _roads)
                if (road.Heights == null) Profile(road);
            Rebuild(_roads, _erasers);
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>old 를 빼고 made 를 넣은 뒤 저장한다. 어느 쪽이든 null 이면 넣거나 빼기만 한다</summary>
        /// <returns>저장하지 못했으면 그 까닭. 길은 바뀐 채로 남는다</returns>
        public string Replace(Road old, params Road[] made)
        {
            List<Road> touched = new List<Road>(made.Length + 1);
            if (old != null && _roads.Remove(old)) touched.Add(old);
            foreach (Road road in made)
            {
                if (road == null) continue;
                if (road.Heights == null) Profile(road);
                _roads.Add(road);
                touched.Add(road);
            }
            Rebuild(touched, new RoadEraser[0]);
            return Save();
        }

        /// <summary>조건에 맞는 길을 모두 지우고 지운 수를 돌려준다.</summary>
        /// <param name="failure">저장하지 못했으면 그 까닭, 아니면 null</param>
        public int RemoveWhere(Predicate<Road> isRemoved, out string failure)
        {
            failure = null;
            List<Road> removed = _roads.FindAll(isRemoved);
            if (removed.Count == 0) return 0;

            _roads.RemoveAll(road => removed.Contains(road));
            Rebuild(removed, new RoadEraser[0]);
            failure = Save();
            return removed.Count;
        }

        /// <summary>원래 길의 한 구간을 지우고, 그 자리에 놓을 길이 있으면 놓는다</summary>
        /// <param name="eraser">지울 구간</param>
        /// <param name="made">놓을 길. null 이면 지우기만 한다</param>
        /// <returns>저장하지 못했으면 그 까닭</returns>
        public string Erase(RoadEraser eraser, Road made)
        {
            _erasers.Add(eraser);
            if (made != null)
            {
                if (made.Heights == null) Profile(made);
                _roads.Add(made);
            }
            Rebuild(made != null ? new[] { made } : new Road[0], new[] { eraser });
            return Save();
        }

        /// <summary>지운 구간을 되돌린다</summary>
        /// <returns>저장하지 못했으면 그 까닭</returns>
        public string Restore(RoadEraser eraser)
        {
            _erasers.Remove(eraser);
            Rebuild(new Road[0], new[] { eraser });
            return Save();
        }

        /// <summary>구간 from 부터 to 까지 지운다. 남은 쪽이 둘이면 두 길이 된다</summary>
        /// <returns>저장하지 못했으면 그 까닭</returns>
        public string RemoveLegs(Road road, int from, int to)
        {
            List<RoadPoint> points = road.CopyPoints();
            Road before = from >= 1 ? new Road(road.Kind, road.Width, points.GetRange(0, from + 1), road.Origin) : null;
            int rest = points.Count - to - 1;
            Road after = rest >= 2 ? new Road(road.Kind, road.Width, points.GetRange(to + 1, rest), road.Origin) : null;
            return Replace(road, before, after);
        }

        /// <summary>그 자리에서 가장 가까운 지운 자리. reach 안에 없으면 null</summary>
        public RoadEraser FindEraser(double x, double y, double reach)
        {
            RoadEraser found = null;
            foreach (RoadEraser eraser in _erasers)
            {
                if (x < eraser.MinX - reach || x > eraser.MaxX + reach || y < eraser.MinY - reach || y > eraser.MaxY + reach) continue;
                double distance = eraser.GetDistance(x, y);
                if (distance >= reach) continue;
                reach = distance;
                found = eraser;
            }
            return found;
        }

        /// <summary>그 자리에서 길까지의 거리가 reach 보다 가까운 가장 가까운 토막. 거리는 길가에서 잰다</summary>
        /// <param name="skip">보지 않을 길 (지금 긋는 길). null 이면 모두 본다</param>
        public bool FindNearest(double x, double y, float reach, Road skip, out Road road, out RoadSegment segment, out double nearX, out double nearY)
        {
            road = null;
            segment = default(RoadSegment);
            nearX = x;
            nearY = y;
            double best = reach;
            foreach (Road candidate in _roads)
            {
                if (candidate == skip) continue;
                foreach (RoadSegment piece in candidate.Segments)
                {
                    double distance = piece.GetDistance(x, y, out double px, out double py) - piece.Half;
                    if (distance >= best) continue;
                    best = distance;
                    road = candidate;
                    segment = piece;
                    nearX = px;
                    nearY = py;
                }
            }
            return road != null;
        }

        /// <summary>존에 닿는 길. 없으면 null</summary>
        public RoadZone FindZone(int zoneX, int zoneY)
        {
            return _zones.Find(zoneX, zoneY);
        }

        /// <summary>중간 거리의 타일(1,024 m)에 닿는 길. 거리가 적히는 160 m 둘레까지 본다. 없으면 null</summary>
        public RoadZone FindTile(int tileX, int tileY)
        {
            return _tiles.Find(tileX, tileY);
        }

        /// <summary>중간 거리의 타일에 닿는 길이 바뀔 때마다 달라지는 값. 닿은 적이 없으면 0</summary>
        public int GetTileVersion(int tileX, int tileY)
        {
            return _tiles.GetVersion(tileX, tileY);
        }

        public IReservedArea[] FindAreas(int zoneX, int zoneY)
        {
            return _zones.Zones.TryGetValue((zoneX, zoneY), out RoadZone[] zone) ? zone : null;
        }

        public int GetVersion(int zoneX, int zoneY)
        {
            return _zones.GetVersion(zoneX, zoneY);
        }

        public bool IsReserved(double worldX, double worldY, float margin)
        {
            const float SIZE = Constants.TERRAIN_ZONE_SIZE;
            RoadZone zone = FindZone((int)Math.Floor(worldX / SIZE), (int)Math.Floor(worldY / SIZE));
            return zone != null && zone.IsNear(worldX, worldY, margin);
        }

        /// <summary>길의 높이를 정한다. 끝이 다른 길에 닿으면 그 길의 높이에 맞춘다</summary>
        /// <param name="skip">높이를 따르지 않을 길 (지금 이어 긋는 길). null 이면 모두 따른다</param>
        public void Profile(Road road, Road skip = null)
        {
            if (road.Origin == RoadOrigin.City) return;     // 도성의 길은 터를 고른 땅을 그대로 따른다
            _profiler?.Apply(road, (x, y) => FindHeight(x, y, road, skip));
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        /// <summary>그 자리에 있는 다른 길의 높이. 없으면 null</summary>
        private float? FindHeight(double x, double y, Road road, Road skip)
        {
            const double REACH = 0.6;       // 붙은 것으로 보는 거리 (m). 길에 붙이면 가운데에 놓인다
            foreach (Road other in _roads)
            {
                if (other == road || other == skip || other.Heights == null) continue;
                foreach (RoadSegment segment in other.Segments)
                {
                    if (segment.GetDistance(x, y, out double px, out double py) >= REACH) continue;

                    double dx = segment.X1 - segment.X0, dy = segment.Y1 - segment.Y0, length = dx * dx + dy * dy;
                    double t = length > 0.0 ? ((px - segment.X0) * dx + (py - segment.Y0) * dy) / length : 0.0;
                    return segment.Z0 + (segment.Z1 - segment.Z0) * (float)t;
                }
            }
            return null;
        }

        /// <summary>네모마다 닿는 길을 다시 나누고, 바뀐 것이 닿는 네모의 버전을 올린다</summary>
        private void Rebuild(IReadOnlyList<Road> roads, IReadOnlyList<RoadEraser> erasers)
        {
            _version++;
            Rebuild(_zones, roads, erasers);
            Rebuild(_tiles, roads, erasers);
        }

        private void Rebuild(Map map, IReadOnlyList<Road> touchedRoads, IReadOnlyList<RoadEraser> touchedErasers)
        {
            Dictionary<(int, int), List<RoadSegment>> pieces = new Dictionary<(int, int), List<RoadSegment>>();
            Dictionary<(int, int), List<RoadEraser>> gone = new Dictionary<(int, int), List<RoadEraser>>();
            List<(int, int)> keys = new List<(int, int)>(4);
            foreach (Road road in _roads)
                foreach (RoadSegment segment in road.Segments)
                {
                    keys.Clear();
                    map.Collect(segment.X0, segment.Y0, segment.X1, segment.Y1, segment.Half, keys);
                    foreach ((int, int) key in keys) Add(pieces, key, segment);
                }
            foreach (RoadEraser eraser in _erasers)
            {
                keys.Clear();
                Collect(map, eraser, keys);
                foreach ((int, int) key in keys) Add(gone, key, eraser);
            }

            Dictionary<(int, int), RoadZone[]> zones = new Dictionary<(int, int), RoadZone[]>(pieces.Count + gone.Count);
            HashSet<(int, int)> all = new HashSet<(int, int)>(pieces.Keys);
            all.UnionWith(gone.Keys);
            foreach ((int, int) key in all)
                zones.Add(key, new[]
                {
                    new RoadZone(pieces.TryGetValue(key, out List<RoadSegment> segments) ? segments.ToArray() : new RoadSegment[0],
                        gone.TryGetValue(key, out List<RoadEraser> erased) ? erased.ToArray() : new RoadEraser[0])
                });
            map.Zones = zones;      // 통째로 바꿔 끼운 뒤에 버전을 올린다

            HashSet<(int, int)> changed = new HashSet<(int, int)>();
            foreach (Road road in touchedRoads)
                foreach (RoadSegment segment in road.Segments) map.Collect(segment.X0, segment.Y0, segment.X1, segment.Y1, segment.Half, changed);
            foreach (RoadEraser eraser in touchedErasers) Collect(map, eraser, changed);
            foreach ((int, int) key in changed) map.Versions[key] = _version;
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;

            foreach (string line in File.ReadAllLines(_path))
            {
                string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) continue;
                try
                {
                    if (words[0] == "road")
                        _roads.Add(new Road((RoadKind)Enum.Parse(typeof(RoadKind), words[1]), float.Parse(words[2], CultureInfo.InvariantCulture), ReadPoints(words, 3)));
                    else if (words[0] == "high" && _roads.Count > 0)
                    {
                        float[] heights = new float[words.Length - 1];
                        for (int i = 0; i < heights.Length; i++) heights[i] = float.Parse(words[i + 1], CultureInfo.InvariantCulture);
                        _roads[_roads.Count - 1].SetHeights(heights, null);
                    }
                    else if ((words[0] == "auto" || words[0] == "city") && _roads.Count > 0)
                    {
                        RoadOrigin origin = words[0] == "auto" ? RoadOrigin.Link : RoadOrigin.City;
                        Road last = _roads[_roads.Count - 1], marked = new Road(last.Kind, last.Width, last.CopyPoints(), origin);
                        if (last.Heights != null) marked.SetHeights(last.Heights, null);
                        _roads[_roads.Count - 1] = marked;
                    }
                    else if (words[0] == "erase")
                        _erasers.Add(new RoadEraser(int.Parse(words[1], CultureInfo.InvariantCulture), ReadPoints(words, 2)));
                }
                catch (Exception e) when (e is FormatException || e is ArgumentException || e is IndexOutOfRangeException)
                {
                    Console.WriteLine($"[RoadStore] 길을 읽지 못함: {line} ({e.Message})");
                }
            }
        }

        private string Save()
        {
            StringBuilder text = new StringBuilder();
            foreach (Road road in _roads)
            {
                text.Append("road ").Append(road.Kind).Append(' ').Append(road.Width.ToString("F2", CultureInfo.InvariantCulture));
                WritePoints(text, road.CopyPoints());
                if (road.Heights != null)
                {
                    text.Append("high");
                    foreach (float height in road.Heights) text.Append(' ').Append(height.ToString("F2", CultureInfo.InvariantCulture));
                    text.AppendLine();
                }
                if (road.Origin == RoadOrigin.Link) text.AppendLine("auto");
                else if (road.Origin == RoadOrigin.City) text.AppendLine("city");
            }
            foreach (RoadEraser eraser in _erasers)
            {
                text.Append("erase ").Append(eraser.Channel);
                WritePoints(text, eraser.Points);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllText(_path, text.ToString());
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Console.WriteLine($"[RoadStore] 저장하지 못함: {e.Message}");
                return e.Message;
            }
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static void Add<T>(Dictionary<(int, int), List<T>> output, (int, int) key, T item)
        {
            if (!output.TryGetValue(key, out List<T> list)) output.Add(key, list = new List<T>());
            list.Add(item);
        }

        /// <summary>지운 자리가 닿는 네모를 모은다</summary>
        private static void Collect(Map map, RoadEraser eraser, ICollection<(int, int)> output)
        {
            const double HALF = 24.0;       // 원래 길의 폭의 절반까지 본다 (m). 고속도로 20 m 와 여유
            for (int i = 1; i < eraser.Points.Count; i++)
                map.Collect(eraser.Points[i - 1].X, eraser.Points[i - 1].Y, eraser.Points[i].X, eraser.Points[i].Y, HALF, output);
        }

        private static List<RoadPoint> ReadPoints(string[] words, int start)
        {
            List<RoadPoint> points = new List<RoadPoint>();
            for (int i = start; i + 1 < words.Length; i += 2)
                points.Add(new RoadPoint(double.Parse(words[i], CultureInfo.InvariantCulture), double.Parse(words[i + 1], CultureInfo.InvariantCulture)));
            return points;
        }

        private static void WritePoints(StringBuilder text, IReadOnlyList<RoadPoint> points)
        {
            foreach (RoadPoint point in points)
                text.Append(' ').Append(point.X.ToString("F2", CultureInfo.InvariantCulture)).Append(' ').Append(point.Y.ToString("F2", CultureInfo.InvariantCulture));
            text.AppendLine();
        }
    }
}

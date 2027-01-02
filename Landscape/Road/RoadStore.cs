using Common;
using Common.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Landscape
{
    /// <summary>
    /// # 놓은 길의 저장과 찾기 (RoadStore)
    /// 월드의 길을 파일 한 장에 둔다. 길은 존을 넘나들므로 존마다 나누지 않는다
    ///
    /// ## 파일
    /// ```
    /// road 종류 폭 x y x y ...
    /// ```
    ///
    /// > 존마다 닿는 토막은 길이 바뀔 때 한 번에 다시 나눈다. 숲과 절벽의 스레드도 읽으므로 표를 통째로 바꿔 끼운다
    /// ! 길을 바꾸는 함수는 메인 스레드에서만 부른다
    /// </summary>
    public sealed class RoadStore : IReservedLand
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float ZONE_MARGIN = 8.0f;     // 존 밖에서도 그 존의 그림에 닿는 거리 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly string _path;                                          // 저장 파일
        private readonly List<Road> _roads = new List<Road>();                  // 놓은 길
        private readonly ConcurrentDictionary<(int, int), int> _versions = new ConcurrentDictionary<(int, int), int>();     // 존 → 버전. 길을 지워도 남는다
        private volatile Dictionary<(int, int), RoadZone[]> _zones = new Dictionary<(int, int), RoadZone[]>();    // 존 → 닿는 토막
        private int _version;                                                   // 길이 바뀐 횟수

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>놓은 길</summary>
        public IReadOnlyList<Road> Roads => _roads;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>파일이 있으면 읽는다</summary>
        public RoadStore(string path)
        {
            _path = path;
            Load();
            Rebuild(_roads);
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
                _roads.Add(road);
                touched.Add(road);
            }
            Rebuild(touched);
            return Save();
        }

        /// <summary>구간 하나를 지운다. 길이 둘로 갈리면 나눠 남긴다</summary>
        /// <returns>저장하지 못했으면 그 까닭</returns>
        public string RemoveLeg(Road road, int leg)
        {
            List<RoadPoint> points = road.CopyPoints();
            Road before = leg >= 1 ? new Road(road.Kind, road.Width, points.GetRange(0, leg + 1)) : null;
            int rest = points.Count - leg - 1;
            Road after = rest >= 2 ? new Road(road.Kind, road.Width, points.GetRange(leg + 1, rest)) : null;
            return Replace(road, before, after);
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

        /// <summary>존에 닿는 토막. 없으면 null</summary>
        public RoadZone FindZone(int zoneX, int zoneY)
        {
            return _zones.TryGetValue((zoneX, zoneY), out RoadZone[] zone) ? zone[0] : null;
        }

        public IReservedArea[] FindAreas(int zoneX, int zoneY)
        {
            return _zones.TryGetValue((zoneX, zoneY), out RoadZone[] zone) ? zone : null;
        }

        public int GetVersion(int zoneX, int zoneY)
        {
            return _versions.TryGetValue((zoneX, zoneY), out int version) ? version : 0;
        }

        public bool IsReserved(double worldX, double worldY, float margin)
        {
            const float SIZE = Constants.TERRAIN_ZONE_SIZE;
            RoadZone zone = FindZone((int)Math.Floor(worldX / SIZE), (int)Math.Floor(worldY / SIZE));
            return zone != null && zone.IsNear(worldX, worldY, margin);
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        /// <summary>존마다의 토막을 다시 나누고, 바뀐 길이 닿는 존의 버전을 올린다</summary>
        private void Rebuild(IReadOnlyList<Road> touched)
        {
            Dictionary<(int, int), List<RoadSegment>> pieces = new Dictionary<(int, int), List<RoadSegment>>();
            List<(int, int)> keys = new List<(int, int)>(4);
            foreach (Road road in _roads)
                foreach (RoadSegment segment in road.Segments)
                {
                    CollectZones(segment, keys);
                    foreach ((int, int) key in keys)
                    {
                        if (!pieces.TryGetValue(key, out List<RoadSegment> list)) pieces.Add(key, list = new List<RoadSegment>());
                        list.Add(segment);
                    }
                }

            Dictionary<(int, int), RoadZone[]> zones = new Dictionary<(int, int), RoadZone[]>(pieces.Count);
            foreach (KeyValuePair<(int, int), List<RoadSegment>> pair in pieces) zones.Add(pair.Key, new[] { new RoadZone(pair.Value.ToArray()) });
            _zones = zones;

            HashSet<(int, int)> changed = new HashSet<(int, int)>();
            foreach (Road road in touched)
                foreach (RoadSegment segment in road.Segments)
                {
                    CollectZones(segment, keys);
                    changed.UnionWith(keys);
                }
            if (changed.Count == 0) return;
            _version++;
            foreach ((int, int) key in changed) _versions[key] = _version;
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;

            foreach (string line in File.ReadAllLines(_path))
            {
                string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0 || words[0] != "road") continue;
                try
                {
                    RoadKind kind = (RoadKind)Enum.Parse(typeof(RoadKind), words[1]);
                    float width = float.Parse(words[2], CultureInfo.InvariantCulture);
                    List<RoadPoint> points = new List<RoadPoint>();
                    for (int i = 3; i + 1 < words.Length; i += 2)
                        points.Add(new RoadPoint(double.Parse(words[i], CultureInfo.InvariantCulture), double.Parse(words[i + 1], CultureInfo.InvariantCulture)));
                    _roads.Add(new Road(kind, width, points));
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
                for (int i = 0; i < road.PointCount; i++)
                {
                    RoadPoint point = road.GetPoint(i);
                    text.Append(' ').Append(point.X.ToString("F2", CultureInfo.InvariantCulture)).Append(' ').Append(point.Y.ToString("F2", CultureInfo.InvariantCulture));
                }
                text.AppendLine();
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
        /// <summary>토막이 닿는 존 (여유 포함)</summary>
        private static void CollectZones(RoadSegment segment, List<(int, int)> output)
        {
            const double SIZE = Constants.TERRAIN_ZONE_SIZE;
            output.Clear();
            double reach = segment.Half + ZONE_MARGIN;
            int x0 = (int)Math.Floor((Math.Min(segment.X0, segment.X1) - reach) / SIZE), x1 = (int)Math.Floor((Math.Max(segment.X0, segment.X1) + reach) / SIZE);
            int y0 = (int)Math.Floor((Math.Min(segment.Y0, segment.Y1) - reach) / SIZE), y1 = (int)Math.Floor((Math.Max(segment.Y0, segment.Y1) + reach) / SIZE);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    output.Add((x, y));
        }
    }
}

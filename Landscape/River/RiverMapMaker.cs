using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using Terrain.Streamer;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 강의 지도 만들기 (RiverMapMaker)
    /// 구워 둔 지형에서 수면의 높이와 물이 흐르는 쪽을 구한다. 지형은 바꾸지 않는다
    ///
    /// ## 수면의 높이를 아는 까닭
    /// 굽는 페이지는 강을 **물가에서 0, 가운데로 갈수록 깊게** 판다. 그래서 물가의 테두리에는 파기 전의 높이가 남아 있다
    ///
    /// ## 차례
    /// 1. 물가까지의 거리(`mid_feature.pack`)에서 물인 칸을 모으고, 고도(`near_elev.pack`)에서 테두리의 높이를 읽는다
    /// 2. 이어진 물길마다 가장 낮은 끝을 하류로 보고, 물길을 따라 잰 거리로 16 m 토막을 낸다
    /// 3. 토막마다 양쪽 물가의 가운데 높이를 수면으로 한다. 낮은 쪽 물가보다 `MAX_RISE` 넘게 높이지는 않는다
    /// 4. 하류로 갈수록 높아지지 않게 고르고 토막 사이를 부드럽게 잇는다. 폴리곤이 만나 높이가 끊긴 곳은 여울이 된다
    ///
    /// - 폭에 견주어 길지 않은 물(못, 저수지)은 흐르지 않는 것으로 보고 한 높이로 둔다
    /// - 정밀한 고도가 있는 존에서만 만든다
    /// - 양쪽 물가의 높이가 다르면 어느 쪽에도 꼭 맞지 않는다. 땅은 `RiverBed` 가 수면에 맞춰 다듬는다
    /// > 백그라운드에서 부른다. 파일만 읽는다
    /// </summary>
    public sealed class RiverMapMaker
    {
        public const float BANK_REACH = 20.0f;              // 물가의 바깥으로 수면을 이어 적는 거리 (m). RiverBed.REACH 보다 두 칸 넘게 커야 한다
        private const int ZONE = 256;                       // 존 한 변 (m)
        private const int TILE = FeatureSdfStreamer.TILE_WORLD_SIZE;        // 거리 그림의 타일 한 변 (m)
        private const int PIXELS = FeatureSdfStreamer.TILE_PIXEL_SIZE;      // 거리 그림의 타일 한 변의 텍셀 수
        private const int TILE_RANGE = 64;                  // 원점에서 이만큼의 타일까지 살핀다
        private const int NODES = TILE / RiverMap.CELL;     // 타일 한 변의 칸 수
        private const float WATER_EDGE = 0.5f;              // 물가까지의 거리가 이보다 작으면 물로 본다 (m). 가는 하천이 끊기지 않게 조금 넉넉히 둔다
        private const float RIM_INSIDE = 1.2f;              // 테두리로 보는 폭: 물 안쪽 (m)
        private const float RIM_OUTSIDE = 0.3f;             // 테두리로 보는 폭: 물 바깥쪽 (m)
        private const float SHORE = 4.5f;                   // 물가에서 이보다 가까운 칸만 테두리를 찾는다 (m)
        private const float SECTION = 16.0f;                // 토막의 길이 (m)
        private const float LOW_RANK = 0.25f;               // 낮은 쪽 물가: 토막의 테두리 높이를 늘어놓아 이 자리 (0 ~ 1)
        private const float HIGH_RANK = 0.75f;              // 높은 쪽 물가: 이 자리 (0 ~ 1)
        private const float STILL_RANK = 0.5f;              // 흐르지 않는 물: 토막들의 높이 가운데 이 자리 (0 ~ 1)
        private const float MAX_RISE = 0.5f;                // 수면이 낮은 쪽 물가보다 높을 수 있는 정도 (m)
        private const float MAX_SINK = 1.0f;                // 하류로 갈수록 낮아지게 고르며 낮추는 최대 높이 (m)
        private const int EVEN_STEPS = 3;                   // 고르기 전에 이웃 토막과 섞는 횟수. 튀는 토막 하나가 하류를 모두 낮추지 않게 한다
        private const int BLEND_STEPS = 2;                  // 고른 뒤에 이웃 토막과 섞는 횟수
        private const int BANK_STEPS = 3;                   // 물가의 원래 높이를 물가를 따라 고르는 횟수 (한 번에 4 m)
        private const float MIN_DEPTH = 0.2f;               // 가장 깊은 곳에 남기는 물 (m). 높이가 끊긴 곳에서도 물길이 이어진다
        private const int SMOOTH_STEPS = 8;                 // 칸 사이를 부드럽게 잇는 횟수 (한 번에 4 m)
        private const float STILL_RATIO = 3.0f;             // 길이가 폭의 이 배수보다 짧으면 흐르지 않는 물이다
        private const int MIN_NODES = 6;                    // 이보다 작은 물은 버린다 (칸)
        private const float BASE_SPEED = 0.35f;             // 평평한 강의 빠르기 (m/s)
        private const float MAX_SPEED = 2.6f;               // 가장 빠른 물 (m/s)
        private static readonly int[] STEP_X = { 1, 1, 0, -1, -1, -1, 0, 1 };       // 이웃 여덟
        private static readonly int[] STEP_Y = { 0, 1, 1, 1, 0, -1, -1, -1 };       // 이웃 여덟

        /// <summary>물길을 따라 16 m 마다 자른 토막</summary>
        private sealed class Section
        {
            public int Bin;                                                 // 하류에서 몇 번째인가
            public readonly List<int> Nodes = new List<int>();              // 칸
            public readonly HashSet<int> Down = new HashSet<int>();         // 바로 아래 토막
            public readonly HashSet<int> Up = new HashSet<int>();           // 바로 위 토막
            public float Target;                                            // 양쪽 물가에서 구한 수면 (m, NaN = 테두리를 찾지 못함)
            public float Highest;                                           // 수면이 이보다 높아지지 않는다 (m)
            public float Level;                                             // 수면 (m)
            public float Floor;                                             // 수면이 이보다 낮아지지 않는다 (m). 강바닥의 낮은 곳에서 조금 위
        }

        private readonly TilePackReader _elevation;         // 1 m 간격의 고도
        private readonly TilePackReader _feature;           // 물가까지의 거리
        private readonly Dictionary<int, int> _index = new Dictionary<int, int>();      // 칸의 자리 -> 번호
        private readonly List<int> _x = new List<int>();            // 칸 X (월드 / 4 m)
        private readonly List<int> _y = new List<int>();            // 칸 Y
        private readonly List<float> _shore = new List<float>();    // 물가까지의 거리 (m)
        private readonly List<bool> _isWater = new List<bool>();    // 물인가. 아니면 물가의 바깥
        private readonly List<float> _rim = new List<float>();      // 테두리의 높이 (m, NaN = 없음)
        private readonly List<float> _bed = new List<float>();      // 강바닥의 높이 (m)
        private float[] _level;                                     // 수면 (m, NaN = 없음)
        private float[] _flowX;                                     // 흐름 X (m/s)
        private float[] _flowY;                                     // 흐름 Y (m/s)
        private float[] _bank;                                      // 가까운 물가의 원래 높이 (m, NaN = 모름)
        private int[] _distance;                                    // 하류에서 물길을 따라 잰 거리 (0.4 m 단위, -1 = 아직)

        /// <summary>찾은 물길의 수</summary>
        public int RiverCount { get; private set; }

        /// <summary>가장 긴 물길의 길이 (m)</summary>
        public float LongestLength { get; private set; }

        /// <summary>가장 낮은 수면 (m)</summary>
        public float LowestLevel { get; private set; } = float.MaxValue;

        /// <summary>가장 높은 수면 (m)</summary>
        public float HighestLevel { get; private set; } = float.MinValue;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="elevation">`near_elev.pack`</param>
        /// <param name="feature">`mid_feature.pack`</param>
        public RiverMapMaker(TilePackReader elevation, TilePackReader feature)
        {
            _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
            _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        }

        /// <summary>지도를 만든다. 한 번만 부른다.</summary>
        public RiverMap Make()
        {
            for (int tileY = -TILE_RANGE; tileY < TILE_RANGE; tileY++)
                for (int tileX = -TILE_RANGE; tileX < TILE_RANGE; tileX++)
                    if (_feature.HasTile(tileX, tileY)) ReadTile(tileX, tileY);

            _level = new float[_x.Count];
            _flowX = new float[_x.Count];
            _flowY = new float[_x.Count];
            _distance = new int[_x.Count];
            for (int i = 0; i < _x.Count; i++)
            {
                _level[i] = float.NaN;
                _distance[i] = -1;
            }

            foreach (List<int> river in FindRivers()) Solve(river);
            ExtendToBank();
            SpreadBank();
            return Pack();
        }

        /// <summary>타일 하나에서 물과 물가의 칸을 모은다.</summary>
        private void ReadTile(int tileX, int tileY)
        {
            byte[] bytes = _feature.RentAndRead(tileX, tileY);
            if (bytes == null) return;

            float[] shore;
            try
            {
                if (_feature.TileBytes < FeatureSdfStreamer.RAW_FILE_BYTES) return;
                shore = new float[PIXELS * PIXELS];
                for (int i = 0; i < shore.Length; i++)
                    shore[i] = (BitConverter.ToUInt16(bytes, i * 8) / (float)ushort.MaxValue - 0.5f) * 2.0f * FeatureSdfStreamer.SDF_RANGE;
            }
            finally { ArrayPool<byte>.Shared.Return(bytes); }

            float[] heights = new float[(ZONE + 1) * (ZONE + 1)];
            int zones = TILE / ZONE, nodes = ZONE / RiverMap.CELL;
            for (int zoneY = 0; zoneY < zones; zoneY++)
            {
                for (int zoneX = 0; zoneX < zones; zoneX++)
                {
                    if (!_elevation.HasTile(tileX * zones + zoneX, tileY * zones + zoneY)) continue;

                    bool isRead = false;        // 물이 있는 존의 고도만 읽는다
                    for (int j = zoneY * nodes; j < (zoneY + 1) * nodes; j++)
                    {
                        for (int i = zoneX * nodes; i < (zoneX + 1) * nodes; i++)
                        {
                            float here = shore[j * 2 * PIXELS + i * 2];
                            if (here > BANK_REACH) continue;

                            bool isWater = GetNearest(shore, i * 2, j * 2) <= WATER_EDGE;
                            if (isWater && !isRead)
                            {
                                if (!ReadHeights(tileX * zones + zoneX, tileY * zones + zoneY, heights)) goto next;
                                isRead = true;
                            }
                            _index.Add(GetKey(tileX * NODES + i, tileY * NODES + j), _x.Count);
                            _x.Add(tileX * NODES + i);
                            _y.Add(tileY * NODES + j);
                            _shore.Add(here);
                            _isWater.Add(isWater);
                            int localX = (i - zoneX * nodes) * RiverMap.CELL, localY = (j - zoneY * nodes) * RiverMap.CELL;
                            _bed.Add(isWater ? heights[localY * (ZONE + 1) + localX] : float.NaN);
                            _rim.Add(isWater && here > -SHORE ? FindRim(heights, localX, localY, shore, zoneX * ZONE, zoneY * ZONE) : float.NaN);
                        }
                    }
                next:;
                }
            }
        }

        /// <summary>칸 둘레의 테두리에서 가장 높은 땅. 파기 전의 높이에 가장 가깝다. 테두리가 없으면 NaN</summary>
        private static float FindRim(float[] heights, int localX, int localY, float[] shore, int offsetX, int offsetY)
        {
            float rim = float.NaN;
            for (int y = Math.Max(0, localY - RiverMap.CELL); y <= Math.Min(ZONE, localY + RiverMap.CELL); y++)
            {
                for (int x = Math.Max(0, localX - RiverMap.CELL); x <= Math.Min(ZONE, localX + RiverMap.CELL); x++)
                {
                    float distance = SampleShore(shore, offsetX + x, offsetY + y);
                    if (distance < -RIM_INSIDE || distance > RIM_OUTSIDE) continue;

                    float height = heights[y * (ZONE + 1) + x];
                    if (!(height <= rim)) rim = height;     // rim 이 NaN 이면 바뀐다
                }
            }
            return rim;
        }

        /// <summary>이어진 물끼리 묶는다.</summary>
        private List<List<int>> FindRivers()
        {
            List<List<int>> rivers = new List<List<int>>();
            bool[] isFound = new bool[_x.Count];
            for (int start = 0; start < _x.Count; start++)
            {
                if (!_isWater[start] || isFound[start]) continue;

                List<int> river = new List<int> { start };
                isFound[start] = true;
                for (int head = 0; head < river.Count; head++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        int next = FindWater(river[head], k);
                        if (next < 0 || isFound[next]) continue;
                        isFound[next] = true;
                        river.Add(next);
                    }
                }
                if (river.Count >= MIN_NODES) rivers.Add(river);
            }
            return rivers;
        }

        /// <summary>물길 하나의 수면과 흐름을 구한다.</summary>
        private void Solve(List<int> river)
        {
            List<int> mouth = FindMouth(river);
            if (mouth == null) return;

            int longest = MeasureDistance(mouth);
            float length = longest * 0.4f, width = river.Count * RiverMap.CELL * RiverMap.CELL / Math.Max(length, 1.0f);
            List<Section> sections = MakeSections(river);
            FillTargets(sections);
            RiverCount++;
            LongestLength = Math.Max(LongestLength, length);

            bool isStill = length < width * STILL_RATIO;
            if (isStill)
            {
                List<float> targets = new List<float>();
                foreach (Section section in sections) targets.Add(section.Target);
                float level = GetRank(targets, STILL_RANK);
                foreach (Section section in sections) section.Level = level;
            }
            else SmoothSections(sections);

            foreach (Section section in sections)
            {
                LowestLevel = Math.Min(LowestLevel, section.Level);
                HighestLevel = Math.Max(HighestLevel, section.Level);
                foreach (int node in section.Nodes) _level[node] = section.Level;
            }
            if (isStill) return;

            SetFlow(sections);
            float[] buffer = new float[river.Count];
            for (int i = 0; i < SMOOTH_STEPS; i++)
            {
                Smooth(river, _level, buffer);
                Smooth(river, _flowX, buffer);
                Smooth(river, _flowY, buffer);
            }

            // 높이가 끊긴 곳에서는 부드럽게 잇느라 수면이 강바닥 밑으로 내려간다. 바닥 위로 올려 물길을 잇는다
            foreach (Section section in sections)
                foreach (int node in section.Nodes) _level[node] = Math.Max(_level[node], section.Floor);
            Smooth(river, _level, buffer);
            Smooth(river, _level, buffer);
        }

        /// <summary>물이 빠져나가는 끝. 지도의 끝에 닿아 있으면 그 폭 전체를 돌려준다. 테두리가 하나도 없으면 null</summary>
        private List<int> FindMouth(List<int> river)
        {
            int lowest = -1, lowestOut = -1;
            float height = float.MaxValue, heightOut = float.MaxValue;
            foreach (int node in river)
            {
                float rim = GetAverageRim(node);
                if (float.IsNaN(rim)) continue;
                if (rim < height)
                {
                    height = rim;
                    lowest = node;
                }
                if (rim < heightOut && IsMapEdge(node))
                {
                    heightOut = rim;
                    lowestOut = node;
                }
            }
            if (lowest < 0) return null;
            if (lowestOut < 0 || heightOut > height + 1.0f) return new List<int> { lowest };

            // 지도의 끝을 따라 이어진 칸. 한 점에서 시작하면 물이 그 점으로 몰려 흐른다
            List<int> mouth = new List<int> { lowestOut };
            HashSet<int> found = new HashSet<int>(mouth);
            for (int head = 0; head < mouth.Count; head++)
            {
                for (int k = 0; k < 8; k++)
                {
                    int next = FindWater(mouth[head], k);
                    if (next >= 0 && IsMapEdge(next) && found.Add(next)) mouth.Add(next);
                }
            }
            return mouth;
        }

        /// <summary>하류에서 물길을 따라 거리를 잰다. 가장 먼 거리를 돌려준다. (걸음의 길이가 10 과 14 뿐이라 통 열다섯을 돌려 쓴다)</summary>
        private int MeasureDistance(List<int> mouth)
        {
            const int BUCKETS = 15;
            List<int>[] buckets = new List<int>[BUCKETS];
            for (int i = 0; i < BUCKETS; i++) buckets[i] = new List<int>();
            foreach (int node in mouth) _distance[node] = 0;
            buckets[0].AddRange(mouth);

            int left = mouth.Count, longest = 0;
            for (int distance = 0; left > 0; distance++)
            {
                List<int> bucket = buckets[distance % BUCKETS];
                for (int i = 0; i < bucket.Count; i++)
                {
                    int node = bucket[i];
                    left--;
                    if (_distance[node] != distance) continue;      // 더 가까운 길로 이미 지나갔다

                    longest = distance;
                    for (int k = 0; k < 8; k++)
                    {
                        int next = FindWater(node, k), far = distance + ((k & 1) == 0 ? 10 : 14);
                        if (next < 0 || (_distance[next] >= 0 && _distance[next] <= far)) continue;
                        _distance[next] = far;
                        buckets[far % BUCKETS].Add(next);
                        left++;
                    }
                }
                bucket.Clear();
            }
            return longest;
        }

        /// <summary>거리가 비슷하고 이어진 칸끼리 토막으로 묶고, 위아래 토막을 잇는다. 섬에서 갈라지면 토막도 둘이 된다.</summary>
        private List<Section> MakeSections(List<int> river)
        {
            const int LENGTH = (int)(SECTION * 2.5f);       // 토막의 길이 (0.4 m 단위)
            List<Section> sections = new List<Section>();
            Dictionary<int, int> owner = new Dictionary<int, int>(river.Count);
            foreach (int start in river)
            {
                if (owner.ContainsKey(start)) continue;

                Section section = new Section { Bin = _distance[start] / LENGTH };
                section.Nodes.Add(start);
                owner.Add(start, sections.Count);
                for (int head = 0; head < section.Nodes.Count; head++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        int next = FindWater(section.Nodes[head], k);
                        if (next < 0 || _distance[next] / LENGTH != section.Bin || owner.ContainsKey(next)) continue;
                        owner.Add(next, sections.Count);
                        section.Nodes.Add(next);
                    }
                }
                sections.Add(section);
            }

            foreach (int node in river)
            {
                int here = owner[node];
                for (int k = 0; k < 8; k++)
                {
                    int next = FindWater(node, k);
                    if (next < 0) continue;
                    int there = owner[next];
                    if (sections[there].Bin < sections[here].Bin) sections[here].Down.Add(there);
                    else if (sections[there].Bin > sections[here].Bin) sections[here].Up.Add(there);
                }
            }
            return sections;
        }

        /// <summary>토막마다 양쪽 물가의 높이에서 수면을 정한다. 테두리가 없는 토막은 이웃에서 받는다.</summary>
        private void FillTargets(List<Section> sections)
        {
            List<float> rims = new List<float>(), beds = new List<float>();
            foreach (Section section in sections)
            {
                rims.Clear();
                beds.Clear();
                foreach (int node in section.Nodes)
                {
                    if (!float.IsNaN(_rim[node])) rims.Add(_rim[node]);
                    beds.Add(_bed[node]);
                }
                if (rims.Count == 0)
                {
                    section.Target = float.NaN;
                    section.Floor = GetRank(beds, 0.1f);
                    continue;
                }
                float low = GetRank(rims, LOW_RANK), high = GetRank(rims, HIGH_RANK), bed = GetRank(beds, 0.1f);
                section.Highest = low + MAX_RISE;
                section.Target = Math.Min((low + high) * 0.5f, section.Highest);
                section.Floor = Math.Min(section.Target, bed + MIN_DEPTH);
            }

            for (bool isLeft = true; isLeft;)
            {
                isLeft = false;
                bool isFilled = false;
                foreach (Section section in sections)
                {
                    if (!float.IsNaN(section.Target)) continue;
                    float target = float.NaN;
                    foreach (int other in Around(section))
                        if (!(sections[other].Target >= target)) target = sections[other].Target;
                    if (float.IsNaN(target)) isLeft = true;
                    else
                    {
                        section.Target = target;
                        section.Highest = target + MAX_RISE;
                        isFilled = true;
                    }
                }
                if (!isFilled) break;
            }
        }

        /// <summary>
        /// 하류로 갈수록 높아지지 않게 고르고 이웃 토막끼리 부드럽게 잇는다.
        /// 상류에서 본 가장 낮은 값만 쓰면 낮은 토막 하나가 하류를 모두 낮춘다. 하류에서 본 가장 높은 값과의 가운데를 쓴다
        /// </summary>
        private static void SmoothSections(List<Section> sections)
        {
            float[] values = new float[sections.Count], buffer = new float[sections.Count];
            for (int i = 0; i < values.Length; i++) values[i] = sections[i].Target;
            for (int step = 0; step < EVEN_STEPS; step++) Blend(sections, values, buffer);

            int[] order = new int[sections.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => sections[b].Bin.CompareTo(sections[a].Bin));      // 상류부터
            float[] lows = (float[])values.Clone(), highs = (float[])values.Clone();
            foreach (int i in order)
                foreach (int down in sections[i].Down) lows[down] = Math.Min(lows[down], lows[i]);
            for (int k = order.Length - 1; k >= 0; k--)
                foreach (int up in sections[order[k]].Up) highs[up] = Math.Max(highs[up], highs[order[k]]);

            for (int i = 0; i < values.Length; i++)
                values[i] = Math.Max(sections[i].Target - MAX_SINK, Math.Min(sections[i].Highest, (lows[i] + highs[i]) * 0.5f));
            for (int step = 0; step < BLEND_STEPS; step++) Blend(sections, values, buffer);
            for (int i = 0; i < values.Length; i++) sections[i].Level = Math.Max(values[i], sections[i].Floor);
        }

        /// <summary>토막마다 이웃과 섞는다.</summary>
        private static void Blend(List<Section> sections, float[] values, float[] buffer)
        {
            for (int i = 0; i < values.Length; i++)
            {
                float sum = values[i] * 2.0f;
                int count = 2;
                foreach (int other in Around(sections[i]))
                {
                    sum += values[other];
                    count++;
                }
                buffer[i] = sum / count;
            }
            Array.Copy(buffer, values, values.Length);
        }

        /// <summary>칸마다 하류 쪽을 가리키게 한다. 가파를수록, 물가에서 멀수록 빠르다.</summary>
        private void SetFlow(List<Section> sections)
        {
            foreach (Section section in sections)
            {
                float rise = 0.0f, deepest = 0.0f;
                foreach (int up in section.Up) rise = Math.Max(rise, sections[up].Level - section.Level);
                foreach (int down in section.Down) rise = Math.Max(rise, section.Level - sections[down].Level);
                foreach (int node in section.Nodes) deepest = Math.Max(deepest, -_shore[node]);
                float speed = Math.Min(MAX_SPEED, BASE_SPEED + 6.0f * (float)Math.Sqrt(Math.Max(0.0f, rise) / SECTION));

                foreach (int node in section.Nodes)
                {
                    float x = 0.0f, y = 0.0f;
                    for (int k = 0; k < 8; k++)
                    {
                        int next = FindWater(node, k);
                        if (next < 0) continue;
                        float fall = (_distance[node] - _distance[next]) / ((k & 1) == 0 ? 10.0f : 14.0f);
                        x += STEP_X[k] * fall;
                        y += STEP_Y[k] * fall;
                    }
                    float size = (float)Math.Sqrt(x * x + y * y);
                    if (size < 1e-4f) continue;

                    float middle = deepest < 1.0f ? 1.0f : Math.Min(1.0f, Math.Max(0.0f, -_shore[node]) / (deepest * 0.6f));
                    float here = speed * (0.45f + 0.55f * middle);
                    _flowX[node] = x / size * here;
                    _flowY[node] = y / size * here;
                }
            }
        }

        /// <summary>물끼리만 섞는다.</summary>
        private void Smooth(List<int> river, float[] values, float[] buffer)
        {
            for (int i = 0; i < river.Count; i++)
            {
                float sum = values[river[i]] * 2.0f;
                int count = 2;
                for (int k = 0; k < 8; k++)
                {
                    int next = FindWater(river[i], k);
                    if (next < 0) continue;
                    sum += values[next];
                    count++;
                }
                buffer[i] = sum / count;
            }
            for (int i = 0; i < river.Count; i++) values[river[i]] = buffer[i];
        }

        /// <summary>물가의 바깥으로 수면을 이어 적는다.</summary>
        private void ExtendToBank()
        {
            List<(int, float, float, float)> found = new List<(int, float, float, float)>();
            for (int step = 0; step < (int)(BANK_REACH / RiverMap.CELL) + 1; step++)
            {
                found.Clear();
                for (int i = 0; i < _x.Count; i++)
                {
                    if (!float.IsNaN(_level[i])) continue;

                    float level = 0.0f, x = 0.0f, y = 0.0f;
                    int count = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        if (!_index.TryGetValue(GetKey(_x[i] + STEP_X[k], _y[i] + STEP_Y[k]), out int next) || float.IsNaN(_level[next])) continue;
                        level += _level[next];
                        x += _flowX[next];
                        y += _flowY[next];
                        count++;
                    }
                    if (count > 0) found.Add((i, level / count, x / count, y / count));
                }
                foreach ((int node, float level, float x, float y) in found)
                {
                    _level[node] = level;
                    _flowX[node] = x;
                    _flowY[node] = y;
                }
            }
        }

        /// <summary>물가의 원래 높이를 물가를 따라 고르고, 물의 안팎으로 이어 적는다. 높은 쪽과 낮은 쪽은 멀어서 섞이지 않는다</summary>
        private void SpreadBank()
        {
            _bank = _rim.ToArray();
            float[] next = new float[_bank.Length];
            int spread = (int)(BANK_REACH / RiverMap.CELL) + 1;
            for (int step = 0; step < BANK_STEPS + spread; step++)
            {
                bool isEven = step < BANK_STEPS;        // 앞의 몇 번은 테두리끼리 고르고, 뒤에는 빈 칸을 채운다
                for (int i = 0; i < _bank.Length; i++)
                {
                    next[i] = _bank[i];
                    if (float.IsNaN(_bank[i]) == isEven) continue;

                    float sum = isEven ? _bank[i] * 2.0f : 0.0f;
                    int count = isEven ? 2 : 0;
                    for (int k = 0; k < 8; k++)
                    {
                        if (!_index.TryGetValue(GetKey(_x[i] + STEP_X[k], _y[i] + STEP_Y[k]), out int other) || float.IsNaN(_bank[other])) continue;
                        sum += _bank[other];
                        count++;
                    }
                    if (count > 0) next[i] = sum / count;
                }
                float[] swap = _bank;
                _bank = next;
                next = swap;
            }
        }

        /// <summary>존마다 나누어 담는다. 가장자리의 칸은 이웃 존에도 담는다.</summary>
        private RiverMap Pack()
        {
            const int NODES_PER_ZONE = RiverMap.SIDE - 1;
            RiverMap map = new RiverMap();
            for (int i = 0; i < _x.Count; i++)
            {
                if (float.IsNaN(_level[i])) continue;

                int zoneX = FloorDivide(_x[i], NODES_PER_ZONE), zoneY = FloorDivide(_y[i], NODES_PER_ZONE);
                int localX = _x[i] - zoneX * NODES_PER_ZONE, localY = _y[i] - zoneY * NODES_PER_ZONE;
                Put(map, zoneX, zoneY, localX, localY, i);
                if (localX == 0) Put(map, zoneX - 1, zoneY, NODES_PER_ZONE, localY, i);
                if (localY == 0) Put(map, zoneX, zoneY - 1, localX, NODES_PER_ZONE, i);
                if (localX == 0 && localY == 0) Put(map, zoneX - 1, zoneY - 1, NODES_PER_ZONE, NODES_PER_ZONE, i);
            }
            return map;
        }

        private void Put(RiverMap map, int zoneX, int zoneY, int localX, int localY, int node)
        {
            RiverMap.Zone zone = map.Find(zoneX, zoneY);
            if (zone == null)
            {
                float[] data = new float[RiverMap.SIDE * RiverMap.SIDE * RiverMap.Zone.CHANNELS];
                for (int i = 0; i < data.Length; i += RiverMap.Zone.CHANNELS) data[i] = float.NaN;
                zone = new RiverMap.Zone(zoneX, zoneY, data);
                map.Add(zone);
            }
            int index = (localY * RiverMap.SIDE + localX) * RiverMap.Zone.CHANNELS;
            zone.Data[index] = _level[node];
            zone.Data[index + 1] = _flowX[node];
            zone.Data[index + 2] = _flowY[node];
            zone.Data[index + 3] = _shore[node];
            zone.Data[index + 4] = float.IsNaN(_bank[node]) ? _level[node] : _bank[node];
        }

        private bool ReadHeights(int zoneX, int zoneY, float[] heights)
        {
            byte[] bytes = _elevation.RentAndRead(zoneX, zoneY);
            if (bytes == null) return false;
            try
            {
                if (_elevation.TileBytes < heights.Length * sizeof(float)) return false;
                Buffer.BlockCopy(bytes, 0, heights, 0, heights.Length * sizeof(float));
                return true;
            }
            finally { ArrayPool<byte>.Shared.Return(bytes); }
        }

        /// <summary>이웃한 물의 번호. 물이 아니면 -1</summary>
        private int FindWater(int node, int direction)
        {
            return _index.TryGetValue(GetKey(_x[node] + STEP_X[direction], _y[node] + STEP_Y[direction]), out int next) && _isWater[next] ? next : -1;
        }

        /// <summary>정밀한 땅이 끝나는 곳의 칸인가</summary>
        private bool IsMapEdge(int node)
        {
            const int NODES_PER_ZONE = RiverMap.SIDE - 1;
            int zoneX = FloorDivide(_x[node], NODES_PER_ZONE), zoneY = FloorDivide(_y[node], NODES_PER_ZONE);
            int localX = _x[node] - zoneX * NODES_PER_ZONE, localY = _y[node] - zoneY * NODES_PER_ZONE;
            return (localX == 0 && !_elevation.HasTile(zoneX - 1, zoneY)) || (localX == NODES_PER_ZONE - 1 && !_elevation.HasTile(zoneX + 1, zoneY))
                || (localY == 0 && !_elevation.HasTile(zoneX, zoneY - 1)) || (localY == NODES_PER_ZONE - 1 && !_elevation.HasTile(zoneX, zoneY + 1));
        }

        /// <summary>둘레 다섯 칸의 테두리 높이의 평균. 튀는 값 하나로 하류를 잘못 고르지 않게 한다</summary>
        private float GetAverageRim(int node)
        {
            if (float.IsNaN(_rim[node])) return float.NaN;
            float sum = 0.0f;
            int count = 0;
            for (int y = -2; y <= 2; y++)
            {
                for (int x = -2; x <= 2; x++)
                {
                    if (!_index.TryGetValue(GetKey(_x[node] + x, _y[node] + y), out int other) || float.IsNaN(_rim[other])) continue;
                    sum += _rim[other];
                    count++;
                }
            }
            return sum / count;
        }

        /// <summary>만든 자료의 표시. 지형을 다시 구우면 달라진다</summary>
        /// <param name="paths">읽는 파일들</param>
        public static long GetSignature(params string[] paths)
        {
            long signature = 17;
            foreach (string path in paths)
            {
                FileInfo file = new FileInfo(path);
                if (file.Exists) signature = unchecked((signature * 31 + file.Length) * 31 + file.LastWriteTimeUtc.Ticks);
            }
            return signature;
        }

        private static IEnumerable<int> Around(Section section)
        {
            foreach (int up in section.Up) yield return up;
            foreach (int down in section.Down) yield return down;
        }

        /// <summary>작은 것부터 늘어놓았을 때 rank (0 ~ 1) 자리의 값. 목록의 순서가 바뀐다</summary>
        private static float GetRank(List<float> values, float rank)
        {
            values.Sort();
            return values[(int)((values.Count - 1) * rank)];
        }

        /// <summary>칸 둘레 2 m 안에서 물가까지의 가장 짧은 거리</summary>
        private static float GetNearest(float[] shore, int x, int y)
        {
            float nearest = float.MaxValue;
            for (int j = Math.Max(0, y - 1); j <= Math.Min(PIXELS - 1, y + 1); j++)
                for (int i = Math.Max(0, x - 1); i <= Math.Min(PIXELS - 1, x + 1); i++) nearest = Math.Min(nearest, shore[j * PIXELS + i]);
            return nearest;
        }

        /// <summary>타일 안의 자리 (m) 에서 물가까지의 거리</summary>
        private static float SampleShore(float[] shore, int x, int y)
        {
            int ix = Math.Min(PIXELS - 2, x / 2), iy = Math.Min(PIXELS - 2, y / 2), index = iy * PIXELS + ix;
            float s = x * 0.5f - ix, t = y * 0.5f - iy;
            return (shore[index] * (1.0f - s) + shore[index + 1] * s) * (1.0f - t) + (shore[index + PIXELS] * (1.0f - s) + shore[index + PIXELS + 1] * s) * t;
        }

        /// <summary>칸의 자리를 수 하나로. 칸은 `TILE_RANGE` 안이라 16 비트씩이면 겹치지 않는다</summary>
        private static int GetKey(int x, int y) => (x << 16) | (y & 0xFFFF);

        private static int FloorDivide(int value, int by) => (int)Math.Floor(value / (double)by);
    }
}

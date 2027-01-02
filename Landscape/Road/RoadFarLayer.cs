using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길을 먼 땅의 그림에 적기 (RoadFarLayer)
    /// 월드 전체를 덮는 거리 그림(`region_feature_sdf_8192.raw`, 텍셀 약 10 m)에서 지운 길을 빼고 새 길을 더한다
    ///
    /// ## 방법
    /// 그림이 커서(256 MB) 통째로 들고 있지 않는다. 길이 닿는 네모(`BLOCK` 텍셀)만 파일에서 다시 읽어 고친 뒤 올린다.
    /// 네모마다 닿는 길의 값(해시)을 기억해, 달라진 네모만 다시 만든다
    ///
    /// - 좁은 길(`MIN_WIDTH` 보다 좁은 것)은 멀리서 보이지 않으므로 적지 않는다
    /// > 파일은 고치지 않는다
    /// ! `Update` 는 GL 컨텍스트가 있는 메인 스레드에서 부른다. 네모를 만드는 일은 백그라운드에서 한다
    /// </summary>
    public sealed class RoadFarLayer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int PIXELS = 8192;                    // 그림 한 변의 텍셀 수
        private const double WORLD_ORIGIN = -4.0 * 9216.0;  // 그림의 왼쪽 아래 (m). `inc_terrain_params.glsl` 의 FAR_WORLD_ORIGIN
        private const double WORLD_SIZE = 9.0 * 9216.0;     // 그림이 덮는 길이 (m). FAR_WORLD_SIZE
        private const double TEXEL = WORLD_SIZE / PIXELS;   // 텍셀 한 변 (m)
        private const float RANGE = 500.0f;                 // 적을 수 있는 가장 먼 거리 (m)
        private const int BLOCK = 64;                       // 네모 한 변의 텍셀 수
        private const double MARGIN = 64.0;                 // 길에서 이 안의 텍셀을 고친다 (m)
        private const float SAME = 12.0f;                   // 구운 거리가 지운 길까지의 거리와 이만큼 안이면 그 길이 가장 가까웠던 것으로 본다 (m)
        private const float MIN_WIDTH = 3.0f;               // 이보다 좁은 길은 적지 않는다 (m)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>네모 하나에 닿는 것</summary>
        private sealed class Block
        {
            public readonly List<RoadSegment> Made = new List<RoadSegment>();       // 새 길의 토막
            public readonly List<RoadEraser> Erasers = new List<RoadEraser>();      // 지운 자리
            public long Hash = 17;                                                  // 닿는 것이 같으면 같은 값

            public void Mix(double value)
            {
                unchecked { Hash = Hash * 31 + (long)(value * 8.0); }
            }
        }

        /// <summary>고친 네모 하나</summary>
        private sealed class Patch
        {
            public int X, Y, Width, Height;     // 텍셀의 자리와 크기
            public byte[] Data;                 // RGBA8
        }

        /// <summary>백그라운드에서 만든 것</summary>
        private sealed class Result
        {
            public readonly List<Patch> Patches = new List<Patch>();                                    // 올릴 네모
            public readonly Dictionary<(int, int), long> Applied = new Dictionary<(int, int), long>();  // 적고 난 뒤의 네모마다의 값
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly string _path;                          // 먼 거리 그림 파일
        private readonly RoadStore _store;                      // 새 길과 지운 자리
        private readonly OriginalRoads _original;               // 원래 길의 선
        private readonly RoadLayer _layer;                      // 갈래마다 그려지는 폭
        private readonly Action<int, int, int, int, byte[]> _upload;    // 네모를 올리는 함수 (x, y, 너비, 높이, RGBA8)
        private readonly Action _finish;                        // 다 올린 뒤에 부르는 함수 (밉맵)
        private Dictionary<(int, int), long> _applied = new Dictionary<(int, int), long>();     // 지금 그림에 적힌 네모
        private Task<Result> _task;                             // 만드는 중인 일 (null = 없음)
        private int _seenVersion = -1;                          // 마지막에 본 길의 버전
        private bool _seenOldStyle;                             // 그때의 옛길 여부

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadFarLayer(string path, RoadStore store, OriginalRoads original, RoadLayer layer, Action<int, int, int, int, byte[]> upload, Action finish)
        {
            _path = path;
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _original = original ?? throw new ArgumentNullException(nameof(original));
            _layer = layer ?? throw new ArgumentNullException(nameof(layer));
            _upload = upload ?? throw new ArgumentNullException(nameof(upload));
            _finish = finish ?? throw new ArgumentNullException(nameof(finish));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>길이 바뀌었으면 바뀐 네모를 만들어 올린다. 프레임에 한 번 부른다</summary>
        public void Update()
        {
            if (_task != null)
            {
                if (!_task.IsCompleted) return;
                if (_task.IsFaulted) Console.WriteLine($"[RoadFarLayer] 먼 땅의 길을 만들지 못함: {_task.Exception.InnerException.Message}");
                else
                {
                    foreach (Patch patch in _task.Result.Patches) _upload(patch.X, patch.Y, patch.Width, patch.Height, patch.Data);
                    if (_task.Result.Patches.Count > 0) _finish();
                    _applied = _task.Result.Applied;
                }
                _task = null;
                return;
            }

            bool isOld = _layer.IsOldStyle;
            if (_store.Version == _seenVersion && isOld == _seenOldStyle) return;
            _seenVersion = _store.Version;
            _seenOldStyle = isOld;

            // 길은 메인 스레드에서만 바뀌므로 여기서 사본을 뜬다
            List<RoadSegment> made = new List<RoadSegment>();
            foreach (Road road in _store.Roads)
                if (road.Width >= MIN_WIDTH) made.AddRange(road.Segments);
            RoadEraser[] erasers = _store.Erasers.ToArray();
            float[] halves = { _layer.GetHalf(0), _layer.GetHalf(1), _layer.GetHalf(2) };
            Dictionary<(int, int), long> applied = _applied;
            _task = Task.Run(() => Build(made, erasers, halves, applied));
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        private Result Build(List<RoadSegment> made, RoadEraser[] erasers, float[] halves, Dictionary<(int, int), long> applied)
        {
            Dictionary<(int, int), Block> blocks = new Dictionary<(int, int), Block>();
            foreach (RoadSegment segment in made)
                foreach (Block block in FindBlocks(blocks, segment.X0, segment.Y0, segment.X1, segment.Y1, MARGIN))
                {
                    block.Made.Add(segment);
                    block.Mix(segment.X0);
                    block.Mix(segment.Y0);
                    block.Mix(segment.X1);
                    block.Mix(segment.Y1);
                    block.Mix(halves[GetChannel(segment.Kind)] - segment.Half);
                    block.Mix(GetChannel(segment.Kind));
                }
            foreach (RoadEraser eraser in erasers)
            {
                HashSet<Block> touched = new HashSet<Block>();
                for (int i = 1; i < eraser.Points.Count; i++)
                    foreach (Block block in FindBlocks(blocks, eraser.Points[i - 1].X, eraser.Points[i - 1].Y, eraser.Points[i].X, eraser.Points[i].Y, MARGIN))
                        touched.Add(block);
                foreach (Block block in touched)
                {
                    block.Erasers.Add(eraser);
                    block.Mix(eraser.Channel);
                    foreach (RoadPoint point in eraser.Points)
                    {
                        block.Mix(point.X);
                        block.Mix(point.Y);
                    }
                }
            }

            Result result = new Result();
            HashSet<(int, int)> keys = new HashSet<(int, int)>(blocks.Keys);
            keys.UnionWith(applied.Keys);       // 길이 없어진 네모는 원래 그림으로 되돌린다
            if (keys.Count == 0 || !File.Exists(_path)) return result;

            using (FileStream file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length != (long)PIXELS * PIXELS * 4) return result;
                foreach ((int, int) key in keys)
                {
                    bool isRoad = blocks.TryGetValue(key, out Block block);
                    if (isRoad) result.Applied.Add(key, block.Hash);
                    if (isRoad && applied.TryGetValue(key, out long hash) && hash == block.Hash) continue;

                    Patch patch = Read(file, key.Item1, key.Item2);
                    if (isRoad && block.Erasers.Count > 0) Erase(patch, block.Erasers.ToArray());
                    if (isRoad && block.Made.Count > 0) Add(patch, block.Made, halves);
                    result.Patches.Add(patch);
                }
            }
            return result;
        }

        /// <summary>지운 길이 가장 가까웠던 텍셀을 남은 길까지의 거리로 바꾼다</summary>
        private void Erase(Patch patch, RoadEraser[] erasers)
        {
            double left = WORLD_ORIGIN + patch.X * TEXEL - MARGIN, right = left + patch.Width * TEXEL + 2.0 * MARGIN;
            double bottom = WORLD_ORIGIN + patch.Y * TEXEL - MARGIN, top = bottom + patch.Height * TEXEL + 2.0 * MARGIN;
            List<RoadSegment>[] gone = new List<RoadSegment>[OriginalRoads.CHANNELS], kept = new List<RoadSegment>[OriginalRoads.CHANNELS];
            for (int i = 0; i < OriginalRoads.CHANNELS; i++)
            {
                gone[i] = new List<RoadSegment>();
                kept[i] = new List<RoadSegment>();
            }
            for (int tileY = OriginalRoads.ToTile(bottom); tileY <= OriginalRoads.ToTile(top); tileY++)
                for (int tileX = OriginalRoads.ToTile(left); tileX <= OriginalRoads.ToTile(right); tileX++)
                    foreach (RoadSegment segment in _original.GetSegments(tileX, tileY))
                    {
                        if (Math.Max(segment.X0, segment.X1) < left || Math.Min(segment.X0, segment.X1) > right
                            || Math.Max(segment.Y0, segment.Y1) < bottom || Math.Min(segment.Y0, segment.Y1) > top) continue;
                        (RoadEraser.IsErased(erasers, segment) ? gone : kept)[segment.Leg].Add(segment);
                    }

            for (int channel = 0; channel < OriginalRoads.CHANNELS; channel++)
            {
                if (gone[channel].Count == 0) continue;
                float[] toGone = Measure(patch, gone[channel], null), toKept = Measure(patch, kept[channel], null);
                for (int i = 0; i < toGone.Length; i++)
                {
                    int at = i * 4 + channel + 1;
                    float baked = patch.Data[at] * (RANGE / 255.0f);
                    if (toGone[i] <= baked + SAME && toKept[i] > baked + RANGE / 255.0f) patch.Data[at] = ToByte(toKept[i]);
                }
            }
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static void Add(Patch patch, List<RoadSegment> made, float[] halves)
        {
            for (int channel = 0; channel < OriginalRoads.CHANNELS; channel++)
            {
                List<RoadSegment> own = made.FindAll(segment => GetChannel(segment.Kind) == channel);
                if (own.Count == 0) continue;
                float[] distances = Measure(patch, own, halves[channel]);
                for (int i = 0; i < distances.Length; i++)
                {
                    int at = i * 4 + channel + 1;
                    byte value = ToByte(distances[i]);
                    if (value < patch.Data[at]) patch.Data[at] = value;
                }
            }
        }

        /// <summary>텍셀마다 가장 가까운 토막까지의 거리 (m). `MARGIN` 안에 없으면 `RANGE`</summary>
        /// <param name="half">채널의 폭의 절반. 토막의 폭과 다른 만큼 거리를 고친다. null 이면 고치지 않는다</param>
        private static float[] Measure(Patch patch, List<RoadSegment> segments, float? half)
        {
            float[] output = new float[patch.Width * patch.Height];
            for (int i = 0; i < output.Length; i++) output[i] = RANGE;

            foreach (RoadSegment segment in segments)
            {
                int x0 = Math.Max(0, ToTexel(Math.Min(segment.X0, segment.X1) - MARGIN) - patch.X), x1 = Math.Min(patch.Width - 1, ToTexel(Math.Max(segment.X0, segment.X1) + MARGIN) - patch.X);
                int y0 = Math.Max(0, ToTexel(Math.Min(segment.Y0, segment.Y1) - MARGIN) - patch.Y), y1 = Math.Min(patch.Height - 1, ToTexel(Math.Max(segment.Y0, segment.Y1) + MARGIN) - patch.Y);
                float bias = half.HasValue ? half.Value - segment.Half : 0.0f;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double worldX = WORLD_ORIGIN + (patch.X + x + 0.5) * TEXEL, worldY = WORLD_ORIGIN + (patch.Y + y + 0.5) * TEXEL;
                        float distance = (float)segment.GetDistance(worldX, worldY);
                        if (distance > MARGIN) continue;
                        distance = Math.Max(0.0f, distance + bias);
                        int at = y * patch.Width + x;
                        if (distance < output[at]) output[at] = distance;
                    }
            }
            return output;
        }

        /// <summary>토막에서 reach 안에 닿는 네모. 없으면 만든다</summary>
        private static List<Block> FindBlocks(Dictionary<(int, int), Block> blocks, double x0, double y0, double x1, double y1, double reach)
        {
            List<Block> output = new List<Block>(4);
            int left = Math.Max(0, ToTexel(Math.Min(x0, x1) - reach)) / BLOCK, right = Math.Min(PIXELS - 1, ToTexel(Math.Max(x0, x1) + reach)) / BLOCK;
            int bottom = Math.Max(0, ToTexel(Math.Min(y0, y1) - reach)) / BLOCK, top = Math.Min(PIXELS - 1, ToTexel(Math.Max(y0, y1) + reach)) / BLOCK;
            for (int y = bottom; y <= top; y++)
                for (int x = left; x <= right; x++)
                {
                    if (!blocks.TryGetValue((x, y), out Block block)) blocks.Add((x, y), block = new Block());
                    output.Add(block);
                }
            return output;
        }

        private static Patch Read(FileStream file, int blockX, int blockY)
        {
            Patch patch = new Patch { X = blockX * BLOCK, Y = blockY * BLOCK, Width = BLOCK, Height = BLOCK, Data = new byte[BLOCK * BLOCK * 4] };
            for (int row = 0; row < BLOCK; row++)
            {
                file.Seek(((long)(patch.Y + row) * PIXELS + patch.X) * 4, SeekOrigin.Begin);
                int read = 0, count = BLOCK * 4;
                while (read < count)
                {
                    int got = file.Read(patch.Data, row * count + read, count - read);
                    if (got <= 0) throw new EndOfStreamException();
                    read += got;
                }
            }
            return patch;
        }

        private static int ToTexel(double world)
        {
            return (int)Math.Floor((world - WORLD_ORIGIN) / TEXEL);
        }

        private static int GetChannel(RoadKind kind)
        {
            return kind == RoadKind.Highway || kind == RoadKind.Stone || kind == RoadKind.Great ? 1 : 2;
        }

        private static byte ToByte(float distance)
        {
            return (byte)Math.Max(0, Math.Min(255, (int)(distance / RANGE * 255.0f + 0.5f)));
        }
    }
}

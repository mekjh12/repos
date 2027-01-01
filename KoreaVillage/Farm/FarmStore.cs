using Common;
using Common.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Terrain.Edit;
using Terrain.Streamer;

namespace KoreaVillage
{
    /// <summary>존 하나에 닿는 배미. 바뀌지 않으므로 여러 스레드에서 읽어도 된다</summary>
    public sealed class ZoneFarm : IWorkedZone
    {
        public readonly FarmPlot[] Plots;       // 존에 닿는 배미. 지운 뒤에는 비어 있다

        /// <summary>바뀔 때마다 달라지는 값</summary>
        public int Version { get; }

        public ZoneFarm(FarmPlot[] plots, int version)
        {
            Plots = plots;
            Version = version;
        }

        /// <summary>존의 고도를 배미에 맞춰 닦고, 바뀐 범위를 돌려준다.</summary>
        public TexelRect Shape(float[] heights, int zoneX, int zoneY)
        {
            return Plots.Length == 0 ? TexelRect.Empty : FarmGround.Shape(heights, zoneX, zoneY, Plots);
        }

        /// <summary>존의 논밭 그림을 만든다. 그릴 배미가 없으면 null.</summary>
        public byte[] Draw(int zoneX, int zoneY) => FarmGround.DrawPicture(zoneX, zoneY, Plots);
    }

    /// <summary>
    /// # 월드의 논밭 (FarmStore)
    /// 모든 마을의 논밭을 메모리에 두고, 존마다 닿는 배미를 찾아 준다. 땅을 닦고 그리는 쪽(`IWorkedLand`), 풀, 나무가 함께 읽는다
    ///
    /// - 땅의 높이가 아니라 **배미의 모양만** 저장한다. 마을 하나가 20 KB 안팎이라 시작할 때 모두 읽는다
    /// - 땅은 존을 읽을 때마다 원본에서 다시 닦는다 -> 지우면 원래 땅으로 돌아간다
    /// > 곡괭이로 판 것(`.edit`)은 닦은 땅 위에 더한다
    /// > 숲, 바위, 절벽에는 논밭인 줄 모르게 비워 둔 땅(`IReservedLand`)으로만 넘긴다
    ///
    /// ! 더하고 지우는 것은 메인 스레드에서 한다. `Find` 는 어느 스레드에서 불러도 된다
    /// </summary>
    public sealed class FarmStore : IReservedLand, IWorkedLand
    {
        private const string PREFIX = "farm_";              // 파일 이름의 앞
        private const string EXTENSION = ".farm";           // 파일의 확장자
        private const int ZONE_SIZE = Constants.TERRAIN_ZONE_SIZE;      // 존 한 변 (m)

        private readonly string _folder;                    // 저장 폴더
        private readonly List<Farmland> _farms = new List<Farmland>();  // 모든 논밭
        private readonly ConcurrentDictionary<(int, int), ZoneFarm> _zones
            = new ConcurrentDictionary<(int, int), ZoneFarm>();         // 존 -> 닿는 배미
        private int _lastVersion;                           // 마지막에 준 버전

        /// <summary>논밭의 수. 손으로 놓은 배미는 하나씩 센다</summary>
        public int Count => _farms.Count;

        /// <summary>모든 논밭</summary>
        public IReadOnlyList<Farmland> Farms => _farms;

        /// <summary>
        /// 생성자. 저장한 논밭을 모두 읽는다.
        /// </summary>
        /// <param name="folder">저장 폴더. 없어도 된다</param>
        public FarmStore(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("저장 폴더가 없습니다", nameof(folder));

            _folder = folder;
            List<FarmPlot> all = new List<FarmPlot>();
            if (!Directory.Exists(folder)) return;
            foreach (string path in Directory.GetFiles(folder, PREFIX + "*" + EXTENSION))
            {
                try
                {
                    _farms.Add(Farmland.Decode(File.ReadAllBytes(path)));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException)
                {
                    Console.WriteLine($"[Farm] 읽지 못함: {path}  {ex.Message}");
                }
            }
            foreach (Farmland farm in _farms) all.AddRange(farm.Plots);
            RebuildZones(all);
        }

        /// <summary>존에 닿는 배미. 논밭이 닿은 적이 없으면 null. 어느 스레드에서 불러도 된다.</summary>
        public ZoneFarm Find(int zoneX, int zoneY)
        {
            return _zones.TryGetValue((zoneX, zoneY), out ZoneFarm zone) ? zone : null;
        }

        /// <summary>엔진이 묻는 존의 일군 땅. `Find` 와 같다</summary>
        IWorkedZone IWorkedLand.Find(int zoneX, int zoneY) => Find(zoneX, zoneY);

        /// <summary>먼 타일의 성긴 그림에 논밭을 그린다. 타일에 닿는 배미가 없으면 false. 어느 스레드에서 불러도 된다.</summary>
        public bool DrawFar(int tileX, int tileY, byte[] picture, int pixels, int texel)
        {
            int size = pixels * texel, zones = size / ZONE_SIZE;
            HashSet<FarmPlot> plots = new HashSet<FarmPlot>();      // 존의 경계에 걸친 배미는 여러 존에 들어 있다
            for (int y = 0; y < zones; y++)
                for (int x = 0; x < zones; x++)
                {
                    ZoneFarm zone = Find(tileX * zones + x, tileY * zones + y);
                    if (zone != null) plots.UnionWith(zone.Plots);
                }
            if (plots.Count == 0) return false;

            FarmGround.DrawCover(tileX * (double)size, tileY * (double)size, plots, picture, pixels, texel);
            return true;
        }

        /// <summary>존의 논밭이 바뀔 때마다 달라지는 값. 닿은 적이 없으면 0</summary>
        public int GetVersion(int zoneX, int zoneY) => Find(zoneX, zoneY)?.Version ?? 0;

        /// <summary>존에 닿는 배미를 비워 둘 자리로 준다. 없으면 null. 어느 스레드에서 불러도 된다.</summary>
        public IReservedArea[] FindAreas(int zoneX, int zoneY) => Find(zoneX, zoneY)?.Plots;

        /// <summary>배미이거나 그 둘레인가</summary>
        public bool IsReserved(double worldX, double worldY, float margin) => FindPlot(worldX, worldY, margin) != null;

        /// <summary>그 자리의 배미. 없으면 null</summary>
        /// <param name="margin">둘레에서 이만큼 밖까지 배미로 본다 (m). `FarmGround.SHAPE_REACH` 보다 작아야 한다</param>
        public FarmPlot FindPlot(double worldX, double worldY, float margin = 0.0f)
        {
            ZoneFarm zone = Find(ToZone(worldX), ToZone(worldY));
            if (zone == null) return null;

            for (int i = 0; i < zone.Plots.Length; i++)
                if (zone.Plots[i].IsNear(worldX, worldY, margin)) return zone.Plots[i];
            return null;
        }

        /// <summary>논밭을 더하고 저장한다.</summary>
        public void Add(Farmland farm)
        {
            if (farm == null) throw new ArgumentNullException(nameof(farm));

            _farms.Add(farm);
            RebuildZones(farm.Plots);
            Save(farm);
        }

        /// <summary>마을의 논밭을 지우고 지운 수를 돌려준다. 파일도 지운다. 손으로 놓은 배미는 남는다.</summary>
        /// <param name="isTarget">가운데가 이 존에 있는 논밭을 지울 것인가. null 이면 모두</param>
        public int Remove(Func<int, int, bool> isTarget)
        {
            List<Farmland> removed = _farms.FindAll(farm => !farm.IsHandMade && (isTarget == null || isTarget(ToZone(farm.X), ToZone(farm.Y))));
            List<FarmPlot> plots = new List<FarmPlot>();
            foreach (Farmland farm in removed)
            {
                _farms.Remove(farm);
                plots.AddRange(farm.Plots);
                Delete(farm);
            }
            RebuildZones(plots);
            return removed.Count;
        }

        /// <summary>배미 하나를 지운다. 마을의 논밭에 든 것이면 나머지는 남는다. 없는 배미면 false.</summary>
        public bool RemovePlot(FarmPlot plot)
        {
            for (int i = 0; i < _farms.Count; i++)
            {
                Farmland farm = _farms[i];
                List<FarmPlot> plots = new List<FarmPlot>(farm.Plots);
                if (!plots.Remove(plot)) continue;

                if (plots.Count == 0)
                {
                    _farms.RemoveAt(i);
                    Delete(farm);
                }
                else
                {
                    _farms[i] = new Farmland(farm.X, farm.Y, plots.ToArray(), farm.IsHandMade);
                    Save(_farms[i]);
                }
                RebuildZones(new[] { plot });
                return true;
            }
            return false;
        }

        private void Save(Farmland farm)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllBytes(GetPath(farm), farm.Encode());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[Farm] 저장하지 못함: {GetPath(farm)}  {ex.Message}");
            }
        }

        private void Delete(Farmland farm)
        {
            try
            {
                File.Delete(GetPath(farm));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[Farm] 지우지 못함: {GetPath(farm)}  {ex.Message}");
            }
        }

        /// <summary>더하거나 지운 배미가 닿는 존의 목록을 새로 만든다.</summary>
        private void RebuildZones(IEnumerable<FarmPlot> changed)
        {
            HashSet<(int, int)> touched = new HashSet<(int, int)>();
            foreach (FarmPlot plot in changed) CollectZones(plot, touched);

            Dictionary<(int, int), List<FarmPlot>> plots = new Dictionary<(int, int), List<FarmPlot>>();
            HashSet<(int, int)> zones = new HashSet<(int, int)>();
            foreach (Farmland farm in _farms)
                foreach (FarmPlot plot in farm.Plots)
                {
                    zones.Clear();
                    CollectZones(plot, zones);
                    foreach ((int, int) zone in zones)
                    {
                        if (!touched.Contains(zone)) continue;
                        if (!plots.TryGetValue(zone, out List<FarmPlot> list)) plots.Add(zone, list = new List<FarmPlot>());
                        list.Add(plot);
                    }
                }

            _lastVersion++;
            foreach ((int, int) zone in touched)
                _zones[zone] = new ZoneFarm(plots.TryGetValue(zone, out List<FarmPlot> list) ? list.ToArray() : new FarmPlot[0], _lastVersion);
        }

        /// <summary>배미가 땅을 바꾸는 존을 모두 담는다.</summary>
        private static void CollectZones(FarmPlot plot, HashSet<(int, int)> output)
        {
            const float REACH = FarmGround.SHAPE_REACH;
            for (int y = ToZone(plot.Y + plot.MinY - REACH); y <= ToZone(plot.Y + plot.MaxY + REACH); y++)
                for (int x = ToZone(plot.X + plot.MinX - REACH); x <= ToZone(plot.X + plot.MaxX + REACH); x++) output.Add((x, y));
        }

        private string GetPath(Farmland farm)
        {
            return Path.Combine(_folder, $"{PREFIX}{(long)Math.Round(farm.X)}_{(long)Math.Round(farm.Y)}{EXTENSION}");
        }

        private static int ToZone(double world) => (int)Math.Floor(world / ZONE_SIZE);
    }
}
using Common;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Farm
{
    /// <summary>존 하나에 닿는 배미. 바뀌지 않으므로 여러 스레드에서 읽어도 된다</summary>
    public sealed class ZoneFarm
    {
        public readonly FarmPlot[] Plots;       // 존에 닿는 배미. 지운 뒤에는 비어 있다
        public readonly int Version;            // 바뀔 때마다 달라지는 값

        public ZoneFarm(FarmPlot[] plots, int version)
        {
            Plots = plots;
            Version = version;
        }
    }

    /// <summary>
    /// # 월드의 논밭 (FarmStore)
    /// 모든 마을의 논밭을 메모리에 두고, 존마다 닿는 배미를 찾아 준다. 땅을 닦고 그리는 쪽(`ZoneStreamer`), 풀, 나무가 함께 읽는다
    ///
    /// - 땅의 높이가 아니라 **배미의 모양만** 저장한다. 마을 하나가 20 KB 안팎이라 시작할 때 모두 읽는다
    /// - 땅은 존을 읽을 때마다 원본에서 다시 닦는다 -> 지우면 원래 땅으로 돌아간다
    /// > 곡괭이로 판 것(`.edit`)은 닦은 땅 위에 더한다
    ///
    /// ! 더하고 지우는 것은 메인 스레드에서 한다. `Find` 는 어느 스레드에서 불러도 된다
    /// </summary>
    public sealed class FarmStore
    {
        private const string PREFIX = "farm_";              // 파일 이름의 앞
        private const string EXTENSION = ".farm";           // 파일의 확장자
        private const int ZONE_SIZE = Constants.TERRAIN_ZONE_SIZE;      // 존 한 변 (m)

        private readonly string _folder;                    // 저장 폴더
        private readonly List<Farmland> _farms = new List<Farmland>();  // 모든 논밭
        private readonly ConcurrentDictionary<(int, int), ZoneFarm> _zones
            = new ConcurrentDictionary<(int, int), ZoneFarm>();         // 존 -> 닿는 배미
        private int _lastVersion;                           // 마지막에 준 버전

        /// <summary>논밭의 수 (마을의 수)</summary>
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
            RebuildZones(_farms);
        }

        /// <summary>존에 닿는 배미. 논밭이 닿은 적이 없으면 null. 어느 스레드에서 불러도 된다.</summary>
        public ZoneFarm Find(int zoneX, int zoneY)
        {
            return _zones.TryGetValue((zoneX, zoneY), out ZoneFarm zone) ? zone : null;
        }

        /// <summary>존의 논밭이 바뀔 때마다 달라지는 값. 닿은 적이 없으면 0</summary>
        public int GetVersion(int zoneX, int zoneY) => Find(zoneX, zoneY)?.Version ?? 0;

        /// <summary>distance 안에 가운데가 있는 논밭이 있는가</summary>
        public bool HasFarmNear(double worldX, double worldY, double distance)
        {
            for (int i = 0; i < _farms.Count; i++)
            {
                double dx = _farms[i].X - worldX, dy = _farms[i].Y - worldY;
                if (dx * dx + dy * dy < distance * distance) return true;
            }
            return false;
        }

        /// <summary>논밭을 더하고 저장한다.</summary>
        public void Add(Farmland farm)
        {
            if (farm == null) throw new ArgumentNullException(nameof(farm));

            _farms.Add(farm);
            RebuildZones(new[] { farm });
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

        /// <summary>논밭을 지우고 지운 수를 돌려준다. 파일도 지운다.</summary>
        /// <param name="isTarget">가운데가 이 존에 있는 논밭을 지울 것인가. null 이면 모두</param>
        public int Remove(Func<int, int, bool> isTarget)
        {
            List<Farmland> removed = _farms.FindAll(farm => isTarget == null || isTarget(ToZone(farm.X), ToZone(farm.Y)));
            _farms.RemoveAll(removed.Contains);
            RebuildZones(removed);
            foreach (Farmland farm in removed)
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
            return removed.Count;
        }

        /// <summary>바뀐 논밭이 닿는 존의 목록을 새로 만든다.</summary>
        private void RebuildZones(IEnumerable<Farmland> changed)
        {
            HashSet<(int, int)> touched = new HashSet<(int, int)>();
            foreach (Farmland farm in changed)
                foreach (FarmPlot plot in farm.Plots) CollectZones(plot, touched);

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
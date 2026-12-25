using System;
using System.Collections.Generic;
using System.Threading;

namespace Structures
{
    /// <summary>
    /// # 구조물 파일 스레드 (StructureFileWorker)
    /// 존 파일을 백그라운드에서 읽고 쓴다. 가까운 존 읽기, 저장, 먼 타일 읽기 순으로 한다
    ///
    /// ## 아직 쓰지 못한 내용
    /// 저장을 맡기면 `_unsaved` 에 두었다가 다 쓴 뒤에 뺀다. 읽을 때는 파일보다 `_unsaved` 를 먼저 본다
    /// - 저장이 끝나기 전에 같은 존을 다시 읽어도 옛 파일을 읽지 않는다
    /// - 쓰기에 실패하면 그대로 남아 `RETRY_DELAY_MS` 마다 다시 해 본다
    ///
    /// ## 읽지 못했을 때
    /// - 내용이 잘못된 파일은 이름을 바꿔 따로 두고 빈 존으로 시작한다
    /// - 열리지 않는 파일(다른 프로그램이 쓰는 중 등)은 그대로 두고, 이번 실행에서는 그 존을 저장하지 않는다
    ///
    /// ---
    /// > 공개 함수는 메인 스레드에서 부른다. 두 스레드가 함께 쓰는 것은 모두 `_lock` 으로 지킨다
    /// </summary>
    internal sealed class StructureFileWorker : IDisposable
    {
        private const int RETRY_DELAY_MS = 5000;        // 쓰기에 실패한 뒤 다시 해 볼 때까지 (ms)
        private const int READ_ATTEMPTS = 3;            // 파일이 열리지 않을 때 해 보는 횟수
        private const int READ_RETRY_MS = 30;           // 그 사이에 기다리는 시간 (ms)
        private const int CLOSE_TIMEOUT_MS = 10000;     // 닫을 때 남은 저장을 기다리는 최대 시간 (ms)
        private static readonly byte[] DELETED = new byte[0];   // `_unsaved` 에서 "파일을 지운다" 는 표시

        /// <summary>읽기 요청 하나</summary>
        private struct LoadRequest
        {
            public int ZoneX;       // 존 X
            public int ZoneY;       // 존 Y
            public int Serial;      // 요청 번호 (결과에 그대로 돌려준다)
        }

        /// <summary>읽은 결과 하나</summary>
        internal struct LoadResult
        {
            public int ZoneX;           // 존 X
            public int ZoneY;           // 존 Y
            public int Serial;          // 요청 번호
            public StructureZone Zone;  // 읽은 존. 파일이 없거나 읽지 못했으면 null
        }

        /// <summary>먼 타일을 읽은 결과 하나</summary>
        internal struct TileResult
        {
            public int TileX;                       // 타일 X
            public int TileY;                       // 타일 Y
            public List<StructureFarZone> Zones;    // 그릴 것이 있는 존
        }

        private readonly string _folder;                                    // 저장 폴더
        private readonly int _zoneSize;                                     // 존 한 변 (m)
        private readonly StructureZoneFile.PackSignature _signature;        // 지금 고도 pack 의 서명
        private readonly Func<int, Blueprint> _findBlueprint;              // 번호로 도면 찾기 (파일 스레드에서도 부른다)

        private readonly object _lock = new object();                       // 아래 목록들을 지킨다
        private readonly Queue<LoadRequest> _loads = new Queue<LoadRequest>();      // 읽을 존
        private readonly Queue<LoadResult> _results = new Queue<LoadResult>();      // 읽은 존 (메인 스레드가 가져간다)
        private readonly Queue<(int, int)> _tiles = new Queue<(int, int)>();        // 읽을 먼 타일
        private readonly Queue<TileResult> _tileResults = new Queue<TileResult>();  // 읽은 먼 타일 (메인 스레드가 가져간다)
        private readonly Dictionary<(int, int), byte[]> _unsaved
            = new Dictionary<(int, int), byte[]>();                         // 아직 쓰지 못한 존의 내용
        private readonly HashSet<(int, int)> _failed = new HashSet<(int, int)>();   // 쓰기에 실패해 기다리는 존
        private readonly HashSet<(int, int)> _blocked = new HashSet<(int, int)>();  // 파일을 지키려고 저장하지 않는 존
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);  // 할 일이 생겼다
        private readonly Thread _thread;                                    // 파일 스레드
        private bool _isClosing;                                            // 닫는 중인가 (_lock)
        private int _isSignatureWarned;                                     // 맵이 바뀌었다고 이미 알렸는가 (0, 1)

        /// <summary>
        /// 생성자. 스레드를 바로 시작한다.
        /// </summary>
        /// <param name="folder">저장 폴더</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="signature">지금 고도 pack 의 서명</param>
        /// <param name="findBlueprint">번호로 도면을 찾는 함수. 파일 스레드에서도 부르므로 여러 스레드에서 불러도 되어야 한다</param>
        public StructureFileWorker(string folder, int zoneSize, StructureZoneFile.PackSignature signature, Func<int, Blueprint> findBlueprint)
        {
            _folder = folder;
            _zoneSize = zoneSize;
            _signature = signature;
            _findBlueprint = findBlueprint;

            _thread = new Thread(Run) { IsBackground = true, Name = "StructureFileWorker" };
            _thread.Start();
        }

        /// <summary>존 읽기를 맡긴다. 결과는 `TryTakeResult` 로 가져간다.</summary>
        public void RequestLoad(int zoneX, int zoneY, int serial)
        {
            lock (_lock) _loads.Enqueue(new LoadRequest { ZoneX = zoneX, ZoneY = zoneY, Serial = serial });
            _wake.Set();
        }

        /// <summary>읽은 결과를 하나 가져간다. 없으면 false.</summary>
        public bool TryTakeResult(out LoadResult result)
        {
            lock (_lock)
            {
                result = _results.Count > 0 ? _results.Dequeue() : new LoadResult();
                return result.Serial != 0;
            }
        }

        /// <summary>먼 타일 읽기를 맡긴다. 결과는 `TryTakeTile` 로 가져간다.</summary>
        public void RequestTile(int tileX, int tileY)
        {
            lock (_lock) _tiles.Enqueue((tileX, tileY));
            _wake.Set();
        }

        /// <summary>읽은 먼 타일을 하나 가져간다. 없으면 false.</summary>
        public bool TryTakeTile(out TileResult result)
        {
            lock (_lock)
            {
                result = _tileResults.Count > 0 ? _tileResults.Dequeue() : new TileResult();
                return result.Zones != null;
            }
        }

        /// <summary>저장을 맡긴다. zone 이 null 이거나 비었으면 파일을 지운다. 내용은 이 안에서 바로 사본을 만든다.</summary>
        public void RequestSave(int zoneX, int zoneY, StructureZone zone)
        {
            byte[] bytes = zone == null || zone.IsEmpty ? DELETED : StructureZoneFile.Encode(zone, _zoneSize, _signature);
            lock (_lock)
            {
                if (_blocked.Contains((zoneX, zoneY)))
                {
                    Console.WriteLine($"[Structure] 존 ({zoneX}, {zoneY}) 은 앞의 파일을 읽지 못해 저장하지 않음");
                    return;
                }
                _unsaved[(zoneX, zoneY)] = bytes;
                _failed.Remove((zoneX, zoneY));
            }
            _wake.Set();
        }

        /// <summary>존을 지금 읽는다. (어느 스레드에서나) 파일이 없거나 읽지 못했으면 null.</summary>
        public StructureZone Load(int zoneX, int zoneY)
        {
            byte[] bytes;
            lock (_lock) _unsaved.TryGetValue((zoneX, zoneY), out bytes);

            string path = StructureZoneFile.GetPath(_folder, zoneX, zoneY);
            if (bytes == null)
            {
                if (!TryRead(path, out bytes))
                {
                    Block(zoneX, zoneY);
                    return null;
                }
            }
            if (bytes == null || bytes.Length == 0) return null;

            StructureZone zone = StructureZoneFile.Decode(bytes, zoneX, zoneY, _zoneSize, _findBlueprint,
                out StructureZoneFile.PackSignature signature, out string error);
            if (zone == null)
            {
                Console.WriteLine($"[Structure] 읽을 수 없는 파일: {path}  {error}");
                if (!StructureZoneFile.SetAside(path)) Block(zoneX, zoneY);
                return null;
            }

            if (zone.UnknownBuildings.Length > 0)
                Console.WriteLine($"[Structure] 존 ({zoneX}, {zoneY}): 도면이 없어 보이지 않는 건물 {zone.UnknownBuildings.Length / StructureZoneFile.BUILDING_BYTES}채 (기록은 남겨 둠)");

            bool isSameMap = signature.Size == _signature.Size && signature.Time == _signature.Time;
            if (!isSameMap && Interlocked.Exchange(ref _isSignatureWarned, 1) == 0)
                Console.WriteLine("[Structure] 저장한 뒤에 고도 pack 이 바뀌었습니다. 구조물이 땅에서 뜨거나 묻힐 수 있습니다");
            return zone;
        }

        /// <summary>저장된 존의 번호를 모두 모은다. 아직 쓰지 못한 것도 넣는다.</summary>
        public List<(int x, int y)> CollectSavedZones()
        {
            HashSet<(int x, int y)> zones = new HashSet<(int x, int y)>();
            lock (_lock)
            {
                foreach ((int, int) key in _unsaved.Keys) zones.Add(key);
            }
            StructureZoneFile.CollectZones(_folder, zones);
            return new List<(int x, int y)>(zones);
        }

        /// <summary>남은 저장을 모두 쓰고 스레드를 끝낸다.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_isClosing) return;
                _isClosing = true;
                _loads.Clear();
                _tiles.Clear();
                _failed.Clear();    // 실패했던 것도 마지막으로 한 번 더 써 본다
            }
            _wake.Set();
            if (!_thread.Join(CLOSE_TIMEOUT_MS)) Console.WriteLine("[Structure] 저장이 제때 끝나지 않음");

            lock (_lock)
            {
                if (_unsaved.Count > 0) Console.WriteLine($"[Structure] 저장하지 못한 존 {_unsaved.Count}개");
            }
        }

        /// <summary>파일 스레드의 본체</summary>
        private void Run()
        {
            while (true)
            {
                LoadRequest load = new LoadRequest();
                int zoneX = 0, zoneY = 0;
                byte[] bytes = null;    // 쓸 내용. 없으면 null
                (int x, int y)? tile = null;    // 읽을 먼 타일
                bool isClosing;

                lock (_lock)
                {
                    isClosing = _isClosing;
                    if (_loads.Count > 0) load = _loads.Dequeue();
                    else bytes = FindUnsaved(out zoneX, out zoneY);
                    if (load.Serial == 0 && bytes == null && _tiles.Count > 0) tile = _tiles.Dequeue();
                }

                if (load.Serial != 0)
                {
                    LoadResult result = new LoadResult { ZoneX = load.ZoneX, ZoneY = load.ZoneY, Serial = load.Serial, Zone = Load(load.ZoneX, load.ZoneY) };
                    lock (_lock) _results.Enqueue(result);
                }
                else if (bytes != null)
                {
                    Save(zoneX, zoneY, bytes);
                }
                else if (tile.HasValue)
                {
                    TileResult result = LoadTile(tile.Value.x, tile.Value.y);
                    lock (_lock) _tileResults.Enqueue(result);
                }
                else if (isClosing)
                {
                    return;
                }
                else if (!_wake.WaitOne(RETRY_DELAY_MS))
                {
                    lock (_lock) _failed.Clear();   // 한동안 할 일이 없었다. 실패한 것을 다시 해 본다
                }
            }
        }

        /// <summary>타일 안의 존을 모두 읽어 멀리서 그릴 만큼만 줄인다.</summary>
        private TileResult LoadTile(int tileX, int tileY)
        {
            const int SIDE = StructureFarStreamer.ZONES_PER_TILE;

            TileResult result = new TileResult { TileX = tileX, TileY = tileY, Zones = new List<StructureFarZone>() };
            for (int i = 0; i < SIDE * SIDE; i++)
            {
                StructureZone zone = Load(tileX * SIDE + i % SIDE, tileY * SIDE + i / SIDE);
                StructureFarZone farZone = zone == null ? null : StructureFarZone.Create(zone);
                if (farZone != null) result.Zones.Add(farZone);
            }
            return result;
        }

        /// <summary>파일을 읽는다. 잠깐 열리지 않을 수 있으므로 몇 번 해 본다. 파일이 없으면 true 이고 bytes 는 null 이다.</summary>
        private static bool TryRead(string path, out byte[] bytes)
        {
            for (int i = 1; ; i++)
            {
                try
                {
                    bytes = StructureZoneFile.Read(path);
                    return true;
                }
                catch (Exception ex) when (StructureZoneFile.IsFileError(ex))
                {
                    if (i < READ_ATTEMPTS)
                    {
                        Thread.Sleep(READ_RETRY_MS);
                        continue;
                    }
                    Console.WriteLine($"[Structure] 읽기 실패: {path}  {ex.Message}");
                    bytes = null;
                    return false;
                }
            }
        }

        private void Block(int zoneX, int zoneY)
        {
            lock (_lock) _blocked.Add((zoneX, zoneY));
        }

        /// <summary>쓸 것을 하나 고른다. 없으면 null. `_lock` 안에서 부른다.</summary>
        private byte[] FindUnsaved(out int zoneX, out int zoneY)
        {
            foreach (KeyValuePair<(int, int), byte[]> pair in _unsaved)
            {
                if (_failed.Contains(pair.Key)) continue;
                zoneX = pair.Key.Item1;
                zoneY = pair.Key.Item2;
                return pair.Value;
            }
            zoneX = 0;
            zoneY = 0;
            return null;
        }

        private void Save(int zoneX, int zoneY, byte[] bytes)
        {
            string path = StructureZoneFile.GetPath(_folder, zoneX, zoneY);
            bool isDone = bytes.Length == 0 ? StructureZoneFile.Delete(path) : StructureZoneFile.Write(path, bytes);

            lock (_lock)
            {
                // 쓰는 동안 새 내용이 들어왔으면 그것을 남겨 두고 다시 쓴다
                bool isLatest = _unsaved.TryGetValue((zoneX, zoneY), out byte[] latest) && ReferenceEquals(latest, bytes);
                if (!isLatest) return;

                if (isDone) _unsaved.Remove((zoneX, zoneY));
                else _failed.Add((zoneX, zoneY));
            }
        }
    }
}
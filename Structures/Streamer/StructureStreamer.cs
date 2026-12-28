using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Structures
{
    /// <summary>
    /// # 구조물 스트리머 (StructureStreamer)
    /// 캐릭터 둘레의 존을 파일에서 읽어 저장소에 올리고, 멀어지면 내린다. 바뀐 존은 저절로 저장한다
    ///
    /// ## 읽기 (캐릭터가 있는 존에서 잰 칸 수)
    /// | 거리 | 하는 일 |
    /// |---|---|
    /// | 1 이하 (3x3) | 아직 없으면 그 자리에서 바로 읽는다. 바닥이 늦게 생겨 캐릭터가 떨어지지 않게 하려는 것이다 |
    /// | 3 이하 (7x7) | 가까운 것부터 백그라운드에서 읽는다 |
    /// | 5 이상 | 내린다. 4 에서는 그대로 두어 경계를 오갈 때 다시 읽지 않는다 |
    ///
    /// 올라오지 않은 먼 존은 `StructureFarStreamer` 가 멀리서 보일 만큼만 줄여서 갖고 있는다
    ///
    /// ## 저장
    /// - 마지막으로 바뀐 뒤 `SAVE_DELAY` 초가 지나면 저장한다
    /// - 내리거나 프로그램을 닫을 때는 기다리지 않고 저장한다
    /// - 조각과 건물이 모두 없어진 존은 파일을 지운다
    ///
    /// ---
    /// > 높이는 저장한 값을 그대로 쓴다. 땅을 다시 재지 않으므로 지형이 로드되기를 기다리지 않는다
    /// ! 아직 읽지 않은 존에 조각이나 건물을 놓으면 안 된다. 캐릭터 옆은 언제나 읽혀 있다 (`IsLoaded`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureStreamer : IDisposable
    {
        private const int NEAR_RADIUS = 1;          // 바로 읽는 거리 (존)
        private const int LOAD_RADIUS = 3;          // 백그라운드에서 읽는 거리 (존)
        private const int UNLOAD_RADIUS = 5;        // 내리는 거리 (존)
        private const double SAVE_DELAY = 2.0;      // 마지막으로 바뀐 뒤 저장할 때까지 (초)

        private const int LOADED = 0;               // `_states` 의 값: 다 읽었다. 이보다 크면 읽는 중인 요청의 번호이다

        private readonly StructureStore _store;                 // 구조물 저장소
        private readonly StructureFileWorker _worker;           // 파일 스레드
        private readonly StructureFarStreamer _far;             // 먼 존
        private readonly Dictionary<(int, int), int> _states
            = new Dictionary<(int, int), int>();                // 존마다 LOADED 또는 요청 번호. 없으면 읽지 않은 존
        private readonly Dictionary<(int, int), double> _changed
            = new Dictionary<(int, int), double>();             // 저장할 존과 마지막으로 바뀐 시각 (초)
        private readonly List<(int, int)> _keys = new List<(int, int)>();      // 돌면서 지울 존 (재사용)
        private readonly Stopwatch _clock = Stopwatch.StartNew();               // 저장 시각을 재는 시계

        private readonly Func<int, int, bool> _isLoaded;        // `IsLoaded` (프레임마다 새로 만들지 않게 담아 둔다)
        private int _centerX = int.MinValue;        // 캐릭터가 있는 존 X
        private int _centerY = int.MinValue;        // 캐릭터가 있는 존 Y
        private int _serial;                        // 마지막 요청 번호 (1 부터)

        /// <summary>존의 저장을 맡겼다 (존 X, 존 Y). 이때부터 `ReadSavedZone` 이 새 내용을 읽는다</summary>
        internal event Action<int, int> ZoneSaved;

        /// <summary>아직 저장을 맡기지 않은 바뀐 존의 수</summary>
        public int ChangedCount => _changed.Count;

        /// <summary>읽어 둔 먼 존의 수</summary>
        public int FarZoneCount => _far.ZoneCount;

        /// <summary>
        /// 생성자. 파일 스레드를 바로 시작한다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="folder">저장 폴더. 없으면 처음 저장할 때 만든다</param>
        /// <param name="elevationPackPath">고도 pack 경로. 맵이 바뀌었는지 알아보는 데만 쓴다</param>
        /// <param name="blueprints">도면 목록. 건물을 읽을 때 도면을 찾는다</param>
        public StructureStreamer(StructureStore store, string folder, string elevationPackPath, BlueprintCatalog blueprints)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("저장 폴더가 없습니다", nameof(folder));
            if (blueprints == null) throw new ArgumentNullException(nameof(blueprints));

            _store = store;
            _worker = new StructureFileWorker(folder, store.ZoneSize, StructureZoneFile.MakeSignature(elevationPackPath), blueprints.Find);
            _far = new StructureFarStreamer(_worker);
            _isLoaded = IsLoaded;
            _store.ZoneChanged += OnZoneChanged;
        }

        /// <summary>
        /// 둘레의 존을 읽고, 먼 존을 내리고, 바뀐 존을 저장한다. 매 프레임, 캐릭터를 움직이기 전에 부른다.
        /// </summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(float worldX, float worldY)
        {
            while (_worker.TryTakeResult(out StructureFileWorker.LoadResult result))
            {
                // 그사이 내렸거나 바로 읽어 버린 존의 결과는 버린다
                if (_states.TryGetValue((result.ZoneX, result.ZoneY), out int state) && state == result.Serial)
                    SetLoaded(result.ZoneX, result.ZoneY, result.Zone);
            }

            int zoneX = _store.ToZone(worldX);
            int zoneY = _store.ToZone(worldY);
            if (zoneX != _centerX || zoneY != _centerY)
            {
                _centerX = zoneX;
                _centerY = zoneY;
                UnloadFar();
                LoadAround();
            }
            _far.Update(zoneX, zoneY);

            SaveChanged(false);
        }

        /// <summary>존을 다 읽었는가. 아무것도 없는 존도 읽었으면 true.</summary>
        public bool IsLoaded(int zoneX, int zoneY)
        {
            return _states.TryGetValue((zoneX, zoneY), out int state) && state == LOADED;
        }

        /// <summary>저장소에 없는, 지금 그릴 먼 존을 모은다.</summary>
        internal void CollectFarZones(List<StructureFarZone> output) => _far.CollectVisible(_isLoaded, output);

        /// <summary>바뀐 존을 기다리지 않고 저장한다. 그 뒤에 `ReadSavedZone` 으로 읽으면 방금 바꾼 것도 들어 있다.</summary>
        internal void SaveNow() => SaveChanged(true);

        /// <summary>저장된 존을 새로 읽는다. 저장소에는 올리지 않는다. (어느 스레드에서나) 없으면 null.</summary>
        internal StructureZone ReadSavedZone(int zoneX, int zoneY) => _worker.Load(zoneX, zoneY);

        /// <summary>저장된 존의 번호를 모두 모은다.</summary>
        internal List<(int x, int y)> CollectSavedZones() => _worker.CollectSavedZones();

        /// <summary>
        /// 저장소에 올라오지 않은 존의 내용을 통째로 바꾼다. 먼 존의 그림도 바뀐다.
        /// ! 올라와 있는 존(`IsLoaded`)에는 쓰지 않는다. 저장소의 내용이 다시 덮어쓴다
        /// </summary>
        internal void ReplaceZone(StructureZone zone)
        {
            (int, int) key = (zone.ZoneX, zone.ZoneY);
            Save(zone.ZoneX, zone.ZoneY, zone);
            _far.HandOver(zone.ZoneX, zone.ZoneY, zone);
            if (!_states.ContainsKey(key)) return;

            // 읽는 중이던 존이다. 옛 내용이 올라오지 않게 새 번호로 다시 읽는다
            _states[key] = ++_serial;
            _worker.RequestLoad(zone.ZoneX, zone.ZoneY, _serial);
        }

        /// <summary>바뀐 존을 모두 저장하고 끝낸다.</summary>
        public void Dispose()
        {
            _store.ZoneChanged -= OnZoneChanged;
            SaveChanged(true);
            _worker.Dispose();
        }

        /// <summary>둘레의 읽지 않은 존을 가까운 것부터 읽는다.</summary>
        private void LoadAround()
        {
            for (int radius = 0; radius <= LOAD_RADIUS; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zoneX = _centerX + dx;
                        int zoneY = _centerY + dy;
                        bool isRequested = _states.TryGetValue((zoneX, zoneY), out int state);
                        if (isRequested && (state == LOADED || radius > NEAR_RADIUS)) continue;

                        if (radius <= NEAR_RADIUS)
                        {
                            SetLoaded(zoneX, zoneY, _worker.Load(zoneX, zoneY));
                        }
                        else
                        {
                            _states[(zoneX, zoneY)] = ++_serial;
                            _worker.RequestLoad(zoneX, zoneY, _serial);
                        }
                    }
                }
            }
        }

        /// <summary>먼 존을 내린다. 바뀐 것이 있으면 먼저 저장을 맡긴다.</summary>
        private void UnloadFar()
        {
            _keys.Clear();
            foreach ((int x, int y) key in _states.Keys)
            {
                if (Math.Max(Math.Abs(key.x - _centerX), Math.Abs(key.y - _centerY)) >= UNLOAD_RADIUS) _keys.Add(key);
            }

            foreach ((int x, int y) key in _keys)
            {
                if (_changed.Remove(key)) Save(key.x, key.y, _store.FindZone(key.x, key.y));
                if (_states[key] == LOADED) _far.HandOver(key.x, key.y, _store.FindZone(key.x, key.y));
                _store.RemoveZone(key.x, key.y);
                _states.Remove(key);
            }
        }

        /// <summary>바뀐 존의 저장을 맡긴다.</summary>
        /// <param name="isAll">기다리지 않고 모두 맡기는가</param>
        private void SaveChanged(bool isAll)
        {
            if (_changed.Count == 0) return;

            double now = _clock.Elapsed.TotalSeconds;
            _keys.Clear();
            foreach (KeyValuePair<(int, int), double> pair in _changed)
            {
                if (isAll || now - pair.Value >= SAVE_DELAY) _keys.Add(pair.Key);
            }

            foreach ((int x, int y) key in _keys)
            {
                _changed.Remove(key);
                Save(key.x, key.y, _store.FindZone(key.x, key.y));
            }
        }

        private void Save(int zoneX, int zoneY, StructureZone zone)
        {
            _worker.RequestSave(zoneX, zoneY, zone);
            ZoneSaved?.Invoke(zoneX, zoneY);
        }

        private void SetLoaded(int zoneX, int zoneY, StructureZone zone)
        {
            _states[(zoneX, zoneY)] = LOADED;
            if (zone != null) _store.AddZone(zone);
        }

        private void OnZoneChanged(int zoneX, int zoneY)
        {
            _changed[(zoneX, zoneY)] = _clock.Elapsed.TotalSeconds;
        }
    }
}
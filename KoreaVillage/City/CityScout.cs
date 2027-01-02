using System;
using System.Threading.Tasks;
using Terrain.Streamer;

namespace KoreaVillage
{
    /// <summary>
    /// # 먼 곳의 도성 자리 (CityScout)
    /// `CityFarFinder` 를 백그라운드에서 돌린다. 고도와 물을 파일에서 바로 읽으므로 가 보지 않은 곳도 본다
    /// > 공개 함수는 메인 스레드에서 부른다
    /// ! `Stop` 은 지형의 pack 을 닫기 전에 부른다
    /// </summary>
    public sealed class CityScout
    {
        private readonly PackVillageGround _ground;     // 땅 (null = 고도 파일 없음). 백그라운드에서만 쓴다
        private Task _task;                             // 백그라운드에서 하는 일 (null = 없음)
        private volatile bool _isStopping;              // 백그라운드에게 그만두라고 알린다
        private double _foundX, _foundY;                // 찾은 자리 (월드)
        private bool _isFound;                          // 찾았는가

        /// <summary>찾는 중인가</summary>
        public bool IsRunning => _task != null && !_task.IsCompleted;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="terrain">지형. 고도와 물의 파일을 함께 쓴다</param>
        public CityScout(TerrainStreamingManager2 terrain)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (terrain.NearElevationPack == null || terrain.MidElevationPack == null) return;
            _ground = new PackVillageGround(terrain.NearElevationPack, terrain.MidElevationPack, terrain.MidFeaturePack, terrain.NearZoneStreamer.EditFolder, null, null);
        }

        /// <summary>찾기 시작한다. 고도 파일이 없으면 false.</summary>
        public bool Start(double worldX, double worldY)
        {
            Stop();
            _isFound = false;
            if (_ground == null) return false;

            _task = Task.Run(() =>
            {
                try
                {
                    CityFarFinder finder = new CityFarFinder(_ground.SampleCoarseHeight, _ground, _ground.Clear);
                    _isFound = finder.TryFind(worldX, worldY, () => _isStopping, out _foundX, out _foundY);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[City] 먼 자리를 찾지 못함: {ex}");
                }
                finally
                {
                    _ground.Clear();
                }
            });
            return true;
        }

        /// <summary>찾은 자리. 아직이거나 없으면 false</summary>
        public bool TryGetResult(out double worldX, out double worldY)
        {
            bool isReady = _task != null && _task.IsCompleted && _isFound;
            worldX = isReady ? _foundX : 0.0;
            worldY = isReady ? _foundY : 0.0;
            return isReady;
        }

        /// <summary>그만둔다. 하던 일이 끝나기를 잠깐 기다린다.</summary>
        public void Stop()
        {
            if (_task == null) return;
            _isStopping = true;
            _task.Wait();
            _task = null;
            _isStopping = false;
        }
    }
}

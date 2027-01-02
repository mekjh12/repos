using Landscape;
using Structures;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성 만들기 (CityMaker)
    /// 둘레에서 좋은 자리를 찾아 성벽, 궁, 길, 마을을 계획한다. 땅을 고르고 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 자리 찾기 (`Begin` 뒤에 매 프레임 `Search`)
    /// 1. 둘레의 땅을 그림으로 읽는다 (`CityTerrain`)
    /// 2. 궁을 놓을 만한 자리를 여럿 찾는다 (`PalaceSiteFinder`). 둘레에 마을과 성벽을 둘 수 있는 곳만 남긴다
    /// 3. 자리마다 크기 셋으로 성벽을 그어 보고 (`CityWallTracer`) 점수를 매긴다
    /// 4. 점수가 좋은 것부터 성벽과 궁을 실제로 짜 본다. 모두 되는 첫 계획이 답이다
    ///
    /// | 좋은 자리 | 까닭 |
    /// |---|---|
    /// | 땅을 적게 고친다 | 궁의 터 |
    /// | 집을 지을 땅이 넓다 | 마을 |
    /// | 성벽이 물과 벼랑을 피한다 | 성벽 |
    /// | 궁이 남쪽을 본다 | 예부터 그랬다. 조금만 친다 |
    ///
    /// ## 짓기
    /// 성벽 (`WallBuilder`) -> 궁 (`PalaceMaker`) -> 길 (`PlanStreets`) -> 마을 (`Village`)
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class CityMaker
    {
        public const float REACH = 760.0f;              // 살펴보는 거리 (m). 정밀한 땅이 올라와 있는 거리보다 작아야 한다
        private const int MAX_PALACES = 12;             // 살펴보는 궁의 자리의 수
        private const int MAX_REPAIRS = 14;             // 성벽 한 줄을 고쳐 보는 횟수
        private const int MAX_TRIALS = 12;              // 실제로 짜 보는 계획의 수
        private const float HOUSE_AREA = 900.0f;        // 집 한 채에 드는 땅 (m²). 길과 빈 땅도 들어 있다
        private const int MIN_HOUSEHOLDS = 12;          // 이만큼도 지을 수 없으면 도성으로 보지 않는다

        /// <summary>점수를 매긴 계획</summary>
        private sealed class Candidate
        {
            public CityPlan Plan;               // 계획
            public CityWallTracer Tracer;       // 성벽 긋기
            public float Score;                 // 점수. 작을수록 좋다
            public int Repairs;                 // 성벽을 고쳐 본 횟수
        }

        private readonly StructureStore _store;                     // 구조물 저장소
        private readonly IVillageGround _ground;                    // 땅
        private readonly PalaceSiteFinder _palaceFinder;            // 궁의 자리 찾기
        private readonly Func<PalaceSite, string> _palaceCheck;     // 그 자리에 궁을 짤 수 없는 까닭. 짤 수 있으면 null
        private readonly Func<double, double, string> _blockQuery;  // 성벽을 놓을 수 없는 까닭. 놓을 수 있으면 null
        private readonly CityGround _cityGround;                    // 마을이 보는 땅
        private readonly CityStreetPlanner _streetPlanner;          // 길 내기
        private readonly Stopwatch _clock = new Stopwatch();        // 이번 프레임에 쓴 시간
        private readonly List<Candidate> _candidates = new List<Candidate>();       // 점수를 매긴 계획
        private readonly List<RampartDraft> _drafts = new List<RampartDraft>();     // 이어 본 성벽 (재사용)
        private List<PalaceSite> _palaces;              // 궁의 자리
        private CityTerrain _terrain;                   // 땅의 그림
        private double _playerX, _playerY;              // 찾기 시작한 자리 (월드)
        private bool _isRead;                           // 땅을 다 읽었는가
        private int _scored;                            // 점수를 매긴 (자리 x 크기) 의 수
        private int _trials;                            // 실제로 짜 본 계획의 수

        /// <summary>성벽 잇기</summary>
        public CityWallBuilder WallBuilder { get; }

        /// <summary>도성의 마을 만들기. `StartVillage` 뒤에 매 프레임 `Step` 을 부른다</summary>
        public VillageMaker Village { get; }

        /// <summary>찾는 중인가</summary>
        public bool IsSearching { get; private set; }

        /// <summary>찾은 계획. 없으면 null</summary>
        public CityPlan Plan { get; private set; }

        /// <summary>찾는 중에 보일 글</summary>
        public string Progress { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="ground">땅. 길과 물은 부르는 쪽이 `REACH` 까지 읽어 두고 버린다</param>
        /// <param name="palaceFinder">궁의 자리 찾기</param>
        /// <param name="palaceCheck">그 자리에 궁을 짤 수 없는 까닭. 짤 수 있으면 null 을 돌려준다</param>
        /// <param name="rampartPlanner">성벽 놓기</param>
        /// <param name="blockQuery">월드 (x, y) 에 성벽을 놓을 수 없는 까닭. 놓을 수 있으면 null 을 돌려준다</param>
        /// <param name="buildingPlacer">집 놓기</param>
        /// <param name="piecePlacer">부재 놓기</param>
        public CityMaker(StructureStore store, IVillageGround ground, PalaceSiteFinder palaceFinder, Func<PalaceSite, string> palaceCheck,
            RampartPlanner rampartPlanner, Func<double, double, string> blockQuery, BuildingPlacer buildingPlacer, PiecePlacer piecePlacer)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _palaceFinder = palaceFinder ?? throw new ArgumentNullException(nameof(palaceFinder));
            _palaceCheck = palaceCheck ?? throw new ArgumentNullException(nameof(palaceCheck));
            _blockQuery = blockQuery ?? throw new ArgumentNullException(nameof(blockQuery));
            WallBuilder = new CityWallBuilder(rampartPlanner);
            _cityGround = new CityGround(ground);
            _streetPlanner = new CityStreetPlanner(store, ground);
            Village = new VillageMaker(store, buildingPlacer, piecePlacer, _cityGround);
        }

        /// <summary>둘레에서 자리를 찾기 시작한다.</summary>
        /// <param name="playerX">캐릭터의 자리 X (월드)</param>
        /// <param name="playerY">캐릭터의 자리 Y (월드)</param>
        public void Begin(double playerX, double playerY)
        {
            Stop();
            _playerX = playerX;
            _playerY = playerY;
            _terrain = new CityTerrain(_ground, _blockQuery, playerX, playerY, REACH);
            _isRead = false;
            _scored = 0;
            _trials = 0;
            Plan = null;
            IsSearching = true;
            Progress = "땅을 살피는 중";
        }

        /// <summary>그만둔다. 놓은 것은 남는다</summary>
        public void Stop()
        {
            IsSearching = false;
            Village.Stop();
            _terrain = null;
            _palaces = null;
            _candidates.Clear();
            _drafts.Clear();
        }

        /// <summary>정한 시간만큼 찾는다. `IsSearching` 이 false 가 되면 끝난 것이다.</summary>
        /// <param name="milliseconds">쓸 시간 (ms). 한 가지 일이 길면 조금 넘는다</param>
        public void Search(double milliseconds)
        {
            _clock.Restart();
            while (IsSearching && _clock.Elapsed.TotalMilliseconds < milliseconds) SearchOnce();
        }

        /// <summary>길을 정하고 놓을 길을 만든다. 성벽과 궁을 놓은 뒤에 부른다.</summary>
        /// <param name="output">비우고 채운다</param>
        public void PlanStreets(List<Road> output)
        {
            _streetPlanner.Plan(Plan, output);
        }

        /// <summary>마을을 만들기 시작한다. 살림집 도면이 하나도 없으면 false.</summary>
        /// <param name="seed">난수의 씨앗</param>
        public bool StartVillage(IReadOnlyList<Blueprint> blueprints, int seed)
        {
            _cityGround.Plan = Plan;
            VillageCharacter character = Plan.CreateVillage(out double x, out double y);
            if (!Village.Start(blueprints, x, y, character, seed)) return false;
            Village.KeepClear(_playerX, _playerY);
            return true;
        }

        private void SearchOnce()
        {
            if (!_isRead)
            {
                _isRead = _terrain.ReadRow();
                if (_isRead) _terrain.BlockStructures(_store, _playerX, _playerY);
                return;
            }
            if (_palaces == null)
            {
                _palaces = _palaceFinder.FindAll(_playerX, _playerY, MAX_PALACES, GetPenalty);
                Progress = $"궁의 자리 {_palaces.Count}곳의 둘레에 성벽을 그어 보는 중";
                if (_palaces.Count == 0) IsSearching = false;
                return;
            }
            int total = _palaces.Count * CitySize.All.Count;
            if (_scored < total)
            {
                Score(_palaces[_scored / CitySize.All.Count], CitySize.All[_scored % CitySize.All.Count]);
                _scored++;
                if (_scored == total) _candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
                return;
            }
            if (_candidates.Count == 0 || _trials >= MAX_TRIALS)
            {
                IsSearching = false;
                return;
            }
            Progress = $"성벽을 맞추는 중 ({_trials + 1}번째 자리)";
            TryBest();
        }

        /// <summary>가장 좋은 계획의 성벽과 궁을 실제로 짜 본다. 성벽이 걸리면 그곳을 피해 다시 긋는다</summary>
        private void TryBest()
        {
            Candidate best = _candidates[0];
            List<float> grounds = new List<float>();
            foreach (PalaceYardPlan gate in best.Plan.CreateGatePlans()) grounds.Add(GetGateGround(gate));
            string problem = WallBuilder.Build(best.Plan, grounds, _drafts, out int failed);
            if (problem != null && best.Repairs++ < MAX_REPAIRS)
            {
                best.Tracer.Forbid(failed);
                if (best.Tracer.TryTrace(out _)) return;
            }
            if (problem == null && MeasureTown(best.Plan) && _palaceCheck(best.Plan.Palace) == null)
            {
                Plan = best.Plan;
                IsSearching = false;
                return;
            }
            _candidates.RemoveAt(0);
            _trials++;
        }

        /// <summary>궁의 자리 하나를 한 가지 크기로 계획하고 점수를 매긴다. 성벽을 두를 수 없거나 마을이 좁으면 버린다</summary>
        private void Score(PalaceSite palace, CitySize size)
        {
            CityPlan plan = new CityPlan(palace, size);
            CityWallTracer tracer = new CityWallTracer(_terrain, plan);
            if (!tracer.TryTrace(out float cost) || !MeasureTown(plan)) return;

            float change = 0.0f;
            foreach (PalaceSection section in palace.Sections) change = Math.Max(change, Math.Max(section.Cut, section.Fill));
            double dx = plan.Area.CenterX - _playerX, dy = plan.Area.CenterY - _playerY;
            float score = change * 0.8f + (cost - 1.0f) * 5.0f - plan.Households * 0.12f + (float)(1.0 - Math.Cos(palace.Wall.Yaw)) + (float)Math.Sqrt(dx * dx + dy * dy) * 0.003f;
            _candidates.Add(new Candidate { Plan = plan, Tracer = tracer, Score = score });
        }

        /// <summary>성벽 안의, 집을 지을 만한 땅을 재어 집의 수를 정한다. 너무 좁으면 false</summary>
        private bool MeasureTown(CityPlan plan)
        {
            const float STEP = 12.0f;       // 재는 간격 (m)
            int count = 0;
            for (double y = plan.Area.CenterY - plan.Area.ReachY; y <= plan.Area.CenterY + plan.Area.ReachY; y += STEP)
                for (double x = plan.Area.CenterX - plan.Area.ReachX; x <= plan.Area.CenterX + plan.Area.ReachX; x += STEP)
                    if (_terrain.IsBuildable(x, y) && plan.IsOpen(x, y)) count++;
            plan.TownArea = count * STEP * STEP;
            plan.Households = Math.Min(plan.Size.Households, (int)(plan.TownArea / HOUSE_AREA));
            return plan.Households >= MIN_HOUSEHOLDS;
        }

        /// <summary>
        /// 궁을 그 자리에 놓았을 때 둘레가 도성에 얼마나 맞지 않는가. 0 이 가장 좋고, 성벽을 두르기 어려우면 무한대이다
        /// </summary>
        /// <param name="gateX">궁문의 가운데 X (월드)</param>
        /// <param name="gateY">궁문의 가운데 Y (월드)</param>
        private float GetPenalty(double gateX, double gateY, float yaw)
        {
            const int RING = 24;            // 성벽이 지날 둘레에서 보는 자리의 수
            const float MAX_BLOCKED = 0.3f; // 그 가운데 막힌 곳의 가장 많은 비율
            CitySize size = CitySize.All[CitySize.All.Count - 1];
            double cos = Math.Cos(yaw), sin = Math.Sin(yaw), middle = (CityPlan.REAR - size.Front) * 0.5, half = (CityPlan.REAR + size.Front) * 0.5;
            int blocked = 0;
            for (int i = 0; i < RING; i++)
            {
                double angle = i * Math.PI * 2.0 / RING, u = Math.Cos(angle) * size.HalfWidth, v = middle + Math.Sin(angle) * half;
                if (_terrain.IsBlocked(gateX + u * cos - v * sin, gateY + u * sin + v * cos)) blocked++;
            }
            if (blocked > RING * MAX_BLOCKED) return float.PositiveInfinity;

            int buildable = 0, seen = 0;
            for (int j = 1; j <= 5; j++)
                for (int i = -3; i <= 3; i++)
                {
                    double u = i * size.HalfWidth * 0.27, v = -size.Front * j / 5.5;
                    if (_terrain.IsBuildable(gateX + u * cos - v * sin, gateY + u * sin + v * cos)) buildable++;
                    seen++;
                }
            return blocked * 0.3f + (1.0f - buildable / (float)seen) * 6.0f + (float)(1.0 - cos) * 0.5f;
        }

        /// <summary>성문의 터의 평균 높이</summary>
        private float GetGateGround(PalaceYardPlan gate)
        {
            const int STEPS = 6;        // 한 변에서 재는 간격의 수
            gate.GetPad(out double centerX, out double centerY, out double halfX, out double halfY);
            float sum = 0.0f;
            for (int j = 0; j <= STEPS; j++)
                for (int i = 0; i <= STEPS; i++)
                {
                    gate.ToWorld(centerX + (i * 2.0 / STEPS - 1.0) * halfX, centerY + (j * 2.0 / STEPS - 1.0) * halfY, out double x, out double y);
                    sum += _terrain.GetHeight(x, y);
                }
            return sum / ((STEPS + 1) * (STEPS + 1));
        }
    }
}

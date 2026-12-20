using OpenGL;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Physics
{
    /// <summary>
    /// # 해소기 측정 (ResolverBenchmark)
    /// 평면 위에 상자를 떨어뜨려 순차 스윕 해소기의 시간과 안정성을 잰다 (로드맵 P0)
    ///
    /// ## 장면
    /// | 장면 | 설명 |
    /// |---|---|
    /// | `Pile` | 상자를 높이를 달리해 좁은 곳에 떨어뜨린다 (무더기) |
    /// | `Tower` | 상자를 2×2 기둥으로 곧게 쌓아 둔다 (쌓기) |
    ///
    /// ## 측정값
    /// - 시간 (ms): 갱신 전체 / 미세 검사 / 해소 -> 평균과 최대. 앞 절반(낙하와 충돌), 뒤 절반(안정되는 구간)을 나눠 낸다
    /// - 해소기: 접촉 수, 강체 수, 위치·속도 훑기 횟수(상한 3, 6), 접촉 적용 횟수
    /// - 넓은 단계: 광역 쌍 수, 동적 × 동적·동적 × 정적 검사 횟수
    /// - 품질: 마지막 갱신의 최대 관통, 상자 속도(평균·최대), 평면 아래로 빠진 상자 수
    /// - 가비지: 측정 중 1세대 수집 횟수 (할당이 없으면 0)
    ///
    /// ## 읽는 법
    /// - 훑기 횟수가 상한에 자주 닿으면 아직 수렴하지 않은 것이다
    /// - 뒤 절반의 평균 속도가 0.05 m/s 넘게 남으면 떨림이 있는 것이다
    /// - 무더기가 늘어날 때 해소 시간이 접촉 수에 비례하는지(선형) 본다
    ///
    /// ---
    /// > 결과는 콘솔에 찍고, 실행 파일 옆 `resolver_benchmark.txt` 에도 쓴다
    /// ! 측정 중에는 화면이 멈춘다 (엔진만 돌리고 그리기는 하지 않는다)
    /// ! 앞의 한 번은 JIT 컴파일 때문에 느리므로 첫 장면 앞에 버리는 준비 실행을 한다
    /// </summary>
    public static class ResolverBenchmark
    {
        const float STEP = 1.0f / 60.0f;     // 고정 시간 간격 (폼과 같다)
        const int STEPS = 900;               // 장면당 스텝 수 (15초)
        const float BOX_HALF = 0.3f;         // 상자 반 변 길이 (폼과 같다)
        const int WARM_UP_BOXES = 10;        // 준비 실행의 상자 수
        const int WARM_UP_STEPS = 120;       // 준비 실행의 스텝 수

        /// <summary>장면 종류</summary>
        public enum Scene
        {
            Pile,    // 무더기: 높이를 달리해 좁은 곳에 떨어뜨린다
            Tower    // 쌓기: 2×2 기둥으로 곧게 쌓는다
        }

        /// <summary>
        /// 장면 하나의 측정 결과를 모은다.
        /// </summary>
        class Stats
        {
            public int Count;             // 합친 스텝 수
            public double TotalSum;       // 갱신 전체 시간 합 (ms)
            public double TotalMax;       // 갱신 전체 시간 최대 (ms)
            public double FineSum;        // 미세 검사 시간 합 (ms)
            public double FineMax;        // 미세 검사 시간 최대 (ms)
            public double ResolveSum;     // 해소 시간 합 (ms)
            public double ResolveMax;     // 해소 시간 최대 (ms)
            public long ContactSum;       // 접촉 수 합
            public int ContactMax;        // 접촉 수 최대
            public int BodyMax;           // 접촉이 있는 강체 수 최대
            public long PosSweepSum;      // 위치 훑기 횟수 합
            public int PosSweepMax;       // 위치 훑기 횟수 최대
            public long VelSweepSum;      // 속도 훑기 횟수 합
            public int VelSweepMax;       // 속도 훑기 횟수 최대
            public long PosAppliedSum;    // 위치 해소 적용 횟수 합
            public long VelAppliedSum;    // 속도 해소 적용 횟수 합
            public long PairSum;          // 광역 쌍 수 합
            public long DynTestSum;       // 동적 × 동적 검사 횟수 합
            public long StaTestSum;       // 동적 × 정적 검사 횟수 합
        }

        /// <summary>
        /// 준비 실행 뒤 상자 10, 20, 40개를 두 장면에서 측정하고 보고서를 만든다.
        /// - 결과는 콘솔에 찍고 `resolver_benchmark.txt` 에도 쓴다
        /// </summary>
        /// <returns>보고서 전체 글</returns>
        public static string RunAll()
        {
            // JIT 컴파일 비용이 첫 측정에 섞이지 않도록 한 번 버리는 실행을 한다.
            Run(Scene.Pile, WARM_UP_BOXES, WARM_UP_STEPS);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 해소기 측정 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("순차 스윕 해소기, 위치 훑기 상한 3, 속도 훑기 상한 6, 스텝 1/60초, " + STEPS + "스텝");
            sb.AppendLine();

            int[] counts = { 10, 20, 40 };
            Scene[] scenes = { Scene.Pile, Scene.Tower };

            for (int s = 0; s < scenes.Length; s++)
            {
                for (int c = 0; c < counts.Length; c++)
                {
                    sb.Append(Run(scenes[s], counts[c], STEPS));
                    sb.AppendLine();
                }
            }

            string report = sb.ToString();
            Console.WriteLine(report);

            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "resolver_benchmark.txt");
                File.WriteAllText(path, report, new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                Console.WriteLine("보고서 파일을 쓰지 못했습니다: " + ex.Message);
            }

            return report;
        }

        /// <summary>
        /// 장면 하나를 돌리고 측정 결과 글을 돌려준다.
        /// </summary>
        /// <param name="scene">장면 종류</param>
        /// <param name="boxCount">상자 수</param>
        /// <param name="steps">스텝 수</param>
        /// <returns>측정 결과 글</returns>
        public static string Run(Scene scene, int boxCount, int steps)
        {
            PhysicsActiveArea physicsActiveArea = new PhysicsActiveArea();
            physicsActiveArea.Init(-100, 100, 5, Vertex3f.Zero);

            // 바닥 평면 (정적)
            physicsActiveArea.AddRigidBody(new RigidPlane(new MatterInfinity(), Vertex3f.UnitZ, Vertex3f.Zero, 200.0f, 200.0f, true));

            List<RigidBody> boxes = new List<RigidBody>();
            Random random = new Random(1234);

            for (int i = 0; i < boxCount; i++)
            {
                RigidBody box = new RigidCube(new MatterTree(), BOX_HALF, BOX_HALF, BOX_HALF);
                box.Position = ScenePosition(scene, i, random);
                physicsActiveArea.AddRigidBody(box);
                physicsActiveArea.AddForce(box, new Gravity());
                boxes.Add(box);
            }

            int half = steps / 2;
            Stats early = new Stats();
            Stats late = new Stats();
            int gcBefore = GC.CollectionCount(0);

            Contact deepest = null;
            float lastMaxPenetration = 0.0f;

            for (int step = 0; step < steps; step++)
            {
                long begin = Stopwatch.GetTimestamp();
                physicsActiveArea.Update(STEP);
                long finish = Stopwatch.GetTimestamp();

                double total = (finish - begin) * 1000.0 / Stopwatch.Frequency;
                Collect(step < half ? early : late, physicsActiveArea, total);
            }

            int gcCount = GC.CollectionCount(0) - gcBefore;

            // 마지막 갱신의 최대 관통
            IReadOnlyList<Contact> contacts = physicsActiveArea.Contacts;
            for (int i = 0; i < contacts.Count; i++)
            {
                if (deepest == null || contacts[i].Penetration > lastMaxPenetration)
                {
                    deepest = contacts[i];
                    lastMaxPenetration = contacts[i].Penetration;
                }
            }

            // 상자 상태: 속도, 평면 아래로 빠졌는지, 가장 높은 곳
            double speedSum = 0.0;
            float speedMax = 0.0f;
            int fallen = 0;
            float highest = float.MinValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                Vertex3f v = boxes[i].Velocity;
                float speed = (float)Math.Sqrt(v * v);
                speedSum += speed;
                if (speed > speedMax) speedMax = speed;
                if (boxes[i].Position.z < -BOX_HALF) fallen++;
                if (boxes[i].Position.z > highest) highest = boxes[i].Position.z;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("## " + scene + " " + boxCount + "개");
            sb.AppendLine("| 구간 | 전체 평균 | 전체 최대 | 미세 평균 | 해소 평균 | 해소 최대 | 접촉 평균 | 접촉 최대 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            AppendTimeRow(sb, "앞 절반(낙하)", early);
            AppendTimeRow(sb, "뒤 절반(안정)", late);
            sb.AppendLine();
            sb.AppendLine("| 구간 | 위치 훑기 평균/최대 | 속도 훑기 평균/최대 | 위치 적용 평균 | 속도 적용 평균 | 강체 최대 | 광역 쌍 평균 | 동적×동적 검사 | 동적×정적 검사 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            AppendSolverRow(sb, "앞 절반(낙하)", early);
            AppendSolverRow(sb, "뒤 절반(안정)", late);
            sb.AppendLine();
            sb.AppendLine("- 마지막 최대 관통: " + lastMaxPenetration.ToString("F4") + " m");
            sb.AppendLine("- 상자 속도: 평균 " + (speedSum / boxes.Count).ToString("F3") + " m/s, 최대 " + speedMax.ToString("F3") + " m/s");
            sb.AppendLine("- 평면 아래로 빠진 상자: " + fallen + "개, 가장 높은 상자 높이 " + highest.ToString("F2") + " m");
            sb.AppendLine("- 측정 중 1세대 가비지 수집: " + gcCount + "회");
            return sb.ToString();
        }

        /// <summary>
        /// 이번 갱신의 측정값을 모은다.
        /// </summary>
        private static void Collect(Stats s, PhysicsActiveArea physicsActiveArea, double total)
        {
            CollisionDetector detector = physicsActiveArea.Detector;
            ContactResolver resolver = detector.Resolver;
            SpatialGrid grid = physicsActiveArea.Grid;

            s.Count++;
            s.TotalSum += total;
            if (total > s.TotalMax) s.TotalMax = total;

            s.FineSum += detector.FineTestMilliseconds;
            if (detector.FineTestMilliseconds > s.FineMax) s.FineMax = detector.FineTestMilliseconds;

            s.ResolveSum += detector.ResolveMilliseconds;
            if (detector.ResolveMilliseconds > s.ResolveMax) s.ResolveMax = detector.ResolveMilliseconds;

            s.ContactSum += resolver.ContactCount;
            if (resolver.ContactCount > s.ContactMax) s.ContactMax = resolver.ContactCount;
            if (resolver.BodyCount > s.BodyMax) s.BodyMax = resolver.BodyCount;

            s.PosSweepSum += resolver.PositionSweepsUsed;
            if (resolver.PositionSweepsUsed > s.PosSweepMax) s.PosSweepMax = resolver.PositionSweepsUsed;
            s.VelSweepSum += resolver.VelocitySweepsUsed;
            if (resolver.VelocitySweepsUsed > s.VelSweepMax) s.VelSweepMax = resolver.VelocitySweepsUsed;

            s.PosAppliedSum += resolver.PositionApplied;
            s.VelAppliedSum += resolver.VelocityApplied;

            s.PairSum += grid.CollisedRigidBodyPaired.Count;
            s.DynTestSum += grid.DynamicTestCount;
            s.StaTestSum += grid.StaticTestCount;
        }

        /// <summary>
        /// 시간 표의 한 줄을 쓴다.
        /// </summary>
        private static void AppendTimeRow(StringBuilder sb, string name, Stats s)
        {
            double n = Math.Max(1, s.Count);
            sb.AppendLine("| " + name
                + " | " + (s.TotalSum / n).ToString("F3") + " ms"
                + " | " + s.TotalMax.ToString("F3") + " ms"
                + " | " + (s.FineSum / n).ToString("F3") + " ms"
                + " | " + (s.ResolveSum / n).ToString("F3") + " ms"
                + " | " + s.ResolveMax.ToString("F3") + " ms"
                + " | " + (s.ContactSum / n).ToString("F1")
                + " | " + s.ContactMax + " |");
        }

        /// <summary>
        /// 해소기 표의 한 줄을 쓴다.
        /// </summary>
        private static void AppendSolverRow(StringBuilder sb, string name, Stats s)
        {
            double n = Math.Max(1, s.Count);
            sb.AppendLine("| " + name
                + " | " + (s.PosSweepSum / n).ToString("F2") + " / " + s.PosSweepMax
                + " | " + (s.VelSweepSum / n).ToString("F2") + " / " + s.VelSweepMax
                + " | " + (s.PosAppliedSum / n).ToString("F1")
                + " | " + (s.VelAppliedSum / n).ToString("F1")
                + " | " + s.BodyMax
                + " | " + (s.PairSum / n).ToString("F1")
                + " | " + (s.DynTestSum / n).ToString("F1")
                + " | " + (s.StaTestSum / n).ToString("F1") + " |");
        }

        /// <summary>
        /// 장면에 따라 i 번째 상자의 시작 위치를 정한다. 상자끼리 처음부터 겹치지 않는다.
        /// </summary>
        private static Vertex3f ScenePosition(Scene scene, int i, Random random)
        {
            if (scene == Scene.Tower)
            {
                // 2×2 기둥. 층마다 4개, 층 간격 0.65 m (상자 높이 0.6 m)
                int layer = i / 4;
                int slot = i % 4;
                float x = (slot % 2 == 0 ? -0.35f : 0.35f) + (float)(random.NextDouble() - 0.5) * 0.04f;
                float y = (slot / 2 == 0 ? -0.35f : 0.35f) + (float)(random.NextDouble() - 0.5) * 0.04f;
                return new Vertex3f(x, y, BOX_HALF + 0.05f + layer * 0.65f);
            }

            // 무더기. 위치는 ±1 m 안에서 무작위, 높이는 상자마다 0.65 m씩 달라 처음에는 겹치지 않는다.
            float px = (float)(random.NextDouble() * 2.0 - 1.0);
            float py = (float)(random.NextDouble() * 2.0 - 1.0);
            return new Vertex3f(px, py, 1.0f + i * 0.65f);
        }
    }
}
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성의 성벽 잇기 (CityWallBuilder)
    /// 계획의 점을 하나씩 `RampartPlanner` 로 이어 닫힌 성벽 하나를 만든다. 손으로 점을 찍는 것과 같은 검사를 거친다
    /// - 치성이나 계단을 놓을 수 없는 점은 모퉁이로 바꿔 다시 해 본다
    /// > 저장소에 넣지 않는다. 넣는 것은 부르는 쪽이 한다
    /// </summary>
    public sealed class CityWallBuilder
    {
        private readonly RampartPlanner _planner;       // 구간 하나 잇기

        /// <summary>
        /// 생성자
        /// </summary>
        public CityWallBuilder(RampartPlanner planner)
        {
            _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        }

        /// <summary>성벽을 잇는다.</summary>
        /// <param name="plan">계획</param>
        /// <param name="gateGrounds">성문마다 고른 땅의 높이 (월드). 성벽의 점의 순서이다</param>
        /// <param name="drafts">구간마다의 모양. 비우고 채운다. 마지막 것의 `Result` 가 닫힌 성벽이다</param>
        /// <param name="failedPoint">놓을 수 없던 구간의 끝의 번호. 닫는 구간이면 0</param>
        /// <returns>놓을 수 없는 까닭. 다 이었으면 null</returns>
        public string Build(CityPlan plan, IReadOnlyList<float> gateGrounds, List<RampartDraft> drafts, out int failedPoint)
        {
            drafts.Clear();
            failedPoint = 0;
            IReadOnlyList<CityWallPoint> points = plan.Points;
            RampartPoint first = new RampartPoint(points[0].X, points[0].Y, float.NaN, 0.0f, points[0].Kind);
            Rampart current = null;
            int gate = 0;
            for (int i = 1; i <= points.Count; i++)
            {
                bool isClosing = i == points.Count;
                CityWallPoint point = points[i % points.Count];
                float ground = point.Kind == RampartPointKind.Gate ? gateGrounds[gate++] : 0.0f;
                RampartDraft draft = _planner.Plan(current, current == null ? first : null, false, point.X, point.Y, point.Kind, isClosing, ground);
                bool isOptional = point.Kind == RampartPointKind.Bastion || point.Kind == RampartPointKind.Stairs;
                if (draft.Problem != null && isOptional && !isClosing)
                    draft = _planner.Plan(current, current == null ? first : null, false, point.X, point.Y, RampartPointKind.Corner, false, ground);
                if (draft.Problem != null)
                {
                    failedPoint = i % points.Count;
                    return draft.Problem;
                }
                drafts.Add(draft);
                current = draft.Result;
            }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 구간의 모양 (RampartRun)
    /// 구간 하나를 마디로 나눈 것. 그리기와 충돌이 함께 쓴다
    ///
    /// ## 자리
    /// 따라 간 거리 s 와, 선에서 밖으로 나온 거리 offset 으로 말한다
    /// - 마디의 단면은 보통 선에 직각이다. 모퉁이에서는 이웃 구간과 맞닿게 비스듬히 자르고, 몇 마디에 걸쳐 직각으로 돌아온다
    /// - 비스듬한 단면에서도 offset 이 같은 점은 모두 선과 나란한 줄 위에 있다
    /// </summary>
    public sealed class RampartRun
    {
        /// <summary>마디의 경계 하나</summary>
        public struct Station
        {
            public float S;                 // 따라 간 거리 (m)
            public float CutX, CutY;        // 단면의 방향. offset 1 m 마다 가는 거리
            public float Top;               // 윗길의 높이 (월드)
            public float Ground;            // 가운데의 땅 (월드)
            public float OuterBottom;       // 바깥면의 밑 (월드). 땅속까지 내려간다
            public float InnerBottom;       // 안쪽 면의 밑 (월드)
            public bool HasParapet;         // 다음 경계까지 여장이 있는가. 치성이 붙은 곳은 비운다
        }

        public const float BAY = KoreaPieces.KAN;       // 마디 하나의 길이 (m). 구간에 맞춰 조금 늘거나 준다
        private const int STRAIGHTEN = 3;               // 비스듬한 단면이 직각으로 돌아오기까지의 마디의 수
        private const float FOUNDATION = 1.0f;          // 땅속으로 내리는 깊이 (m)

        private readonly double _x;         // 시작 X (월드)
        private readonly double _y;         // 시작 Y (월드)

        /// <summary>나아가는 방향 X</summary>
        public float DirX { get; }

        /// <summary>나아가는 방향 Y</summary>
        public float DirY { get; }

        /// <summary>바깥쪽 X</summary>
        public float OutX { get; }

        /// <summary>바깥쪽 Y</summary>
        public float OutY { get; }

        /// <summary>길이 (m)</summary>
        public float Length { get; }

        /// <summary>마디의 경계들. 마디보다 하나 많다</summary>
        public Station[] Stations { get; }

        /// <summary>시작에서 이웃 구간이나 성문에 닿지 않고 끊겼는가</summary>
        public bool IsStartOpen { get; }

        /// <summary>끝에서 이웃 구간이나 성문에 닿지 않고 끊겼는가</summary>
        public bool IsEndOpen { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="rampart">성벽</param>
        /// <param name="index">구간의 번호</param>
        public RampartRun(Rampart rampart, int index)
        {
            rampart.GetEnds(index, out _x, out _y, out double endX, out double endY);
            double length = Math.Sqrt((endX - _x) * (endX - _x) + (endY - _y) * (endY - _y));
            Length = (float)length;
            DirX = (float)((endX - _x) / length);
            DirY = (float)((endY - _y) / length);
            GetOut(DirX, DirY, rampart.IsOuterLeft, out float outX, out float outY);
            OutX = outX;
            OutY = outY;

            RampartPoint start = rampart.GetPoint(index), end = rampart.GetPoint(index + 1);
            int before = rampart.GetLegBefore(index), after = rampart.GetLegAfter((index + 1) % rampart.PointCount);
            IsStartOpen = !GetCut(rampart, start, before, out float startX, out float startY);
            IsEndOpen = !GetCut(rampart, end, after, out float cutX, out float cutY);

            // 치성이 붙은 마디는 치성의 옆면에서 끝난다
            float startFlat = start.Kind == RampartPointKind.Bastion ? RampartShape.BASTION_HALF * (float)Math.Sqrt(startX * startX + startY * startY) : 0.0f;
            float endFlat = end.Kind == RampartPointKind.Bastion ? RampartShape.BASTION_HALF * (float)Math.Sqrt(cutX * cutX + cutY * cutY) : 0.0f;
            List<float> at = new List<float> { 0.0f };
            if (startFlat > 0.0f) at.Add(startFlat);
            float middle = Length - startFlat - endFlat;
            int count = Math.Max(1, (int)Math.Round(middle / BAY));
            for (int i = 1; i <= count; i++) at.Add(startFlat + middle * i / count);
            if (endFlat > 0.0f) at.Add(Length);

            RampartLeg leg = rampart.GetLeg(index);
            int last = at.Count - 1, startSolid = startFlat > 0.0f ? 1 : 0, endSolid = endFlat > 0.0f ? last - 1 : last;
            Stations = new Station[at.Count];
            for (int i = 0; i <= last; i++)
            {
                float fromStart = Math.Max(0.0f, 1.0f - Math.Max(0, i - startSolid) / (float)STRAIGHTEN), fromEnd = Math.Max(0.0f, 1.0f - Math.Max(0, endSolid - i) / (float)STRAIGHTEN);
                if (fromStart + fromEnd > 1.0f)
                {
                    // 짧은 구간. 양 끝에서는 그 끝의 단면만 쓴다
                    if (i <= startSolid) fromEnd = 0.0f;
                    else if (i >= endSolid) fromStart = 0.0f;
                    else
                    {
                        float sum = fromStart + fromEnd;
                        fromStart /= sum;
                        fromEnd /= sum;
                    }
                }
                double rate = at[i] / Length;
                Stations[i] = new Station
                {
                    S = at[i],
                    CutX = OutX + (startX - OutX) * fromStart + (cutX - OutX) * fromEnd,
                    CutY = OutY + (startY - OutY) * fromStart + (cutY - OutY) * fromEnd,
                    Top = i == 0 ? start.Top : i == last ? end.Top : leg.GetTop(rate),
                    Ground = leg.GetGround(rate),
                    OuterBottom = leg.GetOuterLow(rate) - FOUNDATION,
                    InnerBottom = leg.GetInnerLow(rate) - FOUNDATION,
                    HasParapet = !(startFlat > 0.0f && i == 0) && !(endFlat > 0.0f && i == last - 1)
                };
            }
        }

        /// <summary>경계 i 에서 offset 만큼 나온 자리 (월드)</summary>
        public void At(int i, float offset, out double x, out double y)
        {
            Station station = Stations[i];
            x = _x + DirX * (double)station.S + station.CutX * offset;
            y = _y + DirY * (double)station.S + station.CutY * offset;
        }

        /// <summary>s 만큼 가서 직각으로 offset 만큼 나온 자리 (월드)</summary>
        public void AtStraight(float s, float offset, out double x, out double y)
        {
            x = _x + DirX * (double)s + OutX * offset;
            y = _y + DirY * (double)s + OutY * offset;
        }

        /// <summary>바깥쪽의 방향. 나아가는 방향의 오른쪽이고, isLeft 이면 왼쪽이다</summary>
        public static void GetOut(float dirX, float dirY, bool isLeft, out float x, out float y)
        {
            x = isLeft ? -dirY : dirY;
            y = isLeft ? dirX : -dirX;
        }

        /// <summary>점에서 단면을 자르는 방향. 이웃한 것이 없어 직각으로 자르면 false</summary>
        /// <param name="other">점의 건너편 구간. 없으면 -1</param>
        private bool GetCut(Rampart rampart, RampartPoint point, int other, out float x, out float y)
        {
            float outX, outY;
            bool isGate = point.Kind == RampartPointKind.Gate;
            x = OutX;
            y = OutY;
            if (isGate) GetOut(point.GateX, point.GateY, rampart.IsOuterLeft, out outX, out outY);      // 육축의 옆면
            else
            {
                if (other < 0) return false;

                // 두 구간의 바깥쪽의 가운데
                rampart.GetEnds(other, out double x0, out double y0, out double x1, out double y1);
                double length = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                GetOut((float)((x1 - x0) / length), (float)((y1 - y0) / length), rampart.IsOuterLeft, out outX, out outY);
                outX += OutX;
                outY += OutY;
            }
            float scale = 1.0f / Math.Max(0.2f, outX * OutX + outY * OutY);      // offset 이 같은 점이 선과 나란하게
            x = outX * scale;
            y = outY * scale;
            return true;
        }
    }
}

using System;

namespace KoreaVillage
{
    /// <summary>성벽의 점에 세우는 것</summary>
    public enum RampartPointKind
    {
        Corner,         // 모퉁이. 꺾기만 한다
        Bastion,        // 치성. 밖으로 네모나게 나온다
        Stairs,         // 안쪽에 오르는 계단
        Gate,           // 성문. 육축과 홍예, 문루 (구조물 조각으로 짓는다)
    }

    /// <summary>
    /// # 성벽의 점 (RampartPoint)
    /// 성벽은 이 점들을 이은 선이다. 한 번 놓으면 바뀌지 않는다
    /// </summary>
    public sealed class RampartPoint
    {
        /// <summary>자리 X (월드)</summary>
        public double X { get; }

        /// <summary>자리 Y (월드)</summary>
        public double Y { get; }

        /// <summary>윗길의 높이 (월드)</summary>
        public float Top { get; }

        /// <summary>둘레의 가장 낮은 땅 (월드). 치성의 기초를 여기까지 내린다</summary>
        public float Low { get; }

        /// <summary>세우는 것</summary>
        public RampartPointKind Kind { get; }

        /// <summary>성문을 지나는 방향 X. 성문이 아니면 0</summary>
        public float GateX { get; }

        /// <summary>성문을 지나는 방향 Y. 성문이 아니면 0</summary>
        public float GateY { get; }

        /// <summary>성문의 꼴. 성문이 아니면 쓰지 않는다</summary>
        public RampartGateForm GateForm { get; }

        /// <summary>성문의 가로의 절반 (m)</summary>
        public float GateHalf => GetGateHalf(GateForm);

        /// <summary>
        /// 생성자
        /// </summary>
        public RampartPoint(double x, double y, float top, float low, RampartPointKind kind, float gateX = 0.0f, float gateY = 0.0f, RampartGateForm gateForm = RampartGateForm.Triple)
        {
            X = x;
            Y = y;
            Top = top;
            Low = low;
            Kind = kind;
            GateX = gateX;
            GateY = gateY;
            GateForm = gateForm;
        }

        /// <summary>선을 거꾸로 셀 때의 같은 점</summary>
        public RampartPoint Reversed()
        {
            return Kind == RampartPointKind.Gate ? new RampartPoint(X, Y, Top, Low, Kind, -GateX, -GateY, GateForm) : this;
        }

        /// <summary>그 꼴의 성문의 가로의 절반 (m)</summary>
        public static float GetGateHalf(RampartGateForm form)
        {
            return form == RampartGateForm.Wood ? Rampart.WOOD_GATE_HALF : Rampart.GATE_HALF;
        }

        /// <summary>세우는 것의 이름</summary>
        public static string GetName(RampartPointKind kind)
        {
            switch (kind)
            {
                case RampartPointKind.Bastion: return "치성";
                case RampartPointKind.Stairs: return "계단";
                case RampartPointKind.Gate: return "성문";
                default: return "모퉁이";
            }
        }
    }
}

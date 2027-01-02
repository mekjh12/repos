using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    /// <summary>마당을 무엇으로 두르는가</summary>
    public enum PalaceYardForm
    {
        Corridor,   // 회랑. 기둥과 벽, 지붕이 있는 길. 땅이 평평해야 한다
        Fence,      // 궁담과 세 칸 문. 땅을 따라 오르내린다
        GreatFence, // 궁담과 궁문. 궁문이 설 자리만 땅을 고른다
        GreatGate   // 궁문만. 육축에 홍예 셋을 내고 문루를 올린다
    }

    /// <summary>
    /// # 두를 마당 (PalaceYardPlan)
    /// 네모의 자리와 크기. `PalaceYardPlanner.Aim` 이 만든다. 조각은 `PalaceYardPlanner.Build` 가 짠다
    ///
    /// ## 좌표
    /// 원점은 왼쪽 앞의 모퉁이이고 단위는 한 칸(2.4 m)이다. 앞(-y)의 가운데에 문이 있다
    /// - 회랑은 이 줄이 바깥 벽이고, 안쪽 기둥은 두 칸 안에 선다
    /// - 궁담은 이 줄이 담의 가운데이다. 문도 이 줄의 가운데에 걸친다
    /// - 궁문만 세울 때는 가로가 문의 너비와 같고 앞뒤의 칸 수는 쓰지 않는다
    /// </summary>
    public sealed class PalaceYardPlan
    {
        private readonly double _cos;       // 방향의 코사인
        private readonly double _sin;       // 방향의 사인

        /// <summary>회랑인가 궁담인가</summary>
        public PalaceYardForm Form { get; }

        /// <summary>원점 X (월드)</summary>
        public double X { get; }

        /// <summary>원점 Y (월드)</summary>
        public double Y { get; }

        /// <summary>방향 (라디안). 밖에서 문을 바라볼 때 오른쪽이 +x 이다</summary>
        public float Yaw { get; }

        /// <summary>가로의 칸의 수. 문이 가운데에 오도록 4 로 나눈 나머지가 2 이다</summary>
        public int CountX { get; }

        /// <summary>앞뒤의 칸의 수. 짝수이다</summary>
        public int CountY { get; }

        /// <summary>가로 (m)</summary>
        public float Width => CountX * KoreaPieces.KAN;

        /// <summary>앞뒤 (m)</summary>
        public float Depth => CountY * KoreaPieces.KAN;

        /// <summary>문의 왼쪽 끝 (칸)</summary>
        public int GateStart => (CountX - GateCount) / 2;

        /// <summary>문의 가로 (칸)</summary>
        public int GateCount => HasGreatGate ? PalaceYardPlanner.GREAT_GATE_COUNT : PalaceYardPlanner.GATE_COUNT;

        /// <summary>궁담을 두르는가</summary>
        public bool HasFence => Form == PalaceYardForm.Fence || Form == PalaceYardForm.GreatFence;

        /// <summary>육축 위에 문루를 올린 궁문을 세우는가</summary>
        public bool HasGreatGate => Form == PalaceYardForm.GreatFence || Form == PalaceYardForm.GreatGate;

        /// <summary>짓기 전에 땅을 한 높이로 골라야 하는가. 세 칸 문을 낸 궁담은 땅을 그대로 쓴다</summary>
        public bool NeedsPad => Form != PalaceYardForm.Fence;

        /// <summary>가운데에 둔 전각이 선 땅의 높이 (월드). 전각이 없으면 null</summary>
        public float? HallGroundZ { get; }

        /// <summary>성벽 사이에 세우는 성문인가. 윗길이 이어지게 양옆의 여장을 가운데만 비운다</summary>
        public bool IsOnRampart { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        public PalaceYardPlan(PalaceYardForm form, double x, double y, float yaw, int countX, int countY, float? hallGroundZ, bool isOnRampart = false)
        {
            Form = form;
            X = x;
            Y = y;
            Yaw = yaw;
            CountX = countX;
            CountY = countY;
            HallGroundZ = hallGroundZ;
            IsOnRampart = isOnRampart;
            _cos = Math.Cos(yaw);
            _sin = Math.Sin(yaw);
        }

        /// <summary>네모의 자리(칸)를 월드 자리로 바꾼다.</summary>
        public void ToWorld(double x, double y, out double worldX, out double worldY)
        {
            x *= KoreaPieces.KAN;
            y *= KoreaPieces.KAN;
            worldX = X + x * _cos - y * _sin;
            worldY = Y + x * _sin + y * _cos;
        }

        /// <summary>네모의 자리(칸)와 높이의 월드 점</summary>
        public Vertex3f At(double x, double y, float z)
        {
            ToWorld(x, y, out double worldX, out double worldY);
            return new Vertex3f((float)worldX, (float)worldY, z);
        }

        /// <summary>고를 땅의 네모 (칸). 회랑은 마당까지, 궁문은 계단까지이다</summary>
        public void GetPad(out double centerX, out double centerY, out double halfX, out double halfY)
        {
            const double MARGIN = 1.0;                  // 둘레에 더하는 폭 (칸)
            const double GATE_FRONT = 2.0;              // 담의 줄에서 육축의 앞까지 (칸)
            const double GATE_BACK = 4.7;               // 담의 줄에서 등성계단의 끝까지 (칸)
            centerX = CountX * 0.5;
            centerY = HasGreatGate ? (GATE_BACK - GATE_FRONT) * 0.5 : CountY * 0.5;
            halfX = (HasGreatGate ? GateCount : CountX) * 0.5 + MARGIN;
            halfY = (HasGreatGate ? GATE_BACK + GATE_FRONT : CountY) * 0.5 + MARGIN;
        }

        /// <summary>네모의 k 번째 변(0 앞, 1 오른쪽, 2 뒤, 3 왼쪽)의 칸의 수</summary>
        public int GetCount(int k)
        {
            return k % 2 == 0 ? CountX : CountY;
        }

        /// <summary>k 번째 변을 따라 along, 안으로 inward 만큼 간 자리 (칸). 밖에서 볼 때 왼쪽에서 오른쪽으로 간다</summary>
        public void GetSidePoint(int k, double along, double inward, out double x, out double y)
        {
            x = k == 0 ? along : k == 1 ? CountX - inward : k == 2 ? CountX - along : inward;
            y = k == 0 ? inward : k == 1 ? along : k == 2 ? CountY - inward : CountY - along;
        }
    }
}

using OpenGL;
using System;

namespace Structures
{
    /// <summary>
    /// # 화면에 그려지는 땅 (StructureGround)
    /// 지형은 가까운 곳만 1 m 간격 높이로 그리고, 멀면 32 m 간격 높이로 그린다. 두 높이는 산에서 몇십 m 까지 다르다
    /// 집이 뜨거나 묻히지 않게, 지형 셰이더(`terrain_near.tes`)와 **같은 식** 으로 두 높이를 섞은 만큼 구조물을 옮긴다
    ///
    /// | 자리 | 정밀한 높이의 비율 |
    /// |---|---|
    /// | 존 창(7x7 존)의 안쪽 | 1 (옮기지 않는다) |
    /// | 창의 가장자리 `BlendWidth` 안 | 1 -> 0 |
    /// | 창 밖 | 0 (거친 높이까지 옮긴다) |
    ///
    /// ! 지형의 섞는 방법을 바꾸면 `inc_structure_ground.glsl` 도 함께 바꿔야 한다
    /// > 충돌과 저장은 언제나 실제 높이를 쓴다. 그릴 때만 옮긴다
    /// </summary>
    public sealed class StructureGround
    {
        internal const int HAS_HIGH = 1;     // `GetState` 의 값: 정밀한 높이가 있다
        internal const int HAS_LOW = 2;      // `GetState` 의 값: 거친 높이가 있다

        private readonly Func<float, float, float?> _high;      // 정밀한 높이
        private readonly Func<float, float, float?> _low;       // 거친 높이
        private readonly Func<int, int, float> _zoneBlend;      // 존의 로딩 페이드 (0 ~ 1)

        /// <summary>지금 존 창 (월드 minX, minY, maxX, maxY)</summary>
        public Vertex4f Window { get; private set; }

        /// <summary>앞의 존 창. 창이 옮겨 가는 동안 `Lerp` 로 섞는다</summary>
        public Vertex4f PreviousWindow { get; private set; }

        /// <summary>창이 옮겨 간 정도 (0 = 앞의 창, 1 = 지금 창)</summary>
        public float Lerp { get; private set; } = 1.0f;

        /// <summary>창의 가장자리에서 높이를 섞는 폭 (m)</summary>
        public float BlendWidth { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="high">월드 (x, y) 의 정밀한 지형 높이. 없으면 null (`SampleZoneHeight`)</param>
        /// <param name="low">월드 (x, y) 의 거친 지형 높이. 없으면 null (`SampleTileHeight`)</param>
        /// <param name="zoneBlend">존의 로딩 페이드 (0 ~ 1). 없는 존은 0</param>
        /// <param name="blendWidth">창의 가장자리에서 높이를 섞는 폭 (m)</param>
        public StructureGround(Func<float, float, float?> high, Func<float, float, float?> low, Func<int, int, float> zoneBlend, float blendWidth)
        {
            _high = high ?? throw new ArgumentNullException(nameof(high));
            _low = low ?? throw new ArgumentNullException(nameof(low));
            _zoneBlend = zoneBlend ?? throw new ArgumentNullException(nameof(zoneBlend));
            BlendWidth = blendWidth;
        }

        /// <summary>지형의 존 창을 받아 적는다. 매 프레임, 그리기 전에 부른다.</summary>
        /// <param name="zoneX">지금 창의 가운데 존 X</param>
        /// <param name="zoneY">지금 창의 가운데 존 Y</param>
        /// <param name="previousX">앞의 창의 가운데 존 X</param>
        /// <param name="previousY">앞의 창의 가운데 존 Y</param>
        /// <param name="radius">창의 반지름 (존)</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="lerp">창이 옮겨 간 정도 (0 ~ 1). 이징은 이 안에서 한다</param>
        public void SetWindow(int zoneX, int zoneY, int previousX, int previousY, int radius, int zoneSize, float lerp)
        {
            Window = MakeWindow(zoneX, zoneY, radius, zoneSize);
            PreviousWindow = MakeWindow(previousX, previousY, radius, zoneSize);
            Lerp = lerp * lerp * (3.0f - 2.0f * lerp);
        }

        /// <summary>정밀한 높이. 없으면 null.</summary>
        internal float? GetHigh(float worldX, float worldY) => _high(worldX, worldY);

        /// <summary>거친 높이. 없으면 null.</summary>
        internal float? GetLow(float worldX, float worldY) => _low(worldX, worldY);

        /// <summary>존의 로딩 페이드</summary>
        internal float GetZoneBlend(int zoneX, int zoneY) => _zoneBlend(zoneX, zoneY);

        /// <summary>이 존의 땅이 정밀한 지형으로 그려지고 있는가. 아니면 거친 지형이 그려진다.</summary>
        internal bool IsHighDrawn(int zoneX, int zoneY, int zoneSize)
        {
            float x = (zoneX + 0.5f) * zoneSize;
            float y = (zoneY + 0.5f) * zoneSize;
            return x > Window.x && y > Window.y && x < Window.z && y < Window.w && _zoneBlend(zoneX, zoneY) > 0.0f;
        }

        /// <summary>이 존에서 어떤 높이를 읽을 수 있는가. 새로 생기면 옮길 거리를 다시 계산해야 한다.</summary>
        internal int GetState(int zoneX, int zoneY, int zoneSize)
        {
            float x = (zoneX + 0.5f) * zoneSize;
            float y = (zoneY + 0.5f) * zoneSize;
            return (_high(x, y).HasValue ? HAS_HIGH : 0) | (_low(x, y).HasValue ? HAS_LOW : 0);
        }

        private static Vertex4f MakeWindow(int zoneX, int zoneY, int radius, int zoneSize)
        {
            return new Vertex4f((zoneX - radius) * (float)zoneSize, (zoneY - radius) * (float)zoneSize,
                (zoneX + radius + 1) * (float)zoneSize, (zoneY + radius + 1) * (float)zoneSize);
        }
    }
}
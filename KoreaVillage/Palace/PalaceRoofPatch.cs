using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    /// <summary>궁 지붕의 조각이 지붕의 어디인가</summary>
    internal enum PalaceRoofPart
    {
        Strip,      // 처마와 나란한 띠. 밖은 -y
        Start,      // 귀 바로 옆의 처마띠. 귀가 -x 쪽에 있다
        End,        // 귀 바로 옆의 처마띠. 귀가 +x 쪽에 있다
        Corner,     // 두 지붕면이 만나는 귀. 밖은 -x 와 -y
        Valley,     // 꺾이는 안쪽(회첨). 두 지붕면이 골을 이룬다. 마당은 -x 와 -y
        ValleyStart,    // 회첨 바로 옆의 처마띠. 골이 -x 쪽에 있고 처마가 비스듬히 잘린다
        ValleyEnd       // 회첨 바로 옆의 처마띠. 골이 +x 쪽에 있다
    }

    /// <summary>
    /// # 궁 지붕의 곡면 (PalaceRoofPatch)
    /// 궁의 지붕을 2.4 m 마다 자른 띠 한 조각의 높이와 휘어짐을 정한다. 메시(`KoreaPieceBuilder`)와 카메라가 막히는 모양이 같은 식을 쓴다
    ///
    /// ## 자리를 재는 법
    /// - **t** : 기둥 줄에서 안쪽으로 들어온 거리. 처마 끝은 `-EAVE`, 기둥 줄은 0
    /// - **ring** : 밖에서 몇 번째 띠인가. 0 은 처마띠(기둥 줄 ~ 2.4 m), 1 은 2.4 ~ 4.8 m
    ///
    /// ## 높이
    /// 안으로 갈수록 가파른 이차 곡선이다 (`GetProfile`). 깊은 건물일수록 지붕이 높고 가팔라진다
    ///
    /// | t (m) | -1.8 | 0 | 2.4 | 4.8 | 7.2 | 9.6 |
    /// |---|---|---|---|---|---|---|
    /// | 높이 (m) | -0.75 | 0 | 1.2 | 2.63 | 4.3 | 6.2 |
    ///
    /// ## 처마의 곡선
    /// 회첨의 둘레에서는 처마가 곧다
    /// 귀로 갈수록 처마가 위로 들리고(`LIFT`) 밖으로 나간다(`FLARE`). 귀에서 `CURVE_REACH` 까지 걸쳐 휘므로 귀와 그 옆의 띠가 나누어 맡는다
    /// </summary>
    internal sealed class PalaceRoofPatch : IPieceVolume
    {
        public const float EAVE = 1.8f;             // 처마가 기둥 줄 밖으로 나온 길이 (m)
        public const float BASE = 0.3f;             // 공포 윗면에서 기둥 줄의 기와면까지의 높이 (m). 서까래와 지붕면의 두께
        public const float SHEET = 0.14f;           // 지붕면의 두께 (m)
        private const float LIFT = 0.85f;           // 귀 끝이 들리는 높이 (m)
        private const float FLARE = 0.4f;           // 귀 끝이 밖으로 더 나가는 길이 (m)
        private const float CURVE_REACH = 4.8f;     // 귀의 기둥에서 처마가 휘기 시작하는 곳까지 (m)
        private const float SLOPE = 0.4513889f;     // 이차 곡선의 일차 항
        private const float BEND = 0.0202546f;      // 이차 곡선의 이차 항
        private const float BODY = 0.5f;            // 처마의 두께 (m). 카메라가 막히는 모양에 쓴다

        /// <summary>지붕의 어디인가</summary>
        public PalaceRoofPart Part { get; }

        /// <summary>밖에서 몇 번째 띠인가 (0 부터)</summary>
        public int Ring { get; }

        /// <summary>이 띠의 안쪽 끝의 높이 (공포 윗면 기준, m). 메시의 0 이다</summary>
        public float Top => BASE + GetProfile((Ring + 1) * KoreaPieces.KAN);

        /// <summary>크기 밖으로 나온 길이 (m)</summary>
        public float Overhang => Part >= PalaceRoofPart.Valley ? (Part == PalaceRoofPart.Valley ? 0.0f : EAVE) : Ring == 0 ? EAVE + FLARE : 0.0f;

        /// <summary>아랫면보다 더 처지는 길이 (m)</summary>
        public float Droop => 0.0f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="part">지붕의 어디인가</param>
        /// <param name="ring">밖에서 몇 번째 띠인가 (0 부터)</param>
        public PalaceRoofPatch(PalaceRoofPart part, int ring)
        {
            Part = part;
            Ring = ring;
        }

        /// <summary>점이 지붕 속인가</summary>
        public bool IsInside(Piece piece, float x, float y, float z, float margin)
        {
            float half = KoreaPieces.KAN * 0.5f;
            if (x > half || y > half || x < -half - (Part == PalaceRoofPart.Corner ? Overhang : 0.0f) || y < -half - Overhang) return false;

            if (GetInward(x, y) < GetFoot(x)) return false;     // 골 너머는 옆 지붕이 덮는다

            float top = piece.TopZ + GetSurface(x, y).z;
            float bottom = GetInward(x, y) >= 0.0f ? piece.TopZ - piece.Rise : top - BODY;      // 기둥 줄 안쪽은 공포 윗면까지 막힌 것으로 본다
            return z >= bottom - margin && z <= top + margin;
        }

        /// <summary>조각의 (x, y) 에 있는 기와면의 점 (메시 좌표). 귀 둘레에서는 밖으로도 조금 밀린다</summary>
        public Vertex3f GetSurface(float x, float y)
        {
            float t = GetInward(x, y);
            float z = BASE + GetProfile(t) - Top;
            if (Ring > 0 || Part == PalaceRoofPart.Strip || Part >= PalaceRoofPart.Valley) return new Vertex3f(x, y, z);

            float half = KoreaPieces.KAN * 0.5f;
            if (Part != PalaceRoofPart.Corner)
            {
                float along = (Part == PalaceRoofPart.Start ? x + half : half - x) + KoreaPieces.KAN;
                float bend = GetAlong(along) * GetAcross(t);
                return new Vertex3f(x, y - FLARE * bend, z + LIFT * bend);
            }
            float dx = x + half, dy = y + half;
            return new Vertex3f(x - FLARE * GetAlong(dy) * GetAcross(dx), y - FLARE * GetAlong(dx) * GetAcross(dy),
                z + LIFT * GetAlong(Math.Max(dx, dy)) * GetAcross(t));
        }

        /// <summary>조각의 (x, y) 에서 잰 t (기둥 줄에서 안쪽으로 들어온 거리, m)</summary>
        public float GetInward(float x, float y)
        {
            float offset = KoreaPieces.KAN * (Ring + 0.5f);
            return Part == PalaceRoofPart.Corner ? Math.Min(x, y) + offset : Part == PalaceRoofPart.Valley ? Math.Max(x, y) + offset : y + offset;
        }

        /// <summary>처마를 따라 x 인 자리에서 지붕면이 끝나는 t (m). 회첨 옆의 띠는 골에서 비스듬히 잘린다</summary>
        public float GetFoot(float x)
        {
            float half = KoreaPieces.KAN * 0.5f;
            if (Part == PalaceRoofPart.ValleyStart) return Math.Max(-EAVE, -(x + half));
            if (Part == PalaceRoofPart.ValleyEnd) return Math.Max(-EAVE, -(half - x));
            return float.MinValue;
        }

        /// <summary>기둥 줄에서 t 만큼 들어온 곳의 높이 (기둥 줄 기준, m)</summary>
        public static float GetProfile(float t)
        {
            return SLOPE * t + BEND * t * t;
        }

        /// <summary>처마를 따라 귀에 가까운 정도. 귀 끝 1, `CURVE_REACH` 밖은 0</summary>
        private static float GetAlong(float distance)
        {
            float near = Math.Max(0.0f, Math.Min(1.0f, (CURVE_REACH - distance) / (CURVE_REACH + EAVE)));
            return near * near;
        }

        /// <summary>처마 끝에 가까운 정도. 처마 끝 1, 처마띠의 안쪽 끝은 0</summary>
        private static float GetAcross(float t)
        {
            float near = Math.Max(0.0f, Math.Min(1.0f, (KoreaPieces.KAN - t) / (KoreaPieces.KAN + EAVE)));
            return near * near;
        }
    }
}

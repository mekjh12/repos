using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    // 궁의 지붕. 곡면의 식은 PalaceRoofPatch 에 있고, 여기서는 그 위에 기와와 마루를, 그 밑에 서까래를 붙인다
    // 처마는 겹처마이다: 둥근 서까래 위에 네모난 부연을 덧대어 처마를 한 번 더 내민다. 귀에서는 서까래가 부챗살로 벌어진다
    public sealed partial class KoreaPieceBuilder
    {
        private const float KAN_HALF = KoreaPieces.KAN * 0.5f;     // 한 칸의 절반 (m)
        private const float PALACE_TILE = 0.3f;                    // 수키와 골 사이의 간격 (m). 기와 그림과 같다
        private const float RAFTER_END = -1.12f;                   // 둥근 서까래가 끝나는 t (m)
        private const float FLYING_START = -0.85f;                 // 부연이 시작하는 t (m)
        private const float FLYING_END = -1.73f;                   // 부연이 끝나는 t (m)
        private const float HIP_WIDTH = 0.13f;                     // 내림마루와 추녀마루의 폭의 절반 (m)
        private const float HIP_RISE = 0.30f;                      // 내림마루와 추녀마루의 높이 (m)
        private const float GABLE_BOARD = 0.36f;                   // 박공널의 폭 (m)
        private const float VALLEY_HALF = 0.17f;                   // 회첨의 골의 폭의 절반 (m)

        private static readonly int[] BAND_ROWS = { 7, 4, 2, 1 };          // LOD 마다 처마띠를 흐르는 방향으로 나누는 수. 속띠는 절반
        private static readonly int[] BAND_COLUMNS = { 4, 3, 1, 1 };       // LOD 마다 휘는 띠를 처마 방향으로 나누는 수

        // 회벽 그림에 곱하는 단청의 색
        private static readonly Vertex3f PAINT_GREEN = new Vertex3f(0.27f, 0.60f, 0.50f);      // 뇌록. 서까래와 개판
        private static readonly Vertex3f PAINT_BLUE = new Vertex3f(0.22f, 0.42f, 0.72f);       // 삼청. 부연의 마구리
        private static readonly Vertex3f PAINT_ORANGE = new Vertex3f(1.00f, 0.44f, 0.24f);     // 주홍. 평고대와 서까래의 마구리
        private static readonly Vertex3f LIME = new Vertex3f(1.10f, 1.10f, 1.08f);             // 마루에 바른 흰 회
        private static readonly Vertex3f VALLEY_TINT = new Vertex3f(0.62f, 0.64f, 0.68f);      // 회첨의 골. 기와 그림에 곱한다
        private static readonly Vertex3f ORNAMENT = new Vertex3f(0.80f, 0.84f, 0.88f);         // 취두, 용두, 잡상. 기와 그림에 곱한다

        // 옆에서 본 윤곽. 네 값이 한 마디이고 차례로 안쪽 가장자리의 (앞뒤, 높이), 바깥쪽 가장자리의 (앞뒤, 높이) 이다 (m)
        private static readonly float[] DRAGON_TAIL = { -0.36f, -0.10f, 0.34f, -0.10f, -0.40f, 0.36f, 0.40f, 0.36f, -0.34f, 0.66f, 0.47f, 0.70f, -0.10f, 0.86f, 0.49f, 1.02f,
            0.03f, 1.02f, 0.41f, 1.30f, 0.07f, 1.15f, 0.12f, 1.46f, -0.01f, 1.21f, -0.13f, 1.43f, -0.13f, 1.18f, -0.25f, 1.27f };
        private static readonly float[] DRAGON_HEAD = { -0.20f, -0.05f, 0.14f, -0.05f, -0.22f, 0.24f, 0.26f, 0.16f, -0.18f, 0.38f, 0.30f, 0.30f, -0.14f, 0.46f, 0.10f, 0.42f, -0.20f, 0.60f, -0.12f, 0.60f };
        private static readonly float[] FIGURE = { -0.09f, 0.0f, 0.08f, 0.0f, -0.10f, 0.10f, 0.05f, 0.12f, -0.04f, 0.19f, 0.04f, 0.19f, -0.05f, 0.24f, 0.06f, 0.25f, -0.02f, 0.31f, 0.03f, 0.31f };

        private PalaceRoofPatch _patch;      // 만드는 중인 띠의 곡면

        /// <summary>궁의 지붕 조각을 종류에 맞는 모양으로 만든다. 지붕 조각이 아니면 false</summary>
        private bool TryBuildPalaceRoof(PieceKind kind)
        {
            _patch = kind.Volume as PalaceRoofPatch;
            if (_patch != null) BuildRoofBand();
            else if (kind == PalaceRoofPieces.Ridge) AddPalaceRidge(-KAN_HALF, KAN_HALF, -kind.Rise, 0.0f);
            else if (kind == PalaceRoofPieces.RidgeEnd) BuildRidgeEnd(kind);
            else if (kind == PalaceRoofPieces.Finial) BuildFinial(kind);
            else if (kind == PalaceRoofPieces.InnerColumn) AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_HEAD, -kind.Thickness, PILLAR_HEAD, 0.0f }, WHITE, LAYER_RED_WOOD);
            else if (TryFindGable(kind, out int ring, out bool isLeft, out bool isUpper)) BuildPalaceGable(kind, ring, isLeft, isUpper);
            else return false;
            return true;
        }

        /// <summary>띠나 귀 하나: 기와면, 처마 밑, 수키와, 서까래, 추녀와 추녀마루</summary>
        private void BuildRoofBand()
        {
            bool isCorner = _patch.Part == PalaceRoofPart.Corner, isValley = _patch.Part == PalaceRoofPart.Valley;
            bool isEave = HasEave();
            float start = isEave ? -KAN_HALF - PalaceRoofPatch.EAVE : -KAN_HALF;       // 흐르는 방향의 바깥쪽 끝 (조각 좌표)

            AddRoofFace(false, isCorner, start);
            if (isCorner || isValley) AddRoofFace(true, isCorner, start);
            if (_patch.Part >= PalaceRoofPart.Valley) AddValleyLine();

            if (isCorner) AddHipLine(start, isEave);
            if (_lod > 1 || isCorner) return;

            // 안쪽 끝의 도리. 서까래를 받친다. 귀는 안쪽 끝이 점 하나라 도리가 없다
            float purlin = -PalaceRoofPatch.SHEET - 0.12f;
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Bottom;
            AddBox(-KAN_HALF, KAN_HALF, KAN_HALF - 0.12f, KAN_HALF + 0.02f, purlin - 0.24f, purlin, WHITE, LAYER_DANCHEONG, faces);
            if (isValley) AddBox(KAN_HALF - 0.12f, KAN_HALF + 0.02f, -KAN_HALF, KAN_HALF - 0.12f, purlin - 0.235f, purlin - 0.005f, WHITE, LAYER_DANCHEONG, Faces.Ends | Faces.Bottom);
        }

        /// <summary>지붕면 하나. 귀는 대각선에서 만나는 두 면이고, 둘째 면은 x 와 y 를 바꾼 것이다</summary>
        /// <param name="isSwapped">x 로 흐르는 면인가 (귀의 둘째 면)</param>
        /// <param name="isCorner">안쪽 끝이 대각선인가. 아니면 띠의 안쪽 변이다</param>
        /// <param name="start">흐르는 방향의 바깥쪽 끝 (조각 좌표)</param>
        private void AddRoofFace(bool isSwapped, bool isCorner, float start)
        {
            bool isEave = HasEave(), isValley = _patch.Part == PalaceRoofPart.Valley;
            int rows = isEave ? BAND_ROWS[_lod] : Math.Max(1, BAND_ROWS[_lod] / 2);
            float from = isCorner ? start : -KAN_HALF;
            float[] edges = GetFaceColumns(isCorner, from);
            Vertex3f down = P(0.0f, 0.0f, -1.0f), sheet = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET);
            Vertex3f outward = isSwapped ? P(-1.0f, 0.0f, 0.0f) : P(0.0f, -1.0f, 0.0f);
            Vertex3f along = isSwapped ? AXIS_Y : AXIS_X;
            Vertex3f under = _patch.Ring == 0 ? PAINT_GREEN : Shade(WHITE, 0.8f);

            for (int column = 0; column + 1 < edges.Length; column++)
            {
                float a0 = edges[column], a1 = edges[column + 1];
                float foot0 = GetFaceFoot(a0, start), foot1 = GetFaceFoot(a1, start);
                bool isCut = foot0 > start + 0.001f || foot1 > start + 0.001f;      // 골에서 잘린 곳에는 처마 끝이 없다
                float end0 = isCorner ? a0 : KAN_HALF, end1 = isCorner ? a1 : KAN_HALF;
                for (int row = 0; row < rows; row++)
                {
                    // 위(안쪽)에서 아래(처마)로
                    float u0 = Mix(end0, foot0, row / (float)rows), d0 = Mix(end0, foot0, (row + 1) / (float)rows);
                    float u1 = Mix(end1, foot1, row / (float)rows), d1 = Mix(end1, foot1, (row + 1) / (float)rows);
                    Vertex3f a = OnBand(isSwapped, a0, u0), b = OnBand(isSwapped, a1, u1), c = OnBand(isSwapped, a1, d1), d = OnBand(isSwapped, a0, d0);
                    Vertex3f up = u1 - d1 > 0.001f ? Sub(b, c) : Sub(a, d);      // 골에서는 한쪽 변이 점이 된다
                    float run = GetPalaceRun(u0);

                    AddSheet(a, b, c, d, WHITE, LAYER_ROOF_TILE, AXIS_Z, up, null, run);
                    if (_lod < 3) AddSheet(Add(a, sheet), Add(b, sheet), Add(c, sheet), Add(d, sheet), under, LAYER_PLASTER, down, up, null, run);
                    if (row == rows - 1 && isEave && !isCut && _lod < 3) AddSheet(d, c, Add(c, sheet), Add(d, sheet), WHITE, LAYER_RIDGE_TILE, outward, AXIS_Z);
                }
            }
            if (_lod > 0) return;

            for (float a = FirstTile(from); a < KAN_HALF; a += PALACE_TILE)
            {
                float end = isCorner ? a : KAN_HALF, foot = GetFaceFoot(a, start);
                bool isCut = foot > start + 0.001f || isValley;
                if (isCut) foot += VALLEY_HALF * 0.8f;      // 물이 흐르는 골을 비운다
                if (end - foot < 0.1f) continue;
                int count = Math.Max(1, (int)Math.Ceiling(rows * (end - foot) / (KAN_HALF - start)));
                for (int i = 0; i < count; i++)
                {
                    float u = Mix(end, foot, i / (float)count), d = Mix(end, foot, (i + 1) / (float)count);
                    AddTileRow(OnBand(isSwapped, a, u), OnBand(isSwapped, a, d), along, 0.075f, 0.07f, a, GetPalaceRun(u), false, (isEave || isValley) && i == count - 1);
                }
            }

            if (isEave) AddEaveRafters(isSwapped, isCorner);
            else AddInnerRafters(isSwapped, isCorner);
        }

        /// <summary>처마가 있는 조각인가. 회첨은 처마띠의 높이이지만 처마가 없다</summary>
        private bool HasEave()
        {
            return _patch.Ring == 0 && _patch.Part != PalaceRoofPart.Valley;
        }

        /// <summary>지붕면을 처마 방향으로 나누는 자리들</summary>
        private float[] GetFaceColumns(bool isCorner, float from)
        {
            switch (_patch.Part)
            {
                case PalaceRoofPart.ValleyStart: return new[] { -KAN_HALF, -KAN_HALF + PalaceRoofPatch.EAVE, KAN_HALF };      // 골이 끝나는 곳에서 나눈다
                case PalaceRoofPart.ValleyEnd: return new[] { -KAN_HALF, KAN_HALF - PalaceRoofPatch.EAVE, KAN_HALF };
            }
            int count = isCorner ? (_patch.Ring == 0 ? BAND_ROWS[_lod] : 1) : _patch.Part == PalaceRoofPart.Strip ? 1 : _patch.Part == PalaceRoofPart.Valley ? Math.Max(1, 3 - _lod) : BAND_COLUMNS[_lod];
            float[] edges = new float[count + 1];
            for (int i = 0; i <= count; i++) edges[i] = Mix(from, KAN_HALF, i / (float)count);
            return edges;
        }

        /// <summary>처마를 따라 a 인 자리에서 지붕면의 아래 끝 (조각 좌표)</summary>
        private float GetFaceFoot(float a, float start)
        {
            return _patch.Part == PalaceRoofPart.Valley ? a : Math.Max(start, _patch.GetFoot(a) - KAN_HALF);
        }

        /// <summary>회첨의 골: 물이 흐르는 어두운 기왓골, 밑을 받치는 추녀, 용마루가 꺾이는 모퉁이</summary>
        private void AddValleyLine()
        {
            const float RAISE = 0.02f;      // 골 기와를 지붕면에서 띄우는 높이 (m)
            bool isValley = _patch.Part == PalaceRoofPart.Valley;
            if (_lod == 3) return;

            // 골은 회첨에서는 안쪽(+)으로, 처마띠에서는 밖(-)으로 간다. 처마띠는 저마다 제 쪽의 절반을 만든다
            float side = _patch.Part == PalaceRoofPart.ValleyEnd ? -1.0f : 1.0f;
            float origin = -KAN_HALF * side, length = isValley ? KoreaPieces.KAN : PalaceRoofPatch.EAVE;
            int count = _lod == 0 ? 4 : 2;
            Vertex3f raise = P(0.0f, 0.0f, RAISE);
            for (int i = 0; i < count; i++)
            {
                float s0 = length * i / count, s1 = length * (i + 1) / count;
                for (int face = 0; face < (isValley ? 2 : 1); face++)
                {
                    bool isSwapped = face == 1;
                    float f0 = isValley ? -KAN_HALF + s0 : -KAN_HALF - s0, f1 = isValley ? -KAN_HALF + s1 : -KAN_HALF - s1;
                    float a0 = isValley ? f0 : origin + side * s0, a1 = isValley ? f1 : origin + side * s1;
                    float b0 = isValley ? Math.Max(-KAN_HALF, a0 - VALLEY_HALF) : a0 + side * VALLEY_HALF, b1 = isValley ? Math.Max(-KAN_HALF, a1 - VALLEY_HALF) : a1 + side * VALLEY_HALF;
                    Vertex3f p0 = Add(OnBand(isSwapped, a0, f0), raise), p1 = Add(OnBand(isSwapped, a1, f1), raise);
                    Vertex3f q0 = Add(OnBand(isSwapped, b0, f0), raise), q1 = Add(OnBand(isSwapped, b1, f1), raise);
                    AddSheet(p1, q1, q0, p0, VALLEY_TINT, LAYER_RIDGE_TILE, AXIS_Z, Sub(p1, p0));
                }
            }
            if (_lod < 2)
            {
                if (isValley) AddPalaceRafter(false, KAN_HALF, KAN_HALF, -KAN_HALF, -KAN_HALF, 0.11f, 0.2f, 0.06f, 2, PAINT_GREEN, PAINT_GREEN);
                else if (side > 0.0f) AddPalaceRafter(false, -KAN_HALF, -KAN_HALF, -KAN_HALF + PalaceRoofPatch.EAVE - 0.08f, -KAN_HALF - PalaceRoofPatch.EAVE + 0.08f,
                    0.10f, 0.18f, 0.02f, 2, PAINT_GREEN, PAINT_ORANGE);
            }
            if (!isValley) return;

            // 두 용마루가 만나는 모퉁이를 메운다
            float low = KAN_HALF - 0.245f, high = KAN_HALF + 0.245f, top = PalaceRoofPieces.RIDGE_HEIGHT - 0.095f;
            AddBox(low + 0.05f, high - 0.05f, low + 0.05f, high - 0.05f, -0.25f, top - 0.16f, LIME, LAYER_PLASTER, Faces.Sides);
            AddBox(low, high, low, high, -0.25f, 0.125f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top);
            AddBox(low, high, low, high, top - 0.16f, top + 0.1f, WHITE, LAYER_RIDGE_TILE, Faces.All);
        }

        /// <summary>처마띠 밑의 겹처마: 둥근 서까래, 부연, 그 끝을 잇는 평고대</summary>
        private void AddEaveRafters(bool isSwapped, bool isCorner)
        {
            const float ROUND = 0.055f;      // 서까래의 반지름 (m)
            const float SQUARE = 0.042f;     // 부연의 폭의 절반 (m)
            float line = -KAN_HALF;          // 기둥 줄의 조각 좌표
            float last = isCorner ? -KAN_HALF + RAFTER_END + 0.16f : -KAN_HALF;

            for (float a = KAN_HALF - PALACE_TILE * 0.5f; a > last; a -= PALACE_TILE)
            {
                // 귀에서는 안쪽 모퉁이에서 부챗살로 퍼진다. 서로 겹치는 앞부분은 만들지 않는다
                float originA = isCorner ? KAN_HALF : a;
                float slant = (a - originA) / (RAFTER_END - KoreaPieces.KAN);       // t 가 1 m 줄 때 옮겨 가는 거리의 음수
                float first = isCorner ? 1.2f : KoreaPieces.KAN, foot = _patch.GetFoot(a);      // 골에서는 잘린 곳까지만 간다
                AddPalaceRafter(isSwapped, originA + slant * (first - KoreaPieces.KAN), line + first, a, line + Math.Max(RAFTER_END, foot), ROUND, ROUND * 2.0f, 0.0f, 3,
                    PAINT_GREEN, PAINT_ORANGE);
                if (foot > FLYING_START - 0.1f) continue;
                AddPalaceRafter(isSwapped, originA + slant * (FLYING_START - KoreaPieces.KAN), line + FLYING_START,
                    originA + slant * (FLYING_END - KoreaPieces.KAN), line + Math.Max(FLYING_END, foot), SQUARE, SQUARE * 2.0f, 0.0f, 2, PAINT_GREEN, PAINT_BLUE);
            }

            // 서까래 끝과 부연 끝을 잇는 가로대
            AddEaveBoard(isSwapped, isCorner, RAFTER_END - 0.02f, 0.085f, 0.05f);
            AddEaveBoard(isSwapped, isCorner, FLYING_END - 0.02f, 0.0f, 0.06f);
        }

        /// <summary>속띠 밑의 서까래. 안에서 올려다볼 때 보인다</summary>
        private void AddInnerRafters(bool isSwapped, bool isCorner)
        {
            for (float a = KAN_HALF - PALACE_TILE * 0.5f; a > -KAN_HALF; a -= PALACE_TILE)
            {
                float end = isCorner ? a : KAN_HALF, foot = GetFaceFoot(a, -KAN_HALF);
                if (end - foot > 0.1f) AddPalaceRafter(isSwapped, a, end, a, foot, 0.055f, 0.11f, 0.0f, 1, PAINT_GREEN, PAINT_GREEN);
            }
        }

        /// <summary>곡면 밑에 붙어 가는 서까래 하나. 안쪽 (a0, f0) 에서 바깥쪽 (a1, f1) 로 간다</summary>
        /// <param name="half">폭의 절반 (m)</param>
        /// <param name="depth">높이 (m)</param>
        /// <param name="drop">지붕면 밑에서 더 내리는 깊이 (m)</param>
        /// <param name="count">나누는 수</param>
        /// <param name="tip">마구리의 색</param>
        private void AddPalaceRafter(bool isSwapped, float a0, float f0, float a1, float f1, float half, float depth, float drop, int count, Vertex3f color, Vertex3f tip)
        {
            Vertex3f top = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET - drop), bottom = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET - drop - depth);
            Vertex3f flat = Normalize(isSwapped ? P(f1 - f0, a1 - a0, 0.0f) : P(a1 - a0, f1 - f0, 0.0f));
            Vertex3f wide = Scale(P(-flat.y, flat.x, 0.0f), half), narrow = Scale(wide, 0.55f);     // 아래를 좁혀 둥글게 보이게 한다

            for (int i = 0; i < count; i++)
            {
                Vertex3f from = OnBand(isSwapped, Mix(a0, a1, i / (float)count), Mix(f0, f1, i / (float)count));
                Vertex3f to = OnBand(isSwapped, Mix(a0, a1, (i + 1) / (float)count), Mix(f0, f1, (i + 1) / (float)count));
                Vertex3f up = Sub(from, to);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f high = Scale(wide, sign), low = Scale(narrow, sign);
                    AddSheet(Add(Add(from, high), top), Add(Add(from, low), bottom), Add(Add(to, low), bottom), Add(Add(to, high), top), color, LAYER_PLASTER, high, up);
                }
                AddSheet(Sub(Add(from, bottom), narrow), Add(Add(from, bottom), narrow), Add(Add(to, bottom), narrow), Sub(Add(to, bottom), narrow), color, LAYER_PLASTER, P(0.0f, 0.0f, -1.0f), up);
                if (i == count - 1) AddSheet(Sub(Add(to, top), wide), Add(Add(to, top), wide), Add(Add(to, bottom), narrow), Sub(Add(to, bottom), narrow), tip, LAYER_PLASTER, flat, AXIS_Z);
            }
        }

        /// <summary>처마와 나란히 가며 서까래의 끝을 잇는 가로대 (평고대)</summary>
        /// <param name="t">기둥 줄에서 잰 자리 (m)</param>
        /// <param name="drop">지붕면 밑에서 내리는 깊이 (m)</param>
        /// <param name="depth">높이 (m)</param>
        private void AddEaveBoard(bool isSwapped, bool isCorner, float t, float drop, float depth)
        {
            int count = isCorner ? BAND_ROWS[0] : _patch.Part == PalaceRoofPart.Start || _patch.Part == PalaceRoofPart.End ? BAND_COLUMNS[0] : 1;
            float flow = -KAN_HALF + t, from = isCorner ? flow : -KAN_HALF, to = KAN_HALF;
            if (_patch.Part == PalaceRoofPart.ValleyStart) from -= t;      // 골 너머는 옆 지붕의 것이다
            if (_patch.Part == PalaceRoofPart.ValleyEnd) to += t;
            Vertex3f outward = isSwapped ? P(-1.0f, 0.0f, 0.0f) : P(0.0f, -1.0f, 0.0f);
            Vertex3f top = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET - drop), bottom = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET - drop - depth);

            for (int i = 0; i < count; i++)
            {
                float a0 = Mix(from, to, i / (float)count), a1 = Mix(from, to, (i + 1) / (float)count);
                Vertex3f a = OnBand(isSwapped, a0, flow), b = OnBand(isSwapped, a1, flow);
                Vertex3f inner = Scale(outward, -0.06f);
                AddSheet(Add(a, top), Add(b, top), Add(b, bottom), Add(a, bottom), PAINT_ORANGE, LAYER_PLASTER, outward, AXIS_Z);
                AddSheet(Add(a, bottom), Add(b, bottom), Add(Add(b, bottom), inner), Add(Add(a, bottom), inner), PAINT_ORANGE, LAYER_PLASTER, P(0.0f, 0.0f, -1.0f), outward);
            }
        }

        /// <summary>귀의 대각선: 위에는 추녀마루와 잡상, 밑에는 추녀와 사래</summary>
        private void AddHipLine(float start, bool isEave)
        {
            const int FIGURES = 5;              // 잡상의 수
            const float FIGURE_GAP = 0.27f;     // 잡상 사이의 간격 (한 축, m)
            float from = KAN_HALF, to = isEave ? start + 0.1f : start;
            Vertex3f outward = Normalize(P(-1.0f, -1.0f, 0.0f));

            AddRidgeLine(s => _patch.GetSurface(Mix(from, to, s), Mix(from, to, s)), isEave ? BAND_ROWS[_lod] : Math.Max(1, BAND_ROWS[_lod] / 3), outward, isEave);
            if (isEave && _lod < 2)
            {
                for (int i = 0; i < FIGURES; i++)
                {
                    float at = to + 0.42f + i * FIGURE_GAP;
                    AddRibbon(Add(_patch.GetSurface(at, at), P(0.0f, 0.0f, HIP_RISE + 0.05f)), outward, FIGURE, i == 0 ? 1.15f : 1.0f, 0.055f, ORNAMENT);
                }
            }
            if (_lod > 1 || !isEave) return;

            // 추녀와 그 위의 사래. 끝을 색으로 막는다
            AddPalaceRafter(false, KAN_HALF, KAN_HALF, -KAN_HALF + RAFTER_END - 0.1f, -KAN_HALF + RAFTER_END - 0.1f, 0.11f, 0.2f, 0.06f, _lod == 0 ? 4 : 2, PAINT_GREEN, PAINT_ORANGE);
            AddPalaceRafter(false, -KAN_HALF - 0.6f, -KAN_HALF - 0.6f, to - 0.03f, to - 0.03f, 0.10f, 0.17f, -0.03f, _lod == 0 ? 3 : 1, PAINT_GREEN, PAINT_ORANGE);
        }

        /// <summary>지붕면을 따라 내려가는 마루: 흰 회를 바른 몸통에 기와를 덮고, 끝에 용두를 얹는다</summary>
        /// <param name="path">0(위)에서 1(아래)까지의 기와면의 점</param>
        /// <param name="count">나누는 수</param>
        /// <param name="outward">내려가는 쪽 (수평, 길이 1)</param>
        /// <param name="hasHead">아래 끝에 용두를 얹는가</param>
        private void AddRidgeLine(Func<float, Vertex3f> path, int count, Vertex3f outward, bool hasHead)
        {
            const float BURIED = 0.1f;      // 지붕면 밑으로 묻는 깊이 (m)
            if (_lod == 3) return;

            Vertex3f side = P(-outward.y, outward.x, 0.0f), wide = Scale(side, HIP_WIDTH), cap = Scale(side, HIP_WIDTH + 0.03f);
            Vertex3f low = P(0.0f, 0.0f, -BURIED), neck = P(0.0f, 0.0f, HIP_RISE - 0.08f), high = P(0.0f, 0.0f, HIP_RISE);
            for (int i = 0; i < count; i++)
            {
                Vertex3f from = path(i / (float)count), to = path((i + 1) / (float)count);
                Vertex3f up = Sub(from, to);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f body = Scale(wide, sign), brim = Scale(cap, sign);
                    AddSheet(Add(Add(from, body), neck), Add(Add(to, body), neck), Add(Add(to, body), low), Add(Add(from, body), low), LIME, LAYER_PLASTER, body, AXIS_Z);
                    AddSheet(Add(Add(from, brim), high), Add(Add(to, brim), high), Add(Add(to, brim), neck), Add(Add(from, brim), neck), WHITE, LAYER_RIDGE_TILE, brim, AXIS_Z);
                }
                if (_lod == 0) AddTileRow(Add(from, high), Add(to, high), side, HIP_WIDTH * 0.8f, 0.08f, PALACE_TILE * 0.5f, 0.0f, i == 0, i == count - 1);
                AddSheet(Sub(Add(from, high), cap), Add(Add(from, high), cap), Add(Add(to, high), cap), Sub(Add(to, high), cap), WHITE, LAYER_ROOF_TILE, AXIS_Z, up);
                if (i == count - 1) AddSheet(Sub(Add(to, low), wide), Add(Add(to, low), wide), Add(Add(to, high), wide), Sub(Add(to, high), wide), LIME, LAYER_PLASTER, outward, AXIS_Z);
            }
            if (hasHead) AddRibbon(Add(path(0.97f), P(0.0f, 0.0f, HIP_RISE - 0.06f)), outward, DRAGON_HEAD, 0.9f, 0.1f, ORNAMENT);
        }

        /// <summary>용마루: 흰 회를 바른 높은 몸통에 기와를 덮는다</summary>
        /// <param name="bottom">기와면 꼭대기의 높이</param>
        /// <param name="grow">몸통을 키우는 길이. 취두에 묻히는 쪽이 이웃한 용마루와 겹쳐 지글거리지 않게 한다 (m)</param>
        private void AddPalaceRidge(float x0, float x1, float bottom, float grow)
        {
            const float BODY = 0.19f;       // 몸통의 폭의 절반 (m)
            float top = bottom + PalaceRoofPieces.RIDGE_HEIGHT - 0.1f + grow, neck = top - 0.16f;

            if (_lod >= 2)
            {
                AddBox(x0, x1, -BODY - grow, BODY + grow, bottom - 0.25f, neck, LIME, LAYER_PLASTER, Faces.Front | Faces.Back);
                AddBox(x0, x1, -BODY - 0.04f - grow, BODY + 0.04f + grow, neck, top + 0.06f, WHITE, LAYER_RIDGE_TILE, Faces.Front | Faces.Back | Faces.Top);
                return;
            }
            AddBox(x0, x1, -BODY - 0.05f - grow, BODY + 0.05f + grow, bottom - 0.25f, bottom + 0.12f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top);     // 착고와 부고
            AddBox(x0, x1, -BODY - grow, BODY + grow, bottom + 0.12f, neck, LIME, LAYER_PLASTER, Faces.Sides);
            AddBox(x0, x1, -BODY - 0.05f - grow, BODY + 0.05f + grow, neck, top, WHITE, LAYER_RIDGE_TILE, Faces.All);
            if (_lod == 0) AddTileRow(P(x0, 0.0f, top), P(x1, 0.0f, top), AXIS_Y, 0.15f, 0.1f, PALACE_TILE * 0.5f, 0.0f, true, true);
        }

        /// <summary>용마루의 끝. 합각 밖으로 내민 용마루와, 꼬리를 말아 올린 취두</summary>
        private void BuildRidgeEnd(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            AddPalaceRidge(-half, half - 0.06f, -kind.Rise, 0.012f);
            if (_lod == 3)
            {
                AddPanel(-0.1f, half, 0.0f, -kind.Rise, 0.65f, ORNAMENT, LAYER_RIDGE_TILE);
                return;
            }
            AddRibbon(P(half - 0.42f, 0.0f, -kind.Rise + 0.05f), AXIS_X, DRAGON_TAIL, 1.0f, 0.25f, ORNAMENT);
        }

        /// <summary>절병통: 네모 받침 위에 항아리 모양을 얹는다</summary>
        private void BuildFinial(PieceKind kind)
        {
            float bottom = -kind.Rise;
            AddBox(-0.42f, 0.42f, -0.42f, 0.42f, bottom - 0.3f, bottom + 0.3f, LIME, LAYER_PLASTER, Faces.Sides | Faces.Top);
            AddBox(-0.47f, 0.47f, -0.47f, 0.47f, bottom + 0.3f, bottom + 0.38f, WHITE, LAYER_RIDGE_TILE, Faces.All);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.34f, bottom + 0.38f, 0.38f, bottom + 0.55f, 0.20f, bottom + 0.72f, 0.27f, bottom + 0.9f, 0.27f, bottom + 1.0f,
                0.12f, bottom + 1.15f, 0.15f, bottom + 1.27f, 0.0f, 0.0f }, ORNAMENT, LAYER_RIDGE_TILE);
        }

        /// <summary>합각이나 박공의 한 칸: 붉은 널벽, 밖으로 내민 지붕과 박공널, 내림마루</summary>
        /// <param name="ring">밖에서 몇 번째 띠인가</param>
        /// <param name="isLeft">+x 로 갈수록 높은가</param>
        /// <param name="isUpper">처마띠 위에 선 합각인가. 아니면 기둥 위부터 막는 맞배지붕의 박공이다</param>
        private void BuildPalaceGable(PieceKind kind, int ring, bool isLeft, bool isUpper)
        {
            const float BATTEN = 0.3f;      // 널의 이음매를 덮는 쫄대의 간격 (m)
            float verge = isUpper ? PalaceRoofPieces.GABLE_VERGE : PalaceRoofPieces.SIDE_VERGE;
            bool isLowest = ring == (isUpper ? 1 : 0);
            float inner = ring * KoreaPieces.KAN, outer = inner + KoreaPieces.KAN;
            float eave = isUpper || ring > 0 ? inner : -PalaceRoofPatch.EAVE;       // 내민 지붕이 시작하는 t
            float foot = isUpper ? PalaceRoofPieces.GetTop(0) - kind.Rise - 0.3f : -kind.Rise;
            int rows = _lod == 3 ? 1 : _lod == 2 ? 2 : isUpper || ring > 0 ? 3 : 6;
            Vertex3f sheet = P(0.0f, 0.0f, -PalaceRoofPatch.SHEET), down = P(0.0f, 0.0f, -1.0f), front = P(0.0f, -1.0f, 0.0f);
            Func<float, float, Vertex3f> at = (t, y) => P(isLeft ? t - inner - KAN_HALF : KAN_HALF - t + inner, y, PalaceRoofPatch.BASE + PalaceRoofPatch.GetProfile(t) - kind.Rise);

            // 널벽
            int parts = _lod < 2 ? 3 : 1;
            for (int i = 0; i < parts; i++)
            {
                Vertex3f a = at(Mix(inner, outer, i / (float)parts), 0.0f), b = at(Mix(inner, outer, (i + 1) / (float)parts), 0.0f);
                AddSheet(P(a.x, 0.0f, foot), P(b.x, 0.0f, foot), Add(b, sheet), Add(a, sheet), Shade(WHITE, 0.85f), LAYER_RED_WOOD, front, AXIS_Z);
            }
            for (float t = inner + BATTEN * 0.5f; t < outer && _lod == 0; t += BATTEN)
            {
                Vertex3f p = at(t, 0.0f);
                AddBox(p.x - 0.025f, p.x + 0.025f, -0.035f, 0.0f, foot, p.z - PalaceRoofPatch.SHEET, WHITE, LAYER_RED_WOOD, Faces.Front | Faces.Ends, AXIS_Z);
            }
            if (!isUpper && _lod < 2) AddRed(-KAN_HALF, KAN_HALF, -0.14f, 0.14f, foot, foot + 0.26f);      // 맞배의 아래를 가로지르는 보

            for (int i = 0; i < rows; i++)
            {
                float t0 = Mix(outer, eave, i / (float)rows), t1 = Mix(outer, eave, (i + 1) / (float)rows);
                Vertex3f a = at(t0, 0.0f), b = at(t0, -verge), c = at(t1, -verge), d = at(t1, 0.0f);
                Vertex3f up = Sub(a, d);
                AddSheet(a, b, c, d, WHITE, LAYER_ROOF_TILE, AXIS_Z, up, null, GetPalaceRun(t0));
                if (_lod == 3) continue;
                AddSheet(Add(a, sheet), Add(b, sheet), Add(c, sheet), Add(d, sheet), PAINT_GREEN, LAYER_PLASTER, down, up);
                Vertex3f board = P(0.0f, 0.0f, -GABLE_BOARD);
                AddSheet(b, c, Add(c, board), Add(b, board), WHITE, LAYER_RED_WOOD, front, up);
                if (_lod == 2) continue;
                Vertex3f line = P(0.0f, -0.004f, -GABLE_BOARD + 0.07f), edge = P(0.0f, -0.004f, -GABLE_BOARD + 0.02f);      // 박공널 아래의 흰 줄
                AddSheet(Add(b, line), Add(c, line), Add(c, edge), Add(b, edge), WHITE, LAYER_PLASTER, front, up);
                AddSheet(Add(b, board), Add(c, board), Add(Add(c, board), P(0.0f, 0.06f, 0.0f)), Add(Add(b, board), P(0.0f, 0.06f, 0.0f)), WHITE, LAYER_RED_WOOD, down, up);
            }
            if (isUpper && isLowest)
            {
                // 내민 지붕의 아래 끝은 옆 지붕면과 비스듬히 만난다
                Vertex3f a = at(inner, 0.0f), b = at(inner, -verge), c = at(inner - verge, -verge);
                AddSheet(a, b, c, c, WHITE, LAYER_ROOF_TILE, AXIS_Z, Sub(b, c), null, GetPalaceRun(inner));
                if (_lod < 3) AddSheet(b, c, Add(c, P(0.0f, 0.0f, -0.05f)), Add(b, P(0.0f, 0.0f, -GABLE_BOARD)), WHITE, LAYER_RED_WOOD, front, AXIS_Z);
            }
            if (_lod == 0)
            {
                for (float y = -PALACE_TILE * 0.5f; y > -verge; y -= PALACE_TILE)
                    for (int i = 0; i < rows; i++)
                    {
                        float t0 = Mix(outer, eave, i / (float)rows), t1 = Mix(outer, eave, (i + 1) / (float)rows);
                        AddTileRow(at(t0, y), at(t1, y), AXIS_Y, 0.075f, 0.07f, y, GetPalaceRun(t0), false, !isUpper && ring == 0 && i == rows - 1);
                    }
            }

            // 내림마루. 맨 아래 칸의 끝에 용두를 얹는다
            float stop = isLowest ? (isUpper ? inner - 0.1f : -PalaceRoofPatch.EAVE + 0.45f) : inner;
            AddRidgeLine(s => at(Mix(outer, stop, s), -verge + 0.24f), Math.Max(1, rows / (_lod == 0 ? 1 : 2)), P(isLeft ? -1.0f : 1.0f, 0.0f, 0.0f), isLowest);
        }

        /// <summary>납작한 조각 장식. 옆에서 본 윤곽을 두께만큼 밀어낸다</summary>
        /// <param name="origin">윤곽의 (0, 0) 이 놓이는 자리</param>
        /// <param name="outward">윤곽의 앞쪽 (수평, 길이 1)</param>
        /// <param name="outline">마디마다 네 값 (안쪽 앞뒤, 안쪽 높이, 바깥쪽 앞뒤, 바깥쪽 높이)</param>
        /// <param name="scale">크기</param>
        /// <param name="half">두께의 절반 (m)</param>
        private void AddRibbon(Vertex3f origin, Vertex3f outward, float[] outline, float scale, float half, Vertex3f color)
        {
            Vertex3f side = P(-outward.y, outward.x, 0.0f), wide = Scale(side, half);
            Func<int, Vertex3f> at = i => Add(origin, Add(Scale(outward, outline[i] * scale), P(0.0f, 0.0f, outline[i + 1] * scale)));

            for (int i = 0; i + 7 < outline.Length; i += 4)
            {
                Vertex3f a = at(i), b = at(i + 2), c = at(i + 6), d = at(i + 4);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f shift = Scale(wide, sign);
                    AddSheet(Add(a, shift), Add(b, shift), Add(c, shift), Add(d, shift), color, LAYER_RIDGE_TILE, shift, AXIS_Z);
                }
                AddSheet(Sub(b, wide), Add(b, wide), Add(c, wide), Sub(c, wide), color, LAYER_RIDGE_TILE, Sub(b, a), side);      // 바깥쪽 가장자리
                AddSheet(Sub(a, wide), Add(a, wide), Add(d, wide), Sub(d, wide), color, LAYER_RIDGE_TILE, Sub(a, b), side);      // 안쪽 가장자리
                if (i + 11 >= outline.Length) AddSheet(Sub(d, wide), Add(d, wide), Add(c, wide), Sub(c, wide), color, LAYER_RIDGE_TILE, Sub(c, b), side);
            }
        }

        /// <summary>지붕면 위의 점. 처마를 따라 a, 안쪽으로 f 인 자리 (조각 좌표)</summary>
        private Vertex3f OnBand(bool isSwapped, float a, float f)
        {
            return isSwapped ? _patch.GetSurface(f, a) : _patch.GetSurface(a, f);
        }

        /// <summary>합각과 박공의 종류에서 띠의 번호와 방향을 찾는다</summary>
        private static bool TryFindGable(PieceKind kind, out int ring, out bool isLeft, out bool isUpper)
        {
            IReadOnlyList<PieceKind>[] lists = { PalaceRoofPieces.GableLefts, PalaceRoofPieces.GableRights, PalaceRoofPieces.SideLefts, PalaceRoofPieces.SideRights };
            for (int i = 0; i < lists.Length; i++)
            {
                for (int k = 0; k < lists[i].Count; k++)
                {
                    if (lists[i][k] != kind) continue;
                    isUpper = i < 2;
                    isLeft = i % 2 == 0;
                    ring = isUpper ? k + 1 : k;
                    return true;
                }
            }
            ring = 0;
            isLeft = isUpper = false;
            return false;
        }

        /// <summary>수키와를 놓는 첫 자리. 이웃한 띠와 줄이 맞는다</summary>
        private static float FirstTile(float from)
        {
            return (float)Math.Ceiling((from + KAN_HALF) / PALACE_TILE - 0.5f) * PALACE_TILE + PALACE_TILE * 0.5f - KAN_HALF;
        }

        /// <summary>기와 그림의 세로 자리 (m). 처마로 내려갈수록 크다</summary>
        private static float GetPalaceRun(float flow)
        {
            const float STRETCH = 1.12f;    // 기운 만큼 길어진 비율
            return -flow * STRETCH;
        }
    }
}

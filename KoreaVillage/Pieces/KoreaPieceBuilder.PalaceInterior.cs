using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 전각의 속. 우물반자와 대들보, 어좌와 일월오봉 병풍, 그 위의 닫집
    // 높이는 윗면이 0 이고 아래로 -Thickness 까지이다. LOD 2 부터는 아무것도 만들지 않는다 (밖에서 보이지 않는다)
    public sealed partial class KoreaPieceBuilder
    {
        private const float LAYER_COFFER = 24.0f;          // 우물반자 (한 칸 0.6 m)
        private const float LAYER_THRONE = 25.0f;          // 위 1.6 m 는 일월오봉도, 아래 0.8 m 는 0.4 m 씩 두 줄의 투각
        private const float CARVING_START = 1.6f;          // 투각이 시작하는 텍스처의 세로 자리 (m)

        private static readonly Vertex3f GILT = new Vertex3f(0.86f, 0.62f, 0.22f);          // 금칠. 회벽 그림에 곱한다
        private static readonly Vertex3f CUSHION = new Vertex3f(0.78f, 0.58f, 0.16f);       // 누런 방석
        private static readonly Vertex3f CARPET = new Vertex3f(0.50f, 0.13f, 0.11f);        // 단에 깐 붉은 천

        /// <summary>전각 안의 부재를 종류에 맞는 모양으로 만든다</summary>
        private void BuildPalaceInterior(PieceKind kind)
        {
            if (_lod >= 2) return;
            if (kind == PalaceInteriorPieces.Ceiling) BuildCeiling(kind);
            else if (kind == PalaceInteriorPieces.Beam) BuildBeam(kind);
            else if (kind == PalaceInteriorPieces.Dais) BuildDais(kind);
            else if (kind == PalaceInteriorPieces.Steps) BuildDaisSteps(kind);
            else if (kind == PalaceInteriorPieces.Throne) BuildThrone(kind);
            else BuildCanopy(kind);
        }

        /// <summary>반자: 그림을 그린 널과, 1.2 m 마다 굵은 반자틀</summary>
        private void BuildCeiling(PieceKind kind)
        {
            const float PANEL = -0.04f;      // 널의 높이 (m)
            float half = kind.Width * 0.5f, bottom = -kind.Thickness;

            AddBox(-half, half, -half, half, PANEL, 0.0f, WHITE, LAYER_COFFER, Faces.Bottom);
            if (_lod > 0) return;

            for (int i = -1; i <= 1; i++)
            {
                // 가장자리의 틀은 옆 조각과 반씩 나눈다
                float width = i == 0 ? 0.045f : 0.055f, low = i == 0 ? bottom + 0.04f : bottom;
                float a0 = i < 0 ? -half : i * half - width, a1 = i > 0 ? half : i * half + width;
                Faces across = Faces.Bottom | (i > -1 ? Faces.Front : 0) | (i < 1 ? Faces.Back : 0), along = Faces.Bottom | (i > -1 ? Faces.Left : 0) | (i < 1 ? Faces.Right : 0);
                AddBox(-half, half, a0, a1, low, PANEL, WHITE, LAYER_RED_WOOD, across, AXIS_X);
                AddBox(a0, a1, -half, half, low + 0.003f, PANEL, WHITE, LAYER_RED_WOOD, along, AXIS_Y);
            }
        }

        /// <summary>대들보: 단청한 보 위에 좁은 장여를 얹었다</summary>
        private void BuildBeam(PieceKind kind)
        {
            const float STEP = -0.3f;       // 보와 장여의 경계 (m). 단청의 띠 하나가 0.3 m 이다
            float half = kind.Width * 0.5f;
            AddBox(-half, half, -0.20f, 0.20f, -kind.Thickness, STEP, WHITE, LAYER_DANCHEONG, Faces.All & ~Faces.Ends);
            AddBox(-half, half, -0.13f, 0.13f, STEP, 0.0f, WHITE, LAYER_DANCHEONG, Faces.Front | Faces.Back);
        }

        /// <summary>어좌 단: 투각을 두른 옆면, 붉은 천을 깐 윗면, 앞이 열린 난간</summary>
        private void BuildDais(PieceKind kind)
        {
            const float RAIL = 0.48f;       // 난간의 높이 (m)
            const float OPEN = 0.95f;       // 앞이 열린 폭의 절반 (m)
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f, low = -kind.Thickness;

            AddCarved(P(-halfX, -halfY, 0.0f), P(halfX, -halfY, 0.0f), low, 0.0f);
            AddCarved(P(halfX, -halfY, 0.0f), P(halfX, halfY, 0.0f), low, 0.0f);
            AddCarved(P(halfX, halfY, 0.0f), P(-halfX, halfY, 0.0f), low, 0.0f);
            AddCarved(P(-halfX, halfY, 0.0f), P(-halfX, -halfY, 0.0f), low, 0.0f);
            AddBox(-halfX, halfX, -halfY, halfY, -0.05f, 0.0f, WHITE, LAYER_RED_WOOD, Faces.Top, AXIS_X);
            AddBox(-halfX + 0.35f, halfX - 0.35f, -halfY, halfY - 0.3f, 0.0f, 0.012f, CARPET, LAYER_PLASTER, Faces.Top | Faces.Sides);

            // 난간. 뒤와 양옆, 앞은 계단의 양쪽
            float x = halfX - 0.07f, y = halfY - 0.07f;
            AddDaisRail(P(-x, y, 0.0f), P(x, y, 0.0f), RAIL, 4);
            for (int side = -1; side <= 1; side += 2)
            {
                AddDaisRail(P(side * x, -y, 0.0f), P(side * x, y, 0.0f), RAIL, 3);
                AddDaisRail(P(side * OPEN, -y, 0.0f), P(side * x, -y, 0.0f), RAIL, 1);
            }
        }

        /// <summary>축과 나란한 난간 한 줄: 돌란대, 가운데 띠, 마디마다 금칠한 머리의 동자</summary>
        private void AddDaisRail(Vertex3f from, Vertex3f to, float height, int bays)
        {
            float x0 = Math.Min(from.x, to.x), x1 = Math.Max(from.x, to.x), y0 = Math.Min(from.y, to.y), y1 = Math.Max(from.y, to.y);
            AddRed(x0 - 0.03f, x1 + 0.03f, y0 - 0.03f, y1 + 0.03f, height - 0.06f, height);
            AddRed(x0 - 0.02f, x1 + 0.02f, y0 - 0.02f, y1 + 0.02f, height * 0.5f - 0.02f, height * 0.5f + 0.02f);
            for (int i = 0; i <= bays; i++)
            {
                float x = Mix(from.x, to.x, i / (float)bays), y = Mix(from.y, to.y, i / (float)bays);
                AddRed(x - 0.035f, x + 0.035f, y - 0.035f, y + 0.035f, 0.0f, height + 0.05f, Faces.Sides);
                AddBox(x - 0.045f, x + 0.045f, y - 0.045f, y + 0.045f, height + 0.05f, height + 0.12f, GILT, LAYER_PLASTER, _lod == 0 ? Faces.All : Faces.Sides | Faces.Top);
            }
        }

        /// <summary>투각을 입힌 선 면. a 에서 b 로 가며 밖에서 볼 때 오른쪽이다</summary>
        /// <param name="low">밑의 높이</param>
        /// <param name="high">위의 높이. 투각의 첫 줄이 여기서 시작한다</param>
        private void AddCarved(Vertex3f a, Vertex3f b, float low, float high)
        {
            Vertex3f tangent = Normalize(P(b.x - a.x, b.y - a.y, 0.0f)), normal = P(tangent.y, -tangent.x, 0.0f);
            AddFace(P(a.x, a.y, low), P(b.x, b.y, low), P(b.x, b.y, high), P(a.x, a.y, high), WHITE, normal, tangent, LAYER_THRONE, 0.0f, CARVING_START + high);
        }

        /// <summary>어좌 단의 붉은 나무 계단. +y 쪽이 높다</summary>
        private void BuildDaisSteps(PieceKind kind)
        {
            float half = kind.Width * 0.5f, halfDepth = kind.Depth * 0.5f, rise = kind.StairRise, run = kind.StairRun;
            for (int i = 1; i < kind.StepCount; i++)
            {
                // 첫 단은 단의 윗면보다 한 단 낮다
                float top = -i * rise, y1 = halfDepth - (i - 1) * run, y0 = y1 - run;
                AddRed(-half, half, y0, y1, -kind.Thickness, top, Faces.Top | Faces.Front | Faces.Ends);
                AddBox(-half, half, y0 - 0.015f, y0 + 0.03f, top - 0.035f, top + 0.004f, GILT, LAYER_PLASTER, Faces.Front | Faces.Top | Faces.Ends);
                AddBox(-half * 0.6f, half * 0.6f, y0 - 0.02f, y1, top - rise, top + 0.01f, CARPET, LAYER_PLASTER, Faces.Front | Faces.Top);
            }
        }

        /// <summary>어좌: 붉은 의자와 발받침, 그 뒤에 일월오봉도를 그린 병풍</summary>
        private void BuildThrone(PieceKind kind)
        {
            const float PICTURE = 1.6f;     // 그림의 높이 (m)
            const float HALF = 1.2f;        // 그림의 가로의 절반 (m)
            float low = -kind.Thickness, screen = kind.Depth * 0.5f - 0.08f, high = -0.12f;

            // 병풍. 그림의 왼쪽 위가 텍스처의 처음이다
            AddFace(P(-HALF, screen - 0.03f, high - PICTURE), P(HALF, screen - 0.03f, high - PICTURE), P(HALF, screen - 0.03f, high), P(-HALF, screen - 0.03f, high),
                WHITE, P(0.0f, -1.0f, 0.0f), AXIS_X, LAYER_THRONE, HALF, high);
            AddRed(-HALF, HALF, screen - 0.02f, screen + 0.03f, high - PICTURE, high, Faces.Back);
            AddCarved(P(-HALF, screen - 0.04f, 0.0f), P(HALF, screen - 0.04f, 0.0f), low + 0.1f, low + 0.5f);
            AddRed(-HALF, HALF, screen - 0.03f, screen + 0.03f, low + 0.1f, low + 0.5f, Faces.Back);
            AddRed(-HALF - 0.08f, HALF + 0.08f, screen - 0.06f, screen + 0.06f, high, high + 0.09f);
            AddRed(-HALF, HALF, screen - 0.05f, screen + 0.05f, high - PICTURE - 0.07f, high - PICTURE);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (HALF + 0.05f);
                AddRed(x - 0.05f, x + 0.05f, screen - 0.06f, screen + 0.06f, low, high + 0.05f);
                AddBox(x - 0.06f, x + 0.06f, screen - 0.07f, screen + 0.07f, high + 0.05f, 0.0f, GILT, LAYER_PLASTER);
                AddRed(x - 0.07f, x + 0.07f, screen - 0.3f, screen + 0.08f, low, low + 0.1f);
            }

            // 의자
            const float SEAT = 0.5f, BACK = 1.25f, WIDE = 0.52f;
            float front = -0.34f, rear = 0.32f;
            AddCarved(P(-WIDE, front, 0.0f), P(WIDE, front, 0.0f), low + SEAT - 0.4f, low + SEAT);
            AddCarved(P(WIDE, front, 0.0f), P(WIDE, rear, 0.0f), low + SEAT - 0.4f, low + SEAT);
            AddCarved(P(-WIDE, rear, 0.0f), P(-WIDE, front, 0.0f), low + SEAT - 0.4f, low + SEAT);
            AddRed(-WIDE - 0.04f, WIDE + 0.04f, front - 0.04f, rear + 0.04f, low + SEAT - 0.03f, low + SEAT + 0.02f);
            AddBox(-WIDE + 0.06f, WIDE - 0.06f, front + 0.04f, rear - 0.05f, low + SEAT + 0.02f, low + SEAT + 0.1f, CUSHION, LAYER_PLASTER, Faces.Top | Faces.Sides);
            AddCarved(P(-WIDE + 0.06f, rear - 0.03f, 0.0f), P(WIDE - 0.06f, rear - 0.03f, 0.0f), low + BACK - 0.55f, low + BACK - 0.15f);       // 등판
            AddRed(-WIDE, WIDE, rear - 0.02f, rear + 0.03f, low + SEAT, low + BACK - 0.15f, Faces.Front | Faces.Back);
            AddRed(-WIDE - 0.06f, WIDE + 0.06f, rear - 0.05f, rear + 0.05f, low + BACK - 0.15f, low + BACK - 0.07f);
            AddBox(-0.2f, 0.2f, rear - 0.045f, rear + 0.045f, low + BACK - 0.07f, low + BACK + 0.06f, GILT, LAYER_PLASTER);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (WIDE - 0.02f), arm = low + SEAT + 0.3f;
                AddRed(x - 0.04f, x + 0.04f, rear - 0.045f, rear + 0.045f, low, low + BACK);
                AddRed(x - 0.035f, x + 0.035f, front - 0.06f, rear, arm, arm + 0.06f);
                AddRed(x - 0.03f, x + 0.03f, front - 0.01f, front + 0.05f, low, arm);
                AddBox(x - 0.045f, x + 0.045f, front - 0.12f, front - 0.05f, arm - 0.02f, arm + 0.09f, GILT, LAYER_PLASTER);       // 팔걸이 끝의 머리
                AddBox(side * (WIDE + 0.06f) - 0.04f, side * (WIDE + 0.06f) + 0.04f, rear - 0.05f, rear + 0.05f, low + BACK - 0.13f, low + BACK, GILT, LAYER_PLASTER);
            }
            AddRed(-0.3f, 0.3f, -kind.Depth * 0.5f, front - 0.06f, low, low + 0.16f);       // 발받침
        }

        /// <summary>닫집: 네 기둥 위에 단청한 창방과 작은 공포, 밖으로 내민 처마. 안은 작은 반자이다</summary>
        private void BuildCanopy(PieceKind kind)
        {
            const float POST = 0.07f;        // 기둥의 반지름 (m)
            const float FRAME = -0.95f;      // 창방의 밑 (m)
            float x = kind.Width * 0.5f - 0.1f, y = kind.Depth * 0.5f - 0.1f, low = -kind.Thickness;

            for (int i = 0; i < 4; i++)
            {
                float px = i % 2 == 0 ? -x : x, py = i < 2 ? -y : y;
                AddLathe(px, py, 0.0f, 1.0f, 1.0f, new[] { POST, low, POST, FRAME }, WHITE, LAYER_RED_WOOD);
                AddBox(px - 0.11f, px + 0.11f, py - 0.11f, py + 0.11f, low, low + 0.08f, GILT, LAYER_PLASTER, Faces.Sides | Faces.Top);
            }

            // 기둥 사이에 드리운 투각
            AddCarved(P(-x, -y, 0.0f), P(x, -y, 0.0f), FRAME - 0.4f, FRAME);
            AddCarved(P(x, -y + 0.01f, 0.0f), P(-x, -y + 0.01f, 0.0f), FRAME - 0.4f, FRAME);
            for (int side = -1; side <= 1; side += 2)
            {
                AddCarved(P(side * x, -y, 0.0f), P(side * x, y, 0.0f), FRAME - 0.4f, FRAME);
                AddCarved(P(side * x - 0.01f, y, 0.0f), P(side * x - 0.01f, -y, 0.0f), FRAME - 0.4f, FRAME);
            }

            AddHollow(x + 0.06f, y + 0.06f, 0.12f, FRAME, FRAME + 0.3f, LAYER_DANCHEONG);             // 창방
            for (int i = 0; i < 2; i++) AddHollow(x + 0.14f + i * 0.1f, y + 0.14f + i * 0.1f, 0.3f + i * 0.1f, FRAME + 0.3f + i * 0.2f, FRAME + 0.5f + i * 0.2f, LAYER_BRACKET);     // 공포
            AddBox(-x, x, -y, y, FRAME + 0.45f, FRAME + 0.5f, WHITE, LAYER_COFFER, Faces.Bottom);

            // 처마와 지붕
            float eaveX = x + 0.42f, eaveY = y + 0.42f;
            AddBox(-eaveX, eaveX, -eaveY, eaveY, FRAME + 0.7f, FRAME + 0.77f, GILT, LAYER_PLASTER, Faces.Sides | Faces.Bottom);
            AddHollow(eaveX - 0.03f, eaveY - 0.03f, 0.06f, FRAME + 0.77f, FRAME + 0.82f, LAYER_RED_WOOD);
            Vertex3f a = P(-eaveX, -eaveY, FRAME + 0.8f), b = P(eaveX, -eaveY, FRAME + 0.8f), c = P(eaveX, eaveY, FRAME + 0.8f), d = P(-eaveX, eaveY, FRAME + 0.8f);
            Vertex3f left = P(-eaveX + eaveY, 0.0f, 0.0f), right = P(eaveX - eaveY, 0.0f, 0.0f);
            AddSheet(a, b, right, left, PAINT_GREEN, LAYER_PLASTER, AXIS_Z, AXIS_Z);
            AddSheet(c, d, left, right, PAINT_GREEN, LAYER_PLASTER, AXIS_Z, AXIS_Z);
            AddSheet(b, c, right, right, PAINT_GREEN, LAYER_PLASTER, AXIS_Z, AXIS_Z);
            AddSheet(d, a, left, left, PAINT_GREEN, LAYER_PLASTER, AXIS_Z, AXIS_Z);
            AddBox(-eaveX + eaveY, eaveX - eaveY, -0.05f, 0.05f, -0.06f, 0.0f, GILT, LAYER_PLASTER);
        }

        /// <summary>가운데가 빈 네모 틀. 바깥면과 안쪽 면, 밑면</summary>
        /// <param name="thick">틀의 두께 (m)</param>
        private void AddHollow(float x, float y, float thick, float low, float high, float layer)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float y0 = side < 0 ? -y : y - thick, x0 = side < 0 ? -x : x - thick;
                AddBox(-x, x, y0, y0 + thick, low, high, WHITE, layer, Faces.Front | Faces.Back | Faces.Bottom);
                AddBox(x0, x0 + thick, -y, y, low + 0.002f, high, WHITE, layer, Faces.Left | Faces.Right | Faces.Bottom);
            }
        }
    }
}

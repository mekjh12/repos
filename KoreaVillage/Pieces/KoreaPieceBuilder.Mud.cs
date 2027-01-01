using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 초가집의 흙벽과 문, 싸리울과 사립문의 메시
    public sealed partial class KoreaPieceBuilder
    {
        private const float MUD_TOP = 0.16f;            // 흙벽 위 나무(상방)의 높이 (m)
        private const float MUD_BOTTOM = 0.12f;         // 흙벽 아래 나무(하방)의 높이 (m)
        private const float BRUSH_TIP = 0.14f;          // 싸리울에서 들쭉날쭉한 끝의 길이 (m)

        private static readonly Vertex3f MUD_FAR = new Vertex3f(0.94f, 0.93f, 0.92f);       // LOD2 흙벽. 나무 뼈대가 차지하는 넓이만큼 어둡다
        private static readonly Vertex3f MUD_MERGED = new Vertex3f(0.89f, 0.87f, 0.86f);    // LOD3 흙벽. 옆의 기둥 몫까지 더 어둡다
        private static readonly Vertex3f MUD_DOOR_FAR = new Vertex3f(0.87f, 0.88f, 0.90f);  // LOD3 방문과 널문. 흙벽과 문짝의 평균이다

        /// <summary>흙벽: 위아래와 가운데의 나무 사이를 황토로 채운다</summary>
        private void BuildMudWall(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, 0.0f, _lod == 2 ? MUD_FAR : MUD_MERGED, LAYER_MUD);
                return;
            }
            AddMudPanel(-half, half, bottom, kind.Depth * 0.5f);
        }

        /// <summary>봉창 흙벽: 흙벽 가운데에 한지를 바른 작은 창</summary>
        private void BuildMudWindow(PieceKind kind)
        {
            const float HALF = 0.36f;       // 창 너비의 절반
            const float TOP = -0.72f;       // 창의 윗변
            const float BOTTOM = -1.3f;     // 창의 아랫변
            const float FRAME = 0.06f;
            float depth = kind.Depth * 0.5f;

            BuildMudWall(kind);
            if (_lod == 3) return;
            if (_lod == 2)
            {
                // 벽과 다투지 않게 앞뒤로 조금 띄운다
                AddPanel(-HALF, HALF, -depth, BOTTOM, TOP, Shade(WHITE, 0.92f), LAYER_PAPER_DOOR);
                AddPanel(-HALF, HALF, depth, BOTTOM, TOP, Shade(WHITE, 0.92f), LAYER_PAPER_DOOR);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddBox(-HALF, HALF, -depth * 0.9f, depth * 0.9f, BOTTOM, TOP, WHITE, LAYER_PAPER_DOOR, Faces.Front | Faces.Back);
            AddWood(-HALF - FRAME, HALF + FRAME, -depth, depth, TOP, TOP + FRAME, WOOD, faces);
            AddWood(-HALF - FRAME, HALF + FRAME, -depth, depth, BOTTOM - FRAME, BOTTOM, WOOD, faces);
            AddWood(-HALF - FRAME, -HALF, -depth, depth, BOTTOM, TOP, WOOD, faces);
            AddWood(HALF, HALF + FRAME, -depth, depth, BOTTOM, TOP, WOOD, faces);
        }

        /// <summary>방문: 띠살문 두 짝이 밖으로 열려 벽에 붙는다. 앞(-y)이 바깥이다</summary>
        private void BuildMudDoor(PieceKind kind)
        {
            const float LINTEL = 0.3f;
            BuildMudOpening(kind, LINTEL);
            if (_lod < 3) AddPaperLeaves(kind, LINTEL);
        }

        /// <summary>널문: 부엌과 헛간의 널빤지 문. 두 짝이 안으로 열린다</summary>
        private void BuildPlankDoor(PieceKind kind)
        {
            const float LEAF = 0.04f;
            const float LINTEL = 0.35f;
            BuildMudOpening(kind, LINTEL);
            if (_lod < 3) AddPlankLeaves(kind, LEAF, -LINTEL - 0.005f, 2, 1.2f);
        }

        /// <summary>싸리울: 싸리를 세워 엮은 울타리. 윗단이 들쭉날쭉하다</summary>
        private void BuildBrushFence(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, -BRUSH_TIP * 0.5f, WHITE, LAYER_BRUSH);
                return;
            }

            AddBrush(-half, half, 0.0f, depth, bottom, 0.0f);
            for (int i = 0; i < 2; i++)
            {
                float x = -half + kind.Width * (i + 0.5f) * 0.5f;
                AddWood(x - 0.035f, x + 0.035f, depth, depth + 0.07f, bottom, -0.06f, WOOD, _lod == 0 ? Faces.All : Faces.Sides);     // 안쪽의 말뚝
            }
        }

        /// <summary>사립문: 말뚝 두 개 사이에 싸리로 엮은 문짝이 안으로 열린다</summary>
        private void BuildBrushGate(PieceKind kind)
        {
            const float POST = 0.07f;
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float fence = -0.2f;                // 옆 싸리울과 이어지는 윗단

            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half : open + POST;
                float x1 = side < 0 ? -open - POST : half;
                if (_lod >= 2) AddPanel(x0, x1, 0.0f, bottom, fence - BRUSH_TIP * 0.5f, WHITE, LAYER_BRUSH);
                else AddBrush(x0, x1, 0.0f, depth, bottom, fence);
                AddWood(side < 0 ? -open - POST * 2.0f : open, side < 0 ? -open : open + POST * 2.0f, -POST, POST, bottom, 0.0f, WOOD, _lod == 0 ? Faces.All : Faces.Sides);
            }

            // 문짝 하나. 왼쪽 말뚝의 안쪽에 매달려 안(+y)으로 열린다
            float x = -open + 0.03f;
            float end = open - 0.03f;
            float top = -0.35f;
            _hinge = P(x, POST, SWING_IN);
            AddPanel(x, end, POST, bottom + 0.1f, top, WHITE, LAYER_BRUSH);
            if (_lod < 2)
            {
                for (int k = 0; k < 3; k++)
                {
                    float z = Mix(bottom + 0.2f, top - 0.08f, k * 0.5f);
                    AddWood(x, end, POST - 0.03f, POST + 0.03f, z - 0.025f, z + 0.025f, WOOD);
                }
                AddWood(end - 0.05f, end, POST - 0.03f, POST + 0.03f, bottom + 0.06f, top + 0.05f, WOOD);
            }
            _hinge = P(0.0f, 0.0f, 0.0f);
        }

        /// <summary>토방: 돌을 두르고 흙을 다진 낮은 기단</summary>
        private void BuildEarthPlatform(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            AddBox(-half, half, -half, half, -kind.Thickness, 0.0f, WHITE, LAYER_YARD_WALL, _lod >= 2 ? Faces.Sides : Faces.Sides | Faces.Bottom);
            AddTop(half, half, Shade(WHITE, 0.92f), LAYER_MUD);
        }

        /// <summary>가운데가 열린 흙벽: 위의 인방, 양옆의 흙벽, 문설주</summary>
        /// <param name="lintel">문 위 인방의 높이 (m)</param>
        private void BuildMudOpening(PieceKind kind, float lintel)
        {
            const float JAMB = 0.07f;
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod == 3)
            {
                AddPanel(-half, half, 0.0f, bottom, 0.0f, MUD_DOOR_FAR, LAYER_MUD);
                return;
            }
            if (_lod == 2)
            {
                AddPanel(-half, half, 0.0f, -lintel, 0.0f, WOOD, LAYER_WOOD);
                AddPanel(-half, -open, 0.0f, bottom, -lintel, MUD_FAR, LAYER_MUD);
                AddPanel(open, half, 0.0f, bottom, -lintel, MUD_FAR, LAYER_MUD);
                return;
            }

            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddWood(-half, half, -depth, depth, -MUD_TOP, 0.0f, WOOD, faces);
            AddBox(-open - JAMB, open + JAMB, -depth * 0.7f, depth * 0.7f, -lintel, -MUD_TOP, WHITE, LAYER_MUD, faces);
            AddWood(-open - JAMB, open + JAMB, -depth, depth, -lintel, -lintel + 0.08f, WOOD, faces | Faces.Bottom);
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half : open + JAMB;
                float x1 = side < 0 ? -open - JAMB : half;
                AddBox(x0, x1, -depth * 0.7f, depth * 0.7f, bottom, -MUD_TOP, WHITE, LAYER_MUD, faces);
                AddWood(x0, x1, -depth, depth, bottom, bottom + MUD_BOTTOM, WOOD, faces);
                AddWood(side < 0 ? x1 : open, side < 0 ? -open : x0, -depth, depth, bottom, -MUD_TOP, WOOD, faces | Faces.Ends);     // 문설주
            }
        }

        /// <summary>뚫린 곳이 없는 흙벽의 몸통과 나무</summary>
        private void AddMudPanel(float x0, float x1, float bottom, float depth)
        {
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddBox(x0, x1, -depth * 0.7f, depth * 0.7f, bottom, 0.0f, WHITE, LAYER_MUD, faces);
            AddWood(x0, x1, -depth, depth, -MUD_TOP, 0.0f, WOOD, faces);
            AddWood(x0, x1, -depth * 0.85f, depth * 0.85f, bottom + 0.78f, bottom + 0.86f, WOOD, faces);
            AddWood(x0, x1, -depth, depth, bottom, bottom + MUD_BOTTOM, WOOD, faces);
        }

        /// <summary>싸리를 엮은 판. 윗단에 길이가 다른 가지를 세운다</summary>
        private void AddBrush(float x0, float x1, float y, float depth, float bottom, float top)
        {
            const float STEP = 0.05f;       // 가지 묶음 하나의 폭 (m)
            float body = top - BRUSH_TIP;
            // 띠의 높이가 윗단에서 같은 거리에 오게 그림을 맞춘다. 사립문 옆의 울타리와 싸리울의 띠가 이어진다
            for (int side = -1; side <= 1; side += 2)
            {
                float front = y + side * depth * 0.5f;
                AddFace(P(x0, front, bottom), P(x1, front, bottom), P(x1, front, body), P(x0, front, body), WHITE, P(0.0f, side, 0.0f), P(-side, 0.0f, 0.0f), LAYER_BRUSH, 0.0f, top);
            }
            AddBox(x0, x1, y - depth * 0.5f, y + depth * 0.5f, bottom, body, WHITE, LAYER_BRUSH, _lod == 0 ? Faces.Ends | Faces.Top : Faces.Ends);
            if (_lod > 0)
            {
                AddPanel(x0, x1, y, body, top - BRUSH_TIP * 0.5f, WHITE, LAYER_BRUSH);
                return;
            }

            int count = (int)Math.Round((x1 - x0) / STEP);
            for (int i = 0; i < count; i++)
            {
                // 난수 대신 자리마다 정해진 값을 쓴다. 양 끝은 옆 울타리와 높이가 비슷하다
                float a = Mix(x0, x1, i / (float)count), b = Mix(x0, x1, (i + 1) / (float)count);
                float wave = (float)(Math.Sin(i * 2.4) * 0.5 + Math.Sin(i * 5.3 + 1.0) * 0.5);
                float tip = body + BRUSH_TIP * (0.6f + 0.4f * wave);
                float shift = y + depth * 0.45f * (i % 2 == 0 ? -1.0f : 1.0f);
                AddFace(P(a, shift, body), P(b, shift, body), P(Mix(a, b, 0.75f), shift, tip), P(Mix(a, b, 0.25f), shift, tip), WHITE, P(0.0f, -1.0f, 0.0f), AXIS_X, LAYER_BRUSH, 0.0f, 0.0f);
            }
        }
    }
}
using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 궁담. 아래는 큰 장대석, 위는 네모난 사고석에 흰 줄눈을 두르고 기와를 얹는다
    // 높이는 윗면이 0 이고 아래로 -Thickness 까지이다
    public sealed partial class KoreaPieceBuilder
    {
        private const float FENCE_STONE = 0.7f;        // 궁담 아래의 장대석 높이 (m)
        private const float FENCE_CAP = 0.62f;         // 궁담의 지붕의 높이 (m)
        private const float FENCE_BODY = 0.37f;        // 사고석 몸체의 두께의 절반 (m)
        private const float FENCE_EAVE = 0.74f;        // 가운데에서 담 지붕의 처마 끝까지 (m)

        /// <summary>궁담 한 칸</summary>
        private void BuildPalaceFence(PieceKind kind)
        {
            float half = kind.Width * 0.5f, depth = kind.Depth * 0.5f, bottom = -kind.Thickness;
            Faces faces = _lod < 2 ? Faces.Sides : Faces.Front | Faces.Back;

            AddBox(-half, half, -FENCE_BODY, FENCE_BODY, bottom + FENCE_STONE, -FENCE_CAP + 0.05f, WHITE, LAYER_PALACE_WALL, faces);
            AddBox(-half, half, -depth, depth, bottom, bottom + FENCE_STONE, WHITE, LAYER_STONE_BASE, _lod < 3 ? faces | Faces.Top : faces);
            if (_lod < 2) AddBox(-half, half, -depth, depth, -FENCE_CAP - 0.14f, -FENCE_CAP + 0.02f, CARVED_TINT, LAYER_STONE_BASE, Faces.Sides | Faces.Bottom);     // 지붕을 받치는 돌
            AddSmallRoof(half, FENCE_EAVE, -FENCE_CAP, 0.0f);
        }

        /// <summary>담이 꺾이는 곳의 기둥: 같은 돌로 네모나게 쌓고 사모지붕을 얹는다</summary>
        private void BuildPalaceFencePost(PieceKind kind)
        {
            const float SHEET = 0.08f;
            float half = kind.Width * 0.5f, bottom = -kind.Thickness, reach = half + 0.36f;
            float eave = -FENCE_CAP - 0.1f, peak = -0.1f;

            AddBox(-half + 0.06f, half - 0.06f, -half + 0.06f, half - 0.06f, bottom + FENCE_STONE, eave + 0.05f, WHITE, LAYER_PALACE_WALL, Faces.Sides);
            AddBox(-half, half, -half, half, bottom, bottom + FENCE_STONE + 0.01f, WHITE, LAYER_STONE_BASE, Faces.Sides | Faces.Top);
            if (_lod < 2) AddBox(-half, half, -half, half, eave - 0.14f, eave + 0.02f, CARVED_TINT, LAYER_STONE_BASE, Faces.Sides | Faces.Bottom);

            for (int k = 0; k < 4; k++)
            {
                double angle = Math.PI * 0.5 * k;
                float cos = (float)Math.Round(Math.Cos(angle)), sin = (float)Math.Round(Math.Sin(angle));
                Vertex3f outward = P(sin, -cos, 0.0f);      // 첫째 면은 -y 를 본다
                Vertex3f along = P(cos, sin, 0.0f);
                Vertex3f left = Add(Scale(outward, reach), Scale(along, -reach)), right = Add(Scale(outward, reach), Scale(along, reach));
                Vertex3f a = P(left.x, left.y, eave + SHEET), b = P(right.x, right.y, eave + SHEET), top = P(0.0f, 0.0f, peak);
                AddSheet(top, top, b, a, WHITE, LAYER_ROOF_TILE, AXIS_Z, Scale(outward, -1.0f));
                if (_lod < 3) AddSheet(a, b, P(b.x, b.y, eave), P(a.x, a.y, eave), WHITE, LAYER_RIDGE_TILE, outward, AXIS_Z);
                if (_lod == 0)
                {
                    for (float x = -reach + TILE_PITCH * 0.5f + 0.08f; x < reach; x += TILE_PITCH)
                    {
                        float t = 1.0f - Math.Abs(x) / reach;      // 추녀마루에서 처마까지의 비율
                        if (t < 0.15f) continue;
                        Vertex3f foot = Add(Add(Scale(outward, reach), Scale(along, x)), P(0.0f, 0.0f, eave + SHEET));
                        Vertex3f head = Add(Add(Scale(outward, reach * (1.0f - t)), Scale(along, x)), P(0.0f, 0.0f, eave + SHEET + (peak - eave - SHEET) * t));
                        AddTileRow(head, foot, along, 0.065f, 0.06f, x, 0.0f, false, true);
                    }
                }
                if (_lod < 2) AddTileRow(top, P(left.x * 0.98f, left.y * 0.98f, eave + SHEET), Normalize(P(-left.y, left.x, 0.0f)), 0.09f, 0.11f, 0.15f, 0.0f, true, true);     // 추녀마루
            }
            if (_lod < 2) AddSheet(P(-reach, -reach, eave), P(reach, -reach, eave), P(reach, reach, eave), P(-reach, reach, eave), Shade(WHITE, 0.6f), LAYER_PLASTER, P(0.0f, 0.0f, -1.0f), AXIS_Y);
            AddBox(-0.13f, 0.13f, -0.13f, 0.13f, peak - 0.12f, 0.0f, ORNAMENT, LAYER_RIDGE_TILE);
        }
    }
}

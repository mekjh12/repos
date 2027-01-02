using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 궁의 부재. 붉은 둥근 기둥, 겹겹이 짠 공포, 단청한 보, 붉은 틀의 벽과 문.
    // 높이는 윗면이 0 이고 아래로 -Thickness 까지이다. 공포는 가로 1.2 m 마다 한 벌이 온다
    public sealed partial class KoreaPieceBuilder
    {
        private const float PILLAR_FOOT = 0.25f;       // 궁기둥 밑동의 반지름 (m)
        private const float PILLAR_HEAD = 0.22f;       // 궁기둥 머리의 반지름 (m)
        private const float PILLAR_STONE = 0.24f;      // 주춧돌의 높이 (m)
        private const float BRACKET_TIER = 0.2f;       // 다포 한 단의 높이 (m)
        private const int BRACKET_TIERS = 3;           // 다포의 단 수
        private const float PALACE_STONE_DADO = 1.2f;  // 궁벽 아래의 돌 높이 (m)
        private const float PALACE_BEAM = 0.18f;       // 벽의 붉은 틀 너비 (m)

        private static readonly Vertex3f DADO_TINT = new Vertex3f(0.90f, 0.88f, 0.86f);      // 궁벽의 돌에 곱하는 색
        private static readonly Vertex3f BRACKET_UNDER = new Vertex3f(0.62f, 0.66f, 0.66f);  // 공포 사이의 벽. 공포보다 어둡게 들어가 보인다

        /// <summary>궁의 부재를 종류에 맞는 모양으로 만든다</summary>
        private void BuildPalace(PieceKind kind)
        {
            if (kind == KoreaPieces.PalaceColumn) BuildPalaceColumn(kind);
            else if (kind == KoreaPieces.PalaceColumnTop) BuildPalaceColumnTop(kind);
            else if (kind == KoreaPieces.BracketStrip) BuildBracketStrip(kind);
            else if (kind == KoreaPieces.BracketHead) BuildBracketHead(kind);
            else if (kind == KoreaPieces.IkgongStrip) BuildIkgongStrip(kind);
            else if (kind == KoreaPieces.PalaceWall) BuildPalaceWall(kind);
            else if (kind == KoreaPieces.PalaceLattice) BuildPalaceLattice(kind);
            else if (kind == KoreaPieces.PalaceDoor) BuildPalaceDoor(kind);
            else if (kind == KoreaPieces.PalaceTransom) BuildPalaceTransom(kind);
            else if (kind == KoreaPieces.PalaceGate) BuildPalaceGate(kind);
            else if (kind == PalaceTerracePieces.Terrace) BuildTerrace(kind);
            else if (kind == PalaceTerracePieces.RoughPaving) BuildRoughPaving(kind);
            else if (kind == PalaceTerracePieces.StoneRail) BuildStoneRail(kind);
            else if (kind == PalaceTerracePieces.RoyalStairs) BuildRoyalStairs(kind);
            else if (kind == PalaceTerracePieces.RankStone) BuildRankStone(kind);
            else if (kind == PalaceYardPieces.Fence) BuildPalaceFence(kind);
            else if (kind == PalaceYardPieces.FencePost) BuildPalaceFencePost(kind);
            else if (kind == PalaceFortPieces.Base) BuildFortBase(kind);
            else if (kind == PalaceFortPieces.Arch || kind == PalaceFortPieces.GreatArch) BuildFortArch(kind);
            else if (kind == PalaceFortPieces.Parapet) BuildParapet(kind);
            else if (kind == PalaceFortPieces.Stairs) BuildFortStairs(kind);
            else if (kind == PalaceGroundPieces.PackedYard) return;      // 땅속에 있어 보이지 않는다
            else if (PalaceInteriorPieces.IsInterior(kind)) BuildPalaceInterior(kind);
            else if (!TryBuildPalaceRoof(kind)) throw new ArgumentException("메시가 없는 궁의 부재입니다: " + kind.Name, nameof(kind));
        }

        /// <summary>궁기둥 밑토막: 네모 받침과 둥근 주춧돌 위에 위가 조금 가는 붉은 기둥</summary>
        private void BuildPalaceColumn(PieceKind kind)
        {
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                // 멀리서는 곧은 기둥과 네모난 주춧돌만 남긴다. 머리는 공포가 덮는다
                if (_lod == 2) AddBox(-0.32f, 0.32f, -0.32f, 0.32f, bottom, bottom + PILLAR_STONE, WHITE, LAYER_STONE_BASE, Faces.Sides | Faces.Top);
                AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_FOOT, bottom, PILLAR_HEAD, 0.0f }, WHITE, LAYER_RED_WOOD);
                return;
            }
            AddBox(-0.37f, 0.37f, -0.37f, 0.37f, bottom, bottom + 0.1f, WHITE, LAYER_STONE_BASE, _lod == 0 ? Faces.All : Faces.Sides);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.33f, bottom + 0.1f, 0.31f, bottom + 0.18f, 0.27f, bottom + PILLAR_STONE, 0.0f, bottom + PILLAR_STONE }, WHITE, LAYER_STONE_BASE);
            bottom += PILLAR_STONE;
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_FOOT, bottom, PILLAR_HEAD + 0.015f, bottom + 1.3f, PILLAR_HEAD, 0.0f, 0.0f, 0.0f }, WHITE, LAYER_RED_WOOD);
        }

        /// <summary>궁기둥 위토막: 붉은 기둥 위에 단청한 머리</summary>
        private void BuildPalaceColumnTop(PieceKind kind)
        {
            const float BAND = 0.42f;       // 단청한 머리의 높이 (m)
            float bottom = -kind.Thickness;

            if (_lod == 3)
            {
                AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_HEAD, bottom, PILLAR_HEAD, 0.0f }, WHITE, LAYER_RED_WOOD);
                return;
            }
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_HEAD, bottom, PILLAR_HEAD, -BAND }, WHITE, LAYER_RED_WOOD);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { PILLAR_HEAD + 0.006f, -BAND, PILLAR_HEAD + 0.006f, 0.0f, 0.0f, 0.0f }, WHITE, LAYER_DANCHEONG);
        }

        /// <summary>다포 띠: 창방, 평방, 공포 한 벌과 양 끝의 반 벌, 도리</summary>
        private void BuildBracketStrip(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            float plate = bottom + 0.42f;       // 평방의 윗면
            float girder = -0.2f;               // 도리의 밑면

            if (_lod >= 2)
            {
                AddBox(-half, half, -0.16f, 0.16f, bottom, plate, WHITE, LAYER_DANCHEONG, Faces.Front | Faces.Back);
                AddBox(-half, half, -0.34f, 0.34f, plate, girder, WHITE, LAYER_BRACKET, Faces.Front | Faces.Back | Faces.Bottom);
                AddBox(-half, half, -0.48f, 0.48f, girder, 0.0f, WHITE, LAYER_DANCHEONG, Faces.Front | Faces.Back | Faces.Top | Faces.Bottom);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Bottom;
            AddBox(-half, half, -0.12f, 0.12f, bottom, bottom + 0.3f, WHITE, LAYER_DANCHEONG, faces);          // 창방
            AddBox(-half, half, -0.2f, 0.2f, bottom + 0.3f, plate, WHITE, LAYER_DANCHEONG, faces);             // 평방
            AddBox(-half, half, -0.05f, 0.05f, plate, girder, BRACKET_UNDER, LAYER_BRACKET, Faces.Front | Faces.Back);    // 공포 사이의 벽

            AddBracketSet(0.0f, -half, half, plate);
            AddBracketSet(-half, -half, half, plate);
            AddBracketSet(half, -half, half, plate);

            AddBox(-half, half, -0.12f, 0.12f, girder, 0.0f, WHITE, LAYER_DANCHEONG, faces);                   // 도리
            for (int side = -1; side <= 1; side += 2)
                AddBox(-half, half, side < 0 ? -0.5f : 0.36f, side < 0 ? -0.36f : 0.5f, girder - 0.01f, -0.04f, WHITE, LAYER_DANCHEONG, faces);    // 밖으로 내민 도리
        }

        /// <summary>
        /// 다포 한 벌. 위로 갈수록 앞뒤와 옆으로 넓어지는 세 단이다. [x0, x1] 을 벗어나는 쪽은 자른다 (띠의 끝에서는 반 벌)
        /// </summary>
        /// <param name="center">공포 한 벌의 가운데 (m)</param>
        /// <param name="plate">평방의 윗면 높이</param>
        private void AddBracketSet(float center, float x0, float x1, float plate)
        {
            AddClipped(center, 0.17f, x0, x1, 0.17f, plate, plate + 0.08f);     // 주두
            for (int i = 0; i < BRACKET_TIERS; i++)
            {
                float z = plate + 0.06f + i * (BRACKET_TIER - 0.015f);
                float reach = 0.24f + i * 0.11f;       // 앞뒤로 내민 길이
                float arm = 0.2f + i * 0.1f;           // 옆으로 뻗은 길이
                AddClipped(center, 0.055f, x0, x1, reach, z, z + 0.11f);                   // 살미 (앞뒤)
                AddClipped(center, arm, x0, x1, 0.07f, z + 0.015f, z + 0.105f);            // 첨차 (옆)
                if (_lod > 0) continue;

                for (int side = -1; side <= 1; side += 2)
                {
                    AddClipped(center + side * (arm - 0.045f), 0.05f, x0, x1, 0.085f, z + 0.1f, z + 0.185f);       // 첨차 끝의 소로
                    AddBox(Math.Max(x0, center - 0.07f), Math.Min(x1, center + 0.07f), side < 0 ? -reach : reach - 0.1f, side < 0 ? -reach + 0.1f : reach,
                        z + 0.1f, z + 0.185f, WHITE, LAYER_BRACKET);                                               // 살미 끝의 소로
                }
            }
        }

        /// <summary>가로를 [x0, x1] 로 자른 공포의 나무토막. 남는 것이 없으면 만들지 않는다</summary>
        private void AddClipped(float center, float halfX, float x0, float x1, float halfY, float z0, float z1)
        {
            float a = Math.Max(x0, center - halfX), b = Math.Min(x1, center + halfX);
            if (b - a < 0.005f) return;
            AddBox(a, b, -halfY, halfY, z0, z1, WHITE, LAYER_BRACKET);
        }

        /// <summary>다포 귀: 기둥머리에서 네 방향으로 뻗는 공포. 띠의 반 벌을 덮도록 조금 크다</summary>
        private void BuildBracketHead(PieceKind kind)
        {
            float bottom = -kind.Thickness;
            float plate = bottom + 0.42f;
            float girder = -0.2f;

            if (_lod >= 2)
            {
                AddBox(-0.24f, 0.24f, -0.24f, 0.24f, bottom, plate, WHITE, LAYER_DANCHEONG, Faces.Sides);
                AddBox(-0.44f, 0.44f, -0.44f, 0.44f, plate, girder, WHITE, LAYER_BRACKET, Faces.Sides | Faces.Bottom);
                AddBox(-0.5f, 0.5f, -0.5f, 0.5f, girder, 0.005f, WHITE, LAYER_DANCHEONG, Faces.Sides | Faces.Top);
                return;
            }
            AddBox(-0.23f, 0.23f, -0.23f, 0.23f, bottom, plate, WHITE, LAYER_DANCHEONG, _lod == 0 ? Faces.All : Faces.Sides | Faces.Bottom);
            AddBox(-0.2f, 0.2f, -0.2f, 0.2f, plate, plate + 0.08f, WHITE, LAYER_BRACKET);      // 주두
            for (int i = 0; i < BRACKET_TIERS; i++)
            {
                float z = plate + 0.06f + i * (BRACKET_TIER - 0.015f);
                float reach = 0.28f + i * 0.11f;
                AddBox(-reach, reach, -0.075f, 0.075f, z, z + 0.112f, WHITE, LAYER_BRACKET);
                AddBox(-0.075f, 0.075f, -reach, reach, z + 0.002f, z + 0.11f, WHITE, LAYER_BRACKET);
                if (_lod > 0) continue;

                float corner = reach * 0.72f;
                for (int side = -1; side <= 1; side += 2)
                {
                    AddBox(side * reach - 0.055f, side * reach + 0.055f, -0.09f, 0.09f, z + 0.1f, z + 0.187f, WHITE, LAYER_BRACKET);
                    AddBox(-0.09f, 0.09f, side * reach - 0.055f, side * reach + 0.055f, z + 0.101f, z + 0.186f, WHITE, LAYER_BRACKET);
                    for (int other = -1; other <= 1; other += 2)
                        AddBox(side * corner - 0.06f, side * corner + 0.06f, other * corner - 0.06f, other * corner + 0.06f,
                            z + 0.02f, z + 0.13f, WHITE, LAYER_BRACKET);                       // 귀로 뻗는 토막
                }
            }
            AddBox(-0.51f, 0.51f, -0.14f, 0.14f, girder - 0.005f, 0.004f, WHITE, LAYER_DANCHEONG);
            AddBox(-0.14f, 0.14f, -0.51f, 0.51f, girder - 0.007f, 0.006f, WHITE, LAYER_DANCHEONG);
        }

        /// <summary>익공 띠: 창방, 화반, 끝이 새 혀처럼 나온 익공, 도리</summary>
        private void BuildIkgongStrip(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddBox(-half, half, -0.13f, 0.13f, bottom, -0.16f, WHITE, LAYER_DANCHEONG, Faces.Front | Faces.Back | Faces.Bottom);
                AddBox(-half, half, -0.16f, 0.16f, -0.16f, 0.0f, WHITE, LAYER_DANCHEONG, Faces.Front | Faces.Back | Faces.Top);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Bottom;
            AddBox(-half, half, -0.11f, 0.11f, bottom, bottom + 0.26f, WHITE, LAYER_DANCHEONG, faces);          // 창방
            AddBox(-half, half, -0.04f, 0.04f, bottom + 0.26f, -0.16f, BRACKET_UNDER, LAYER_BRACKET, Faces.Front | Faces.Back);
            AddBox(-half, half, -0.15f, 0.15f, -0.16f, 0.0f, WHITE, LAYER_DANCHEONG, faces);                    // 도리
            AddBox(-0.16f, 0.16f, -0.08f, 0.08f, bottom + 0.26f, -0.16f, WHITE, LAYER_BRACKET);                 // 화반
            for (int end = -1; end <= 1; end += 2)
            {
                float x = end * half;
                float x0 = end < 0 ? x : x - 0.1f, x1 = end < 0 ? x + 0.1f : x;
                AddBox(x0, x1, -0.3f, 0.3f, bottom + 0.22f, bottom + 0.34f, WHITE, LAYER_BRACKET);
                AddBox(x0, x1, -0.38f, 0.38f, bottom + 0.34f, -0.17f, WHITE, LAYER_BRACKET);
            }
        }

        /// <summary>붉게 칠한 긴 나무 상자. 긴 쪽으로 결이 간다</summary>
        private void AddRed(float x0, float x1, float y0, float y1, float z0, float z1, Faces faces = Faces.All)
        {
            float x = x1 - x0, y = y1 - y0, z = z1 - z0;
            Vertex3f grain = x >= y && x >= z ? AXIS_X : (y >= z ? AXIS_Y : AXIS_Z);
            AddBox(x0, x1, y0, y1, z0, z1, WHITE, LAYER_RED_WOOD, faces, grain, 0.61f * _woodCount++);
        }

        /// <summary>벽 둘레의 붉은 틀: 상방, 하방, 양 끝의 벽선</summary>
        private void AddPalaceFrame(float half, float depth, float bottom, Faces faces)
        {
            AddRed(-half, half, -depth, depth, -PALACE_BEAM, 0.0f, faces);
            AddRed(-half, half, -depth * 1.02f, depth * 1.02f, bottom, bottom + PALACE_BEAM, faces);
            for (int side = -1; side <= 1; side += 2)
                AddRed(side < 0 ? -half : half - 0.09f, side < 0 ? -half + 0.09f : half, -depth * 0.9f, depth * 0.9f,
                    bottom + PALACE_BEAM, -PALACE_BEAM, faces);
        }

        /// <summary>궁벽: 아래는 돌, 가운데 붉은 띠, 위는 회벽</summary>
        private void BuildPalaceWall(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float dado = bottom + PALACE_STONE_DADO;

            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, dado, DADO_TINT, LAYER_STONE_BASE);
                AddPanel(-half, half, 0.0f, dado, -PALACE_BEAM, WHITE, LAYER_PLASTER);
                AddPanel(-half, half, 0.0f, -PALACE_BEAM, 0.0f, WHITE, LAYER_RED_WOOD);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddBox(-half, half, -depth * 0.75f, depth * 0.75f, bottom, dado, DADO_TINT, LAYER_STONE_BASE, faces);
            AddBox(-half, half, -depth * 0.45f, depth * 0.45f, dado, 0.0f, WHITE, LAYER_PLASTER, faces);
            AddPalaceFrame(half, depth, bottom, faces);
            AddRed(-half, half, -depth * 0.95f, depth * 0.95f, dado, dado + 0.14f, faces);
        }

        /// <summary>궁창호: 붉은 머름 위에 빗살창 두 짝</summary>
        private void BuildPalaceLattice(PieceKind kind)
        {
            const float SILL = 0.75f;       // 머름의 높이 (m)
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, bottom + SILL, WHITE, LAYER_RED_WOOD);
                AddPanel(-half, half, 0.0f, bottom + SILL, -PALACE_BEAM, WHITE, LAYER_LATTICE);
                AddPanel(-half, half, 0.0f, -PALACE_BEAM, 0.0f, WHITE, LAYER_RED_WOOD);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddRed(-half, half, -depth * 0.5f, depth * 0.5f, bottom, bottom + SILL, faces);                             // 머름
            AddRed(-half, half, -depth * 0.9f, depth * 0.9f, bottom + SILL, bottom + SILL + 0.1f, faces);
            AddBox(-half, half, -0.02f, 0.02f, bottom + SILL, -PALACE_BEAM, WHITE, LAYER_LATTICE, faces);                // 창
            AddPalaceFrame(half, depth, bottom, faces);
            AddRed(-0.06f, 0.06f, -depth * 0.8f, depth * 0.8f, bottom + SILL, -PALACE_BEAM, faces);                     // 가운데 선
        }

        /// <summary>교창: 붉은 틀 안의 낮은 빛창 두 칸</summary>
        private void BuildPalaceTransom(PieceKind kind)
        {
            const float BOARD = 0.4f;       // 창 아래와 위의 널 높이 (m)
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, bottom + BOARD, WHITE, LAYER_RED_WOOD);
                AddPanel(-half, half, 0.0f, bottom + BOARD, -BOARD, WHITE, LAYER_LATTICE);
                AddPanel(-half, half, 0.0f, -BOARD, 0.0f, WHITE, LAYER_RED_WOOD);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddRed(-half, half, -depth * 0.5f, depth * 0.5f, bottom, bottom + BOARD, faces);
            AddRed(-half, half, -depth * 0.5f, depth * 0.5f, -BOARD, 0.0f, faces);
            AddBox(-half, half, -0.02f, 0.02f, bottom + BOARD, -BOARD, WHITE, LAYER_LATTICE, faces);
            AddPalaceFrame(half, depth, bottom, faces);
            AddRed(-0.06f, 0.06f, -depth * 0.8f, depth * 0.8f, bottom + PALACE_BEAM, -PALACE_BEAM, faces);
        }

        /// <summary>사분합문: 네 짝 가운데 양옆 두 짝은 붙박이, 가운데 두 짝은 밖(-y)으로 열린다</summary>
        private void BuildPalaceDoor(PieceKind kind)
        {
            const float GAP = 0.02f;        // 문짝 아래의 틈 (m)
            const float TOP_GAP = 0.004f;   // 문짝 위의 틈 (m). 넓으면 뒤가 비쳐 흰 줄이 보인다
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float lintel = kind.LintelHeight;
            float front = -depth;
            Faces faces = _lod == 0 ? Faces.All : _lod == 1 ? Faces.Front | Faces.Back | Faces.Bottom : Faces.Front | Faces.Back;

            AddRed(-half, half, -depth, depth, -lintel, 0.0f, faces | Faces.Bottom);
            for (int side = -1; side <= 1; side += 2)
            {
                AddRed(side < 0 ? -half : half - 0.09f, side < 0 ? -half + 0.09f : half, -depth * 0.9f, depth * 0.9f, bottom, -lintel, faces);
                AddRed(side < 0 ? -open - 0.07f : open, side < 0 ? -open : open + 0.07f, -depth * 0.95f, depth * 0.95f, bottom, -lintel, faces);
                AddPalaceLeaf(side < 0 ? -half + 0.09f : open + 0.07f, side < 0 ? -open - 0.07f : half - 0.09f, 0.0f, bottom, -lintel);     // 붙박이

                float gap = _lod >= 2 ? 0.0f : 0.004f;
                _hinge = P(side * open, front - 0.015f, side * SWING_OUT);
                AddPalaceLeaf(side < 0 ? -open + gap : gap, side < 0 ? -gap : open - gap, front + 0.04f, bottom + GAP, -lintel - TOP_GAP);
                _hinge = P(0.0f, 0.0f, 0.0f);
            }
        }

        /// <summary>분합문 한 짝: 아래는 궁판, 위는 빗살</summary>
        /// <param name="y">문짝 가운데의 앞뒤 자리</param>
        private void AddPalaceLeaf(float x0, float x1, float y, float z0, float z1)
        {
            const float PANEL = 0.7f;       // 궁판의 높이 (m)
            const float FRAME = 0.07f;      // 문틀의 너비 (m)
            const float THICK = 0.03f;      // 문틀 두께의 절반 (m)

            if (_lod >= 2)
            {
                AddPanel(x0, x1, y, z0, z0 + PANEL, WHITE, LAYER_RED_WOOD);
                AddPanel(x0, x1, y, z0 + PANEL, z1, WHITE, LAYER_LATTICE);
                return;
            }
            AddBox(x0, x1, y - 0.014f, y + 0.014f, z0 + PANEL, z1, WHITE, LAYER_LATTICE, Faces.Front | Faces.Back);
            AddRed(x0, x1, y - 0.02f, y + 0.02f, z0, z0 + PANEL);
            AddRed(x0, x0 + FRAME, y - THICK, y + THICK, z0, z1);
            AddRed(x1 - FRAME, x1, y - THICK, y + THICK, z0, z1);
            AddRed(x0 + FRAME, x1 - FRAME, y - THICK, y + THICK, z1 - FRAME, z1);
            AddRed(x0 + FRAME, x1 - FRAME, y - THICK, y + THICK, z0 + PANEL - FRAME * 0.5f, z0 + PANEL + FRAME * 0.5f);
            if (_lod == 0) AddRed(x0 + FRAME, x1 - FRAME, y - THICK, y + THICK, z0 + FRAME, z0 + FRAME * 2.0f);
        }

        /// <summary>궁판문: 양옆은 붉은 널벽, 가운데 두 짝은 안(+y)으로 열리는 붉은 널문, 위는 홍살</summary>
        private void BuildPalaceGate(PieceKind kind)
        {
            const float BAR_GAP = 0.2f;     // 홍살 사이의 간격 (m)
            const float LEAF = 0.07f;       // 문짝의 두께 (m)
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float lintel = -kind.LintelHeight;      // 문 위 인방의 밑면
            Faces faces = _lod == 0 ? Faces.All : Faces.Sides | Faces.Bottom;

            AddRed(-half, half, -depth, depth, lintel, lintel + 0.18f, faces);
            AddRed(-half, half, -depth * 0.7f, depth * 0.7f, -0.12f, 0.0f, faces);
            int bars = (int)Math.Round(kind.Width / BAR_GAP);
            for (int i = 0; i <= bars && _lod < 2; i++)
            {
                float x = Math.Max(-half + 0.02f, Math.Min(half - 0.02f, -half + i * BAR_GAP));
                AddRed(x - 0.02f, x + 0.02f, -0.02f, 0.02f, lintel + 0.18f, -0.12f, Faces.Sides);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half : open;
                float x1 = side < 0 ? -open : half;
                AddRed(x0 + 0.03f, x1 - 0.03f, -depth * 0.3f, depth * 0.3f, bottom, lintel, faces);
                AddRed(side < 0 ? -open - 0.16f : open, side < 0 ? -open : open + 0.16f, -depth, depth, bottom, lintel, faces);
                AddRed(side < 0 ? -half : half - 0.12f, side < 0 ? -half + 0.12f : half, -depth * 0.95f, depth * 0.95f, bottom, lintel, faces);

                float gap = _lod >= 2 ? 0.0f : 0.005f;
                float a = side < 0 ? -open + gap : gap, b = side < 0 ? -gap : open - gap;
                _hinge = P(side * open, depth, -side * SWING_IN);
                if (_lod >= 2)
                {
                    AddPanel(a, b, depth - LEAF * 0.5f, bottom + 0.04f, lintel, WHITE, LAYER_RED_WOOD);
                }
                else
                {
                    AddBox(a, b, depth - LEAF, depth, bottom + 0.04f, lintel - 0.005f, WHITE, LAYER_RED_WOOD, Faces.All, AXIS_Z, side * 0.4f);
                    for (int k = 0; k < 3 && _lod == 0; k++)
                    {
                        float z = bottom + 0.4f + k * 0.65f;
                        AddBox(a + 0.03f, b - 0.03f, depth - LEAF * 1.4f, depth + LEAF * 0.4f, z - 0.05f, z + 0.05f, DADO_TINT, LAYER_RIDGE_TILE);     // 쇠 띠장
                    }
                }
                _hinge = P(0.0f, 0.0f, 0.0f);
            }
        }
    }
}

using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;

namespace csgl3d
{
    // 궁 한 번에 짓기의 폼 쪽 연결. 배치와 땅의 높이는 KoreaVillage/Palace 의 PalaceMaker 가, 자리 찾기는 PalaceSiteFinder 가 한다
    // 핫바 4 궁궐의 둘째 쪽에서 궁 세우기를 고른다
    //   캐릭터 앞에 궁문이, 그 뒤로 궁이 놓인다 (110 x 278 m). Ctrl + 휠 = 방향, 왼쪽 클릭 = 짓기
    //   놓을 수 없는 곳에서 클릭하면 둘레에서 좋은 자리를 찾아 보여 준다. 다시 클릭하면 그 자리에 짓고, Ctrl + 휠을 돌리면 그만둔다
    //   Shift + 클릭 = 바깥 궁담이나 궁문을 겨눠 안의 것까지 모두 지우기. 고른 땅과 심은 나무는 남는다
    //   하늘색 줄 = 놓일 자리와 고를 땅, 빨강 = 놓을 수 없음, 노랑 = 지울 것
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float PALACE_FRONT = 14.0f;           // 캐릭터에서 궁문의 가운데까지의 거리 (m)
        private const float PALACE_REMOVE_REACH = 200.0f;   // 지울 궁을 겨눌 수 있는 거리 (m)
        private const float PALACE_GROUND_REACH = 600.0f;   // 길과 물을 읽어 두는 거리 (m). 자리를 찾는 범위보다 커야 한다
        private const float PALACE_WATER_GAP = 8.0f;        // 물가에서 떨어져 있을 거리 (m)
        private const float PALACE_WAY_GAP = 2.0f;          // 길 가장자리에서 떨어져 있을 거리 (m)
        private const int PALACE_PREVIEW_MS = 300;          // 놓일 자리를 다시 재는 간격 (ms)
        private const int PALACE_YAW_STEP = 15;             // 휠 한 칸에 돌리는 각도 (도)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private PalaceMaker _palaceMaker;                               // 궁 짜기
        private PalaceSiteFinder _palaceSiteFinder;                     // 좋은 자리 찾기
        private VillageGround _palaceGround;                            // 길과 물까지의 거리. 도구를 쓰는 동안만 읽어 둔다
        private readonly List<Piece> _palacePieces = new List<Piece>(); // 짠 조각이나 겨눈 궁의 조각
        private PalaceSite _palaceSite;                                 // 놓일 자리 (null = 아직 재지 않음)
        private bool _isPalaceSiteFound;                                // 찾아낸 자리인가. 캐릭터를 따라다니지 않는다
        private bool _isPalaceToolUsed;                                 // 궁 도구를 쓰면서 길과 물의 그림을 읽어 두었는가
        private int _palaceSiteTick;                                    // 자리를 잰 때 (Environment.TickCount)
        private int _palaceYawDegree;                                   // 보는 방향에서 더 돌린 각도 (도)
        private Piece _palaceRemoveTarget;                              // 지우려고 겨눈 조각. 바뀔 때만 궁을 다시 모은다

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>궁 도구를 준비한다. 회랑과 지붕의 도구, 논밭을 만든 뒤에 부른다.</summary>
        private void InitPalace(Func<float, float, float?> zoneHeight)
        {
            _palaceGround = new VillageGround(_terrainStreamer, _structureStreamer.IsLoaded, IsAwayFromRampart);
            _palaceMaker = new PalaceMaker(_structures, _palaceRoofPlanner, _palaceYardPlanner, zoneHeight, GetPalaceBlock);
            _palaceSiteFinder = new PalaceSiteFinder(_structures, _palaceMaker, zoneHeight, GetPalaceBlock);
        }

        private bool IsPalaceSelected()
        {
            return GetSelectedItem() == ITEM_PALACE;
        }

        /// <summary>그 자리에 궁을 놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        private string GetPalaceBlock(double worldX, double worldY)
        {
            if (_palaceGround.GetWaterDistance(worldX, worldY) < PALACE_WATER_GAP) return "물이 있음";
            if (_palaceGround.GetWayDistance(worldX, worldY) < PALACE_WAY_GAP) return "길이 지나감";
            if (!IsAwayFromRampart(worldX, worldY)) return "성벽이 있음";
            return _farms.IsReserved(worldX, worldY, 1.0f) ? "논밭이 있음" : null;
        }

        /// <summary>궁의 방향을 휠 칸 수만큼 돌린다. 찾아낸 자리를 보고 있으면 그만둔다.</summary>
        private void TurnPalace(int notches)
        {
            if (_isPalaceSiteFound) _isPalaceSiteFound = false;
            else _palaceYawDegree = (_palaceYawDegree + notches * PALACE_YAW_STEP) % 360;
            _palaceSite = null;
        }

        /// <summary>궁 도구를 내려놓았으면 읽어 둔 것을 버린다. 매 프레임 부른다.</summary>
        private void ReleasePalaceTool()
        {
            if (!_isPalaceToolUsed || IsPalaceSelected() || IsRampartSelected() || IsCityRunning()) return;

            _isPalaceToolUsed = false;
            _isPalaceSiteFound = false;
            _palaceSite = null;
            _palaceRemoveTarget = null;
            _palacePieces.Clear();
            _palaceGround.Release();
        }

        /// <summary>궁이 놓일 자리를 보여 주고 짓기 요청을 처리한다.</summary>
        private void UpdatePalacePlacing(Camera camera, bool isRequested)
        {
            _isPalaceToolUsed = true;
            _palaceRemoveTarget = null;
            Vertex3f origin = GetAimOrigin(camera);
            if (!_palaceGround.Prepare(origin.x, origin.y, PALACE_GROUND_REACH))
            {
                _hudGroup.SetText("culled", "궁: 길과 물을 읽는 중");
                return;
            }

            bool isOld = unchecked(Environment.TickCount - _palaceSiteTick) > PALACE_PREVIEW_MS;
            if (_palaceSite == null || (!_isPalaceSiteFound && (isOld || isRequested))) AimPalace(camera, origin);

            string problem = _palaceSite.Problem;
            ShowPalaceSite(_palaceSite, problem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR);
            if (!isRequested)
            {
                _hudGroup.SetText("culled", GetPalaceText(origin));
                return;
            }

            if (problem == null) BuildPalace(_palaceSite);
            else FindPalaceSite(origin);
        }

        /// <summary>캐릭터 앞의 자리를 잰다.</summary>
        private void AimPalace(Camera camera, Vertex3f origin)
        {
            GetHorizontalForward(camera, out float dirX, out float dirY);
            double step = PALACE_YAW_STEP * Math.PI / 180.0;
            double forward = Math.Round(Math.Atan2(dirY, dirX) / step) * step;      // 보는 쪽에 궁이 놓인다
            float yaw = (float)Math.IEEERemainder(forward - Math.PI * 0.5 + _palaceYawDegree * Math.PI / 180.0, Math.PI * 2.0);
            _palaceSite = _palaceMaker.Survey(origin.x + dirX * PALACE_FRONT, origin.y + dirY * PALACE_FRONT, yaw);
            _palaceSiteTick = Environment.TickCount;
        }

        /// <summary>둘레에서 좋은 자리를 찾아 그 자리를 보인다.</summary>
        private void FindPalaceSite(Vertex3f origin)
        {
            PalaceSite found = _palaceSiteFinder.Find(origin.x, origin.y);
            if (found == null)
            {
                _hudGroup.SetText("culled", $"궁: 여기는 {_palaceSite.Problem}. 둘레 {PalaceSiteFinder.REACH:F0} m 안에도 좋은 자리가 없음. 더 평평한 곳으로 간다");
                return;
            }
            _palaceSite = found;
            _isPalaceSiteFound = true;
            _hudGroup.SetText("culled", GetPalaceText(origin));
        }

        /// <summary>땅을 고르고 궁을 짓는다.</summary>
        private void BuildPalace(PalaceSite site)
        {
            string problem = TryBuildPalace(site, out string result);
            if (problem != null)
            {
                _hudGroup.SetText("culled", $"궁: 지을 수 없음. {problem}");
                return;
            }
            _hudGroup.SetText("culled", $"{result} (Shift + 클릭 = 지우기)");
            _palaceSite = null;
            _isPalaceSiteFound = false;
        }

        /// <summary>땅을 고르고 궁을 놓는다. 놓지 못했으면 그 까닭</summary>
        /// <param name="result">지은 것을 알리는 글</param>
        private string TryBuildPalace(PalaceSite site, out string result)
        {
            result = null;
            string problem = _palaceMaker.Build(site, _palacePieces) ?? _palaceYardPlanner.FindConflict(_palacePieces);
            if (problem == null && !_palacePieces.TrueForAll(piece => _structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY))) problem = "둘레를 불러오는 중";
            int felled = 0;
            for (int i = 0; i < site.Sections.Length && problem == null; i++)
            {
                TerrainPad pad = PalaceMaker.GetPad(site, site.Sections[i]);
                if (!IsPadStructuresLoaded(pad) || !TryApplyPad(pad)) problem = "지형을 읽는 중";
                else felled += _terrainStreamer.NearTreeStreamer?.FellInside(new GroundRect
                {
                    X = pad.X, Y = pad.Y, Cos = (float)Math.Cos(site.Wall.Yaw), Sin = (float)Math.Sin(site.Wall.Yaw), HalfX = pad.HalfX, HalfY = pad.HalfY
                }) ?? 0;
            }
            // 고른 땅에 맞춰 다시 짠다 (담의 높이와 기초의 깊이)
            problem = problem ?? _palaceMaker.Build(site, _palacePieces);
            if (problem != null)
            {
                _palacePieces.Clear();
                return problem;
            }

            foreach (Piece piece in _palacePieces) _structures.Add(piece);
            int planted = _terrainStreamer.NearTreeStreamer?.PlantGenerated(_palaceMaker.Trees) ?? 0;
            result = $"궁을 지음. 조각 {_palacePieces.Count}개, 나무 {felled}그루 베고 {planted}그루 심음";
            _palacePieces.Clear();
            return null;
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 궁을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdatePalaceRemoving(Camera camera, bool isRequested)
        {
            _isPalaceToolUsed = true;
            _palaceSite = null;
            _isPalaceSiteFound = false;
            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, PALACE_REMOVE_REACH, out _);
            if (target == null || target != _palaceRemoveTarget || isRequested) _palaceMaker.CollectInside(target, _palacePieces);
            _palaceRemoveTarget = target;

            if (!isRequested)
            {
                foreach (Piece piece in _palacePieces)
                    if (piece.Kind == PalaceRoofPieces.Ridge || piece.Kind == PalaceYardPieces.Fence || piece.Kind == PalaceFortPieces.Parapet) AddRidgeMarker(piece, PAD_COLOR_RESTORE);
                _hudGroup.SetText("culled", _palacePieces.Count > 0 ? $"궁: 노란 줄 안의 것을 모두 지움 (조각 {_palacePieces.Count}개)" : "궁: 지울 궁의 바깥 궁담이나 궁문을 겨눈다");
                return;
            }
            foreach (Piece piece in _palacePieces) _structures.Remove(piece);
            _hudGroup.SetText("culled", _palacePieces.Count > 0 ? $"궁 지움 (조각 {_palacePieces.Count}개). 고른 땅과 심은 나무는 남는다" : "궁: 지울 궁의 바깥 궁담이나 궁문을 겨눈다");
            _palacePieces.Clear();
            _palaceRemoveTarget = null;
        }

        /// <summary>놓일 자리를 알리는 글</summary>
        private string GetPalaceText(Vertex3f origin)
        {
            PalaceSite site = _palaceSite;
            string size = $"궁 {site.Wall.Width:F0} x {site.Wall.Depth:F0} m";
            if (site.Problem != null) return $"{size}: 놓을 수 없음. {site.Problem}. 클릭 = 좋은 자리 찾기";

            float cut = 0.0f, fill = 0.0f;
            foreach (PalaceSection section in site.Sections)
            {
                cut = Math.Max(cut, section.Cut);
                fill = Math.Max(fill, section.Fill);
            }
            string work = $"깎기 {cut:F1} m, 돋우기 {fill:F1} m";
            if (!_isPalaceSiteFound) return $"{size}: {work}. 클릭 = 짓기, Ctrl + 휠 = 방향";

            Vertex3f center = site.GetCenter();
            float dx = center.x - origin.x, dy = center.y - origin.y;
            return $"{size}: {GetCompassName(Math.Atan2(dy, dx) * 180.0 / Math.PI)}쪽 {Math.Sqrt(dx * dx + dy * dy):F0} m 에서 자리를 찾음. {work}. 클릭 = 짓기, Ctrl + 휠 = 그만두기";
        }

        /// <summary>바깥 궁담과 궁문, 고를 땅을 줄로 보인다.</summary>
        private void ShowPalaceSite(PalaceSite site, Vertex3f color)
        {
            AddPalaceYardLines(site.Wall, color);
            if (site.Sections == null) return;
            foreach (PalaceSection section in site.Sections) AddPadLines(PalaceMaker.GetPad(site, section), color);
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>동쪽(+X)에서 반시계로 잰 각도(도)가 가리키는 방위의 이름</summary>
        private static string GetCompassName(double angle)
        {
            string[] names = { "북", "북동", "동", "남동", "남", "남서", "서", "북서" };
            return names[(int)Math.Round(ToCompass(angle) / 45.0f) % names.Length];
        }
    }
}

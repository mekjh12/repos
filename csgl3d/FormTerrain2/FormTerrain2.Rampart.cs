using Common;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.IO;
using Terrain.Edit;

namespace csgl3d
{
    // 성벽 쌓기의 폼 쪽 연결. 높이 정하기와 모양, 충돌은 KoreaVillage/Rampart 가 한다
    // 핫바 ] 성곽에서 목책이나 도성 성벽을 고른다. 단계마다 아이템이 따로 있다 (RampartProfile)
    //   끊긴 끝에서 이어 그으면 고른 것과 상관없이 그 성벽의 단계를 따른다
    //   땅을 겨누고 클릭하면 점이 놓이고, 다음 점을 클릭할 때마다 그 사이에 성벽이 선다
    //   Ctrl + 휠 = 다음 점에 세울 것 (모퉁이, 치성, 계단, 성문), Ctrl + Shift + 휠 = 밖의 방향 뒤집기 (첫 구간을 놓기 전에만)
    //   첫 점을 클릭하면 닫히고, 마지막 점을 클릭하면 그만 긋는다. 끊긴 끝을 클릭하면 거기서 이어 긋는다
    //   Shift + 클릭 = 겨눈 구간 지우기. 성문은 구조물 조각이므로 남는다 (궁문 세우기의 Shift + 클릭으로 지운다)
    //   하늘색 줄 = 놓일 성벽. 높은 줄이 밖의 여장이다. 빨강 = 놓을 수 없음, 노랑 = 지울 것
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string RAMPART_SAVE_FOLDER = "ramparts";      // 성벽을 저장하는 폴더 (Saves/지형 이름 아래)
        private const string RAMPART_SAVE_FILE = "ramparts.txt";    // 그 폴더의 파일
        private const float RAMPART_REACH = 180.0f;                 // 땅이나 성벽을 겨눌 수 있는 거리 (m)
        private const float RAMPART_END_REACH = 5.0f;               // 겨눈 자리가 점에서 이 안이면 그 점을 고른 것으로 본다 (m)
        private const float RAMPART_WATER_GAP = 5.0f;               // 물가에서 떨어져 있을 거리 (m)
        private const float RAMPART_FARM_GAP = 3.0f;                // 논밭에서 떨어져 있을 거리 (m)
        private const float RAMPART_KEEP = 5.0f;                    // 집과 논밭, 궁을 성벽에서 띄우는 거리 (m)
        private const int RAMPART_PREVIEW_MS = 120;                 // 이어 볼 성벽을 다시 재는 간격 (ms)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private RampartField _ramparts;                                     // 놓인 성벽 (모양과 충돌)
        private RampartRenderer _rampartRenderer;                           // 성벽 그리기
        private RampartPlanner _rampartPlanner;                             // 성벽 놓기
        private RampartPointKind _rampartKind = RampartPointKind.Corner;    // 다음 점에 세울 것
        private bool _isRampartOuterLeft;                                   // 나아가는 방향의 왼쪽이 밖인가 (첫 구간을 놓기 전)
        private Rampart _rampartCurrent;                                    // 잇고 있는 성벽 (null = 없음)
        private int _rampartItem;                                           // 긋기 시작할 때 고른 아이템. 바꾸면 그만 긋는다
        private RampartPoint _rampartFirst;                                 // 첫 구간을 기다리는 첫 점 (null = 없음)
        private RampartDraft _rampartDraft;                                 // 이어 본 것 (null = 아직 재지 않음)
        private PalaceYardPlan _rampartGate;                                // 이어 본 것의 성문 (null = 성문이 아님)
        private TerrainPad _rampartPad;                                     // 성문을 세우기 전에 고를 땅
        private int _rampartTick;                                           // 이어 본 때 (Environment.TickCount)
        private readonly List<Piece> _rampartPieces = new List<Piece>();    // 성문의 조각이나 치울 바위 (재사용)
        private readonly List<GroundRect> _rampartCover = new List<GroundRect>();       // 성벽이 덮는 자리 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>성벽을 읽고 도구를 준비한다. 구조물 렌더러와 논밭을 만든 뒤에 부른다.</summary>
        private void InitRamparts(Func<float, float, float?> zoneHeight)
        {
            _ramparts = new RampartField(new RampartStore(Path.Combine(GetSaveFolder(RAMPART_SAVE_FOLDER), RAMPART_SAVE_FILE)));
            _rampartRenderer = new RampartRenderer(StrRes.PROJECT_PATH, _ramparts, _structureGround, _structureRenderer, _structures.ZoneSize);
            _rampartPlanner = new RampartPlanner(_ramparts, _structures, zoneHeight, GetRampartBlock);
            _hiZ.AttachRenderer(_rampartRenderer);
            _worldVillages.Ramparts = _ramparts;
            _farmMaker.Ramparts = _ramparts;
        }

        private bool IsRampartSelected()
        {
            int item = GetSelectedItem();
            return item == ITEM_RAMPART || item == ITEM_PALISADE;
        }

        /// <summary>긋는 성벽의 단계. 잇는 성벽이 있으면 그것을 따른다</summary>
        private RampartProfile GetRampartProfile()
        {
            return _rampartCurrent?.Profile ?? (GetSelectedItem() == ITEM_PALISADE ? RampartProfile.Palisade : RampartProfile.Capital);
        }

        /// <summary>그 자리에 성벽을 놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        private string GetRampartBlock(double worldX, double worldY)
        {
            if (_palaceGround.GetWaterDistance(worldX, worldY) < RAMPART_WATER_GAP) return "물이 있음";
            return _farms.IsReserved(worldX, worldY, RAMPART_FARM_GAP) ? "논밭이 있음" : null;
        }

        /// <summary>그 자리가 성벽에서 떨어져 있는가. 집과 논밭을 놓을 때 본다</summary>
        private bool IsAwayFromRampart(double worldX, double worldY)
        {
            return _ramparts == null || !_ramparts.IsNearKeep(worldX, worldY, RAMPART_KEEP);
        }

        /// <summary>다음 점에 세울 것이나 밖의 방향을 바꾼다.</summary>
        private void ChangeRampart(int notches, bool isSide)
        {
            _rampartDraft = null;
            if (!isSide)
            {
                if (!GetRampartProfile().HasBastion)
                {
                    // 치성과 계단이 없는 단계는 모퉁이와 성문만 오간다
                    if (notches % 2 != 0) _rampartKind = _rampartKind == RampartPointKind.Gate ? RampartPointKind.Corner : RampartPointKind.Gate;
                    return;
                }
                _rampartKind = (RampartPointKind)((((int)_rampartKind + notches) % 4 + 4) % 4);
                return;
            }
            if (_rampartCurrent == null && notches % 2 != 0) _isRampartOuterLeft = !_isRampartOuterLeft;
        }

        /// <summary>성벽 도구를 내려놓았으면 긋던 것을 끝낸다. 매 프레임 부른다.</summary>
        private void ReleaseRampartTool()
        {
            if (!IsRampartSelected() || ((_rampartCurrent != null || _rampartFirst != null) && GetSelectedItem() != _rampartItem)) EndRampart();
        }

        /// <summary>그만 긋는다. 놓은 성벽은 남는다</summary>
        private void EndRampart()
        {
            _rampartCurrent = null;
            _rampartFirst = null;
            _rampartDraft = null;
            _rampartGate = null;
        }

        /// <summary>다음 점을 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdateRampartPlacing(Camera camera, bool isRequested)
        {
            _isPalaceToolUsed = true;       // 물의 그림을 궁 도구와 함께 쓴다
            Vertex3f origin = GetAimOrigin(camera);
            if (!_palaceGround.Prepare(origin.x, origin.y, PALACE_GROUND_REACH))
            {
                _hudGroup.SetText("culled", "성벽: 길과 물을 읽는 중");
                return;
            }
            if (!PickRampartGround(origin, camera.Forward, out Vertex3f aim))
            {
                _hudGroup.SetText("culled", "성벽: 땅을 겨눈다");
                return;
            }
            if (_rampartCurrent == null && _rampartFirst == null) StartRampart(aim, isRequested);
            else ContinueRampart(aim, isRequested);
        }

        /// <summary>첫 점을 놓거나, 끊긴 끝에서 이어 긋기 시작한다.</summary>
        private void StartRampart(Vertex3f aim, bool isRequested)
        {
            Rampart open = FindRampartEnd(aim, out int point);
            if (open != null)
            {
                RampartPoint end = open.GetPoint(point);
                AddRampartPost(end.X, end.Y, end.Top, PREVIEW_COLOR_SNAP);
                _hudGroup.SetText("culled", $"성벽: 클릭 = 이 {open.Profile.Name}의 끝에서 이어 긋기");
                if (!isRequested) return;
                if (point == 0) open.Reverse();
                _rampartCurrent = open;
                _rampartItem = GetSelectedItem();
                _ramparts.Refresh();
                return;
            }

            RampartProfile profile = GetRampartProfile();
            if (!profile.HasBastion && _rampartKind != RampartPointKind.Gate) _rampartKind = RampartPointKind.Corner;
            bool isGate = _rampartKind == RampartPointKind.Gate;
            AddRampartPost(aim.x, aim.y, aim.z + profile.Height, isGate ? ERASE_COLOR : PREVIEW_COLOR_SNAP);
            _hudGroup.SetText("culled", isGate ? "성벽: 성문은 첫 점에 둘 수 없음. Ctrl + 휠 = 세울 것 바꾸기"
                : $"성벽: {profile.Name}의 첫 점 ({RampartPoint.GetName(_rampartKind)}). 클릭 = 놓기, Ctrl + 휠 = 세울 것");
            if (!isRequested || isGate) return;
            _rampartFirst = new RampartPoint(aim.x, aim.y, float.NaN, 0.0f, _rampartKind);
            _rampartKind = RampartPointKind.Corner;
            _rampartItem = GetSelectedItem();
        }

        /// <summary>마지막 점에서 겨눈 자리까지 이어 보고, 요청이 있으면 놓는다.</summary>
        private void ContinueRampart(Vertex3f aim, bool isRequested)
        {
            RampartPoint last = _rampartCurrent != null ? _rampartCurrent.GetPoint(_rampartCurrent.PointCount - 1) : _rampartFirst;
            if (IsNearRampartPoint(last, aim))
            {
                AddRampartPost(last.X, last.Y, aim.z + GetRampartProfile().Height, PAD_COLOR_RESTORE);
                _hudGroup.SetText("culled", "성벽: 클릭 = 그만 긋기");
                if (isRequested) EndRampart();
                return;
            }

            bool isClosing = _rampartCurrent != null && _rampartCurrent.LegCount >= 2 && IsNearRampartPoint(_rampartCurrent.GetPoint(0), aim);
            bool isOld = unchecked(Environment.TickCount - _rampartTick) > RAMPART_PREVIEW_MS;
            if (_rampartDraft == null || isOld || isRequested) PlanRampart(last, aim, isClosing);

            RampartDraft draft = _rampartDraft;
            Vertex3f color = draft.Problem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR;
            if (draft.Run != null) AddRampartLines(draft.Shape, draft.Shape.Runs.Length - 1, color);
            else AddRampartPost(aim.x, aim.y, aim.z + GetRampartProfile().Height, color);
            if (_rampartGate != null) AddPalaceYardLines(_rampartGate, color);
            if (draft.Result != null) AddWoodGateLines(draft.Result, color);

            string name = isClosing ? "닫기" : RampartPoint.GetName(_rampartKind);
            if (!isRequested)
            {
                string turn = _rampartCurrent == null ? ", Ctrl + Shift + 휠 = 안팎 뒤집기" : "";
                _hudGroup.SetText("culled", $"성벽: {name}까지 {draft.Length:F0} m" + (draft.Problem != null ? $". 놓을 수 없음. {draft.Problem}"
                    : $", 가장 가파른 곳 {draft.Slope:F0}도. 클릭 = 놓기, Ctrl + 휠 = 세울 것{turn}, 마지막 점 클릭 = 그만"));
                return;
            }
            if (draft.Problem == null) BuildRampart(aim, isClosing);
            else _hudGroup.SetText("culled", $"성벽: 놓을 수 없음. {draft.Problem}");
        }

        /// <summary>마지막 점에서 겨눈 자리까지 이어 본다. 성문이면 땅의 높이부터 정한다</summary>
        private void PlanRampart(RampartPoint last, Vertex3f aim, bool isClosing)
        {
            _rampartTick = Environment.TickCount;
            _rampartGate = null;
            bool isOuterLeft = _rampartCurrent?.IsOuterLeft ?? _isRampartOuterLeft;
            string problem = null;
            RampartProfile profile = GetRampartProfile();
            if (_rampartKind == RampartPointKind.Gate && !isClosing && profile.GateForm == RampartGateForm.Triple)
            {
                Rampart.GetLeave(last, out double x, out double y);
                float dx = (float)(aim.x - x), dy = (float)(aim.y - y), length = (float)Math.Sqrt(dx * dx + dy * dy);
                if (length > 1.0f)
                {
                    _rampartGate = RampartPlanner.CreateGatePlan(new RampartPoint(aim.x, aim.y, 0.0f, 0.0f, RampartPointKind.Gate, dx / length, dy / length), isOuterLeft);
                    problem = MeasureGatePad(_rampartGate, out _rampartPad);
                }
            }
            // 나무 문은 터를 고르지 않는다. 겨눈 땅에 선다
            _rampartDraft = _rampartPlanner.Plan(_rampartCurrent, _rampartFirst, isOuterLeft, aim.x, aim.y, _rampartKind, isClosing, _rampartGate != null ? _rampartPad.Height : aim.z, profile);
            if (problem != null) _rampartDraft.Block(problem);
        }

        /// <summary>성문을 세우기 전에 고를 땅. 고를 수 없으면 그 까닭을 돌려준다</summary>
        private string MeasureGatePad(PalaceYardPlan gate, out TerrainPad pad)
        {
            gate.GetPad(out double centerX, out double centerY, out double halfX, out double halfY);
            Vertex3f center = gate.At(centerX, centerY, 0.0f);
            pad = new TerrainPad(PadMode.Level, center.x, center.y, gate.Yaw, (float)halfX * KoreaPieces.KAN, (float)halfY * KoreaPieces.KAN, 0.0f);
            if (!_terrainStreamer.NearZoneStreamer.TryGetPadAverage(pad, out float average)) return "지형 높이가 없음";
            pad = pad.WithHeight(average);
            return GetPadProblem(pad, out _);
        }

        /// <summary>이어 본 것을 놓는다.</summary>
        private void BuildRampart(Vertex3f aim, bool isClosing)
        {
            _rampartPieces.Clear();
            if (_rampartGate != null)
            {
                float ground = _rampartPad.Height;
                string problem = _palaceYardPlanner.Build(_rampartGate, ground, _rampartPieces) ?? _palaceYardPlanner.FindConflict(_rampartPieces);
                if (problem == null && !_rampartPieces.TrueForAll(piece => _structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY))) problem = "둘레를 불러오는 중";
                if (problem == null && !TryApplyPad(_rampartPad)) problem = "지형을 읽는 중";
                if (problem == null)
                {
                    // 고른 땅에 맞춰 다시 잰다 (성벽의 밑과 성문의 기초)
                    TerrainPad pad = _rampartPad;
                    _rampartDraft = _rampartPlanner.Plan(_rampartCurrent, _rampartFirst, _isRampartOuterLeft, aim.x, aim.y, _rampartKind, isClosing, pad.Height, GetRampartProfile());
                    problem = _rampartDraft.Problem ?? _palaceYardPlanner.Build(_rampartGate, pad.Height, _rampartPieces);
                }
                if (problem != null)
                {
                    _hudGroup.SetText("culled", $"성벽: 성문을 세울 수 없음. {problem}");
                    _rampartPieces.Clear();
                    _rampartDraft = null;
                    return;
                }
                foreach (Piece piece in _rampartPieces) _structures.Add(piece);
            }

            RampartDraft draft = _rampartDraft;
            _rampartPlanner.CollectCover(draft, _rampartCover);
            if (_rampartGate != null) _rampartCover.Add(new GroundRect
            {
                X = _rampartPad.X, Y = _rampartPad.Y, Cos = (float)Math.Cos(_rampartGate.Yaw), Sin = (float)Math.Sin(_rampartGate.Yaw), HalfX = _rampartPad.HalfX, HalfY = _rampartPad.HalfY
            });
            int felled = 0;
            foreach (GroundRect rect in _rampartCover) felled += _terrainStreamer.NearTreeStreamer?.FellInside(rect) ?? 0;
            _rampartPlanner.CollectWildRocks(_rampartCover, _rampartPieces);
            foreach (Piece rock in _rampartPieces) _structures.RemoveWild(rock);
            _rampartPieces.Clear();

            _ramparts.Store.Replace(_rampartCurrent, draft.Result);
            string failure = CommitRamparts();
            string name = isClosing ? "성벽을 닫음" : $"{RampartPoint.GetName(_rampartKind)}까지 성벽 {draft.Length:F0} m 놓음";
            _hudGroup.SetText("culled", name + (felled > 0 ? $", 나무 {felled}그루 벰" : "") + (failure == null ? " (Shift + 클릭 = 지우기)" : $". 저장하지 못함: {failure}"));

            if (isClosing) EndRampart();
            else
            {
                _rampartCurrent = draft.Result;
                _rampartFirst = null;
                _rampartDraft = null;
                _rampartGate = null;
                _rampartKind = RampartPointKind.Corner;
            }
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 구간을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateRampartRemoving(Camera camera, bool isRequested)
        {
            _rampartDraft = null;
            bool isFound = _ramparts.Pick(GetAimOrigin(camera), camera.Forward, RAMPART_REACH, _terrainStreamer.SampleZoneHeight, out Rampart rampart, out int leg);
            if (isFound) AddRampartLines(_ramparts.Find(rampart), leg, PAD_COLOR_RESTORE);
            if (!isRequested)
            {
                _hudGroup.SetText("culled", isFound ? "성벽: 클릭 = 노란 줄의 구간 지우기" : "성벽: 지울 구간을 겨눈다");
                return;
            }
            if (!isFound) return;

            _ramparts.Store.RemoveLeg(rampart, leg);
            EndRampart();
            string failure = CommitRamparts();
            _hudGroup.SetText("culled", "성벽 한 구간 지움" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>바뀐 성벽을 저장하고 모양과 그림자에 반영한다. 저장하지 못했으면 그 까닭</summary>
        private string CommitRamparts()
        {
            string failure = _ramparts.Store.Save();
            _ramparts.Refresh();
            _shadow?.Invalidate();
            return failure;
        }

        /// <summary>시선이 처음 닿는 땅. 없으면 false</summary>
        private bool PickRampartGround(Vertex3f from, Vertex3f forward, out Vertex3f hit)
        {
            const float STEP = 0.5f;        // 시선을 따라 살피는 간격 (m)
            hit = from;
            for (float t = STEP; t < RAMPART_REACH; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t, z = from.z + forward.z * t;
                float? ground = _terrainStreamer.SampleZoneHeight(x, y);
                if (!ground.HasValue) return false;
                if (z > ground.Value) continue;
                hit = new Vertex3f(x, y, ground.Value);
                return true;
            }
            return false;
        }

        /// <summary>겨눈 자리에 있는, 끊긴 끝. 없으면 null</summary>
        private Rampart FindRampartEnd(Vertex3f aim, out int point)
        {
            point = -1;
            foreach (Rampart rampart in _ramparts.Store.Ramparts)
            {
                if (rampart.IsClosed) continue;
                point = IsNearRampartPoint(rampart.GetPoint(rampart.PointCount - 1), aim) ? rampart.PointCount - 1 : IsNearRampartPoint(rampart.GetPoint(0), aim) ? 0 : -1;
                if (point >= 0) return rampart;
            }
            return null;
        }

        /// <summary>그 구간의 윗길과 여장, 붙은 치성과 계단을 줄로 보인다. 여장이 있는 높은 줄이 밖이다</summary>
        private void AddRampartLines(RampartShape shape, int leg, Vertex3f color)
        {
            if (shape == null) return;

            RampartRun run = shape.Runs[leg];
            RampartProfile profile = shape.Rampart.Profile;
            Action<double, double, float, double, double, float> line = (x0, y0, z0, x1, y1, z1) =>
                _padLines.Add(new MarkerLine { From = new Vertex3f((float)x0, (float)y0, z0), To = new Vertex3f((float)x1, (float)y1, z1), Color = color });
            for (int i = 0; i < run.Stations.Length; i++)
            {
                RampartRun.Station at = run.Stations[i];
                run.At(i, profile.Outer, out double outerX, out double outerY);
                run.At(i, profile.Inner, out double innerX, out double innerY);
                float rail = at.Top + profile.ParapetHeight;
                if (i % 3 == 0 || i == run.Stations.Length - 1)
                {
                    line(outerX, outerY, at.OuterBottom, outerX, outerY, rail);
                    line(innerX, innerY, at.Top, outerX, outerY, at.Top);
                }
                if (i == 0) continue;
                RampartRun.Station before = run.Stations[i - 1];
                run.At(i - 1, profile.Outer, out double x, out double y);
                line(x, y, before.Top + profile.ParapetHeight, outerX, outerY, rail);
                run.At(i - 1, profile.Inner, out x, out y);
                line(x, y, before.Top, innerX, innerY, at.Top);
            }
            foreach (RampartBastion bastion in shape.Bastions)
            {
                if (bastion.Before != run && bastion.After != run) continue;
                float top = bastion.Point.Top + RampartShape.PARAPET_HEIGHT;
                bastion.At(bastion.Left, RampartShape.OUTER, out double x0, out double y0);
                bastion.At(bastion.Left, RampartShape.BASTION_FRONT, out double x1, out double y1);
                bastion.At(bastion.Right, RampartShape.BASTION_FRONT, out double x2, out double y2);
                bastion.At(bastion.Right, RampartShape.OUTER, out double x3, out double y3);
                line(x0, y0, top, x1, y1, top);
                line(x1, y1, top, x2, y2, top);
                line(x2, y2, top, x3, y3, top);
                line(x1, y1, bastion.Point.Low, x1, y1, top);
                line(x2, y2, bastion.Point.Low, x2, y2, top);
            }
            foreach (RampartStairs stairs in shape.Stairs)
            {
                if (stairs.Run != run) continue;
                float end = RampartShape.STAIRS_LANDING + stairs.StepCount * RampartShape.STAIRS_RUN, low = stairs.Point.Top - stairs.StepCount * RampartShape.STAIRS_RISE;
                stairs.At(0.0f, RampartShape.STAIRS_INNER, out double x0, out double y0);
                stairs.At(RampartShape.STAIRS_LANDING, RampartShape.STAIRS_INNER, out double x1, out double y1);
                stairs.At(end, RampartShape.STAIRS_INNER, out double x2, out double y2);
                line(x0, y0, stairs.Point.Top, x1, y1, stairs.Point.Top);
                line(x1, y1, stairs.Point.Top, x2, y2, low);
            }
        }

        /// <summary>새 점이 나무 문이면 두 기둥과 인방을 줄로 보인다.</summary>
        private void AddWoodGateLines(Rampart result, Vertex3f color)
        {
            RampartPoint gate = result.GetPoint(result.LegCount);
            if (!RampartShape.IsWoodGate(gate)) return;

            float ground = gate.Top - result.Profile.Height, top = ground + result.Profile.Height + RampartShape.WOOD_GATE_POST;
            float away = RampartShape.WOOD_GATE_OPENING;
            Vertex3f left = new Vertex3f((float)(gate.X - gate.GateX * away), (float)(gate.Y - gate.GateY * away), top);
            Vertex3f right = new Vertex3f((float)(gate.X + gate.GateX * away), (float)(gate.Y + gate.GateY * away), top);
            _padLines.Add(new MarkerLine { From = new Vertex3f(left.x, left.y, ground), To = left, Color = color });
            _padLines.Add(new MarkerLine { From = new Vertex3f(right.x, right.y, ground), To = right, Color = color });
            _padLines.Add(new MarkerLine { From = left, To = right, Color = color });
        }

        /// <summary>점의 자리에 말뚝을 세워 보인다.</summary>
        private void AddRampartPost(double x, double y, float top, Vertex3f color)
        {
            const float ARM = 1.5f;      // 꼭대기의 십자의 절반 (m)
            Vertex3f head = new Vertex3f((float)x, (float)y, top);
            float ground = _terrainStreamer.SampleZoneHeight(head.x, head.y) ?? top - GetRampartProfile().Height;
            _padLines.Add(new MarkerLine { From = new Vertex3f(head.x, head.y, ground), To = head, Color = color });
            _padLines.Add(new MarkerLine { From = new Vertex3f(head.x - ARM, head.y, top), To = new Vertex3f(head.x + ARM, head.y, top), Color = color });
            _padLines.Add(new MarkerLine { From = new Vertex3f(head.x, head.y - ARM, top), To = new Vertex3f(head.x, head.y + ARM, top), Color = color });
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        private static bool IsNearRampartPoint(RampartPoint point, Vertex3f aim)
        {
            double dx = point.X - aim.x, dy = point.Y - aim.y;
            return dx * dx + dy * dy < RAMPART_END_REACH * RAMPART_END_REACH;
        }
    }
}

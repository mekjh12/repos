using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 먼 존의 구조물 (StructureFarZone)
    /// 존 하나의 구조물을 멀리서 그릴 만큼만 줄인 것. 충돌, 겨누기, 저장에는 쓰지 않는다. 만든 뒤에는 바뀌지 않는다
    ///
    /// ## 묶음 (`Group`)
    /// 먼 지형은 높이가 32 m 간격이라 실제 땅과 다르다. 집이 뜨거나 묻히지 않게 **묶음마다 통째로** 올리고 내린다
    /// - 건물 한 채, 맞닿은 낱개 조각으로 지은 집 한 채, 담장 한 줄이 저마다 묶음 하나이다
    /// - 실제로 옮기는 일은 버텍스 셰이더가 한다 (`StructureGround`)
    /// </summary>
    internal sealed class StructureFarZone : IStructureContent
    {
        /// <summary>함께 오르내리는 묶음</summary>
        internal struct Group
        {
            public Footprint Area;      // 바닥 자리 (존 원점 기준)
            public float GroundZ;       // 이 묶음이 앉은 실제 땅의 높이 (월드, m)
            public int Look;            // 건물의 겉모습 (`Building.Look`). 낱개 조각은 0
            public bool IsFence;        // 담장인가. 가장 높은 땅이 아니라 가운데 땅에 맞춘다
        }

        /// <summary>존 X</summary>
        public int ZoneX { get; }

        /// <summary>존 Y</summary>
        public int ZoneY { get; }

        /// <summary>바뀌지 않으므로 늘 0</summary>
        public int Version => 0;

        /// <summary>그릴 조각 수</summary>
        public int DrawCount => Runs.Count;

        /// <summary>이어 붙인 부재 (존 원점 기준)</summary>
        public IReadOnlyList<PieceRun> Runs { get; }

        /// <summary>묶음</summary>
        public IReadOnlyList<Group> Groups { get; }

        /// <summary>알리는 자리. 부재는 멀리서 그리지 않아도 자리는 남는다 (`ChimneySmoke` 의 연기)</summary>
        public List<PieceSpot> Spots { get; }

        private StructureFarZone(int zoneX, int zoneY, List<PieceRun> runs, List<Group> groups, List<PieceSpot> spots)
        {
            ZoneX = zoneX;
            ZoneY = zoneY;
            Runs = runs;
            Groups = groups;
            Spots = spots;
        }

        /// <summary>존의 구조물을 줄인다. 그릴 것이 없으면 null. (파일 스레드에서도 부른다)</summary>
        public static StructureFarZone Create(StructureZone zone)
        {
            if (zone.Pieces.Count == 0 && zone.Buildings.Count == 0) return null;

            List<PieceRun> runs = new List<PieceRun>();
            List<Group> groups = new List<Group>();
            for (int i = 0; i < zone.Buildings.Count; i++) AddBuilding(zone.Buildings[i], runs, groups);
            AddLoosePieces(PieceRunMerger.Merge(zone.Pieces), runs, groups);
            return runs.Count > 0 ? new StructureFarZone(zone.ZoneX, zone.ZoneY, runs, groups, PieceSpot.Collect(zone)) : null;
        }

        /// <summary>건물 한 채. 도면마다 미리 이어 붙인 것을 건물의 자리로 옮긴다.</summary>
        private static void AddBuilding(Building building, List<PieceRun> runs, List<Group> groups)
        {
            Blueprint blueprint = building.Blueprint;
            for (int i = 0; i < blueprint.Runs.Count; i++)
            {
                PieceRun run = blueprint.Runs[i];
                float x = run.LocalX - Blueprint.ORIGIN;
                float y = run.LocalY - Blueprint.ORIGIN;
                building.RotateToWorld(ref x, ref y);

                run.LocalX = building.LocalX + x;
                run.LocalY = building.LocalY + y;
                run.TopZ += building.BaseZ;
                run.BottomZ = run.IsGrounded ? Math.Min(run.TopZ - run.Kind.Thickness, building.BottomZ) : run.BottomZ + building.BaseZ;
                run.Yaw += building.Yaw;
                run.Group = groups.Count;
                runs.Add(run);
            }
            groups.Add(new Group
            {
                Area = new Footprint(building.LocalX, building.LocalY, blueprint.Width, blueprint.Depth, building.Yaw),
                GroundZ = building.BaseZ,
                Look = building.Look
            });
        }

        /// <summary>낱개 조각. 맞닿은 것끼리 묶고, 담장은 한 줄마다 따로 묶는다.</summary>
        private static void AddLoosePieces(List<PieceRun> loose, List<PieceRun> runs, List<Group> groups)
        {
            const float TOUCH_GAP = 0.1f;       // 이만큼 떨어져 있어도 맞닿은 것으로 본다 (m)
            int[] group = new int[loose.Count];
            for (int i = 0; i < group.Length; i++) group[i] = -1;

            Stack<int> open = new Stack<int>();
            for (int i = 0; i < loose.Count; i++)
            {
                if (group[i] >= 0) continue;

                // 맞닿은 것을 끝까지 따라가며 같은 번호를 준다
                int number = groups.Count;
                Footprint area = loose[i].GetFootprint();
                bool isFence = loose[i].Kind.IsFence;
                float ground = float.MaxValue;
                group[i] = number;
                open.Push(i);
                while (open.Count > 0)
                {
                    PieceRun run = loose[open.Pop()];
                    Footprint runArea = run.GetFootprint();
                    if (run.IsGrounded) ground = Math.Min(ground, isFence ? run.BottomZ + PiecePlacer.FOUNDATION_DEPTH : run.TopZ - run.Kind.Rise);
                    if (runArea.HalfX * runArea.HalfY > area.HalfX * area.HalfY) area = runArea;    // 가장 넓은 것(대개 기단)의 자리를 묶음의 자리로 삼는다

                    for (int k = 0; k < loose.Count && !isFence; k++)
                    {
                        if (group[k] >= 0 || loose[k].Kind.IsFence || !runArea.IsOverlapping(loose[k].GetFootprint(), -TOUCH_GAP)) continue;
                        group[k] = number;
                        open.Push(k);
                    }
                }
                if (ground == float.MaxValue) ground = loose[i].TopZ - loose[i].Kind.Rise;
                groups.Add(new Group { Area = area, GroundZ = ground, IsFence = isFence });
            }

            for (int i = 0; i < loose.Count; i++)
            {
                PieceRun run = loose[i];
                run.Group = group[i];
                runs.Add(run);
            }
        }
    }
}
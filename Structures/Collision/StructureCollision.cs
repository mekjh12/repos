using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 구조물 충돌 (StructureCollision)
    /// 캐릭터가 디딜 높이와, 옆면에 막혔을 때 밀려난 자리를 알려 준다
    ///
    /// | 이름 | 답 |
    /// |---|---|
    /// | `GetSupportHeight` | 이 자리에서 디딜 수 있는 가장 높은 윗면 |
    /// | `ResolveCircle` | 올라설 수 없는 옆면에 막혔을 때 밀려난 자리 |
    /// | `GetCeilingHeight` | 뛰어오를 때 머리를 막는 가장 낮은 밑면 |
    ///
    /// - 윗면이 `발 높이 + 턱 높이` 이하이면 바닥이고, 그보다 높으면 벽이다. 조각 종류로 나누지 않는다
    /// - 건물은 그 자리에서 도면 좌표로 옮겨 도면의 부재와 검사한다. 건물이 늘어도 도면은 하나이다
    /// - 문은 열려 있으면 뚫린 곳(`OpeningWidth`)으로 지나갈 수 있고, 닫혀 있으면 벽과 같다. 열린 문짝은 막지 않는다. 건물의 문은 건물마다 다르므로 도면을 검사할 때 건물에 묻는다
    /// - 지붕은 옆을 막지도 받치지도 않고, 밑에서 뛰어오를 때만 머리를 막는다
    /// - 바위는 상자가 아니라 겉면의 높이로 본다 (`RockShape`). 완만한 쪽으로는 걸어 오르고, 가파른 쪽은 막힌다. 저절로 난 바위도 같다
    /// - 돌계단은 단마다 높이가 다른 바닥으로 본다. 올라설 수 없는 단부터 위쪽만 막는다
    ///
    /// ---
    /// ! 메인 스레드 전용이다
    /// TODO: 던진 물체 충돌
    /// </summary>
    public sealed class StructureCollision
    {
        private const int RESOLVE_ITERATIONS = 3;        // 여러 조각에 동시에 닿을 때 밀어내기를 되풀이하는 최대 횟수
        private const int ROCK_PROBES = 4;               // 바위의 옆면을 찾을 때 반지름 안을 나누어 살피는 수

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly List<Piece> _near = new List<Piece>(32);       // 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public StructureCollision(StructureStore store)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            _store = store;
        }

        /// <summary>
        /// 이 자리에서 디딜 수 있는 가장 높은 윗면. 없으면 null.
        /// </summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        /// <param name="maxTopZ">디딜 수 있는 가장 높은 높이 (발 높이 + 턱 높이). 이보다 높은 윗면은 건너뛴다</param>
        public float? GetSupportHeight(float worldX, float worldY, float maxTopZ)
        {
            const float SEAM = 1.0e-3f;     // 이음선 바로 위에 섰을 때 양쪽 모두에서 빠지지 않게 한다 (m)

            _store.CollectSolid(worldX, worldY, 0.0f, 0.0f, _near);

            float? best = null;
            for (int i = 0; i < _near.Count; i++)
            {
                Piece piece = _near[i];
                if (piece.Kind.Role == PieceRole.Roof || (piece.Kind.StepCount == 0 && !piece.Kind.IsRock && piece.TopZ > maxTopZ)) continue;
                if (best.HasValue && piece.HighestZ <= best.Value) continue;

                _store.ToPieceSpace(piece, worldX, worldY, out float x, out float y);
                if (Math.Abs(x) > piece.Width * 0.5f + SEAM || Math.Abs(y) > piece.Depth * 0.5f + SEAM) continue;

                float topZ = piece.Kind.IsRock ? GetRockTop(piece, x, y) : GetTopZ(piece, y);
                if (topZ != RockShape.EMPTY && topZ <= maxTopZ && (!best.HasValue || topZ > best.Value)) best = topZ;
            }

            _store.CollectBuildingsNear(worldX, worldY, 0.0f, 0.0f, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                Building building = _nearBuildings[i];
                building.ToBlueprintSpace(worldX, worldY, _store.ZoneSize, out float x, out float y);
                float? top = building.Blueprint.Collision.GetSupportHeight(x, y, maxTopZ - building.BaseZ);
                if (top.HasValue && (!best.HasValue || top.Value + building.BaseZ > best.Value)) best = top.Value + building.BaseZ;
            }
            return best;
        }

        /// <summary>
        /// 세운 원기둥(캐릭터)을 올라설 수 없는 조각 밖으로 민다. 부딪혔으면 true 이고 (resolvedX, resolvedY) 가 밀려난 자리이다.
        /// - 부딪히지 않았으면 false 이고 위치는 입력 그대로이다
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="footZ">발 높이 (월드)</param>
        /// <param name="height">키 (m)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="stepHeight">턱 높이 (m). 윗면이 `footZ + stepHeight` 이하인 조각은 막지 않는다</param>
        /// <param name="resolvedX">밀려난 뒤 X</param>
        /// <param name="resolvedY">밀려난 뒤 Y</param>
        public bool ResolveCircle(float worldX, float worldY, float footZ, float height, float radius, float stepHeight,
            out float resolvedX, out float resolvedY)
        {
            resolvedX = worldX;
            resolvedY = worldY;
            bool hit = false;

            for (int iter = 0; iter < RESOLVE_ITERATIONS; iter++)
            {
                if (!PushOutOnce(ref resolvedX, ref resolvedY, footZ, height, radius, stepHeight, null)) break;
                hit = true;
            }
            return hit;
        }

        /// <summary>
        /// 이 자리의 머리 위에서 막는 가장 낮은 밑면(위층 바닥, 마루, 지붕의 도리). 없으면 null.
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="headZ">머리 높이 (월드). 이보다 낮은 밑면은 건너뛴다</param>
        /// <param name="radius">반지름 (m)</param>
        public float? GetCeilingHeight(float worldX, float worldY, float headZ, float radius)
        {
            _store.CollectNear(worldX, worldY, radius, radius, _near);

            float? lowest = null;
            for (int i = 0; i < _near.Count; i++)
            {
                Piece piece = _near[i];
                if (piece.BottomZ < headZ || (lowest.HasValue && piece.BottomZ >= lowest.Value)) continue;

                _store.ToPieceSpace(piece, worldX, worldY, out float x, out float y);
                float dx = Math.Max(0.0f, Math.Abs(x) - piece.Kind.Width * 0.5f);
                float dy = Math.Max(0.0f, Math.Abs(y) - piece.Kind.Depth * 0.5f);
                if (dx * dx + dy * dy < radius * radius) lowest = piece.BottomZ;
            }

            _store.CollectBuildingsNear(worldX, worldY, radius, radius, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                Building building = _nearBuildings[i];
                building.ToBlueprintSpace(worldX, worldY, _store.ZoneSize, out float x, out float y);
                float? bottom = building.Blueprint.Collision.GetCeilingHeight(x, y, headZ - building.BaseZ, radius);
                if (bottom.HasValue && (!lowest.HasValue || bottom.Value + building.BaseZ < lowest.Value)) lowest = bottom.Value + building.BaseZ;
            }
            return lowest;
        }

        /// <summary>원에 닿을 수 있는 조각과 건물마다 한 번씩 밀어낸다. 하나라도 밀었으면 true.</summary>
        /// <param name="owner">이 저장소가 도면의 것이면, 지금 검사하는 건물. 월드의 저장소이면 null</param>
        private bool PushOutOnce(ref float worldX, ref float worldY, float footZ, float height, float radius, float stepHeight, Building owner)
        {
            _store.CollectSolid(worldX, worldY, radius, radius, _near);
            bool moved = false;

            for (int i = 0; i < _near.Count; i++)
            {
                Piece piece = _near[i];
                if (piece.Kind.Role == PieceRole.Roof) continue;
                if (piece.HighestZ <= footZ + stepHeight) continue;   // 올라설 수 있다
                if (piece.BottomZ >= footZ + height) continue;    // 머리 위에 있다

                bool isPushed = piece.Kind.StepCount > 0 ? PushOutOfStairs(piece, footZ + stepHeight, radius, ref worldX, ref worldY)
                    : piece.Kind.IsRock ? PushOutOfRock(piece, footZ + stepHeight, radius, ref worldX, ref worldY)
                    : PushOutOfPiece(piece, IsPassable(piece, owner), radius, ref worldX, ref worldY);
                if (isPushed) moved = true;
            }

            _store.CollectBuildingsNear(worldX, worldY, radius, radius, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                if (PushOutOfBuilding(_nearBuildings[i], ref worldX, ref worldY, footZ, height, radius, stepHeight)) moved = true;
            }
            return moved;
        }

        /// <summary>도면 좌표에서 밀어낸 만큼을 월드 방향으로 돌려 더한다. 겹치지 않으면 false.</summary>
        private bool PushOutOfBuilding(Building building, ref float worldX, ref float worldY, float footZ, float height, float radius, float stepHeight)
        {
            building.ToBlueprintSpace(worldX, worldY, _store.ZoneSize, out float startX, out float startY);
            float x = startX;
            float y = startY;
            if (!building.Blueprint.Collision.PushOutOnce(ref x, ref y, footZ - building.BaseZ, height, radius, stepHeight, building)) return false;

            float pushX = x - startX;
            float pushY = y - startY;
            building.RotateToWorld(ref pushX, ref pushY);
            worldX += pushX;
            worldY += pushY;
            return true;
        }

        /// <summary>원을 조각 밖으로 민다. 지나갈 수 있으면 뚫린 곳 양옆의 두 토막으로 나눠 본다. 겹치지 않으면 false.</summary>
        private bool PushOutOfPiece(Piece piece, bool isPassable, float radius, ref float worldX, ref float worldY)
        {
            float halfWidth = piece.Kind.Width * 0.5f;
            float halfOpening = piece.Kind.OpeningWidth * 0.5f;
            float halfDepth = piece.Kind.Depth * 0.5f;
            if (!isPassable) return PushOutOfRect(piece, 0.0f, halfWidth, 0.0f, halfDepth, radius, ref worldX, ref worldY);

            float jambCenter = (halfWidth + halfOpening) * 0.5f;
            float jambHalf = (halfWidth - halfOpening) * 0.5f;
            bool left = PushOutOfRect(piece, -jambCenter, jambHalf, 0.0f, halfDepth, radius, ref worldX, ref worldY);
            bool right = PushOutOfRect(piece, jambCenter, jambHalf, 0.0f, halfDepth, radius, ref worldX, ref worldY);
            return left || right;
        }

        /// <summary>돌계단에서 maxTopZ 보다 높은 단들 밖으로 민다. 겹치지 않으면 false.</summary>
        private bool PushOutOfStairs(Piece piece, float maxTopZ, float radius, ref float worldX, ref float worldY)
        {
            int blocked = 0;        // 높은 쪽(+y)부터 센, 올라설 수 없는 단의 수
            while (blocked < piece.Kind.StepCount && piece.TopZ - (blocked + 1) * piece.Kind.StairRise > maxTopZ) blocked++;
            if (blocked == 0) return false;

            float halfY = blocked * piece.Kind.StairRun * 0.5f;
            return PushOutOfRect(piece, 0.0f, piece.Kind.Width * 0.5f, piece.Kind.Depth * 0.5f - halfY, halfY, radius, ref worldX, ref worldY);
        }

        /// <summary>
        /// 바위에서 maxTopZ 보다 높이 솟은 곳 밖으로 민다. 겹치지 않으면 false.
        /// - 원 안을 촘촘히 살펴 높은 곳을 찾고, 그 자리들에서 멀어지는 쪽으로 가장 깊이 들어간 만큼 민다
        /// </summary>
        private bool PushOutOfRock(Piece piece, float maxTopZ, float radius, ref float worldX, ref float worldY)
        {
            const float EPSILON = 1.0e-3f;
            _store.ToPieceSpace(piece, worldX, worldY, out float x, out float y);
            if (Math.Abs(x) > piece.Width * 0.5f + radius || Math.Abs(y) > piece.Depth * 0.5f + radius) return false;

            float step = radius / ROCK_PROBES;
            float awayX = 0.0f, awayY = 0.0f, nearest = float.MaxValue;
            for (int j = -ROCK_PROBES; j <= ROCK_PROBES; j++)
            {
                for (int i = -ROCK_PROBES; i <= ROCK_PROBES; i++)
                {
                    float dx = i * step, dy = j * step, distance = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (distance >= radius - EPSILON) continue;
                    float top = GetRockTop(piece, x + dx, y + dy);
                    if (top == RockShape.EMPTY || top <= maxTopZ) continue;

                    nearest = Math.Min(nearest, distance);
                    if (distance < EPSILON) continue;
                    float weight = (radius - distance) / distance;      // 깊이 들어간 자리일수록 세게 민다
                    awayX -= dx * weight;
                    awayY -= dy * weight;
                }
            }
            if (nearest == float.MaxValue) return false;

            float length = (float)Math.Sqrt(awayX * awayX + awayY * awayY);
            if (length < EPSILON)
            {
                // 둘레가 모두 높으면 바위의 가운데에서 멀어지는 쪽으로 나간다
                awayX = x;
                awayY = y;
                length = (float)Math.Sqrt(x * x + y * y);
                if (length < EPSILON) { awayX = 1.0f; awayY = 0.0f; length = 1.0f; }
            }
            float push = (radius - nearest) / length;
            float cos = (float)Math.Cos(piece.Yaw), sin = (float)Math.Sin(piece.Yaw);
            worldX += (awayX * cos - awayY * sin) * push;
            worldY += (awayX * sin + awayY * cos) * push;
            return true;
        }

        /// <summary>원을 조각의 일부(중심 center, 절반 크기 half)의 사각형 밖으로 민다. 겹치지 않으면 false.</summary>
        private bool PushOutOfRect(Piece piece, float centerX, float halfX, float centerY, float halfY, float radius, ref float worldX, ref float worldY)
        {
            const float EPSILON = 1.0e-3f;    // 이만큼 이하로 겹친 것은 닿기만 한 것으로 본다 (m)

            _store.ToPieceSpace(piece, worldX, worldY, out float x, out float y);
            x -= centerX;
            y -= centerY;

            float pushX, pushY;
            if (Math.Abs(x) < halfX && Math.Abs(y) < halfY)
            {
                // 중심이 안에 있으면 가장 가까운 변으로 나간다
                float outX = halfX - Math.Abs(x);
                float outY = halfY - Math.Abs(y);
                pushX = outX <= outY ? (x < 0.0f ? -1.0f : 1.0f) * (outX + radius) : 0.0f;
                pushY = outX <= outY ? 0.0f : (y < 0.0f ? -1.0f : 1.0f) * (outY + radius);
            }
            else
            {
                float dx = x - Math.Max(-halfX, Math.Min(halfX, x));
                float dy = y - Math.Max(-halfY, Math.Min(halfY, y));
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                if (distance >= radius - EPSILON) return false;

                if (distance < EPSILON)
                {
                    // 변 위에 정확히 있으면 방향을 구할 수 없으므로 그 변의 바깥쪽으로 민다
                    bool onX = halfX - Math.Abs(x) <= halfY - Math.Abs(y);
                    dx = onX ? (x < 0.0f ? -1.0f : 1.0f) : 0.0f;
                    dy = onX ? 0.0f : (y < 0.0f ? -1.0f : 1.0f);
                }
                else
                {
                    dx /= distance;
                    dy /= distance;
                }
                pushX = dx * (radius - distance);
                pushY = dy * (radius - distance);
            }

            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);
            worldX += pushX * cos - pushY * sin;
            worldY += pushX * sin + pushY * cos;
            return true;
        }

        /// <summary>가운데로 지나갈 수 있는가. 뚫린 곳이 있고, 문이면 열려 있어야 한다</summary>
        internal static bool IsPassable(Piece piece, Building owner)
        {
            if (piece.Kind.OpeningWidth <= 0.0f) return false;
            if (!piece.Kind.IsDoor) return true;
            return owner != null ? owner.IsDoorOpen(owner.Blueprint.FindDoor(piece)) : piece.IsDoorOpen;
        }

        /// <summary>바위 좌표 (x, y) 에서 겉면의 높이 (월드). 바위가 없는 자리이면 `RockShape.EMPTY`</summary>
        internal static float GetRockTop(Piece rock, float x, float y)
        {
            float height = RockShape.Of(rock.Kind).GetHeight(x / rock.Scale, y / rock.Scale);
            return height == RockShape.EMPTY ? height : rock.TopZ + height * rock.Scale + rock.GetTiltHeight(x, y);
        }

        /// <summary>조각의 세로 자리 y 에서 디디는 높이. 돌계단만 자리마다 다르다</summary>
        private static float GetTopZ(Piece piece, float y)
        {
            if (piece.Kind.StepCount == 0) return piece.TopZ;

            int step = (int)Math.Floor((piece.Kind.Depth * 0.5f - y) / piece.Kind.StairRun);
            return piece.TopZ - (Math.Max(0, Math.Min(piece.Kind.StepCount - 1, step)) + 1) * piece.Kind.StairRise;
        }
    }
}
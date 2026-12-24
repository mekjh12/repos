using Characters;
using Common.Abstractions;
using OpenGL;
using Physics;
using Physics.Characters;
using Physics.Rendering;
using System.Windows.Forms;
using Terrain.Streamer;

namespace csgl3d
{
    public partial class FormTerrain2
    {
        // ── 물리 테스트 (던지기 + 지형 충돌) ─────────────────────────
        // 지형 충돌은 엔진의 월드 콜라이더(TerrainHalfPlaneCollider)가 맡는다. 접촉은 엔진 해소기가 다른 강체 접촉과 함께 푼다.
        // 키: U=공, I=상자, Y=원기둥, T=원뿔 던지기, O=삭제, Z=시험 NPC 10마리 세우기, G=시험 NPC 모두 지우기, K=깊이검사 켜기/끄기, B=해소기 측정(화면이 잠시 멈춤), C=캐릭터 캡슐 보이기/숨기기
        // 물리 좌표는 _physicsEngine.Area.WorldOrigin 기준의 지역 좌표다. (변환은 Area.ToLocal / Area.ToWorld)
        // 엔진의 그리드 범위가 한정되어 있어 지형의 월드 좌표를 그대로 쓰지 않는다.
        // 원점에서 멀어지면 엔진을 새로 만들지 않고 PhysicsEngine.PrepareUpdate 가 Area.Follow 로 원점만 옮긴다.

        private const float THROW_SPEED = 15.0f;             // 던지는 속도 (m/s)
        private const float THROW_LIFE = 30.0f;              // 물체 수명 (초)
        private const float BALL_RADIUS = 0.3f;
        private const float BOX_HALF = 0.3f;
        private const float CYLINDER_RADIUS = 0.25f;        // 원기둥 반지름
        private const float CYLINDER_HEIGHT = 0.8f;         // 원기둥 전체 높이
        private const float CONE_RADIUS = 0.3f;             // 원뿔 밑면 반지름
        private const float CONE_HEIGHT = 0.7f;             // 원뿔 전체 높이

        private const float TERRAIN_RESTITUTION = 0.35f;     // 지형 반발계수 (TerrainHalfPlaneCollider 에 넘긴다)
        private const float CHARACTER_ROLL_SLOPE = 1.0f;     // 이보다 가파른 땅에서 캐릭터가 구른다 (1 m 갈 때 내려가는 높이. 1 = 45도)
        private const float SLOPE_REACH = 1.5f;              // 캐릭터가 선 땅의 기울기를 재는 거리 (m). 곡괭이로 판 작은 구덩이에서는 구르지 않게 넓게 잰다
        private const float TERRAIN_FRICTION = 0.6f;         // 지형 마찰계수 (TerrainHalfPlaneCollider 에 넘긴다)

        private PhysicsEngine _physicsEngine;               // null = 아직 던진 물체 없음 (한 번 만들면 계속 쓴다). 영역은 _physicsEngine.Area
        private PhysicsRenderer _physicsRenderer;
        private Keys _physicsRequest = Keys.None;            // 카메라가 필요하므로 Update 에서 처리
        private bool _physicsDepthTest = true;
        private bool _showCharacterBodies = false;           // 캐릭터 충돌 캡슐을 디버그로 그리는가 (C 키)

        /// <summary>Init3d 에서 부른다 (GL 컨텍스트 필요).</summary>
        private void InitPhysics()
        {
            _physicsRenderer = new PhysicsRenderer();
        }

        /// <summary>물리 키를 처리했으면 true.</summary>
        private bool HandlePhysicsKey(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.U:      // 공 던지기
                case Keys.I:      // 상자 던지기
                case Keys.Y:      // 원기둥 던지기
                case Keys.T:      // 원뿔 던지기
                    _physicsRequest = e.KeyCode;
                    return true;
                case Keys.C:      // 캐릭터 몸체 켜기/끄기 (카메라가 필요하므로 Update 에서 처리)
                    _physicsRequest = e.KeyCode;
                    return true;
                case Keys.Z:      // 시험 NPC 세우기
                case Keys.G:      // 시험 NPC 지우기
                    _physicsRequest = e.KeyCode;
                    return true;
                case Keys.O:      // 던진 물체 삭제
                    _physicsEngine?.Area.Clear();   // 캐릭터 캡슐도 같이 빠지지만 다음 프레임에 다시 올라간다
                    _hudGroup.SetText("culled", "던진 물체 삭제");
                    return true;
                case Keys.B:      // 해소기 측정 (콘솔과 resolver_benchmark.txt 에 결과를 남긴다)
                    ResolverBenchmark.RunAll();
                    _hudGroup.SetText("culled", "해소기 측정 끝 (resolver_benchmark.txt)");
                    return true;
                case Keys.K:      // 깊이검사 토글 (진단용)
                    _physicsDepthTest = !_physicsDepthTest;
                    _hudGroup.SetText("culled", $"물리 깊이검사 {(_physicsDepthTest ? "ON" : "OFF")}");
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>던지기 요청을 처리하고 물리를 한 프레임 돌린다. 캐릭터 갱신은 UpdateActor 가 먼저 한다.</summary>
        private void UpdatePhysics(float duration, Camera camera)
        {
            if (_physicsRequest == Keys.C)
            {
                ToggleCharacterBodies();
                _physicsRequest = Keys.None;
            }
            else if (_physicsRequest == Keys.Z)
            {
                SpawnTestNpcs();
                _physicsRequest = Keys.None;
            }
            else if (_physicsRequest == Keys.G)
            {
                ClearTestNpcs();
                _physicsRequest = Keys.None;
            }
            else if (_physicsRequest != Keys.None)
            {
                Throw(camera, _physicsRequest);
                _physicsRequest = Keys.None;
            }

            _physicsEngine?.Update(duration);
        }

        /// <summary>
        /// 엔진과 캐릭터 관리자가 없으면 만든다. 
        /// 원점을 따라가는 일은 매 프레임 UpdateActors 가 PhysicsEngine.PrepareUpdate 로 한다.
        /// </summary>
        private void EnsureEngine(Vertex3f pivot)
        {
            if (_physicsEngine != null) return;

            // 물리 엔진이 생성되지 않았으면 만든다.
            _physicsEngine = new PhysicsEngine();
            _physicsEngine.Init(-100, 100, 5, pivot);

            // 월드 콜라이더에 지형 높이 샘플러를 등록한다.
            _physicsEngine.Area.AddWorldCollider(
                new TerrainHalfPlaneCollider((wx, wy) => _terrainStreamer.SampleHeight(wx, wy))
                {
                    Friction = TERRAIN_FRICTION,
                    Restitution = TERRAIN_RESTITUTION
                });

            // 나무 (MatterTree 의 마찰 0.5, 반발 0.4 가 기본값)
            _physicsEngine.Area.AddWorldCollider(new VerticalCylinderCollider(QueryTreeCylinders));

            // 캐릭터 충돌은 바닥 높이(지형, 구조물)와 장애물(나무, 구조물) 질의를 델리게이트로 받는다 (Physics 는 Terrain 을 모른다)
            CharacterSystem system = new CharacterSystem(_physicsEngine.Area,
                SampleCharacterGround, ResolveCharacterObstacles)
            { StepHeight = CHARACTER_STEP_HEIGHT, RollSlope = CHARACTER_ROLL_SLOPE, SlopeQuery = GetCharacterSlope, CeilingQuery = GetCharacterCeiling };
            _characters = new CharacterManager(system);

            // 시험 NPC 는 캐릭터 관리자가 있어야 만들 수 있다. 당나귀 리그가 없으면 만들지 않는다.
            if (_donkeyRig != null)
                _testNpcSystem = new TestNpcSystem(_characters, _donkeyKind, (x, y) => _terrainStreamer.SampleHeight(x, y));
        }

        /// <summary>캐릭터를 나무와 구조물의 높은 옆면 밖으로 민다. 어느 것에도 부딪히지 않았으면 false.</summary>
        private bool ResolveCharacterObstacles(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY)
        {
            bool hitTree = ResolveCharacterTrees(x, y, footZ, height, radius, out resolvedX, out resolvedY);
            bool hitStructure = ResolveCharacterStructures(resolvedX, resolvedY, footZ, height, radius, out resolvedX, out resolvedY);
            return hitTree || hitStructure;
        }

        /// <summary>캐릭터의 머리 위에서 막는 구조물의 밑면. 없으면 null.</summary>
        private float? GetCharacterCeiling(float x, float y, float headZ, float radius)
        {
            return _structureCollision?.GetCeilingHeight(x, y, headZ, radius);
        }

        /// <summary>캐릭터가 선 땅의 내리막. 구조물 위에 있거나 정밀한 높이가 없으면 false.</summary>
        private bool GetCharacterSlope(float x, float y, float footZ, out float downX, out float downY)
        {
            const float ON_GROUND = 0.05f;      // 땅보다 이만큼 높으면 구조물 위에 있다 (m)
            downX = 0f;
            downY = 0f;
            float? here = _terrainStreamer.SampleZoneHeight(x, y);
            if (!here.HasValue || footZ > here.Value + ON_GROUND) return false;

            float? east = _terrainStreamer.SampleZoneHeight(x + SLOPE_REACH, y);
            float? west = _terrainStreamer.SampleZoneHeight(x - SLOPE_REACH, y);
            float? north = _terrainStreamer.SampleZoneHeight(x, y + SLOPE_REACH);
            float? south = _terrainStreamer.SampleZoneHeight(x, y - SLOPE_REACH);
            if (!east.HasValue || !west.HasValue || !north.HasValue || !south.HasValue) return false;

            downX = (west.Value - east.Value) / (2f * SLOPE_REACH);
            downY = (south.Value - north.Value) / (2f * SLOPE_REACH);
            return true;
        }

        /// <summary>캐릭터를 나무 밖으로 민다. 나무 스트리머가 없거나 부딪히지 않았으면 false.</summary>
        private bool ResolveCharacterTrees(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY)
        {
            resolvedX = x;
            resolvedY = y;

            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            if (trees == null) return false;

            TreeCollisionHit hit;
            if (!trees.ResolveCircle(x, y, footZ, height, radius, out hit)) return false;

            resolvedX = hit.X;
            resolvedY = hit.Y;
            return true;
        }

        /// <summary>
        /// 월드 사각형 안의 나무를 세운 원기둥으로 output 배열에 채운다. 나무 스트리머가 없으면 0.
        ///
        /// 나무 하나는 float 5개를 차지한다. (모두 월드 좌표)
        /// - output[n * 5 + 0] : 줄기 중심 x
        /// - output[n * 5 + 1] : 줄기 중심 y
        /// - output[n * 5 + 2] : 아래 z (밑동 높이)
        /// - output[n * 5 + 3] : 위 z (밑동 높이 + 나무 높이 * 스케일)
        /// - output[n * 5 + 4] : 반지름 (줄기 반지름 * 스케일)
        ///
        /// 채우는 규칙
        /// - 채울 수 있는 나무 수는 output 길이 / 5 이다. 가득 차면 거기서 멈춘다
        /// - 사각형에서 완전히 벗어난 나무는 넣지 않는다
        /// - 밑동 높이를 아직 모르는 나무도 넣지 않는다
        ///
        /// 반환값은 float 수가 아니라 나무 수이다.
        /// </summary>
        /// <param name="minX">사각형 최소 x (월드)</param>
        /// <param name="minY">사각형 최소 y (월드)</param>
        /// <param name="maxX">사각형 최대 x (월드)</param>
        /// <param name="maxY">사각형 최대 y (월드)</param>
        /// <param name="output">채울 배열 (길이 / 5 그루까지 들어간다)</param>
        /// <returns>채운 나무 수</returns>
        private int QueryTreeCylinders(float minX, float minY, float maxX, float maxY, float[] output)
        {
            TreeStreamer treeStreamer = _terrainStreamer.NearTreeStreamer;
            if (treeStreamer == null) return 0;
            return treeStreamer.QueryCylinders(minX, minY, maxX, maxY, output);
        }

        /// <summary>캐릭터 충돌 캡슐을 디버그로 그릴지 켜고 끈다. 충돌은 그대로 처리된다.</summary>
        private void ToggleCharacterBodies()
        {
            _showCharacterBodies = !_showCharacterBodies;
            ApplyCharacterBodyVisibility();
            _hudGroup.SetText("culled", $"캐릭터 캡슐 {(_showCharacterBodies ? "표시" : "숨김")}");
        }

        /// <summary>모든 캐릭터 캡슐에 표시 여부를 적용한다.</summary>
        private void ApplyCharacterBodyVisibility()
        {
            if (_characters == null) return;

            for (int slot = 0; slot < CharacterManager.CAPACITY; slot++)
            {
                Character character = _characters.GetAt(slot);
                if (character == null) continue;
                character.Motion.Body.Visible = _showCharacterBodies;
            }
        }

        // ── 던지기 ───────────────────────────────────────────────────
        private void Throw(Camera camera, Keys key)
        {
            Vertex3f pivot = camera.PivotPosition;

            EnsureEngine(pivot);

            // 뷰 행렬의 셋째 행은 카메라의 뒤쪽 방향이다. (행렬 인덱스는 [열, 행])
            Matrix4x4f view = camera.ViewMatrix;
            Vertex3f forward = new Vertex3f(view[0, 2], view[1, 2], view[2, 2]).Normalized;

            RigidBody body;
            string name;
            Vertex3f color;
            switch (key)
            {
                case Keys.U:
                    body = new RigidSphere(new MatterTree(), BALL_RADIUS);
                    name = "공";
                    color = new Vertex3f(1.0f, 0.3f, 0.2f);
                    break;
                case Keys.I:
                    body = new RigidCube(new MatterTree(), BOX_HALF, BOX_HALF, BOX_HALF);
                    name = "상자";
                    color = new Vertex3f(1.0f, 0.8f, 0.2f);
                    break;
                case Keys.Y:
                    body = new RigidCylinder(new MatterTree(), CYLINDER_RADIUS, CYLINDER_HEIGHT);
                    name = "원기둥";
                    color = new Vertex3f(0.3f, 0.8f, 1.0f);
                    break;
                default:
                    body = new RigidCone(new MatterTree(), CONE_RADIUS, CONE_HEIGHT);
                    name = "원뿔";
                    color = new Vertex3f(0.7f, 0.4f, 1.0f);
                    break;
            }

            Vertex3f start = pivot + forward * 1.0f + new Vertex3f(0, 0, 0.5f);
            body.Position = _physicsEngine.Area.ToLocal(start);
            body.Velocity = forward * THROW_SPEED + new Vertex3f(0, 0, 3.0f);
            if (key != Keys.U) body.Rotation = new Vertex3f(2.0f, 3.0f, 1.0f);
            body.Color = color;
            body.Life = THROW_LIFE;

            if (!_physicsEngine.Area.AddRigidBody(body)) return;   // 슬롯이 가득 차 밀어낼 물체도 없다
            _physicsEngine.Area.AddForce(body, new Gravity());

            _hudGroup.SetText("culled", $"{name} 던지기 (물체 {_physicsEngine.Area.RigidbodyCount}개)");
        }

        // ── 렌더링 ───────────────────────────────────────────────────
        /// <summary>BlitToScreen 에서 깊이를 복사한 뒤에 부른다 (지형에 가려지도록).</summary>
        private void RenderPhysics(Camera camera)
        {
            if (_physicsEngine == null) return;

            if (_physicsDepthTest) Gl.Enable(EnableCap.DepthTest);
            else Gl.Disable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);   // 앞 패스가 남긴 값에 기대지 않는다
            Gl.DepthMask(true);
            Gl.ColorMask(true, true, true, true);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            // 복사해 온 깊이(지형·풀·캐릭터)는 근거리 패스 클립으로 기록돼 있으므로 같은 클립으로 투영한다 (RenderActor 와 같음)
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = ACTOR_CLIP_NEAR;
            camera.FAR = ACTOR_CLIP_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            _physicsRenderer.Render(_physicsEngine.Area, vp);

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
        }

        private void DisposePhysics()
        {
            _physicsEngine = null;
            _characters = null;
            _testNpcSystem = null;
            _physicsRenderer?.Dispose();
            _physicsRenderer = null;
        }
    }
}
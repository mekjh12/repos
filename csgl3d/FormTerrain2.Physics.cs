using Common;
using Common.Abstractions;
using Geometry;
using GlWindow;
using OpenGL;
using Physics;
using Physics.Rendering;
using System;
using System.Windows.Forms;
using Terrain.Streamer;
using ZetaExt;

namespace csgl3d
{
    public partial class FormTerrain2
    {
        // ── 물리 테스트 (던지기 + 지형 충돌) ─────────────────────────
        // 지형 충돌은 엔진의 월드 콜라이더(TerrainHalfPlaneCollider)가 맡는다. 접촉은 엔진 해소기가 다른 강체 접촉과 함께 푼다.
        // 키: U=공, I=상자, Y=원기둥, T=원뿔 던지기, O=삭제, K=깊이검사 켜기/끄기, B=해소기 측정(화면이 잠시 멈춤), C=캐릭터 몸체 켜기/끄기
        // 물리 좌표는 _physics.WorldOrigin 기준의 지역 좌표다.
        // 엔진의 그리드 범위가 한정되어 있어 지형의 월드 좌표를 그대로 쓰지 않는다.
        // 원점에서 멀어지면 엔진을 새로 만들지 않고 RebaseOrigin 으로 원점만 옮긴다.

        private const float PHYSICS_STEP = 1.0f / 60.0f;    // 고정 시간 간격(초)
        private const int PHYSICS_MAX_STEPS = 2;             // 한 프레임에서 따라잡는 최대 횟수
        private const float THROW_SPEED = 15.0f;             // 던지는 속도 (m/s)
        private const float THROW_LIFE = 30.0f;              // 물체 수명 (초)
        private const float PHYSICS_AREA = 60.0f;            // 원점에서 이보다 멀어지면 원점을 옮긴다
        private const float BALL_RADIUS = 0.3f;
        private const float BOX_HALF = 0.3f;
        private const float CYLINDER_RADIUS = 0.25f;        // 원기둥 반지름
        private const float CYLINDER_HEIGHT = 0.8f;         // 원기둥 전체 높이
        private const float CONE_RADIUS = 0.3f;             // 원뿔 밑면 반지름
        private const float CONE_HEIGHT = 0.7f;             // 원뿔 전체 높이

        private const float CHARACTER_RADIUS = 0.3f;         // 캐릭터 물리 몸체 반지름 (나무 충돌 반지름과 같게)
        private const float CHARACTER_HEIGHT = 1.8f;         // 캐릭터 물리 몸체 전체 높이

        private const float TERRAIN_RESTITUTION = 0.35f;     // 지형 반발계수 (TerrainHalfPlaneCollider 에 넘긴다)
        private const float TERRAIN_FRICTION = 0.6f;         // 지형 마찰계수 (TerrainHalfPlaneCollider 에 넘긴다)

        private PhysicsActiveArea _physicsActiveArea;       // null = 아직 던진 물체 없음 (한 번 만들면 계속 쓴다)
        private PhysicsRenderer _physicsRenderer;
        private float _physicsAccumulator;
        private Keys _physicsRequest = Keys.None;            // 카메라가 필요하므로 Update 에서 처리
        private bool _physicsDepthTest = true;
        private CharacterBody _character;                    // 캐릭터 물리 몸체 (null = 한 번도 켠 적 없음)
        private bool _characterEnabled = true;              // 캐릭터 몸체를 물리 세계에 올려 두었는가

        /// <summary>Init3d 에서 부른다 (GL 컨텍스트 필요).</summary>
        private void InitPhysics()
        {
            _physicsRenderer = new PhysicsRenderer();

            // 캐릭터 충돌캡슐을 초기화한다.
            InitCharacter();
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
                case Keys.O:      // 던진 물체 삭제
                    _physicsActiveArea?.Clear();
                    _character?.Reset();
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

        private void UpdatePhysics(float duration, Camera camera)
        {
            if (_physicsRequest == Keys.C)
            {
                ToggleCharacter(camera);
                _physicsRequest = Keys.None;
            }
            else if (_physicsRequest != Keys.None)
            {
                Throw(camera, _physicsRequest);
                _physicsRequest = Keys.None;
            }

            if (_physicsActiveArea == null) return;

            UpdateCharacterBody(duration, camera);

            _physicsAccumulator = Math.Min(_physicsAccumulator + duration, PHYSICS_STEP * PHYSICS_MAX_STEPS);
            while (_physicsAccumulator >= PHYSICS_STEP)
            {
                _physicsActiveArea.Update(PHYSICS_STEP);
                _physicsAccumulator -= PHYSICS_STEP;
            }
        }

        // ── 엔진 준비 / 캐릭터 몸체 ──────────────────────────────────
        /// <summary>엔진이 없으면 만들고, 있으면 원점에서 멀어졌을 때 원점만 옮긴다.</summary>
        private void EnsureEngine(Vertex3f pivot)
        {
            if (_physicsActiveArea == null)
            {
                _physicsActiveArea = new PhysicsActiveArea();
                _physicsActiveArea.Init(-100, 100, 5);
                _physicsActiveArea.RebaseOrigin(pivot);
                _physicsActiveArea.AddWorldCollider(new TerrainHalfPlaneCollider((wx, wy) => _terrainStreamer.SampleHeight(wx, wy))
                {
                    Friction = TERRAIN_FRICTION,
                    Restitution = TERRAIN_RESTITUTION
                });
                _physicsActiveArea.AddWorldCollider(new VerticalCylinderCollider(QueryTreeCylinders));   // 나무 (MatterTree 의 마찰 0.5, 반발 0.4 가 기본값)
                _physicsAccumulator = 0.0f;
            }
            else
            {
                // 원점에서 멀어졌으면 원점만 옮긴다. 던져 둔 물체는 월드 위치 그대로 남는다.
                Vertex3f far = pivot - _physicsActiveArea.WorldOrigin;
                if (far.x * far.x + far.y * far.y > PHYSICS_AREA * PHYSICS_AREA)
                {
                    _physicsActiveArea.RebaseOrigin(far);
                }
            }
        }

        /// <summary>월드 사각형 안의 나무를 세운 원기둥으로 채운다. 나무 스트리머가 없으면 0.</summary>
        private int QueryTreeCylinders(float minX, float minY, float maxX, float maxY, float[] output)
        {
            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            return trees == null ? 0 : trees.QueryCylinders(minX, minY, maxX, maxY, output);
        }

        /// <summary>캐릭터 몸체를 켜거나 끈다. 끄면 엔진에서 빼지는 않고 위치 갱신만 멈춘다.</summary>
        private void ToggleCharacter(Camera camera)
        {
            _characterEnabled = !_characterEnabled;
            if (_characterEnabled)
            {
                EnsureEngine(camera.PivotPosition);
                if (_character == null) _character = new CharacterBody(CHARACTER_RADIUS, CHARACTER_HEIGHT);
                _character.Reset();
            }
            _hudGroup.SetText("culled", $"캐릭터 몸체 {(_characterEnabled ? "ON" : "OFF")}");
        }

        public void InitCharacter()
        {
            if (_characterEnabled)
            {
                if (_character == null) _character = new CharacterBody(CHARACTER_RADIUS, CHARACTER_HEIGHT);
                _character.Reset();
            }
            _hudGroup?.SetText("culled", $"캐릭터 몸체 {(_characterEnabled ? "ON" : "OFF")}");
        }

        /// <summary>캐릭터 몸체를 지금 발 위치로 옮긴다. 켜져 있고 지형 높이가 있을 때만.</summary>
        private void UpdateCharacterBody(float duration, Camera camera)
        {
            if (!_characterEnabled || _character == null) return;

            Vertex3f pivot = camera.PivotPosition;
            float? height = _terrainStreamer.SampleHeight(pivot.x, pivot.y);
            if (height == null) return;

            _character.Place(_physicsActiveArea, new Vertex3f(pivot.x, pivot.y, height.Value), duration);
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
            body.Position = start - _physicsActiveArea.WorldOrigin;
            body.Velocity = forward * THROW_SPEED + new Vertex3f(0, 0, 3.0f);
            if (key != Keys.U) body.Rotation = new Vertex3f(2.0f, 3.0f, 1.0f);
            body.Color = color;
            body.Life = THROW_LIFE;

            if (!_physicsActiveArea.AddRigidBody(body)) return;   // 슬롯이 가득 차 밀어낼 물체도 없다
            _physicsActiveArea.AddForce(body, new Gravity());

            _hudGroup.SetText("culled", $"{name} 던지기 (물체 {_physicsActiveArea.RigidbodyCount}개)");
        }

        // ── 렌더링 ───────────────────────────────────────────────────
        /// <summary>BlitToScreen 에서 깊이를 복사한 뒤에 부른다 (지형에 가려지도록).</summary>
        private void RenderPhysics(Camera camera)
        {
            if (_physicsActiveArea == null) return;

            if (_physicsDepthTest) Gl.Enable(EnableCap.DepthTest);
            else Gl.Disable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);   // 앞 패스가 남긴 값에 기대지 않는다
            Gl.DepthMask(true);
            Gl.ColorMask(true, true, true, true);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            Vertex3f worldOrigin = _physicsActiveArea.WorldOrigin;
            Matrix4x4f origin = Matrix4x4f.Identity;
            origin.Translate(worldOrigin.x, worldOrigin.y, worldOrigin.z);

            // 복사해 온 깊이(지형·풀·캐릭터)는 근거리 패스 클립으로 기록돼 있으므로 같은 클립으로 투영한다 (RenderActor 와 같음)
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = ACTOR_CLIP_NEAR;
            camera.FAR = ACTOR_CLIP_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            _physicsRenderer.Render(_physicsActiveArea, vp * origin, Matrix4x4f.Identity);

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
        }

        private void DisposePhysics()
        {
            _physicsActiveArea = null;
            _character = null;
            _characterEnabled = false;
            _physicsRenderer?.Dispose();
            _physicsRenderer = null;
        }
    }
}
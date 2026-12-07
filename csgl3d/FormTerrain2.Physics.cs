using Common;
using Common.Abstractions;
using Geometry;
using GlWindow;
using OpenGL;
using Physics;
using Physics.Rendering;
using System;
using System.Windows.Forms;
using ZetaExt;

namespace csgl3d
{
    public partial class FormTerrain2
    {
        // ── 물리 테스트 (던지기 + 지형 충돌) ─────────────────────────
        // 키: U=공, I=상자, Y=원기둥, T=원뿔 던지기, O=삭제, K=깊이검사 켜기/끄기
        // 물리 좌표는 _physicsOrigin 기준의 지역 좌표다.
        // 엔진의 그리드 범위가 한정되어 있어 지형의 월드 좌표를 그대로 쓰지 않는다.

        private const float PHYSICS_STEP = 1.0f / 60.0f;    // 고정 시간 간격(초)
        private const int PHYSICS_MAX_STEPS = 4;             // 한 프레임에서 따라잡는 최대 횟수
        private const float THROW_SPEED = 15.0f;             // 던지는 속도 (m/s)
        private const float THROW_LIFE = 30.0f;              // 물체 수명 (초)
        private const float PHYSICS_AREA = 60.0f;            // 원점에서 이보다 멀어지면 장면을 새로 만든다
        private const float BALL_RADIUS = 0.3f;
        private const float BOX_HALF = 0.3f;
        private const float CYLINDER_RADIUS = 0.25f;        // 원기둥 반지름
        private const float CYLINDER_HEIGHT = 0.8f;         // 원기둥 전체 높이
        private const float CONE_RADIUS = 0.3f;             // 원뿔 밑면 반지름
        private const float CONE_HEIGHT = 0.7f;             // 원뿔 전체 높이
        private const int RIM_SAMPLES = 8;                  // 원형 테두리 한 바퀴의 접촉 후보점 수
        private const int MAX_TERRAIN_HITS = 16;            // 한 물체의 최대 지형 접촉점 수 (원기둥: 테두리 2개)

        private const float TERRAIN_RESTITUTION = 0.35f;     // 반발계수
        private const float TERRAIN_FRICTION = 0.6f;         // 마찰계수
        private const int TERRAIN_ITERATIONS = 4;

        private PhysicEngine _physics;                       // null = 아직 던진 물체 없음
        private PhysicsRenderer _physicsRenderer;
        private Vertex3f _physicsOrigin;
        private float _physicsAccumulator;
        private Keys _physicsRequest = Keys.None;            // 카메라가 필요하므로 Update 에서 처리
        private bool _physicsDepthTest = true;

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
                case Keys.O:      // 던진 물체 삭제
                    _physics = null;
                    _hudGroup.SetText("culled", "던진 물체 삭제");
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
            if (_physicsRequest != Keys.None)
            {
                Throw(camera, _physicsRequest);
                _physicsRequest = Keys.None;
            }

            if (_physics == null) return;

            _physicsAccumulator = Math.Min(_physicsAccumulator + duration, PHYSICS_STEP * PHYSICS_MAX_STEPS);
            while (_physicsAccumulator >= PHYSICS_STEP)
            {
                _physics.Update(PHYSICS_STEP);
                CollideWithTerrain();
                _physicsAccumulator -= PHYSICS_STEP;
            }
        }

        // ── 던지기 ───────────────────────────────────────────────────
        private void Throw(Camera camera, Keys key)
        {
            Vertex3f pivot = camera.PivotPosition;

            float dx = pivot.x - _physicsOrigin.x;
            float dy = pivot.y - _physicsOrigin.y;
            if (_physics == null || dx * dx + dy * dy > PHYSICS_AREA * PHYSICS_AREA)
            {
                _physics = new PhysicEngine();
                _physics.Init(-100, 100, 5);
                _physicsOrigin = pivot;
                _physicsAccumulator = 0.0f;
            }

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
            body.Position = start - _physicsOrigin;
            body.Velocity = forward * THROW_SPEED + new Vertex3f(0, 0, 3.0f);
            if (key != Keys.U) body.Rotation = new Vertex3f(2.0f, 3.0f, 1.0f);
            body.Color = color;
            body.Life = THROW_LIFE;

            _physics.AddRigidBody(body);
            _physics.AddForce(body, new Gravity());

            _hudGroup.SetText("culled", $"{name} 던지기 (물체 {_physics.RigidbodyCount}개)");
        }

        // ── 지형 충돌 ────────────────────────────────────────────────
        private struct TerrainHit
        {
            public Vertex3f Point;      // 접촉점 (지역 좌표)
            public Vertex3f Normal;     // 지면 법선
            public float Depth;         // 관통 깊이
            public float Target;        // 충돌 후 목표 법선 속도
            public float Impulse;       // 누적 법선 충격량
        }

        private readonly TerrainHit[] _terrainHits = new TerrainHit[MAX_TERRAIN_HITS];

        private void CollideWithTerrain()
        {
            foreach (RigidBody body in _physics.RigidBodies)
            {
                int count = 0;

                if (body is RigidSphere sphere)
                {
                    Vertex3f p = body.Position;
                    if (TrySampleGround(p, out float h, out Vertex3f n))
                    {
                        float depth = sphere.Radius - (p.z - h) * n.z;
                        if (depth > 0) AddHit(ref count, p - n * sphere.Radius, n, depth);
                    }
                }
                else if (body is RigidCube cube)
                {
                    Matrix4x4f m = body.TransformMatrix;
                    for (int i = 0; i < 8; i++)
                    {
                        AddPointHit(ref count, m,
                            (i & 1) == 0 ? -cube.Xscale : cube.Xscale,
                            (i & 2) == 0 ? -cube.Yscale : cube.Yscale,
                            (i & 4) == 0 ? -cube.Zscale : cube.Zscale);
                    }
                }
                else if (body is RigidCylinder cylinder)
                {
                    // 위아래 두 원형 테두리의 점들이 지형에 닿는지 검사한다.
                    Matrix4x4f m = body.TransformMatrix;
                    float halfHeight = cylinder.Height * 0.5f;
                    AddRimHits(ref count, m, cylinder.Radius, -halfHeight);
                    AddRimHits(ref count, m, cylinder.Radius, halfHeight);
                }
                else if (body is RigidCone cone)
                {
                    // 밑면 테두리와 꼭짓점(+Z)이 지형에 닿는지 검사한다.
                    Matrix4x4f m = body.TransformMatrix;
                    float halfHeight = cone.Height * 0.5f;
                    AddRimHits(ref count, m, cone.Radius, -halfHeight);
                    AddPointHit(ref count, m, 0.0f, 0.0f, halfHeight);
                }

                if (count > 0) ResolveTerrainHits(body, count);
            }
        }

        private void AddHit(ref int count, Vertex3f point, Vertex3f normal, float depth)
        {
            if (count >= MAX_TERRAIN_HITS) return;
            _terrainHits[count++] = new TerrainHit { Point = point, Normal = normal, Depth = depth };
        }

        /// <summary>강체의 로컬 좌표점이 지면 아래에 있으면 접촉으로 추가한다.</summary>
        private void AddPointHit(ref int count, Matrix4x4f m, float lx, float ly, float lz)
        {
            Vertex4f w = m * new Vertex4f(lx, ly, lz, 1.0f);
            Vertex3f p = new Vertex3f(w.x, w.y, w.z);

            if (TrySampleGround(p, out float h, out Vertex3f n) && p.z < h)
                AddHit(ref count, p, n, (h - p.z) * n.z);
        }

        /// <summary>로컬 높이 z 의 원형 테두리를 RIM_SAMPLES 개의 점으로 나누어 접촉을 검사한다.</summary>
        private void AddRimHits(ref int count, Matrix4x4f m, float radius, float z)
        {
            for (int i = 0; i < RIM_SAMPLES; i++)
            {
                float angle = 2.0f * (float)Math.PI * i / RIM_SAMPLES;
                AddPointHit(ref count, m, radius * (float)Math.Cos(angle), radius * (float)Math.Sin(angle), z);
            }
        }

        /// <summary>지역 좌표 p 아래의 지면 높이(지역 좌표)와 법선을 구한다.</summary>
        private bool TrySampleGround(Vertex3f p, out float height, out Vertex3f normal)
        {
            const float D = 0.5f;
            float x = p.x + _physicsOrigin.x;
            float y = p.y + _physicsOrigin.y;

            height = 0.0f;
            normal = Vertex3f.UnitZ;

            float? h = _terrainStreamer.SampleHeight(x, y);
            if (h == null) return false;

            float hx0 = _terrainStreamer.SampleHeight(x - D, y) ?? h.Value;
            float hx1 = _terrainStreamer.SampleHeight(x + D, y) ?? h.Value;
            float hy0 = _terrainStreamer.SampleHeight(x, y - D) ?? h.Value;
            float hy1 = _terrainStreamer.SampleHeight(x, y + D) ?? h.Value;

            height = h.Value - _physicsOrigin.z;
            normal = new Vertex3f((hx0 - hx1) / (2 * D), (hy0 - hy1) / (2 * D), 1.0f).Normalized;
            return true;
        }

        /// <summary>접촉점마다 현재 속도를 다시 계산하며 충격량을 나누어 적용한다.</summary>
        private void ResolveTerrainHits(RigidBody body, int count)
        {
            int deepest = 0;
            for (int i = 0; i < count; i++)
            {
                float vn = body.GetWorldVelocity(_terrainHits[i].Point) * _terrainHits[i].Normal;
                _terrainHits[i].Target = vn < -1.0f ? -TERRAIN_RESTITUTION * vn : 0.0f;
                if (_terrainHits[i].Depth > _terrainHits[deepest].Depth) deepest = i;
            }

            for (int iteration = 0; iteration < TERRAIN_ITERATIONS; iteration++)
            {
                for (int i = 0; i < count; i++)
                {
                    Vertex3f point = _terrainHits[i].Point;
                    Vertex3f n = _terrainHits[i].Normal;

                    // 법선 방향 (누적 충격량은 음수가 될 수 없다)
                    float vn = body.GetWorldVelocity(point) * n;
                    float j = (_terrainHits[i].Target - vn) / body.GetVelocityPerUnitImpulse(point, n);
                    float total = Math.Max(0.0f, _terrainHits[i].Impulse + j);
                    j = total - _terrainHits[i].Impulse;
                    _terrainHits[i].Impulse = total;
                    ApplyImpulse(body, point, n * j);

                    // 마찰
                    Vertex3f v = body.GetWorldVelocity(point);
                    Vertex3f tangent = v - n * (v * n);
                    float speed = (float)Math.Sqrt(tangent * tangent);
                    if (speed < 0.0001f) continue;

                    tangent = tangent * (1.0f / speed);
                    float jt = speed / body.GetVelocityPerUnitImpulse(point, tangent);
                    jt = Math.Min(jt, TERRAIN_FRICTION * total / TERRAIN_ITERATIONS);
                    ApplyImpulse(body, point, tangent * -jt);
                }
            }

            // 가장 깊은 접촉만큼 지면 밖으로 밀어낸다.
            body.Position += _terrainHits[deepest].Normal * _terrainHits[deepest].Depth;
        }

        private static void ApplyImpulse(RigidBody body, Vertex3f point, Vertex3f impulse)
        {
            Vertex3f r = point - body.Position;
            body.Velocity += impulse * body.InverseMass;
            body.Rotation += body.InverseInertiaTensorWorld * r.Cross(impulse);
        }

        // ── 렌더링 ───────────────────────────────────────────────────
        /// <summary>BlitToScreen 에서 깊이를 복사한 뒤에 부른다 (지형에 가려지도록).</summary>
        private void RenderPhysics(Camera camera)
        {
            if (_physics == null) return;

            if (_physicsDepthTest) Gl.Enable(EnableCap.DepthTest);
            else Gl.Disable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);   // 앞 패스가 남긴 값에 기대지 않는다
            Gl.DepthMask(true);
            Gl.ColorMask(true, true, true, true);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            Matrix4x4f origin = Matrix4x4f.Identity;
            origin.Translate(_physicsOrigin.x, _physicsOrigin.y, _physicsOrigin.z);

            // 복사해 온 깊이(지형·풀·캐릭터)는 근거리 패스 클립으로 기록돼 있으므로 같은 클립으로 투영한다 (RenderActor 와 같음)
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = ACTOR_CLIP_NEAR;
            camera.FAR = ACTOR_CLIP_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            _physicsRenderer.Render(_physics, vp * origin, Matrix4x4f.Identity);

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
        }

        private void DisposePhysics()
        {
            _physics = null;
            _physicsRenderer?.Dispose();
            _physicsRenderer = null;
        }
    }
}
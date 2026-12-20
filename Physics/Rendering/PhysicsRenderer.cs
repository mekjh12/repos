using OpenGL;
using System;
using System.Collections.Generic;

namespace Physics.Rendering
{
    public class PhysicsRenderer : IDisposable
    {
        class Mesh : IDisposable
        {
            readonly uint _vao, _vbo;
            readonly int _count;

            public Mesh(List<float> v)
            {
                float[] data = v.ToArray();
                _count = data.Length / 3;
                _vao = Gl.GenVertexArray();
                _vbo = Gl.GenBuffer();
                Gl.BindVertexArray(_vao);
                Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
                Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(data.Length * sizeof(float)), data, BufferUsage.StaticDraw);
                Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 0, IntPtr.Zero);
                Gl.EnableVertexAttribArray(0);
                Gl.BindVertexArray(0);
                Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            }

            public void Draw()
            {
                Gl.BindVertexArray(_vao);
                Gl.DrawArrays(OpenGL.PrimitiveType.Triangles, 0, _count);
                Gl.BindVertexArray(0);
            }

            public void Dispose()
            {
                Gl.DeleteVertexArrays(_vao);
                Gl.DeleteBuffers(_vbo);
            }
        }

        readonly ColorShader _shader = new ColorShader();
        readonly Mesh _cube = new Mesh(CubeVertices());
        readonly Mesh _rect = new Mesh(RectVertices());
        readonly Mesh _sphere = new Mesh(SphereVertices(16, 24));
        readonly Mesh _cylinder = new Mesh(CylinderVertices(24));
        readonly Mesh _cone = new Mesh(ConeVertices(24));

        /// <summary>
        /// 영역의 강체와 입자를 그린다.
        /// - 강체와 입자의 위치는 영역의 지역 좌표이므로, 월드 기준 viewProj 에 `area.WorldOrigin` 이동을 여기서 곱한다
        /// </summary>
        /// <param name="area">그릴 물리 활성 영역</param>
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬</param>
        public void Render(PhysicsActiveArea area, Matrix4x4f viewProj)
        {
            Vertex3f origin = area.WorldOrigin;
            Matrix4x4f localToWorld = Matrix4x4f.Identity;
            localToWorld.Translate(origin.x, origin.y, origin.z);

            _shader.Bind();
            _shader.LoadViewProj(viewProj * localToWorld);

            // 열거자 객체를 만들지 않도록 슬롯을 인덱스로 훑는다.
            int slotCount = area.RigidBodySlotCount;
            for (int i = 0; i < slotCount; i++)
            {
                RigidBody body = area.GetRigidBodyAt(i);
                if (body == null) continue;
                if (!body.Visible) continue;

                Gl.Disable(EnableCap.CullFace);

                if (body is RigidCube cube)
                    Draw(_cube, body, cube.Xscale, cube.Yscale, cube.Zscale);
                else if (body is RigidSphere sphere)
                    Draw(_sphere, body, sphere.Radius, sphere.Radius, sphere.Radius);
                else if (body is RigidCylinder cylinder)
                    Draw(_cylinder, body, cylinder.Radius, cylinder.Radius, cylinder.Height);
                else if (body is RigidCone cone)
                    Draw(_cone, body, cone.Radius, cone.Radius, cone.Height, (cone.BaseZ + cone.ApexZ) * 0.5f);   // 메시는 기하 중심 기준이라 무게중심 원점에서 +h/4 이동
                else if (body is RigidCapsule capsule)
                    DrawCapsule(body, capsule.Radius, capsule.HalfLength);
                else if (body is RigidPlane plane)
                {
                    if (plane.IsHalfPlane) Gl.Enable(EnableCap.CullFace);
                    Draw(_rect, body, plane.Width * 0.5f, plane.Height * 0.5f, 1.0f);
                }
            }

            Gl.Disable(EnableCap.CullFace);

            IReadOnlyList<Particle> particles = area.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                Matrix4x4f model = Matrix4x4f.Identity;
                model.Translate(p.Position.x, p.Position.y, p.Position.z);
                model.Scale(p.HalfSize, p.HalfSize, p.HalfSize);
                _shader.LoadModel(model);
                _shader.LoadColor(p.Color);
                _cube.Draw();
            }

            _shader.Unbind();
        }

        public void Dispose()
        {
            _cube.Dispose();
            _rect.Dispose();
            _sphere.Dispose();
            _cylinder.Dispose();
            _cone.Dispose();
            _shader.Dispose();
        }

        // zOffset: 메시를 강체의 로컬 z축 방향으로 옮길 거리 (메시 중심이 강체 원점이 아닌 원뿔에서 사용)
        void Draw(Mesh mesh, RigidBody body, float sx, float sy, float sz, float zOffset = 0.0f)
        {
            Matrix4x4f scale = Matrix4x4f.Identity;
            if (zOffset != 0.0f) scale.Translate(0.0f, 0.0f, zOffset);
            scale.Scale(sx, sy, sz);
            _shader.LoadModel(body.TransformMatrix * scale);
            _shader.LoadColor(body.Color);
            mesh.Draw();
        }

        // 캡슐 = 가운데 원기둥 + 양 끝 구. 구는 반구 부분만 바깥에 보이므로 안쪽 절반은 원기둥에 가려진다.
        void DrawCapsule(RigidBody body, float radius, float halfLength)
        {
            if (halfLength > 0.0f) Draw(_cylinder, body, radius, radius, halfLength * 2.0f);
            Draw(_sphere, body, radius, radius, radius, halfLength);
            Draw(_sphere, body, radius, radius, radius, -halfLength);
        }

        static void Add(List<float> v, params float[] values) => v.AddRange(values);

        // XY 평면의 사각형, +Z에서 볼 때 반시계 방향
        static List<float> RectVertices()
        {
            var v = new List<float>();
            Add(v, -1, -1, 0, 1, -1, 0, 1, 1, 0);
            Add(v, -1, -1, 0, 1, 1, 0, -1, 1, 0);
            return v;
        }

        static List<float> CubeVertices()
        {
            var v = new List<float>();
            int[,] quad = { { -1, -1 }, { 1, -1 }, { 1, 1 }, { -1, -1 }, { 1, 1 }, { -1, 1 } };

            for (int axis = 0; axis < 3; axis++)
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 0; i < 6; i++)
                    {
                        float[] p = new float[3];
                        p[axis] = side;
                        p[(axis + 1) % 3] = quad[i, 0];
                        p[(axis + 2) % 3] = quad[i, 1];
                        v.AddRange(p);
                    }
            return v;
        }

        static List<float> SphereVertices(int stacks, int slices)
        {
            var v = new List<float>();

            void Point(int i, int j)
            {
                double theta = Math.PI * i / stacks;
                double phi = 2 * Math.PI * j / slices;
                Add(v, (float)(Math.Sin(theta) * Math.Cos(phi)),
                       (float)(Math.Sin(theta) * Math.Sin(phi)),
                       (float)Math.Cos(theta));
            }

            for (int i = 0; i < stacks; i++)
                for (int j = 0; j < slices; j++)
                {
                    Point(i, j); Point(i + 1, j); Point(i + 1, j + 1);
                    Point(i, j); Point(i + 1, j + 1); Point(i, j + 1);
                }
            return v;
        }

        // 반지름 1, 높이 1 (z: -0.5 ~ 0.5)
        static List<float> CylinderVertices(int slices)
        {
            var v = new List<float>();

            for (int i = 0; i < slices; i++)
            {
                double a = 2 * Math.PI * i / slices;
                double b = 2 * Math.PI * (i + 1) / slices;
                float ax = (float)Math.Cos(a), ay = (float)Math.Sin(a);
                float bx = (float)Math.Cos(b), by = (float)Math.Sin(b);

                Add(v, ax, ay, -0.5f, bx, by, -0.5f, bx, by, 0.5f);
                Add(v, ax, ay, -0.5f, bx, by, 0.5f, ax, ay, 0.5f);
                Add(v, 0, 0, 0.5f, ax, ay, 0.5f, bx, by, 0.5f);
                Add(v, 0, 0, -0.5f, bx, by, -0.5f, ax, ay, -0.5f);
            }
            return v;
        }

        // 밑면 반지름 1, 높이 1 (z: -0.5 ~ 0.5), 꼭짓점은 +Z쪽
        static List<float> ConeVertices(int slices)
        {
            var v = new List<float>();

            for (int i = 0; i < slices; i++)
            {
                double a = 2 * Math.PI * i / slices;
                double b = 2 * Math.PI * (i + 1) / slices;
                float ax = (float)Math.Cos(a), ay = (float)Math.Sin(a);
                float bx = (float)Math.Cos(b), by = (float)Math.Sin(b);

                Add(v, ax, ay, -0.5f, bx, by, -0.5f, 0, 0, 0.5f);
                Add(v, 0, 0, -0.5f, bx, by, -0.5f, ax, ay, -0.5f);
            }
            return v;
        }
    }
}
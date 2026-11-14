using Model3d;
using OpenGL;
using System.Collections.Generic;
using Pose = Common.Mathematics.Pose;

namespace Foliage.LSystem
{
    /// <summary>
    /// 간단한 L-System 기반 꽃/잎/크로커스 메시를 생성한다.
    /// TreeLoader와 달리 가지 없이 꽃잎·잎 형태를 직접 만든다.
    /// </summary>
    public class LoaderLSystem
    {
        // ----------------------------------------------------------------
        // 공통 헬퍼
        // ----------------------------------------------------------------

        /// <summary>RawModel3d를 GPU에 업로드한다 (vertex+texcoord, 별도 VBO).</summary>
        private static RawModel3d UploadModel(List<float> positions, List<float> texcoords,
            string debugName = "")
        {
            float[] pos = positions.ToArray();
            float[] tex = texcoords.ToArray();

            // 속성별 별도 VBO: slot 0 = position(3), slot 1 = texcoord(2)
            uint vao = GpuLoader.StoreDataInAttributeList(RawModel3d.UNIFORM_LOCATION_ATRRIBUTE_NUMBER.VERTEX, 3, pos);
            GpuLoader.StoreDataInAttributeList(RawModel3d.UNIFORM_LOCATION_ATRRIBUTE_NUMBER.TEXCOORD, 2, tex);

            int vertCount = pos.Length / 3;
            RawModel3d model = new RawModel3d(vao, pos) { IsDrawElement = false };
            model.VertexCount = vertCount;
            return model;
        }

        // ----------------------------------------------------------------
        // 1. 장미 잎 (Load3dRoseLeaf)
        // ----------------------------------------------------------------

        /// <summary>장미 나선형 꽃잎 메시를 생성한다.</summary>
        // ① 수정: GlobalParam을 static에서 꺼내지 않고 직접 주입받는다.
        public static RawModel3d Load3dRoseLeaf(MString sentence, GlobalParam g)
        {
            List<float> positions = new List<float>();
            List<float> texcoords = new List<float>();

            Pose pose = new Pose(ZetaExt.Quaternion4.Identity, Vertex3f.Zero);

            float stepLen = g.ContainsKey("stepLen") ? g["stepLen"] : 1.0f;
            float leafSize = g.ContainsKey("leafSize") ? g["leafSize"] : 0.5f;

            Stack<Pose> stack = new Stack<Pose>();

            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                float param = c.Length > 0 ? c[0] : 0.0f;

                Vertex3f fwd = pose.Forward();
                Vertex3f up = pose.Up();
                Vertex3f left = pose.Left();

                if (c.Alphabet == "F")
                {
                    Vertex3f start = pose.Position;
                    float r = param > 0 ? param : stepLen;
                    pose.Position = start + fwd * r;

                    // 선분을 얇은 사각형 두 삼각형으로 표현
                    Vertex3f perp = left * leafSize;
                    AddQuad(positions, texcoords, start - perp, start + perp,
                        pose.Position + perp, pose.Position - perp);
                }
                else if (c.Alphabet == "+")
                    pose.Quaternion = up.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-")
                    pose.Quaternion = up.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&")
                    pose.Quaternion = left.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^")
                    pose.Quaternion = left.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "\\")
                    pose.Quaternion = fwd.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "/")
                    pose.Quaternion = fwd.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "[")
                    stack.Push(pose);
                else if (c.Alphabet == "]" && stack.Count > 0)
                    pose = stack.Pop();
            }

            return UploadModel(positions, texcoords, "RoseLeaf");
        }

        // ----------------------------------------------------------------
        // 2. 단순 잎 (Load3dLeaf)
        // ----------------------------------------------------------------

        /// <summary>단순 잎 메시를 생성한다.</summary>
        public static RawModel3d Load3dLeaf(MString sentence, GlobalParam g)
        {
            List<float> positions = new List<float>();
            List<float> texcoords = new List<float>();

            Pose pose = new Pose(ZetaExt.Quaternion4.Identity, Vertex3f.Zero);

            float stepLen = g.ContainsKey("stepLen") ? g["stepLen"] : 1.0f;
            float leafWidth = g.ContainsKey("leafWidth") ? g["leafWidth"] : 0.3f;

            Stack<Pose> stack = new Stack<Pose>();

            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                float param = c.Length > 0 ? c[0] : 0.0f;

                Vertex3f fwd = pose.Forward();
                Vertex3f up = pose.Up();
                Vertex3f left = pose.Left();

                if (c.Alphabet == "F" || c.Alphabet == "G")
                {
                    Vertex3f start = pose.Position;
                    float r = param > 0 ? param : stepLen;
                    pose.Position = start + fwd * r;

                    Vertex3f perp = left * leafWidth;
                    AddQuad(positions, texcoords, start - perp, start + perp,
                        pose.Position + perp, pose.Position - perp);
                }
                else if (c.Alphabet == "+")
                    pose.Quaternion = up.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-")
                    pose.Quaternion = up.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&")
                    pose.Quaternion = left.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^")
                    pose.Quaternion = left.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "[")
                    stack.Push(pose);
                else if (c.Alphabet == "]" && stack.Count > 0)
                    pose = stack.Pop();
            }

            return UploadModel(positions, texcoords, "Leaf");
        }

        // ----------------------------------------------------------------
        // 3. 크로커스 꽃 (Load3dCrocuses)
        // ----------------------------------------------------------------

        /// <summary>크로커스(꽃잎 여러 장) 메시를 생성한다.</summary>
        public static RawModel3d Load3dCrocuses(MString sentence, GlobalParam g)
        {
            List<float> positions = new List<float>();
            List<float> texcoords = new List<float>();

            Pose pose = new Pose(ZetaExt.Quaternion4.Identity, Vertex3f.Zero);

            float stepLen = g.ContainsKey("stepLen") ? g["stepLen"] : 1.0f;
            float petalSize = g.ContainsKey("petalSize") ? g["petalSize"] : 0.4f;

            Stack<Pose> stack = new Stack<Pose>();

            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                float param = c.Length > 0 ? c[0] : 0.0f;

                Vertex3f fwd = pose.Forward();
                Vertex3f up = pose.Up();
                Vertex3f left = pose.Left();

                if (c.Alphabet == "F")
                {
                    Vertex3f start = pose.Position;
                    float r = param > 0 ? param : stepLen;
                    pose.Position = start + fwd * r;

                    Vertex3f perp = left * petalSize;
                    AddQuad(positions, texcoords, start - perp, start + perp,
                        pose.Position + perp, pose.Position - perp);
                }
                else if (c.Alphabet == "P")
                {
                    // 꽃잎 돌출부: 현재 방향 기준으로 타원형 삼각형 팬 (간략화)
                    AddPetal(positions, texcoords, pose, left, petalSize);
                }
                else if (c.Alphabet == "+")
                    pose.Quaternion = up.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-")
                    pose.Quaternion = up.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&")
                    pose.Quaternion = left.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^")
                    pose.Quaternion = left.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "[")
                    stack.Push(pose);
                else if (c.Alphabet == "]" && stack.Count > 0)
                    pose = stack.Pop();
            }

            return UploadModel(positions, texcoords, "Crocuses");
        }

        // ----------------------------------------------------------------
        // 4. Aono-Kunii 모델 (Load3dByAonoKunii)
        // ----------------------------------------------------------------

        /// <summary>Aono &amp; Kunii (1984) 식물 성장 모델 메시를 생성한다.</summary>
        public static RawModel3d Load3dByAonoKunii(MString sentence, GlobalParam g)
        {
            List<float> positions = new List<float>();
            List<float> texcoords = new List<float>();

            Pose pose = new Pose(ZetaExt.Quaternion4.Identity, Vertex3f.Zero);

            float stepLen = g.ContainsKey("stepLen") ? g["stepLen"] : 1.0f;
            float leafWidth = g.ContainsKey("leafWidth") ? g["leafWidth"] : 0.25f;

            Stack<Pose> stack = new Stack<Pose>();

            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                float param = c.Length > 0 ? c[0] : 0.0f;

                Vertex3f fwd = pose.Forward();
                Vertex3f up = pose.Up();
                Vertex3f left = pose.Left();

                if (c.Alphabet == "F")
                {
                    Vertex3f start = pose.Position;
                    float r = param > 0 ? param : stepLen;
                    pose.Position = start + fwd * r;

                    Vertex3f perp = left * leafWidth;
                    AddQuad(positions, texcoords, start - perp, start + perp,
                        pose.Position + perp, pose.Position - perp);
                }
                else if (c.Alphabet == "+")
                    pose.Quaternion = up.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-")
                    pose.Quaternion = up.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&")
                    pose.Quaternion = left.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^")
                    pose.Quaternion = left.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "\\")
                    pose.Quaternion = fwd.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "/")
                    pose.Quaternion = fwd.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "|")
                    pose.Quaternion = up.Rotate(180f).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "[")
                    stack.Push(pose);
                else if (c.Alphabet == "]" && stack.Count > 0)
                    pose = stack.Pop();
            }

            return UploadModel(positions, texcoords, "AonoKunii");
        }

        // ----------------------------------------------------------------
        // 5. Honda 모델 (Load3dByHonda)
        // ----------------------------------------------------------------

        /// <summary>Honda (1971) 나뭇가지 분지 모델 메시를 생성한다.</summary>
        public static RawModel3d Load3dByHonda(MString sentence, GlobalParam g)
        {
            List<float> positions = new List<float>();
            List<float> texcoords = new List<float>();

            Pose pose = new Pose(ZetaExt.Quaternion4.Identity, Vertex3f.Zero);

            float stepLen = g.ContainsKey("stepLen") ? g["stepLen"] : 1.0f;
            float branchW = g.ContainsKey("branchW") ? g["branchW"] : 0.15f;

            Stack<Pose> stack = new Stack<Pose>();

            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                float param = c.Length > 0 ? c[0] : 0.0f;

                Vertex3f fwd = pose.Forward();
                Vertex3f up = pose.Up();
                Vertex3f left = pose.Left();

                if (c.Alphabet == "F" || c.Alphabet == "A" || c.Alphabet == "B")
                {
                    Vertex3f start = pose.Position;
                    float r = param > 0 ? param : stepLen;
                    pose.Position = start + fwd * r;

                    Vertex3f perp = left * branchW;
                    AddQuad(positions, texcoords, start - perp, start + perp,
                        pose.Position + perp, pose.Position - perp);
                }
                else if (c.Alphabet == "+")
                    pose.Quaternion = up.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-")
                    pose.Quaternion = up.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&")
                    pose.Quaternion = left.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^")
                    pose.Quaternion = left.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "\\")
                    pose.Quaternion = fwd.Rotate(param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "/")
                    pose.Quaternion = fwd.Rotate(-param).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "[")
                    stack.Push(pose);
                else if (c.Alphabet == "]" && stack.Count > 0)
                    pose = stack.Pop();
            }

            return UploadModel(positions, texcoords, "Honda");
        }

        // ----------------------------------------------------------------
        // 도형 헬퍼
        // ----------------------------------------------------------------

        /// <summary>4꼭짓점 사각형을 두 삼각형으로 추가한다 (CCW).</summary>
        private static void AddQuad(List<float> pos, List<float> tex,
            Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d)
        {
            // 삼각형 1: a-b-c
            AddVertex(pos, tex, a, new Vertex2f(0, 0));
            AddVertex(pos, tex, b, new Vertex2f(1, 0));
            AddVertex(pos, tex, c, new Vertex2f(1, 1));
            // 삼각형 2: a-c-d
            AddVertex(pos, tex, a, new Vertex2f(0, 0));
            AddVertex(pos, tex, c, new Vertex2f(1, 1));
            AddVertex(pos, tex, d, new Vertex2f(0, 1));
        }

        /// <summary>꽃잎 팬(부채꼴)을 추가한다.</summary>
        private static void AddPetal(List<float> pos, List<float> tex,
            Pose pose, Vertex3f leftAxis, float size)
        {
            Vertex3f center = pose.Position;
            Vertex3f fwd = pose.Forward();
            int segments = 8;
            float arc = 180.0f / segments;

            Vertex3f prev = center + leftAxis * size;
            for (int i = 1; i <= segments; i++)
            {
                Vertex3f next = center + fwd.Rotate(leftAxis, arc * i).Normalized * size;
                AddVertex(pos, tex, center, new Vertex2f(0.5f, 0.5f));
                AddVertex(pos, tex, prev, new Vertex2f(0, 0));
                AddVertex(pos, tex, next, new Vertex2f(1, 1));
                prev = next;
            }
        }

        private static void AddVertex(List<float> pos, List<float> tex,
            Vertex3f p, Vertex2f uv)
        {
            pos.Add(p.x); pos.Add(p.y); pos.Add(p.z);
            tex.Add(uv.x); tex.Add(uv.y);
        }
    }
}
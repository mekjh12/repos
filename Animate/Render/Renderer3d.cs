using Camera3d;
using Common.Abstractions;
using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Animate
{
    public static class Renderer3d
    {
        #region 기본 3D 모델
        public static RawModel3d Point = Loader3d.LoadPoint(0, 0, 0);
        /// <summary>기본 라인 모델</summary>
        public static RawModel3d Line = Loader3d.LoadLine(0, 0, 0, 1, 0, 0);
        /// <summary>Z축 방향 라인 모델</summary>
        public static RawModel3d LineZ = Loader3d.LoadLine(0, 0, 0, 0, 0, 1);
        /// <summary>기본 큐브 모델</summary>
        public static RawModel3d Cube = Loader3d.LoadCube();
        /// <summary>기본 원뿔 모델 (4면체, 높이 3.0)</summary>
        public static RawModel3d Cone = Loader3d.LoadCone(4, 1.0f, 3.0f, false);
        /// <summary>기본 구체 모델 (반지름 1, 6면체)</summary>
        public static RawModel3d Sphere = Loader3d.LoadSphere(r: 1, piece: 6);
        /// <summary>지구본 모델 (반지름 1, 20면체)</summary>
        public static RawModel3d Earth = Loader3d.LoadSphere(r: 1, piece: 20);
        /// <summary>기본 사각형 모델</summary>
        public static RawModel3d Rect = Loader3d.LoadPlane();
        /// <summary>기본 쿼드 모델</summary>
        public static RawModel3d Quad = Loader3d.LoadQuad();
        /// <summary>기본 좌표축 모델</summary>
        public static RawModel3d Axis = Loader3d.LoadAxis(1);
        /// <summary>기본 실린더 모델 (12면체)</summary>
        public static RawModel3d Cylinder = Loader3d.LoadPrism(12, 1, 1, 1, Matrix4x4f.Identity);
        #endregion


        private static uint _lineVAO = 0; // RenderLine 전용 VAO
        private static uint _lineVBO = 0; // RenderLine 전용 VBO
        private static readonly float[] _lineVertices = new float[6]; // RenderLine 이 매번 새로 만들지 않도록 재사용하는 버퍼

        /// <summary>
        /// 두 점 사이에 선 하나를 그린다
        /// > 첫 호출에서 VAO / VBO 를 만들고 이후에는 정점 6개짜리 버퍼를 재사용한다
        /// ! `Animate.ColorShader` 가 필요하다. 다른 `ColorShader`(예: `Shader.ColorShader`)로는 부를 수 없다
        /// </summary>
        /// <param name="shader">선 색을 그리는 셰이더</param>
        /// <param name="camera">카메라</param>
        /// <param name="start">시작점 (월드)</param>
        /// <param name="end">끝점 (월드)</param>
        /// <param name="color">색</param>
        /// <param name="thick">선 두께 (픽셀)</param>
        public static void RenderLine(ColorShader shader, Camera camera, Vertex3f start, Vertex3f end,
                                       Vertex4f color, float thick)
        {
            // 첫 실행 시 VAO 생성
            if (_lineVAO == 0)
            {
                _lineVAO = Gl.GenVertexArray();
                _lineVBO = Gl.GenBuffer();
                Gl.BindVertexArray(_lineVAO);
                Gl.BindBuffer(BufferTarget.ArrayBuffer, _lineVBO);
                Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(sizeof(float) * 6),
                              null, BufferUsage.DynamicDraw);
                Gl.EnableVertexAttribArray(0);
                Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 0, IntPtr.Zero);
                Gl.BindVertexArray(0);
            }

            shader.Bind();
            shader.LoadColor(color);

            // 버퍼 데이터 업데이트
            float[] vertices = _lineVertices;
            vertices[0] = start.x; vertices[1] = start.y; vertices[2] = start.z;
            vertices[3] = end.x; vertices[4] = end.y; vertices[5] = end.z;

            Gl.BindVertexArray(_lineVAO);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _lineVBO);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero,
                             (uint)(sizeof(float) * vertices.Length), vertices);

            Gl.LineWidth(thick);
            shader.LoadMvp(camera.ProjectiveMatrix * camera.ViewMatrix);

            Gl.DrawArrays(PrimitiveType.Lines, 0, 2);

            Gl.LineWidth(1.0f);
            Gl.BindVertexArray(0);
            shader.Unbind();
        }

        public static void RenderBone(AxisShader shader, ColorShader cshader, Camera camera, IAnimActor actor, Bone bone,
            float lineWidth = 2.0f, float axisLength = 30.0f)
        {
            Matrix4x4f vp = camera.VPMatrix;
            int boneIndex = bone.Index;
            Matrix4x4f rootTransform = actor.Animator.RootTransforms[boneIndex];
            shader.RenderAxes(actor.ModelMatrix, rootTransform, vp, axisLength, lineWidth);

            Matrix4x4f finalMatrix = actor.ModelMatrix * rootTransform;
            Vertex3f p = finalMatrix.Position;
            Renderer3d.RenderPoint(cshader, p, camera, new Vertex4f(0, 1, 1, 1), 0.02f);
        }

        public static void RenderPoint(ColorShader shader, Vertex3f point, Camera camera, Vertex4f color, float size = 0.1f)
        {
            shader.Bind();
            shader.LoadColor(color);
            shader.LoadMvp(camera.ProjectiveMatrix * camera.ViewMatrix * Matrix4x4f.Translated(point.x, point.y, point.z) * Matrix4x4f.Scaled(size, size, size));
            Gl.BindVertexArray(Sphere.VAO);
            Gl.EnableVertexAttribArray(0);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, Sphere.VertexCount);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            shader.Unbind();
        }

        // 1단계: 아이템 대신 간단한 큐브로 테스트
        public static void TestRenderSimpleCube(AnimateShader shader, Matrix4x4f model, Matrix4x4f vp,
            Matrix4x4f[] boneTransforms, int testBoneIndex)
        {
            shader.Bind();
            shader.LoadIsSkinningEnabled(false);

            shader.LoadVPMatrix(vp);
            shader.LoadModelMatrix(model);


            // 테스트용: 특정 본 위치에 간단한 형태 렌더링
            Matrix4x4f testScale = Matrix4x4f.Scaled(10.1f, 10.1f, 10.1f); // 작은 크기로 테스트


            Matrix4x4f testTransform = boneTransforms[52];
            shader.LoadPMatrix(testTransform * testScale);

            // 기본 큐브 렌더링 (텍스처 없이)
            Gl.BindVertexArray(Renderer3d.Cube.VAO);
            Gl.EnableVertexAttribArray(0);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, Renderer3d.Cube.VertexCount);

            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            shader.Unbind();
        }

        public static void RenderRigidBody(AnimateShader shader, Matrix4x4f model, Matrix4x4f vp,
            List<ItemAttachment> items, Matrix4x4f[] boneTransforms)
        {
            // GC 압박을 줄이기 위하여 model과 vp는 GPU에서 계산한다.
            shader.Bind();
            shader.LoadVPMatrix(vp);
            shader.LoadModelMatrix(model);
            shader.LoadIsSkinningEnabled(false);

            foreach (ItemAttachment item in items)
            {
                if (item.BoneIndex < 0) continue;

                Matrix4x4f testTransform = boneTransforms[item.BoneIndex] * item.LocalTransform;
                shader.LoadPMatrix(testTransform);

                Gl.BindVertexArray(item.Model.VAO);
                Gl.EnableVertexAttribArray(0);
                Gl.EnableVertexAttribArray(1);
                Gl.EnableVertexAttribArray(2);

                if (item.Model is TexturedModel)
                {
                    if (item.Model.Texture != null)
                    {
                        shader.LoadDiffuseMap(TextureUnit.Texture0, item.Model.Texture.TextureID);
                    }
                }

                if (item.Model.IsDrawElement)
                {
                    Gl.DrawElements(PrimitiveType.Triangles, item.Model.VertexCount, DrawElementsType.UnsignedInt, System.IntPtr.Zero);
                }
                else
                {
                    Gl.DrawArrays(PrimitiveType.Triangles, 0, item.Model.VertexCount);
                }

                Gl.DisableVertexAttribArray(0);
                Gl.DisableVertexAttribArray(1);
                Gl.DisableVertexAttribArray(2);
                Gl.BindVertexArray(0);
            }

            shader.Unbind();
        }

        /// <summary>모델의 VAO 를 묶는다. 스키닝이 읽는 정점 속성은 처음 한 번만 켠다.</summary>
        internal static void BindSkinModel(TexturedModel model)
        {
            Gl.BindVertexArray(model.VAO);
            if (model.IsSkinReady) return;

            model.IsSkinReady = true;
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);
            Gl.EnableVertexAttribArray(2);
            Gl.EnableVertexAttribArray(4);
            Gl.EnableVertexAttribArray(5);
        }

        public static void RenderSkinning(AnimateShader shader, Matrix4x4f model, Matrix4x4f vp, List<TexturedModel> texturedModels, Matrix4x4f[] finalAnimatedBoneMatrices, List<Vertex4f> dyes = null)
        {
            shader.Bind();
            shader.LoadVPMatrix(vp);
            shader.LoadModelMatrix(model);
            shader.LoadIsSkinningEnabled(true);
            shader.LoadAllBoneMatrices(finalAnimatedBoneMatrices);

            for (int i = 0; i < texturedModels.Count; i++)
            {
                TexturedModel texturedModel = texturedModels[i];
                BindSkinModel(texturedModel);
                shader.LoadDye(dyes != null ? dyes[i] : new Vertex4f(1.0f, 1.0f, 1.0f, 0.0f));

                // 텍스처 바인딩을 드로우 직전으로 이동
                if (texturedModel.Texture != null)
                {
                    shader.LoadDiffuseMap(TextureUnit.Texture0, texturedModel.Texture.TextureID);
                }

                // 즉시 드로우
                if (texturedModel.IsDrawElement)
                {
                    Gl.DrawElements(PrimitiveType.Triangles, texturedModel.VertexCount, DrawElementsType.UnsignedInt, System.IntPtr.Zero);
                }
                else
                {
                    Gl.DrawArrays(PrimitiveType.Triangles, 0, texturedModel.VertexCount);
                }

                // 속성은 켠 채로 둔다. 그릴 때마다 끄고 켜면 드라이버가 정점 설정을 매번 다시 확인한다
                Gl.BindVertexArray(0);
            }

            shader.Unbind();
        }

        public static void RenderLocalAxis(ColorShader shader, Matrix4x4f mat, Matrix4x4f vp, float thick = 1.0f)
        {
            Gl.Disable(EnableCap.DepthTest);
            shader.Bind();
            Gl.LineWidth(thick);
            Gl.BindVertexArray(Renderer3d.Line.VAO);
            Gl.EnableVertexAttribArray(0);

            Matrix4x4f mvp = vp * mat * Matrix4x4f.Scaled(10, 10, 10);

            shader.LoadMvp(mvp);
            shader.LoadColor(new Vertex4f(1, 0, 0, 1)); // red
            Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);

            shader.LoadMvp(mvp * Matrix4x4f.RotatedZ(90));
            shader.LoadColor(new Vertex4f(0, 1, 0, 1)); // green
            Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);

            shader.LoadMvp(mvp * Matrix4x4f.RotatedY(-90));
            shader.LoadColor(new Vertex4f(0, 0, 1, 1)); // blue
            Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);

            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            shader.Unbind();
            Gl.Enable(EnableCap.DepthTest);
            Gl.LineWidth(1.0f);
        }


        public static void RenderLocalAxis(ColorShader shader, List<Entity> entities, Camera camera, float thick = 3.0f)
        {
            OrbitCamera orbitCamera = camera as OrbitCamera;

            Gl.Disable(EnableCap.DepthTest);
            shader.Bind();
            Gl.LineWidth(thick);
            Gl.BindVertexArray(Renderer3d.Line.VAO);
            Gl.EnableVertexAttribArray(0);

            Matrix4x4f vp = orbitCamera.VPMatrix;

            foreach (Entity entity in entities)
            {
                Matrix4x4f mvp = vp * entity.OBB.ModelMatrix;

                shader.LoadMvp(mvp);
                shader.LoadColor(new Vertex4f(1, 0, 0, 1)); // red
                Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);

                shader.LoadMvp(mvp * Matrix4x4f.RotatedZ(90));
                shader.LoadColor(new Vertex4f(0, 1, 0, 1)); // green
                Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);

                shader.LoadMvp(mvp * Matrix4x4f.RotatedY(-90));
                shader.LoadColor(new Vertex4f(0, 0, 1, 1)); // blue
                Gl.DrawArrays(PrimitiveType.Lines, 0, Renderer3d.Line.VertexCount);
            }

            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            shader.Unbind();
            Gl.Enable(EnableCap.DepthTest);
            Gl.LineWidth(1.0f);
        }

        public static void RenderLocalAxis(AxisShader shader, Camera camera, float size, float thick,
            Matrix4x4f? localModel = null, bool isDepthTest = false)
        {
            Matrix4x4f model = localModel ?? Matrix4x4f.Identity;
            Matrix4x4f scale = Matrix4x4f.Scaled(10.3f * size, size, 10.5f * size);

            if (isDepthTest)
                Gl.Enable(EnableCap.DepthTest);
            else
                Gl.Disable(EnableCap.DepthTest);

            shader.Bind();
            shader.LoadMvp(camera.ProjectiveMatrix * camera.ViewMatrix * model * scale);

            Gl.LineWidth(thick);
            Gl.BindVertexArray(AxisGeometry.VAO);
            Gl.DrawArrays(PrimitiveType.Lines, 0, AxisGeometry.VertexCount);
            Gl.BindVertexArray(0);
            shader.Unbind();

            Gl.LineWidth(1.0f);
            Gl.Enable(EnableCap.DepthTest);
        }
    }
}
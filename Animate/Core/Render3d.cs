using Common.Abstractions;
using OpenGL;
using Shader;

namespace Animate
{
    /// <summary>
    /// OBB(방향성 경계 상자) 디버그 렌더링.
    /// </summary>
    public static class Render3d
    {
        public static void RenderOBB(ColorShader shader, OBBMat obb, Camera camera)
        {
            if (obb == null) return;

            shader.Bind();
            shader.LoadColor(obb.Color);
            shader.LoadMvp(camera.ProjectiveMatrix * camera.ViewMatrix * obb.ModelMatrix);
            DrawCube();
            shader.Unbind();
        }

        public static void RenderBoneOBB(ColorShader shader, Bone bone, Matrix4x4f model, Animator animator, Camera camera)
        {
            if (bone.OBB == null) return; // 정점이 적은 본은 OBB가 없다.

            // 모델 전체에 스케일 적용
            Matrix4x4f finalMatrix =
                model *
                animator.GetRootTransform(bone) *
                bone.BoneMatrixSet.InverseBindPoseTransform *
                bone.OBB.ModelMatrix;

            RenderOBB(shader, finalMatrix, bone.OBB.Color, camera);
        }

        public static void RenderOBB(ColorShader shader, Matrix4x4f obb, Vertex4f color, Camera camera)
        {
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            shader.Bind();
            shader.LoadColor(color);
            shader.LoadMvp(camera.ProjectiveMatrix * camera.ViewMatrix * obb);
            DrawCube();
            shader.Unbind();

            Gl.Disable(EnableCap.Blend);
        }

        private static void DrawCube()
        {
            Gl.BindVertexArray(Renderer3d.Cube.VAO);
            Gl.EnableVertexAttribArray(0);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, Renderer3d.Cube.VertexCount);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
        }
    }
}
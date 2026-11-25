using Model3d;
using OpenGL;
using System;

namespace Foliage.LSystem
{
    /// <summary>
    /// CPU 메시(TreeMeshData) → GPU(VAO) 업로드.
    /// .ftree 에서 읽은 메시를 그리려고 올릴 때 쓴다. (L-System 해석과 무관)
    ///
    /// 정점 레이아웃은 mesh.SplitOpt 를 따른다 (기본 stride 26 floats):
    ///  loc0 aPosition vec3 · loc1 aNormal vec3 · loc2 aPivot vec4 · loc3 aBranchDir vec3 ·
    ///  loc4 aWind vec3 · loc5 aPivot2 vec4 · loc6 aBranchDir2 vec4 · loc7 aTexCoord vec2
    ///
    /// GL 컨텍스트가 현재인 스레드(메인)에서 호출해야 한다.
    /// </summary>
    public static class TreeMeshUploader
    {
        /// <summary>TreeMeshData를 VAO로 올려 RawModel3d를 만든다.</summary>
        public static RawModel3d Upload(TreeMeshData mesh)
        {
            if (mesh == null || mesh.Vertices == null || mesh.Indices == null)
                throw new ArgumentException("메시(Vertices, Indices)가 비어 있습니다.", nameof(mesh));

            uint vao = GpuLoader.LoadData(mesh.Vertices, mesh.SplitOpt, mesh.Indices, BufferUsage.StaticDraw);
            RawModel3d rawModel = new RawModel3d(vao, mesh.Vertices) { IsDrawElement = true };
            rawModel.IndexCount = mesh.Indices.Length;
            return rawModel;
        }
    }
}
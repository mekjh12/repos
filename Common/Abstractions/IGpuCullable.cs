using OpenGL;

namespace Common
{
    /// <summary>
    /// GPU 컬링 + Indirect Draw 공통 인터페이스
    /// </summary>
    public interface IGpuCullable
    {
        void UpdateAABBs();                         // SSBO 업로드
        void Cull(Matrix4x4f vp, Matrix4x4f view); // Compute 실행
        void DrawAll();                             // Indirect Draw
        void Dispose();                             // 리소스 해제
    }
}
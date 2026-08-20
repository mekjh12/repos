using OpenGL;

namespace Common
{
    // Common 또는 별도 네임스페이스
    public interface IWaterTileShader
    {
        void LoadModelMatrix(Matrix4x4f model);
        void LoadHeightMap(uint texId);
        void LoadNormalMap(uint texId);
        void LoadTime(float time);
    }
}

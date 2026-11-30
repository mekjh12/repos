using Common.Abstractions;   // Camera 가 Common 에 있으면 이 줄은 필요 없다

namespace Common
{
    /// <summary>
    /// HiZ 깊이를 그리는 렌더러의 추상화.
    /// Occlusion(HiZPass)과 렌더러 구현체(HiZBufferRenderer)가 서로를 참조하지 않고
    /// 공통 프로젝트(Common)의 이 인터페이스만 바라보도록 한다.
    /// </summary>
    public interface IHiZDepthRenderer
    {
        void Update(Camera camera);
        void Render(float duration);
    }
}
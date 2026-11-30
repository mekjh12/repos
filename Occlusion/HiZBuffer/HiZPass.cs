using System;
using Common;
using Common.Abstractions;
using Shader;

namespace Occlusion
{
    /// <summary>
    /// HiZ(계층적 Z 버퍼) 리소스와 프레임당 갱신 순서를 관리한다.
    /// 소유: HierarchyZBuffer, IHiZDepthRenderer (HzmDepthShader 는 ShaderManager 소유).
    /// </summary>
    public sealed class HiZPass : IDisposable
    {
        /// <summary>다운샘플링 레벨</summary>
        public const int DOWN_LEVEL = 3;

        private readonly string _projectPath;

        private HierarchyZBuffer _buffer;               // 계층적 Z 버퍼
        private IHiZDepthRenderer _renderer;            // HiZ 깊이 렌더러
        private HzmDepthShader _depthShader;            // HZM 깊이 셰이더 (ShaderManager 소유)
        private bool _disposed;

        public HierarchyZBuffer Buffer => _buffer;
        public HzmDepthShader DepthShader => _depthShader;

        public HiZPass(string projectPath)
        {
            _projectPath = projectPath;
        }

        /// <summary>
        /// Init() 에서 호출. ShaderManager 에 HzmDepthShader 가 등록된 이후여야 한다.
        /// </summary>
        public void BindShader()
        {
            _depthShader = ShaderManager.Instance.GetShader<HzmDepthShader>();
        }

        /// <summary>
        /// Init3d() 에서 지형 렌더러보다 먼저 호출.
        /// </summary>
        public HierarchyZBuffer CreateBuffer(int width, int height)
        {
            _buffer = new HierarchyZBuffer(width >> DOWN_LEVEL, height >> DOWN_LEVEL, _projectPath);
            return _buffer;
        }

        /// <summary>
        /// 렌더러를 넘겨받는다. 소유권도 넘어오므로 HiZPass.Dispose() 에서 함께 해제된다.
        /// (렌더러가 지형 렌더러의 VAO 를 필요로 하고 지형 렌더러는 버퍼를 필요로 하므로 생성 시점에 못 넘긴다.)
        /// </summary>
        public void AttachRenderer(IHiZDepthRenderer renderer)
        {
            _renderer = renderer;
        }

        /// <summary>
        /// 프레임당 호출 (핫패스, 할당 없음): 깊이를 그리고 → 밉맵을 만든다.
        /// </summary>
        public void Update(Camera camera, float duration)
        {
            _buffer.BindFramebuffer();
            _buffer.PrepareRenderSurface();
            _renderer.Update(camera);
            _renderer.Render(duration);
            _buffer.UnbindFramebuffer();
            _buffer.GenerateMipmapsUsingFragment(maxLevel: -1, isTransferToCpu: false, isBufferCaptured: false);
        }

        /// <summary>창 크기 변경 시 호출.</summary>
        public void Resize(int width, int height)
        {
            if (_buffer == null) return;
            _buffer.ReBuild(width >> DOWN_LEVEL, height >> DOWN_LEVEL);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            TryDispose(_renderer);
            TryDispose(_buffer);

            _renderer = null;
            _buffer = null;
            _depthShader = null;    // ShaderManager 가 소유하므로 여기서 해제하지 않는다
        }

        private static void TryDispose(object o)
        {
            try { (o as IDisposable)?.Dispose(); }
            catch (Exception ex) { Console.WriteLine($"[Dispose] {o?.GetType().Name}: {ex.Message}"); }
        }
    }
}
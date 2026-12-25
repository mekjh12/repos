using System;
using System.Collections.Generic;
using Common;
using Common.Abstractions;
using OpenGL;
using Shader;

namespace Occlusion
{
    /// <summary>
    /// HiZ(계층적 Z 버퍼) 리소스와 프레임당 갱신 순서를 관리한다.
    /// 소유: HierarchyZBuffer, IHiZDepthRenderer 들 (HzmDepthShader 는 ShaderManager 소유).
    /// 깊이를 그리는 것은 여럿일 수 있다. AttachRenderer 를 부른 순서대로 같은 깊이 버퍼에 이어 그린다 (지형, 구조물).
    /// </summary>
    public sealed class HiZPass : IDisposable
    {
        /// <summary>
        /// 레벨 0 의 크기를 화면의 몇 분의 1 로 할 것인가 (2 의 거듭제곱의 지수). 1 = 화면의 1/2.
        /// 깊이는 텍셀 가운데 한 점의 값이므로, 크게 줄이면 집과 집 사이의 좁은 틈이 막힌 것으로 보여 그 뒤가 사라진다.
        /// </summary>
        public const int DOWN_LEVEL = 1;

        private readonly string _projectPath;

        private HierarchyZBuffer _buffer;               // 계층적 Z 버퍼
        private readonly List<IHiZDepthRenderer> _renderers = new List<IHiZDepthRenderer>();   // HiZ 깊이 렌더러 (그리는 순서)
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
        /// 렌더러를 넘겨받는다. 여러 번 부르면 부른 순서대로 그린다. 소유권도 넘어오므로 HiZPass.Dispose() 에서 함께 해제된다.
        /// (렌더러가 지형 렌더러의 VAO 를 필요로 하고 지형 렌더러는 버퍼를 필요로 하므로 생성 시점에 못 넘긴다.)
        /// </summary>
        public void AttachRenderer(IHiZDepthRenderer renderer)
        {
            if (renderer == null) throw new ArgumentNullException(nameof(renderer));
            _renderers.Add(renderer);
        }

        /// <summary>
        /// 프레임당 호출 (핫패스, 할당 없음): 깊이를 그리고 → 밉맵을 만든다.
        /// 카메라 UBO 에 이번 프레임의 카메라가 올라가 있어야 한다. 지형은 UBO 의 행렬로 그린다.
        /// </summary>
        public void Update(Camera camera, float duration)
        {
            _buffer.BindFramebuffer();
            _buffer.PrepareRenderSurface();
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);    // 와이어프레임(F 키)이면 선으로 그려져 아무것도 가리지 못한다. 화면에 그리는 쪽은 저마다 다시 정한다
            for (int i = 0; i < _renderers.Count; i++)
            {
                _renderers[i].Update(camera);
                _renderers[i].Render(duration);
            }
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

            for (int i = 0; i < _renderers.Count; i++) TryDispose(_renderers[i]);
            TryDispose(_buffer);

            _renderers.Clear();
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
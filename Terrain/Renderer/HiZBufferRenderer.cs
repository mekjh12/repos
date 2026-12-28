using Common;
using Common.Abstractions;
using System;

namespace Terrain
{
    /// <summary>
    /// # HiZ 에 그리는 지형 (HiZBufferRenderer)
    /// 근거리 지형(존 7 x 7, 약 900 m)을 HiZ 의 깊이 버퍼에 그린다. 언덕 뒤에 숨은 나무, 구조물, 땅을 거를 수 있게 한다
    ///
    /// - 화면에 그리는 것과 같은 메시, 같은 LOD, 같은 높이를 쓴다 (`NearTerrainRenderer.RenderHiZ`). HiZ 의 땅이 화면의 땅보다 앞에 서지 않는다
    /// - 전에는 둘레 3 x 3 존만, 거리와 상관없이 1 m 간격으로 쪼개 그렸다. 멀리서 내려다보면 삼각형이 118만 개까지 늘었다
    ///
    /// ! 이번 프레임의 존(`TerrainStreamingManager2.Update`)과 카메라 UBO 가 정해진 뒤에 그려야 한다
    /// > 근거리 존 밖의 땅은 그리지 않는다
    /// </summary>
    public sealed class HiZBufferRenderer : IHiZDepthRenderer
    {
        private readonly TerrainRenderer3 _terrain;     // 땅의 메시와 셰이더를 가진 렌더러
        private Camera _camera;                         // 이번 프레임의 카메라

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="terrain">지형 렌더러</param>
        public HiZBufferRenderer(TerrainRenderer3 terrain)
        {
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        }

        /// <summary>이번 프레임의 카메라를 받는다.</summary>
        public void Update(Camera camera)
        {
            _camera = camera;
        }

        /// <summary>묶여 있는 HiZ 깊이 버퍼에 그린다.</summary>
        public void Render(float duration)
        {
            if (_camera != null) _terrain.RenderHiZ(_camera);
        }
    }
}

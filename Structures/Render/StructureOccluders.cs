using Common;
using Common.Abstractions;
using System;

namespace Structures
{
    /// <summary>
    /// # HiZ 에 그리는 구조물 (StructureOccluders)
    /// 카메라 둘레의 건물을 HiZ 버퍼에 지형과 함께 그린다. 집과 담장 뒤에 숨은 것도 거를 수 있게 한다
    ///
    /// - 화면에 그리는 것과 같은 메시, 같은 LOD, 같은 자리를 쓴다. 열린 문과 기둥 사이처럼 실제로 보이는 틈은 HiZ 에서도 뚫려 있다
    /// - 멀리 있는 집은 화면에서 작아 거의 가리지 못하므로 `Distance` 안만 그린다
    ///
    /// ! 이번 프레임의 카메라와 땅(`StructureGround.SetWindow`)이 정해진 뒤에 그려야 한다
    /// </summary>
    public sealed class StructureOccluders : IHiZDepthRenderer
    {
        private readonly StructureRenderer _renderer;   // 메시와 놓인 조각을 가진 렌더러
        private readonly StructureStore _store;         // 구조물 저장소
        private Camera _camera;                         // 이번 프레임의 카메라

        /// <summary>HiZ 에 구조물을 그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>카메라에서 이 거리(수평, m) 안의 조각만 그린다</summary>
        public float Distance { get; set; } = 300.0f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="renderer">구조물 렌더러</param>
        /// <param name="store">구조물 저장소</param>
        public StructureOccluders(StructureRenderer renderer, StructureStore store)
        {
            _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>이번 프레임의 카메라를 받는다.</summary>
        public void Update(Camera camera)
        {
            _camera = camera;
        }

        /// <summary>묶여 있는 HiZ 깊이 버퍼에 이어 그린다.</summary>
        public void Render(float duration)
        {
            if (IsEnabled && _camera != null) _renderer.RenderDepth(_store, _camera.VPMatrix, _camera.Position, Distance);
        }
    }
}
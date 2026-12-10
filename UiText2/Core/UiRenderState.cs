using OpenGL;

namespace UiText2
{
    /// <summary>
    /// UI 를 그리기 전후의 GL 상태를 프레임 단위로 한 번에 저장·설정·복원한다.
    ///
    /// UI 는 화면 정렬 2D 쿼드이므로 컬링·깊이 테스트를 끄고 알파 블렌딩을 켠다.
    /// 3D 패스가 쓰던 상태는 End 에서 그대로 돌려준다. (블렌드 함수·방정식 포함)
    /// Begin/End 는 중첩될 수 있고, 가장 바깥 Begin/End 만 실제로 GL 을 건드린다.
    ///
    /// GC: 상태 조회는 out int 로 받는다. 할당 없음.
    /// </summary>
    public static class UiRenderState
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private static int _depth;             // Begin 중첩 깊이 (0 이면 비활성)

        private static bool _cullWasOn;        // 저장: 컬링 켜짐 여부
        private static bool _depthWasOn;       // 저장: 깊이 테스트 켜짐 여부
        private static bool _blendWasOn;       // 저장: 블렌드 켜짐 여부

        private static int _srcRgb;            // 저장: 블렌드 소스 RGB 계수
        private static int _dstRgb;            // 저장: 블렌드 대상 RGB 계수
        private static int _srcAlpha;          // 저장: 블렌드 소스 알파 계수
        private static int _dstAlpha;          // 저장: 블렌드 대상 알파 계수
        private static int _equationRgb;       // 저장: 블렌드 방정식 RGB
        private static int _equationAlpha;     // 저장: 블렌드 방정식 알파

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>Begin 과 End 사이인지 여부. true 면 렌더러는 GL 상태를 건드리지 않는다.</summary>
        public static bool IsActive => _depth > 0;

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>
        /// 현재 GL 상태를 저장하고 UI 용 상태로 바꾼다.
        /// 이미 활성이면 깊이만 올리고 반환한다.
        /// </summary>
        public static void Begin()
        {
            _depth++;
            if (_depth > 1) return;

            Save();
            ApplyUiState();
        }

        /// <summary>
        /// 저장해 둔 GL 상태를 복원한다.
        /// 가장 바깥 End 에서만 복원하며, Begin 없이 호출되면 무시한다.
        /// </summary>
        public static void End()
        {
            if (_depth <= 0) return;

            _depth--;
            if (_depth > 0) return;

            Restore();
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>컬링·깊이·블렌드 상태와 블렌드 함수·방정식을 읽어 저장한다.</summary>
        private static void Save()
        {
            _cullWasOn = Gl.IsEnabled(EnableCap.CullFace);
            _depthWasOn = Gl.IsEnabled(EnableCap.DepthTest);
            _blendWasOn = Gl.IsEnabled(EnableCap.Blend);

            Gl.Get(GetPName.BlendSrcRgb, out _srcRgb);
            Gl.Get(GetPName.BlendDstRgb, out _dstRgb);
            Gl.Get(GetPName.BlendSrcAlpha, out _srcAlpha);
            Gl.Get(GetPName.BlendDstAlpha, out _dstAlpha);
            Gl.Get(GetPName.BlendEquationRgb, out _equationRgb);
            Gl.Get(GetPName.BlendEquationAlpha, out _equationAlpha);
        }

        /// <summary>컬링·깊이 테스트를 끄고, 블렌드를 켜고 SrcAlpha / OneMinusSrcAlpha 로 설정한다.</summary>
        private static void ApplyUiState()
        {
            if (_cullWasOn) Gl.Disable(EnableCap.CullFace);
            if (_depthWasOn) Gl.Disable(EnableCap.DepthTest);
            if (!_blendWasOn) Gl.Enable(EnableCap.Blend);

            Gl.BlendEquation(BlendEquationMode.FuncAdd);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        }

        /// <summary>Save 에서 저장한 상태를 되돌린다.</summary>
        private static void Restore()
        {
            Gl.BlendFuncSeparate(
                (BlendingFactor)_srcRgb, (BlendingFactor)_dstRgb,
                (BlendingFactor)_srcAlpha, (BlendingFactor)_dstAlpha);
            Gl.BlendEquationSeparate(
                (BlendEquationMode)_equationRgb, (BlendEquationMode)_equationAlpha);

            if (_cullWasOn) Gl.Enable(EnableCap.CullFace);
            if (_depthWasOn) Gl.Enable(EnableCap.DepthTest);
            if (!_blendWasOn) Gl.Disable(EnableCap.Blend);
        }
    }
}
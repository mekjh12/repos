using OpenGL;

namespace BillBoard
{
    /// <summary>
    /// 임포스터로 구울 물체. 굽기 셰이더와 메시는 물체 쪽이 가진다 (이 DLL은 물체 형식을 모른다).
    ///
    /// 굽기 셰이더 출력 규칙 (MRT 2장, 블렌딩 없음, 깊이 테스트 켬)
    ///   layout(location = 0) out vec4 : rgb = 조명 없는 기본색, a = 1 (보이는 픽셀).
    ///                                   보이지 않는 픽셀은 discard (알파 테스트).
    ///   layout(location = 1) out vec4 : rgb = 모델 공간 법선 × 0.5 + 0.5 (뒷면이면 뒤집은 법선),
    ///                                   a   = 깊이 0~1 = (시선 거리 − DepthNear) ÷ DepthRange
    ///                                         (0 = 바운딩 구 앞면, 1 = 뒷면)
    ///   시선 거리 = −(View × 위치).z
    /// </summary>
    public interface IImpostorBakeSource
    {
        /// <summary>로그·파일 이름용.</summary>
        string Name { get; }

        /// <summary>모델 공간 AABB. 바운딩 구 = AABB 중심, 반지름 = 대각선 ÷ 2.</summary>
        void GetBounds(out Vertex3f min, out Vertex3f max);

        /// <summary>굽기 시작 (셰이더·VAO·텍스처 바인딩 등 한 번만 할 일).</summary>
        void BeginBake();

        /// <summary>칸 하나를 그린다. FBO·뷰포트·클리어는 베이커가 이미 해 두었다.</summary>
        void DrawForBake(in ImpostorBakeView view);

        /// <summary>굽기 끝 (바인딩 해제).</summary>
        void EndBake();
    }

    /// <summary>
    /// CPU 로 구울 수 있는 물체. ImpostorBaker 는 이 인터페이스가 있으면 GPU 대신 이것을 쓴다
    /// (OpenGL 을 쓰지 않으므로 GL 상태·드라이버와 무관). 출력 규칙은 IImpostorBakeSource 의 셰이더 규칙과 같다.
    /// </summary>
    public interface IImpostorCpuBakeSource : IImpostorBakeSource
    {
        /// <summary>
        /// 칸 하나를 그린다. 여러 스레드에서 동시에 호출되므로 공유 상태를 바꾸면 안 된다.
        /// 버퍼는 베이커가 이미 지워 두었다 (albedo 0, normalDepth (128,128,128,255), depth = float.MaxValue).
        /// </summary>
        /// <param name="size">버퍼 한 변 픽셀 수</param>
        /// <param name="albedo">RGBA8, 아래 행부터 (y 위쪽이 +), size × size × 4</param>
        /// <param name="normalDepth">RGBA8, 같은 배치</param>
        /// <param name="depth">깊이 테스트용 (작을수록 가까움), size × size</param>
        void RasterizeForBake(in ImpostorBakeView view, int size, byte[] albedo, byte[] normalDepth, float[] depth);
    }

    /// <summary>칸 하나를 그릴 때 필요한 값.</summary>
    public struct ImpostorBakeView
    {
        public Matrix4x4f View;
        public Matrix4x4f Projection;
        /// <summary>Projection × View.</summary>
        public Matrix4x4f ViewProjection;

        /// <summary>바운딩 구 중심 (모델 공간).</summary>
        public Vertex3f Center;
        /// <summary>바운딩 구 반지름 (여유 포함).</summary>
        public float Radius;
        /// <summary>중심 → 카메라 단위 벡터.</summary>
        public Vertex3f Direction;
        public Vertex3f CameraPosition;

        /// <summary>깊이 0 이 되는 시선 거리 (= 카메라 거리 − 반지름).</summary>
        public float DepthNear;
        /// <summary>깊이 0~1 에 해당하는 시선 거리 폭 (= 2 × 반지름).</summary>
        public float DepthRange;

        public int YawIndex;
        public int PitchIndex;
    }
}
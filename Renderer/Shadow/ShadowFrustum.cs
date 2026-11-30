using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 캐스케이드 계산에 필요한 카메라 정보. 월드는 Z-up 이고, Right / Up / Forward 는 월드 기준 정규직교 벡터다.
    /// </summary>
    // Camera 클래스와 분리해 두어 계산기를 카메라 구현과 무관하게 테스트할 수 있다.
    public readonly struct CameraFrustum
    {
        /// <summary>카메라(눈) 월드 위치.</summary>
        // 궤도 카메라라면 Pivot 이 아니라 실제 눈 위치.
        public Vertex3f Position { get; }

        /// <summary>카메라 오른쪽 방향.</summary>
        public Vertex3f Right { get; }

        /// <summary>카메라 위쪽 방향.</summary>
        public Vertex3f Up { get; }

        /// <summary>카메라 앞(시선) 방향.</summary>
        public Vertex3f Forward { get; }

        /// <summary>초점 거리 g.</summary>
        // g = 1 / tan(수직 FOV / 2)
        // 시선 깊이 u 에서 절두체 절반 높이 = u / g
        // Camera.FocalLength 가 이 정의인지 확인 필요. 픽셀 단위라면 변환해서 넘긴다.
        public float FocalLength { get; }

        /// <summary>종횡비 s.</summary>
        // s = 너비 / 높이
        // 시선 깊이 u 에서 절두체 절반 너비 = u * s / g
        public float Aspect { get; }

        public CameraFrustum(Vertex3f position, Vertex3f right, Vertex3f up, Vertex3f forward,
                             float focalLength, float aspect)
        {
            Position = position;
            Right = right;
            Up = up;
            Forward = forward;
            FocalLength = focalLength;
            Aspect = aspect;
        }
    }
}
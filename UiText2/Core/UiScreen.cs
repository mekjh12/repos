using System;

namespace UiText2
{
    /// <summary>
    /// 클라이언트(렌더링 영역) 픽셀 크기와 가로세로 비율을 보관하는 전역 정보.
    /// 좌표 규약은 0~1 정규화, Y 는 top-down.
    /// 최소화(크기 0)처럼 비정상 크기는 무시하고 마지막 정상 값을 유지한다.
    /// </summary>
    public static class UiScreen
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int DEFAULT_WIDTH = 1280;    // Resize 호출 전 기본 너비(px)
        private const int DEFAULT_HEIGHT = 720;    // Resize 호출 전 기본 높이(px)
        private const int MIN_SIZE = 1;            // 이보다 작은 크기는 최소화로 보고 무시

        // ── 멤버변수 ─────────────────────────────────────────────────
        private static int _width = DEFAULT_WIDTH;                              // 클라이언트 너비(px)
        private static int _height = DEFAULT_HEIGHT;                            // 클라이언트 높이(px)
        private static float _aspect = (float)DEFAULT_WIDTH / DEFAULT_HEIGHT;   // 너비 / 높이
        private static float _onePixelX = 1f / DEFAULT_WIDTH;                   // 1px 가 정규화 X 로 얼마인지
        private static float _onePixelY = 1f / DEFAULT_HEIGHT;                  // 1px 가 정규화 Y 로 얼마인지
        private static int _version;                                            // 크기가 바뀔 때마다 증가 (변경 감지용)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>클라이언트 너비(px)</summary>
        public static int Width => _width;

        /// <summary>클라이언트 높이(px)</summary>
        public static int Height => _height;

        /// <summary>가로세로 비율 (너비 / 높이)</summary>
        public static float Aspect => _aspect;

        /// <summary>1px 에 해당하는 정규화 X 크기 (1 / 너비)</summary>
        public static float OnePixelX => _onePixelX;

        /// <summary>1px 에 해당하는 정규화 Y 크기 (1 / 높이)</summary>
        public static float OnePixelY => _onePixelY;

        /// <summary>크기가 바뀔 때마다 1씩 증가한다. 크기 변경 감지용.</summary>
        public static int Version => _version;

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>
        /// 클라이언트 크기를 갱신한다. 한 변이라도 MIN_SIZE 미만이면 무시한다.
        /// 값이 실제로 바뀌었을 때만 true 를 반환하고 Version 을 올린다.
        /// </summary>
        public static bool Resize(int width, int height)
        {
            if (width < MIN_SIZE || height < MIN_SIZE) return false;
            if (width == _width && height == _height) return false;

            _width = width;
            _height = height;
            _aspect = (float)width / height;
            _onePixelX = 1f / width;
            _onePixelY = 1f / height;
            _version++;
            return true;
        }

        /// <summary>픽셀 좌표를 0~1 정규화 좌표(Y top-down)로 변환한다.</summary>
        public static void ToNormalized(int pixelX, int pixelY, out float x, out float y)
        {
            x = pixelX * _onePixelX;
            y = pixelY * _onePixelY;
        }

        /// <summary>0~1 정규화 좌표를 픽셀 좌표로 변환한다. (반올림)</summary>
        public static void ToPixel(float x, float y, out int pixelX, out int pixelY)
        {
            pixelX = (int)Math.Floor(x * _width + 0.5f);
            pixelY = (int)Math.Floor(y * _height + 0.5f);
        }
    }
}
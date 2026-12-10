using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 소프트웨어 마우스 커서. PNG 텍스처를 로드해 그리고, 없으면 사각형 두 개로 만든 기본 커서로 대체한다.
    /// 크기는 화면 비례가 아니라 픽셀 고정이다(UiScreen 으로 0~1 환산해서 그림).
    /// Load/Draw/Dispose 는 GL 스레드에서 호출해야 한다.
    /// </summary>
    public class UiCursor : IDisposable
    {
        // ── 상수 ──
        private const int DEFAULT_SIZE_PX = 24;          // 기본 커서 높이(px)
        private const float DEFAULT_OUTLINE = 0.003f;    // 기본 커서 테두리 두께 (화면 높이 비율)
        private const float DEFAULT_BOX_RATIO = 0.5f;    // 기본 커서 사각형 변 길이 / 커서 높이

        // ── 멤버변수 ──
        private uint _texture;                           // 커서 텍스처 (0 이면 기본 커서)
        private int _texWidth;                           // PNG 가로(px) — 비율 계산용
        private int _texHeight;                          // PNG 세로(px)
        private float _hotX;                             // 핫스팟 X (커서 크기 대비 0~1)
        private float _hotY;                             // 핫스팟 Y (커서 크기 대비 0~1)
        private readonly uint[] _handle = new uint[1];   // 삭제용 재사용 배열

        // ── 속성 ──

        /// <summary>PNG 텍스처가 로드되어 있는가. false 면 기본 커서를 그린다.</summary>
        public bool HasTexture { get { return _texture != 0; } }

        /// <summary>그릴지 여부. UiRoot 가 UI 모드/창 안 여부로 정한다.</summary>
        public bool IsVisible { get; set; }

        /// <summary>커서 높이(px). 가로는 PNG 비율을 따른다. 기본 24.</summary>
        public int SizePx { get; set; }

        /// <summary>SizePx 에 곱하는 배율(고해상도 모니터용). 기본 1.</summary>
        public float Scale { get; set; }

        /// <summary>텍스처에 곱할 색. 기본 흰색(원본 그대로).</summary>
        public Vertex4f Tint { get; set; }

        // ── 생성자 ──
        public UiCursor()
        {
            IsVisible = true;
            SizePx = DEFAULT_SIZE_PX;
            Scale = 1f;
            Tint = new Vertex4f(1f, 1f, 1f, 1f);
        }

        // ── 공개함수 ──

        /// <summary>
        /// PNG 를 로드한다. hotspotX/Y 는 PNG 원본 픽셀 기준의 클릭 기준점.
        /// 파일이 없거나 실패하면 false 를 반환하고 기존 커서(없으면 기본 커서)를 유지한다.
        /// </summary>
        public bool Load(string pngPath, int hotspotX, int hotspotY)
        {
            if (string.IsNullOrEmpty(pngPath) || !System.IO.File.Exists(pngPath))
                return false;

            int w, h;
            try
            {
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(pngPath))
                {
                    w = bmp.Width;
                    h = bmp.Height;
                }
            }
            catch (Exception)
            {
                return false;
            }
            if (w <= 0 || h <= 0)
                return false;

            uint tex = LoaderFont.LoadTexture(pngPath);
            if (tex == 0)
                return false;

            ReleaseTexture();

            _texture = tex;
            _texWidth = w;
            _texHeight = h;
            _hotX = Clamp01((float)hotspotX / w);
            _hotY = Clamp01((float)hotspotY / h);
            return true;
        }

        /// <summary>핫스팟이 (pixelX, pixelY)(클라이언트 픽셀)에 오도록 그린다. IsVisible 이 false 면 생략.</summary>
        public void Draw(int pixelX, int pixelY)
        {
            if (!IsVisible) return;

            bool ownState = !UiRenderState.IsActive;
            if (ownState) UiRenderState.Begin();
            try
            {
                if (_texture != 0)
                    DrawTextured(pixelX, pixelY);
                else
                    DrawDefault(pixelX, pixelY);
            }
            finally
            {
                if (ownState) UiRenderState.End();
            }
        }

        /// <summary>텍스처를 해제한다.</summary>
        public void Dispose()
        {
            ReleaseTexture();
        }

        // ── 비공개함수 ──

        /// <summary>PNG 텍스처로 그린다. 세로 = SizePx × Scale, 가로는 PNG 비율.</summary>
        private void DrawTextured(int pixelX, int pixelY)
        {
            float h = SizePx * Scale;
            float w = h * _texWidth / _texHeight;
            if (w <= 0f || h <= 0f) return;

            Rect r = new Rect(
                (pixelX - _hotX * w) * UiScreen.OnePixelX,
                (pixelY - _hotY * h) * UiScreen.OnePixelY,
                w * UiScreen.OnePixelX,
                h * UiScreen.OnePixelY);

            ImageRenderer.Shared.Draw(r, _texture, Tint);
        }

        /// <summary>기본 커서(흰 사각형 + 검은 테두리, 핫스팟 좌상단)를 그린다.</summary>
        private void DrawDefault(int pixelX, int pixelY)
        {
            float side = SizePx * Scale * DEFAULT_BOX_RATIO;
            if (side <= 0f) return;

            Rect r = new Rect(
                pixelX * UiScreen.OnePixelX,
                pixelY * UiScreen.OnePixelY,
                side * UiScreen.OnePixelX,
                side * UiScreen.OnePixelY);

            Vertex4f border = new Vertex4f(0f, 0f, 0f, Tint.w);

            RectRenderer.Shared.Draw(r, Tint);                       // 채움
            RectRenderer.Shared.DrawOutline(r, border, DEFAULT_OUTLINE); // 테두리(안쪽)
        }

        /// <summary>보유한 텍스처를 삭제하고 기본 커서 상태로 되돌린다.</summary>
        private void ReleaseTexture()
        {
            if (_texture != 0)
            {
                _handle[0] = _texture;
                Gl.DeleteTextures(_handle);
                _texture = 0;
            }
        }

        // ── 정적함수 ──

        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }
    }
}
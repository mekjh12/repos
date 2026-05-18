using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;

namespace Common
{
    /// <summary>
    /// RAW 파일 뷰어 - 파일명 컨벤션에서 채널/비트/사이즈를 자동 파싱
    ///
    /// 파일명 형식: tile_{X}_{Y}_{pixFmt}_{dataTag}.raw
    ///   pixFmt 예: rgb3u8, rgba4u8, r1u16, rgb3u16 ...
    ///   dataTag 예: elev, normal, height, (기타 → raw fallback)
    ///
    /// dataTag별 해석:
    ///   elev   → Mapbox Terrain-RGB  elevation = -10000 + (R×65536 + G×256 + B) × 0.1
    ///   normal → RGB 원본 출력 (노말맵)
    ///   기타   → RGB 원본 출력 (fallback)
    /// </summary>
    public class Raw16HeightmapViewer2
    {
        // ─────────────────────────────────────────────────────────
        // 열거형
        // ─────────────────────────────────────────────────────────

        public enum DataTag
        {
            Elev,
            ElevLow,      // ← 추가
            Normal,
            NormalLow,    // ← 추가
            Raw
        }

        public enum ColorMode
        {
            Grayscale,
            Terrain,
            Rainbow,
            Heatmap
        }

        // ─────────────────────────────────────────────────────────
        // 내부 상태
        // ─────────────────────────────────────────────────────────

        private int _width;
        private int _channels;
        private int _bpp;           // bytes per channel (u8=1, u16=2)

        private byte[] _rawData;           // 원본 바이트
        private float[] _normalizedData;    // 0~1 정규화 (시각화용, elev 전용)
        private float[] _elevationData;     // 실제 고도값 배열 미터 (elev 전용)

        private bool _isLoaded = false;
        private DataTag _dataTag = DataTag.Raw;
        private string _pixFmt = "";  // 원본 토큰 (예: "rgb3u8")
        private string _currentFile = "";

        private int _tileX;
        private int _tileY;

        // Mapbox 고도 통계
        private float _mapboxMinElev;
        private float _mapboxMaxElev;

        // 뷰어 설정
        private ColorMode _colorMode = ColorMode.Grayscale;
        private bool _autoContrast = false;

        // ─────────────────────────────────────────────────────────
        // 공개 프로퍼티
        // ─────────────────────────────────────────────────────────

        public bool IsLoaded => _isLoaded;
        public DataTag Tag => _dataTag;
        public bool IsElev => _dataTag == DataTag.Elev || _dataTag == DataTag.ElevLow;
        public bool IsNormalMap => _dataTag == DataTag.Normal || _dataTag == DataTag.NormalLow;
        public bool IsLowRes => _dataTag == DataTag.ElevLow || _dataTag == DataTag.NormalLow;
        public string PixFmt => _pixFmt;
        public string CurrentFile => _currentFile;
        public ColorMode CurrentColorMode => _colorMode;
        public bool AutoContrast { get => _autoContrast; set => _autoContrast = value; }
        public int Width => _width;
        public int Channels => _channels;
        public int Bpp => _bpp;
        public int TileX => _tileX;
        public int TileY => _tileY;
        public float MapboxMinElev => _mapboxMinElev;
        public float MapboxMaxElev => _mapboxMaxElev;

        // ─────────────────────────────────────────────────────────
        // 생성자
        // ─────────────────────────────────────────────────────────

        public Raw16HeightmapViewer2() { }

        // ─────────────────────────────────────────────────────────
        // 파일 로드
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// RAW 파일 로드.
        /// 파일명에서 tileX/Y, pixFmt(channels/bpp), dataTag 를 파싱하고
        /// 파일 크기에서 정사각형 사이즈(2의 거듭제곱)를 자동 역산한다.
        /// </summary>
        public bool LoadRaw16File(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[Viewer] 파일 없음: {filePath}");
                return false;
            }

            // ── 파일명 파싱 ───────────────────────────────
            if (!TryParseFileName(Path.GetFileName(filePath),
                    out int tileX, out int tileY,
                    out string pixFmt, out int channels, out int bpp,
                    out DataTag dataTag))
            {
                Console.WriteLine($"[Viewer] 파일명 형식 불일치: {Path.GetFileName(filePath)}");
                Console.WriteLine("[Viewer] 지원 형식: tile_{{X}}_{{Y}}_{{pixFmt}}_{{dataTag}}.raw");
                Console.WriteLine("[Viewer] pixFmt 예: rgb3u8, rgba4u8, r1u16");
                return false;
            }

            try
            {
                byte[] rawBytes = File.ReadAllBytes(filePath);

                // ── 여기에 삽입 ───────────────────────────────────────────
                if (dataTag == DataTag.Elev || dataTag == DataTag.ElevLow)
                {
                    long totalBytes = rawBytes.Length;
                    long pixelsF = totalBytes / 4;
                    int sF = (int)Math.Round(Math.Sqrt(pixelsF));
                    if (totalBytes % 4 == 0 && (long)sF * sF == pixelsF)
                    {
                        channels = 1;
                        bpp = 4;
                        pixFmt = "r32f";
                    }
                    else
                    {
                        long pixelsR = totalBytes / 3;
                        int sR = (int)Math.Round(Math.Sqrt(pixelsR));
                        if (totalBytes % 3 == 0 && (long)sR * sR == pixelsR)
                        {
                            channels = 3;
                            bpp = 1;
                            pixFmt = "rgb3u8";
                        }
                    }
                }

                // ── 사이즈 역산 ───────────────────────────
                if (!TryCalcSquarePow2Size(rawBytes.Length, channels, bpp, out int side))
                {
                    Console.WriteLine($"[Viewer] 파일 크기 오류: {rawBytes.Length} bytes" +
                                      $" → {pixFmt}(ch={channels}, bpp={bpp}) 정사각형(2의 거듭제곱) 불일치");
                    return false;
                }

                _width = side;
                _channels = channels;
                _bpp = bpp;
                _pixFmt = pixFmt;
                _dataTag = dataTag;
                _tileX = tileX;
                _tileY = tileY;

                Console.WriteLine($"[Viewer] 파싱: tile=({tileX},{tileY})" +
                                  $"  fmt={pixFmt}(ch={channels}, bpp={bpp})" +
                                  $"  tag={dataTag}  size={side}×{side}");

                // 수정 후
                return (dataTag == DataTag.Elev || dataTag == DataTag.ElevLow)
                    ? LoadElev(rawBytes, filePath)
                    : LoadRgbRaw(rawBytes, filePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Viewer] 로드 실패: {ex.Message}");
                return false;
            }
        }

        // ─────────────────────────────────────────────────────────
        // 내부 로드 구현
        // ─────────────────────────────────────────────────────────

        private bool LoadElev(byte[] rawBytes, string filePath)
        {
            _rawData = rawBytes;
            _normalizedData = new float[_width * _width];
            _elevationData = new float[_width * _width];

            _mapboxMinElev = float.MaxValue;
            _mapboxMaxElev = float.MinValue;

            // ── r32f: Float32 직접 읽기 ──────────────────────────────
            if (_bpp == 4 && _channels == 1)
            {
                for (int i = 0; i < _width * _width; i++)
                {
                    float elev = BitConverter.ToSingle(rawBytes, i * 4);
                    _elevationData[i] = elev;
                    if (elev < _mapboxMinElev) _mapboxMinElev = elev;
                    if (elev > _mapboxMaxElev) _mapboxMaxElev = elev;
                }
            }
            // ── rgb3u8: Mapbox Terrain-RGB ───────────────────────────
            else
            {
                int stride = _channels * _bpp;
                for (int i = 0; i < _width * _width; i++)
                {
                    byte r = rawBytes[i * stride + 0];
                    byte g = rawBytes[i * stride + 1];
                    byte b = rawBytes[i * stride + 2];
                    float elev = -10000f + (r * 65536 + g * 256 + b) * 0.1f;
                    _elevationData[i] = elev;
                    if (elev < _mapboxMinElev) _mapboxMinElev = elev;
                    if (elev > _mapboxMaxElev) _mapboxMaxElev = elev;
                }
            }

            // 0~1 정규화
            float range = _mapboxMaxElev - _mapboxMinElev;
            for (int i = 0; i < _elevationData.Length; i++)
                _normalizedData[i] = range > 0.001f
                    ? (_elevationData[i] - _mapboxMinElev) / range
                    : 0f;

            _currentFile = filePath;
            _isLoaded = true;

            Console.WriteLine($"[Viewer] elev 로드 완료: {Path.GetFileName(filePath)} ({_width}×{_width})" +
                              (_width == 1025 ? "  [경계공유 타일]" : ""));
            Console.WriteLine($"[Viewer] 고도 범위: {_mapboxMinElev:F1}m ~ {_mapboxMaxElev:F1}m");
            return true;
        }

        private bool LoadRgbRaw(byte[] rawBytes, string filePath)
        {
            _rawData = rawBytes;
            _normalizedData = null;
            _elevationData = null;

            _currentFile = filePath;
            _isLoaded = true;

            Console.WriteLine($"[Viewer] {_dataTag} 로드 완료: {Path.GetFileName(filePath)} ({_width}×{_width})");
            return true;
        }

        // ─────────────────────────────────────────────────────────
        // 파일명 파싱
        // ─────────────────────────────────────────────────────────

        // pixFmt 정규식: rgb3u8 / rgba4u8 / r1u16 등
        // 그룹: (1)채널문자열  (2)채널수  (3)비트수
        private static readonly Regex PixFmtRegex =
            new Regex(@"^([a-zA-Z]+)(\d+)u(\d+)$", RegexOptions.IgnoreCase);

        /// <summary>
        /// 파일명 파싱.
        /// 형식: tile_{X}_{Y}_{pixFmt}_{dataTag}.raw
        /// X, Y 는 음수 가능.
        /// pixFmt: [채널문자열][채널수]u[비트수]  예) rgb3u8, r1u16, rgba4u8
        /// dataTag: elev / normal / 기타(→ Raw fallback)
        /// </summary>
        private static bool TryParseFileName(string fileName,
            out int tileX, out int tileY,
            out string pixFmt, out int channels, out int bpp,
            out DataTag dataTag)
        {
            tileX = 0; tileY = 0;
            pixFmt = ""; channels = 0; bpp = 0;
            dataTag = DataTag.Raw;

            string name = Path.GetFileNameWithoutExtension(fileName);

            if (!name.StartsWith("tile_", StringComparison.OrdinalIgnoreCase))
                return false;

            // 뒤에서부터 토큰을 역방향으로 추출 (음수 X/Y 대응)
            // tile_-1_3_rf32_elev → dataTag=elev, pixFmt=rgb3u8, Y=3, X=-1

            // 수정 후 — tagStr을 먼저 꺼낸 뒤 "low"이면 한 토큰 더 합치기
            if (!TryPopToken(ref name, out string tagStr)) return false;

            if (tagStr.Equals("low", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryPopToken(ref name, out string baseTag)) return false;
                tagStr = baseTag + "_low";
            }

            if (!TryPopToken(ref name, out string fmtStr)) return false;
            if (!TryPopToken(ref name, out string yStr)) return false;
            if (!TryPopToken(ref name, out string xStr)) return false;

            // tileX / tileY
            if (!int.TryParse(xStr, out tileX)) return false;
            if (!int.TryParse(yStr, out tileY)) return false;

            // pixFmt 파싱: rgb3u8 → channels=3, bpp=1
            //              rf32   → channels=1, bpp=4
            if (fmtStr.Equals("rf32", StringComparison.OrdinalIgnoreCase) || fmtStr.Equals("r32f", StringComparison.OrdinalIgnoreCase))
            {
                channels = 1;
                bpp = 4;
                pixFmt = fmtStr;
            }
            else
            {
                Match m = PixFmtRegex.Match(fmtStr);
                if (!m.Success) return false;
                if (!int.TryParse(m.Groups[2].Value, out channels)) return false;
                if (!int.TryParse(m.Groups[3].Value, out int bits)) return false;
                if (bits % 8 != 0) return false;
                bpp = bits / 8;
                pixFmt = fmtStr;
            }

            // 수정 후 — tagStr이 "low"이면 앞 토큰까지 합쳐서 판별
            if (tagStr.Equals("low", StringComparison.OrdinalIgnoreCase))
            {
                // name에서 토큰 하나 더 꺼내기 (예: "normal" 또는 "elev")
                if (!TryPopToken(ref name, out string baseTag)) return false;
                tagStr = baseTag + "_low";   // "normal_low" / "elev_low"
            }

            dataTag = tagStr.Equals("elev", StringComparison.OrdinalIgnoreCase) ? DataTag.Elev
                    : tagStr.Equals("elev_low", StringComparison.OrdinalIgnoreCase) ? DataTag.ElevLow
                    : tagStr.Equals("normal", StringComparison.OrdinalIgnoreCase) ? DataTag.Normal
                    : tagStr.Equals("normal_low", StringComparison.OrdinalIgnoreCase) ? DataTag.NormalLow
                    : DataTag.Raw;

            return true;
        }

        /// <summary>
        /// "tile_-1_3_rgb3u8_elev" 에서 마지막 '_' 이후 토큰을 꺼내고
        /// name 을 그 앞까지 줄인다. 음수('-' 포함)도 올바르게 처리된다.
        /// </summary>
        private static bool TryPopToken(ref string name, out string token)
        {
            int idx = name.LastIndexOf('_');
            if (idx < 0) { token = ""; return false; }
            token = name.Substring(idx + 1);
            name = name.Substring(0, idx);
            return true;
        }

        // ─────────────────────────────────────────────────────────
        // 사이즈 역산
        // ─────────────────────────────────────────────────────────

        // ─────────────────────────────────────────────────────────
        // 사이즈 역산
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// fileSize == side × side × channels × bpp 를 만족하는 side 역산.
        /// 지원 크기: 2의 거듭제곱(128, 256, 512, 1024) 또는
        ///            2의 거듭제곱+1(129, 257, 513, 1025) — 경계 공유 타일
        /// </summary>
        private static bool TryCalcSquarePow2Size(long fileSize, int channels, int bpp, out int side)
        {
            side = 0;
            int bytesPerPixel = channels * bpp;
            if (bytesPerPixel <= 0 || fileSize % bytesPerPixel != 0) return false;

            long pixels = fileSize / bytesPerPixel;
            int s = (int)Math.Round(Math.Sqrt(pixels));

            if ((long)s * s != pixels) return false;
            if (s <= 0) return false;

            // 2의 거듭제곱: 128, 256, 512, 1024 ...
            bool isPow2 = (s & (s - 1)) == 0;

            // 2의 거듭제곱+1: 129, 257, 513, 1025 ...
            bool isPow2Plus1 = s > 1 && ((s - 1) & (s - 2)) == 0;

            if (!isPow2 && !isPow2Plus1) return false;

            side = s;
            return true;
        }

        // ─────────────────────────────────────────────────────────
        // 비트맵 생성
        // ─────────────────────────────────────────────────────────

        public Bitmap CreateBitmap()
        {
            if (!_isLoaded) return null;

            Bitmap bitmap = new Bitmap(_width, _width, PixelFormat.Format24bppRgb);
            BitmapData bmpData = bitmap.LockBits(
                new Rectangle(0, 0, _width, _width),
                ImageLockMode.WriteOnly,
                PixelFormat.Format24bppRgb);

            int stride = _channels * _bpp;

            unsafe
            {
                byte* ptr = (byte*)bmpData.Scan0;
                int bStride = bmpData.Stride;

                for (int y = 0; y < _width; y++)
                {
                    for (int x = 0; x < _width; x++)
                    {
                        int index = y * _width + x;
                        int offset = y * bStride + x * 3;
                        Color color;

                        if (_dataTag == DataTag.Elev || _dataTag == DataTag.ElevLow)
                        {
                            color = GetColorForHeight(_normalizedData[index]);
                        }
                        else
                        {
                            // Normal / Raw → RGB 원본 출력 (ch < 3 은 Gray 처리)
                            int src = index * stride;
                            if (_channels >= 3)
                            {
                                color = Color.FromArgb(_rawData[src], _rawData[src + 1], _rawData[src + 2]);
                            }
                            else
                            {
                                byte v = _rawData[src];
                                color = Color.FromArgb(v, v, v);
                            }
                        }

                        ptr[offset + 0] = color.B;
                        ptr[offset + 1] = color.G;
                        ptr[offset + 2] = color.R;
                    }
                }
            }

            bitmap.UnlockBits(bmpData);
            return bitmap;
        }

        public Bitmap CreateResizedBitmap(int width, int height)
        {
            Bitmap original = CreateBitmap();
            if (original == null) return null;

            Bitmap resized = new Bitmap(width, height);
            using (Graphics g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(original, 0, 0, width, height);
            }
            original.Dispose();
            return resized;
        }

        // ─────────────────────────────────────────────────────────
        // 색상 계산
        // ─────────────────────────────────────────────────────────

        private Color GetColorForHeight(float height)
        {
            height = Math.Max(0, Math.Min(1, height));
            switch (_colorMode)
            {
                case ColorMode.Grayscale:
                    byte gray = (byte)(height * 255);
                    return Color.FromArgb(gray, gray, gray);
                case ColorMode.Terrain: return GetTerrainColor(height);
                case ColorMode.Rainbow: return GetRainbowColor(height);
                case ColorMode.Heatmap: return GetHeatmapColor(height);
                default: return Color.White;
            }
        }

        private Color GetTerrainColor(float h)
        {
            if (h < 0.30f) return LerpColor(Color.FromArgb(0, 50, 100), Color.FromArgb(0, 100, 150), h / 0.30f);
            if (h < 0.35f) return LerpColor(Color.FromArgb(194, 178, 128), Color.FromArgb(240, 220, 130), (h - 0.30f) / 0.05f);
            if (h < 0.60f) return LerpColor(Color.FromArgb(50, 150, 50), Color.FromArgb(100, 200, 100), (h - 0.35f) / 0.25f);
            if (h < 0.80f) return LerpColor(Color.FromArgb(139, 90, 43), Color.FromArgb(180, 140, 90), (h - 0.60f) / 0.20f);
            return LerpColor(Color.FromArgb(200, 200, 200), Color.White, (h - 0.80f) / 0.20f);
        }

        private Color GetRainbowColor(float h)
        {
            float f = h * 6.0f;
            int s = (int)f;
            float t = f - s;
            switch (s)
            {
                case 0: return LerpColor(Color.Purple, Color.Blue, t);
                case 1: return LerpColor(Color.Blue, Color.Cyan, t);
                case 2: return LerpColor(Color.Cyan, Color.Green, t);
                case 3: return LerpColor(Color.Green, Color.Yellow, t);
                case 4: return LerpColor(Color.Yellow, Color.Red, t);
                default: return Color.Red;
            }
        }

        private Color GetHeatmapColor(float h)
        {
            if (h < 0.25f) return LerpColor(Color.Blue, Color.Cyan, h / 0.25f);
            if (h < 0.50f) return LerpColor(Color.Cyan, Color.Green, (h - 0.25f) / 0.25f);
            if (h < 0.75f) return LerpColor(Color.Green, Color.Yellow, (h - 0.50f) / 0.25f);
            return LerpColor(Color.Yellow, Color.Red, (h - 0.75f) / 0.25f);
        }

        private Color LerpColor(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // ─────────────────────────────────────────────────────────
        // 픽셀 조회
        // ─────────────────────────────────────────────────────────

        /// <summary>정규화 고도값 0~1 조회 (elev 전용)</summary>
        public float? GetHeightAt(int x, int y)
        {
            if (!_isLoaded || _normalizedData == null) return null;
            if (x < 0 || x >= _width || y < 0 || y >= _width) return null;
            return _normalizedData[y * _width + x];
        }

        /// <summary>RGB 원본 색상 조회 (channels >= 3 인 경우)</summary>
        public Color? GetRgbAt(int x, int y)
        {
            if (!_isLoaded || _rawData == null || _channels < 3) return null;
            if (x < 0 || x >= _width || y < 0 || y >= _width) return null;
            int i = (y * _width + x) * _channels * _bpp;
            return Color.FromArgb(_rawData[i], _rawData[i + 1], _rawData[i + 2]);
        }

        /// <summary>실제 고도(미터) 조회 (elev 전용)</summary>
        public float? GetElevationAt(int x, int y)
        {
            if (!_isLoaded || _elevationData == null) return null;
            if (x < 0 || x >= _width || y < 0 || y >= _width) return null;
            return _elevationData[y * _width + x];
        }

        // ─────────────────────────────────────────────────────────
        // 뷰어 제어
        // ─────────────────────────────────────────────────────────

        public void SetColorMode(ColorMode mode)
        {
            _colorMode = mode;
            Console.WriteLine($"[Viewer] Color Mode: {mode}");
        }

        public void ToggleAutoContrast()
        {
            _autoContrast = !_autoContrast;
            Console.WriteLine($"[Viewer] Auto Contrast: {_autoContrast}");
        }

        public void PrintInfo()
        {
            Console.WriteLine("═══════════════════════════════════════");
            if (!_isLoaded) { Console.WriteLine("[Viewer] 로드된 파일 없음"); return; }

            Console.WriteLine($"파일    : {Path.GetFileName(_currentFile)}");
            Console.WriteLine($"포맷    : {_pixFmt}  (ch={_channels}, bpp={_bpp})");
            Console.WriteLine($"태그    : {_dataTag}");
            Console.WriteLine($"타일    : ({_tileX}, {_tileY})");
            Console.WriteLine($"크기    : {_width}×{_width}");
            if (_dataTag == DataTag.Elev)
            {
                Console.WriteLine($"고도    : {_mapboxMinElev:F1}m ~ {_mapboxMaxElev:F1}m");
                Console.WriteLine($"공식    : elevation = -10000 + (R×65536 + G×256 + B) × 0.1");
                Console.WriteLine($"컬러모드: {_colorMode}");
            }
            Console.WriteLine("═══════════════════════════════════════");
        }
    }
}
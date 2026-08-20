using System;
using System.IO;

namespace Renderer
{
    /// <summary>
    /// 3D 노이즈 텍스처를 TGA 파일로 저장/로드.
    /// 
    /// [지원 포맷]
    ///   읽기: type=2 (비압축), type=10 (RLE 압축)  ← 참조 TGA 호환
    ///   쓰기: type=2 (비압축)
    /// 
    /// [저장 구조]
    ///   width  = size
    ///   height = size * size  (Z 슬라이스를 세로로 쌓음)
    ///   128³ RGBA: 128 x 16384
    ///    32³ RGBA:  32 x  1024
    /// </summary>
    public static class CloudNoiseTgaIO
    {
        private const string FILE_LOW = "cloud_noise_low.tga";
        private const string FILE_HIGH = "cloud_noise_high.tga";

        public static string PathLow(string dir) => Path.Combine(dir, FILE_LOW);
        public static string PathHigh(string dir) => Path.Combine(dir, FILE_HIGH);

        // ── 유효성 검사 ──────────────────────────────────────────────
        public static bool IsValidLow(string dir) =>
            IsValid(PathLow(dir), CloudNoiseGenerator.LOW_FREQ_SIZE);
        public static bool IsValidHigh(string dir) =>
            IsValid(PathHigh(dir), CloudNoiseGenerator.HIGH_FREQ_SIZE);

        // ── 저장 (비압축 type=2) ─────────────────────────────────────
        public static void SaveLow(string dir, byte[] rgbaData)
        {
            Directory.CreateDirectory(dir);
            int size = CloudNoiseGenerator.LOW_FREQ_SIZE;
            WriteTga(PathLow(dir), rgbaData, size, size * size);
            Console.WriteLine($"[CloudNoiseTga] 저주파 저장: {PathLow(dir)}");
        }

        public static void SaveHigh(string dir, byte[] rgbaData)
        {
            Directory.CreateDirectory(dir);
            int size = CloudNoiseGenerator.HIGH_FREQ_SIZE;
            WriteTga(PathHigh(dir), rgbaData, size, size * size);
            Console.WriteLine($"[CloudNoiseTga] 고주파 저장: {PathHigh(dir)}");
        }

        // ── 로드 (type=2 비압축 / type=10 RLE 자동 판별) ─────────────
        public static byte[] LoadLow(string dir)
        {
            int size = CloudNoiseGenerator.LOW_FREQ_SIZE;
            var data = ReadTga(PathLow(dir), size, size * size);
            Console.WriteLine($"[CloudNoiseTga] 저주파 로드: {PathLow(dir)}");
            return data;
        }

        public static byte[] LoadHigh(string dir)
        {
            int size = CloudNoiseGenerator.HIGH_FREQ_SIZE;
            var data = ReadTga(PathHigh(dir), size, size * size);
            Console.WriteLine($"[CloudNoiseTga] 고주파 로드: {PathHigh(dir)}");
            return data;
        }

        // ============================================================
        //  WRITE — 비압축 TGA (type=2, top-left)
        // ============================================================
        private static void WriteTga(string path, byte[] rgbaData, int width, int height)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                // 헤더 18바이트
                bw.Write((byte)0);              // ID length
                bw.Write((byte)0);              // Color map type
                bw.Write((byte)2);              // Image type: 비압축 True-Color
                bw.Write((short)0);             // Color map spec (5바이트)
                bw.Write((short)0);
                bw.Write((byte)0);
                bw.Write((short)0);             // X origin
                bw.Write((short)0);             // Y origin
                bw.Write((short)width);
                bw.Write((short)height);
                bw.Write((byte)32);             // 32bpp (RGBA)
                bw.Write((byte)0x28);           // descriptor: top-left, 8bit alpha

                // 픽셀 데이터: RGBA → BGRA
                int total = width * height;
                for (int i = 0; i < total; i++)
                {
                    int src = i * 4;
                    bw.Write(rgbaData[src + 2]); // B
                    bw.Write(rgbaData[src + 1]); // G
                    bw.Write(rgbaData[src + 0]); // R
                    bw.Write(rgbaData[src + 3]); // A
                }
            }
        }

        // ============================================================
        //  READ — 비압축(type=2) / RLE 압축(type=10) 자동 판별
        //  항상 RGBA byte[] 로 반환
        // ============================================================
        private static byte[] ReadTga(string path, int expectedWidth, int expectedHeight)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (BinaryReader br = new BinaryReader(fs))
            {
                // ── 헤더 파싱 ────────────────────────────────────────
                byte idLength = br.ReadByte();
                byte colorMap = br.ReadByte();
                byte imgType = br.ReadByte();
                br.ReadBytes(5);                // color map spec 스킵
                br.ReadInt16();                 // x origin
                br.ReadInt16();                 // y origin
                short width = br.ReadInt16();
                short height = br.ReadInt16();
                byte bpp = br.ReadByte();
                byte desc = br.ReadByte();
                if (idLength > 0) br.ReadBytes(idLength);

                if (width != expectedWidth || height != expectedHeight)
                    throw new InvalidDataException(
                        $"[CloudNoiseTga] 크기 불일치: ({width}x{height}) != ({expectedWidth}x{expectedHeight})");

                int fileChannels = bpp / 8;
                int totalPixels = width * height;
                bool flipY = (desc & 0x20) == 0; // bit5=0 → bottom-left

                byte[] result = new byte[totalPixels * 4]; // 항상 RGBA 반환

                if (imgType == 2)
                {
                    // ── 비압축 ───────────────────────────────────────
                    ReadPixelsRaw(br, result, totalPixels, fileChannels, width, height, flipY);
                }
                else if (imgType == 10)
                {
                    // ── RLE 압축 ─────────────────────────────────────
                    ReadPixelsRle(br, result, totalPixels, fileChannels, width, height, flipY);
                }
                else
                {
                    throw new NotSupportedException($"[CloudNoiseTga] 미지원 imgType={imgType}");
                }

                return result;
            }
        }

        // ── 비압축 픽셀 읽기 ─────────────────────────────────────────
        private static void ReadPixelsRaw(BinaryReader br, byte[] result,
            int totalPixels, int fileChannels, int width, int height, bool flipY)
        {
            for (int row = 0; row < height; row++)
            {
                int dstRow = flipY ? (height - 1 - row) : row;
                for (int col = 0; col < width; col++)
                {
                    int dst = (dstRow * width + col) * 4;
                    ReadPixel(br, result, dst, fileChannels);
                }
            }
        }

        // ── RLE 압축 픽셀 읽기 (type=10) ─────────────────────────────
        private static void ReadPixelsRle(BinaryReader br, byte[] result,
            int totalPixels, int fileChannels, int width, int height, bool flipY)
        {
            // RLE은 행 단위가 아닌 선형 픽셀 순서로 압축됨
            // 먼저 선형 버퍼에 디코딩 후 flipY 적용
            byte[] linear = new byte[totalPixels * 4];
            int pixelIdx = 0;

            while (pixelIdx < totalPixels)
            {
                byte packet = br.ReadByte();
                int count = (packet & 0x7F) + 1;

                if ((packet & 0x80) != 0)
                {
                    // RLE 패킷: 같은 픽셀 반복
                    byte[] pixel = new byte[4];
                    ReadPixelRaw(br, pixel, 0, fileChannels);
                    for (int i = 0; i < count && pixelIdx < totalPixels; i++, pixelIdx++)
                    {
                        int dst = pixelIdx * 4;
                        linear[dst + 0] = pixel[0];
                        linear[dst + 1] = pixel[1];
                        linear[dst + 2] = pixel[2];
                        linear[dst + 3] = pixel[3];
                    }
                }
                else
                {
                    // Raw 패킷: 연속 픽셀
                    for (int i = 0; i < count && pixelIdx < totalPixels; i++, pixelIdx++)
                    {
                        int dst = pixelIdx * 4;
                        ReadPixelRaw(br, linear, dst, fileChannels);
                    }
                }
            }

            // flipY 적용해서 result로 복사
            for (int row = 0; row < height; row++)
            {
                int srcRow = flipY ? (height - 1 - row) : row;
                int src = srcRow * width * 4;
                int dst = row * width * 4;
                Array.Copy(linear, src, result, dst, width * 4);
            }
        }

        // ── 단일 픽셀 읽기 (BGRA → RGBA, result 배열에 직접 쓰기) ────
        private static void ReadPixel(BinaryReader br, byte[] result, int dst, int fileChannels)
        {
            byte[] tmp = new byte[4];
            ReadPixelRaw(br, tmp, 0, fileChannels);
            result[dst + 0] = tmp[0];
            result[dst + 1] = tmp[1];
            result[dst + 2] = tmp[2];
            result[dst + 3] = tmp[3];
        }

        private static void ReadPixelRaw(BinaryReader br, byte[] buf, int dst, int fileChannels)
        {
            if (fileChannels == 4)
            {
                byte b = br.ReadByte();
                byte g = br.ReadByte();
                byte r = br.ReadByte();
                byte a = br.ReadByte();
                buf[dst + 0] = r;
                buf[dst + 1] = g;
                buf[dst + 2] = b;
                buf[dst + 3] = a;
            }
            else if (fileChannels == 3)
            {
                byte b = br.ReadByte();
                byte g = br.ReadByte();
                byte r = br.ReadByte();
                buf[dst + 0] = r;
                buf[dst + 1] = g;
                buf[dst + 2] = b;
                buf[dst + 3] = 255;
            }
            else
            {
                byte v = br.ReadByte();
                buf[dst + 0] = v;
                buf[dst + 1] = v;
                buf[dst + 2] = v;
                buf[dst + 3] = 255;
            }
        }

        // ============================================================
        //  VALIDATION — 헤더만 빠르게 확인
        // ============================================================
        private static bool IsValid(string path, int expectedSize)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    br.ReadBytes(12);
                    short w = br.ReadInt16();
                    short h = br.ReadInt16();
                    if (w != expectedSize || h != expectedSize * expectedSize)
                    {
                        Console.WriteLine($"[CloudNoiseTga] 크기 불일치 ({w}x{h}), 재생성");
                        return false;
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
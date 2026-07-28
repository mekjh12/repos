using Common;
using Common.Abstractions;
using OpenGL;
using Shader;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ZetaExt;

namespace Terrain
{
    public class WaterFlowGenerator
    {
        uint _mapTextureId = 0;
        uint _quadVAO;
        uint _quadVBO;

        int _width;
        int _height;

        bool _useBuffer0 = true;
        uint _waterBuffer0;
        uint _waterBuffer1;

        uint _calcBuffer;
        uint _fluxBuffer;
        uint _riverMask;
        uint _riverMaskPass2Temp;   // Pass 2 임시 버퍼
        uint _riverMaskPass2Out;    // Pass 2 출력: 스무딩
        uint _riverMaskPass3Temp;   // Pass 3 임시 버퍼
        uint _riverMaskFinal;       // Pass 3 출력: 최종 결과


        WaterFlowComputeShader _compShader;
        RiverMaskPass1ComputeShader _riverMaskPass1Shader;
        RiverMaskPass2ComputeShader _riverMaskPass2Shader;
        RiverMaskPass3ComputeShader _riverMaskPass3Shader;
        DisplayShader _displayShader;

        float _time = 0.0f;

        // ---------------------------------------------------------------------------
        // 속성
        // ---------------------------------------------------------------------------
        public uint WriteBuffer => _useBuffer0 ? _waterBuffer0 : _waterBuffer1;
        public uint ReadBuffer => _useBuffer0 ? _waterBuffer1 : _waterBuffer0;
        public uint RiverMaskFinal => _riverMaskFinal;

        // ---------------------------------------------------------------------------
        // 생성자
        // ---------------------------------------------------------------------------

        public WaterFlowGenerator()
        {
            _waterBuffer0 = 0;
            _waterBuffer1 = 0;
            _calcBuffer = 0;
            _fluxBuffer = 0;

            _compShader = new WaterFlowComputeShader(StrRes.PROJECT_PATH);
            _riverMaskPass1Shader = new RiverMaskPass1ComputeShader(StrRes.PROJECT_PATH);
            _riverMaskPass2Shader = new RiverMaskPass2ComputeShader(StrRes.PROJECT_PATH);
            _riverMaskPass3Shader = new RiverMaskPass3ComputeShader(StrRes.PROJECT_PATH);
            _displayShader = new DisplayShader(StrRes.PROJECT_PATH);

            CreateFullscreenQuad();
        }

        private void CreateFullscreenQuad()
        {
            float[] vertices = {
                -1.0f,  1.0f,   0.0f, 1.0f,
                -1.0f, -1.0f,   0.0f, 0.0f,
                 1.0f, -1.0f,   1.0f, 0.0f,

                -1.0f,  1.0f,   0.0f, 1.0f,
                 1.0f, -1.0f,   1.0f, 0.0f,
                 1.0f,  1.0f,   1.0f, 1.0f
            };

            _quadVAO = Gl.GenVertexArray();
            Gl.BindVertexArray(_quadVAO);

            _quadVBO = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVBO);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(sizeof(float) * vertices.Length),
                          vertices, BufferUsage.StaticDraw);

            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false,
                                   4 * sizeof(float), IntPtr.Zero);
            Gl.EnableVertexAttribArray(0);

            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false,
                                   4 * sizeof(float), new IntPtr(2 * sizeof(float)));
            Gl.EnableVertexAttribArray(1);

            Gl.BindVertexArray(0);
        }

        // GPU 시뮬레이션 고정 해상도
        const int SIM_SIZE = 1024;

        // ---------------------------------------------------------------------------
        // RAW 높이맵 로드
        // ---------------------------------------------------------------------------
        // RAW 파일 포맷:
        //   [0~3]   uint32 LE  너비  (w)
        //   [4~7]   uint32 LE  높이  (h)
        //   [8~15]  8바이트    패딩 (미사용)
        //   [16~ ]  float32[]  높이값 (픽셀 수 = w × h)
        //
        // 헤더 유효성 조건:
        //   w > 0 && w < 65536 && h == w && |(fileSize-16)/4 - w*h| < 2
        // 조건 불만족 시 헤더 없는 것으로 간주 → offset=0, 크기=√(fileSize/4)
        // ---------------------------------------------------------------------------
        public string Load(string fileName)
        {
            byte[] raw = File.ReadAllBytes(fileName);

            // ── 헤더 판별 ──────────────────────────────────────────────────────────
            int w, h, offset;

            uint wh = BitConverter.ToUInt32(raw, 0);
            uint hh = BitConverter.ToUInt32(raw, 4);
            long bodyPx = (raw.LongLength - 16) / 4;
            bool hasHeader = wh > 0 && wh < 65536
                          && hh == wh
                          && Math.Abs(bodyPx - (long)(wh * hh)) < 2;

            if (hasHeader)
            {
                w = (int)wh;
                h = (int)hh;
                offset = 16;
            }
            else
            {
                int sq = (int)Math.Round(Math.Sqrt(raw.LongLength / 4.0));
                w = sq;
                h = sq;
                offset = 0;
            }

            // ── float32 배열로 읽기 ────────────────────────────────────────────────
            int pixelCount = w * h;
            float[] rawHeightData = new float[pixelCount];
            System.Buffer.BlockCopy(raw, offset, rawHeightData, 0, pixelCount * sizeof(float));

            // ── SIM_SIZE(1024)로 다운샘플 ─────────────────────────────────────────
            float[] heightData = Downsample(rawHeightData, w, h, SIM_SIZE, SIM_SIZE);

            // ── R32F 텍스처 생성 ────────────────────────────────────────────────────
            if (_mapTextureId != 0)
                Gl.DeleteTextures(_mapTextureId);

            _width = SIM_SIZE;
            _height = SIM_SIZE;

            _mapTextureId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, _mapTextureId);

            Gl.TexImage2D(
                TextureTarget.Texture2d, 0, InternalFormat.R32f,
                _width, _height, 0,
                OpenGL.PixelFormat.Red,
                PixelType.Float,
                heightData
            );

            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // ── 물 버퍼 생성 (최초 1회) ────────────────────────────────────────────
            string result = "";
            if (_waterBuffer0 == 0)
            {
                _waterBuffer0 = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _waterBuffer1 = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _calcBuffer = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _fluxBuffer = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _riverMask = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _riverMaskPass2Temp = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _riverMaskPass2Out = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _riverMaskPass3Temp = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);
                _riverMaskFinal = CreateWaterBuffer(_width, _height, InternalFormat.Rgba32f, OpenGL.PixelFormat.Rgba);

                result += $"[WaterFlow] 버퍼 생성 완료 - Buffer0: {_waterBuffer0}, Buffer1: {_waterBuffer1}\r\n";
            }

            string headerInfo = hasHeader ? "헤더 있음 (offset=16)" : "헤더 없음 (크기 추정)";
            result += $"RAW 높이맵 로드 완료: {Path.GetFileName(fileName)}  원본({w}×{h}) → GPU({_width}×{_height})  [{headerInfo}]  텍스처ID={_mapTextureId}\r\n";

            return result;
        }

        public void Move(float flowVelocityConstant = 0.1f, float evaporationFactor = 0.001f)
        {
            _compShader.Bind();
            {
                _compShader.SetMode(3);
                _compShader.BindBuffers(_mapTextureId, ReadBuffer, WriteBuffer, _calcBuffer, _fluxBuffer);
                _compShader.Dispatch(_width, _height);
                Gl.MemoryBarrier(MemoryBarrierMask.ShaderImageAccessBarrierBit | MemoryBarrierMask.TextureFetchBarrierBit);

                _compShader.SetMode(4);
                _compShader.SetFlowVelocityConstant(flowVelocityConstant);
                _compShader.SetEvaporationBaseRate(evaporationFactor);
                _compShader.BindBuffers(_mapTextureId, ReadBuffer, WriteBuffer, _calcBuffer, _fluxBuffer);
                _compShader.Dispatch(_width, _height);
                Gl.MemoryBarrier(MemoryBarrierMask.ShaderImageAccessBarrierBit | MemoryBarrierMask.TextureFetchBarrierBit);
            }
            _compShader.Unbind();

            // 버퍼 스왑 추가!
            _useBuffer0 = !_useBuffer0;
        }

        public void RunRiverMaskPass1(float minWaterDepth = 0.05f, float minFluxMagnitude = 0.01f, float deepWaterDepth = 0.2f)
        {
            _riverMaskPass1Shader.Bind();
            {
                _riverMaskPass1Shader.SetParameters(minWaterDepth, minFluxMagnitude, deepWaterDepth);
                _riverMaskPass1Shader.BindBuffers(WriteBuffer, _riverMask);
                _riverMaskPass1Shader.Dispatch(_width, _height);
                Gl.MemoryBarrier(MemoryBarrierMask.ShaderImageAccessBarrierBit);
            }
            _riverMaskPass1Shader.Unbind();
        }

        public void RunRiverMaskPass2(int iterations)
        {
            // Step 2: Pass 2 실행 (Opening)
            _riverMaskPass2Shader.PerformOpening(
                _riverMask,          // 입력
                _riverMaskPass2Temp, // 임시 버퍼
                _riverMaskPass2Out,  // 출력
                _width, _height,
                iterations: iterations
            );
        }

        public void RunRiverMaskPass3()
        {
            // Pass 3: Multi-pass Blur (매우 부드러움)
            _riverMaskPass3Shader.PerformMultiPassBlur(
                _riverMaskPass2Out,
                _riverMaskPass3Temp,
                _riverMask,        // 재활용
                _riverMaskFinal,
                _width,
                _height,
                passes: 10,
                sigma: 1.5f
            );
        }

        public void Clear()
        {
            ClearWaterBuffer(_waterBuffer0);
            ClearWaterBuffer(_waterBuffer1);
            ClearWaterBuffer(_calcBuffer);
            _useBuffer0 = true;
        }

        public void RunAddWater(float amount = 0.01f)
        {
            _compShader.Bind();
            {
                _compShader.SetMode(0);
                _compShader.SetRainWaterAmount(amount);
                _compShader.LoadUniforms(new Vertex2f(1000.0f, 1000.0f), 1000.0f);
                Dispatch();
            }
            _compShader.Unbind();
        }

        public void RunRandomAddWater()
        {
            _compShader.Bind();
            {
                float rx = Rand.NextFloat * 2000.0f;
                float ry = Rand.NextFloat * 2000.0f;

                _compShader.LoadUniforms(new Vertex2f(rx, ry), 200.0f);
                _compShader.SetMode(1);
                Dispatch();
            }
            _compShader.Unbind();
        }

        public void Dispatch()
        {
            _compShader.BindBuffers(_mapTextureId, ReadBuffer, WriteBuffer, _calcBuffer, _fluxBuffer);
            _compShader.Dispatch(_width, _height);
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderImageAccessBarrierBit | MemoryBarrierMask.TextureFetchBarrierBit);
            _useBuffer0 = !_useBuffer0;
        }

        public void WriteGradient()
        {
            _compShader.Bind();
            {
                _compShader.SetMode(2);
                Dispatch();
            }
            _compShader.Unbind();
        }

        public void Render(float deltaTime, float scaled, bool useHeightMap)
        {
            _time += deltaTime;

            uint currentBuffer = WriteBuffer;

            Gl.Disable(EnableCap.DepthTest);

            _displayShader.Bind();
            _displayShader.LoadNoiseTexture(TextureUnit.Texture0, currentBuffer);
            _displayShader.LoadHeightMapTexture(TextureUnit.Texture1, _mapTextureId);
            _displayShader.LoadScaled(scaled);
            _displayShader.LoadUseHeightMap(useHeightMap);
            _displayShader.LoadFlip(false);

            Gl.BindVertexArray(_quadVAO);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);
            _displayShader.Unbind();

            Gl.Enable(EnableCap.DepthTest);
        }

        public void RenderRiver(float deltaTime, float scaled, bool useHeightMap)
        {
            _time += deltaTime;

            uint currentBuffer = WriteBuffer;

            Gl.Disable(EnableCap.DepthTest);

            _displayShader.Bind();
            _displayShader.LoadNoiseTexture(TextureUnit.Texture0, _riverMaskFinal);
            _displayShader.LoadHeightMapTexture(TextureUnit.Texture1, _mapTextureId);
            _displayShader.LoadScaled(scaled);
            _displayShader.LoadUseHeightMap(useHeightMap);
            _displayShader.LoadFlip(false);

            Gl.BindVertexArray(_quadVAO);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);
            _displayShader.Unbind();

            Gl.Enable(EnableCap.DepthTest);
        }

        /// <summary>
        /// 높이맵 자체를 noiseTexture 슬롯에 바인딩해 표시
        /// scaled로 밝기 조절 (미터 단위 값이므로 작은 값 권장: 0.001~0.01)
        /// </summary>
        public void RenderHeightMap(float scaled)
        {
            Gl.Disable(EnableCap.DepthTest);

            _displayShader.Bind();
            _displayShader.LoadNoiseTexture(TextureUnit.Texture0, _mapTextureId);
            _displayShader.LoadHeightMapTexture(TextureUnit.Texture1, _mapTextureId);
            _displayShader.LoadScaled(scaled);
            _displayShader.LoadUseHeightMap(false);
            _displayShader.LoadUseGrayMode(true);   // R채널만 표시
            _displayShader.LoadFlip(false);

            Gl.BindVertexArray(_quadVAO);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);
            _displayShader.Unbind();

            Gl.Enable(EnableCap.DepthTest);
        }

        private uint CreateWaterBuffer(int width, int height, InternalFormat internalFormat, OpenGL.PixelFormat pixelFormat)
        {
            uint buffer = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, buffer);

            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                internalFormat,
                width, height, 0,
                pixelFormat,
                PixelType.Float,
                IntPtr.Zero
            );

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, Gl.LINEAR);

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[WaterFlow {buffer}] 버퍼 생성됨");
            return buffer;
        }

        // ---------------------------------------------------------------------------
        // 다운샘플 (박스 필터 평균)
        // JS의 downsample()과 동일한 방식
        // ---------------------------------------------------------------------------
        private static float[] Downsample(float[] src, int srcW, int srcH, int dstW, int dstH)
        {
            // 원본과 동일 크기면 그대로 반환
            if (srcW == dstW && srcH == dstH)
                return src;

            float[] dst = new float[dstW * dstH];
            float scaleX = (float)srcW / dstW;
            float scaleY = (float)srcH / dstH;

            for (int dy = 0; dy < dstH; dy++)
            {
                float srcY0 = dy * scaleY;
                float srcY1 = srcY0 + scaleY;
                int y0 = (int)srcY0;
                int y1 = Math.Min((int)Math.Ceiling(srcY1), srcH);

                for (int dx = 0; dx < dstW; dx++)
                {
                    float srcX0 = dx * scaleX;
                    float srcX1 = srcX0 + scaleX;
                    int x0 = (int)srcX0;
                    int x1 = Math.Min((int)Math.Ceiling(srcX1), srcW);

                    float sum = 0f;
                    int count = 0;
                    for (int sy = y0; sy < y1; sy++)
                    {
                        for (int sx = x0; sx < x1; sx++)
                        {
                            sum += src[sy * srcW + sx];
                            count++;
                        }
                    }
                    dst[dy * dstW + dx] = count > 0 ? sum / count : 0f;
                }
            }
            return dst;
        }

        private void ClearWaterBuffer(uint buffer, float value = 0.0f)
        {
            if (buffer == 0) return;

            float[] data = new float[_width * _height * 4];

            for (int i = 0; i < data.Length; i++)
            {
                data[i] = value;
            }

            Gl.BindTexture(TextureTarget.Texture2d, buffer);
            Gl.TexSubImage2D(
                TextureTarget.Texture2d,
                0, 0, 0,
                _width,
                _height,
                OpenGL.PixelFormat.Rgba,
                PixelType.Float,
                data
            );
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[WaterFlow {buffer}] 버퍼 초기화됨, 값=0.5");
        }

        public Bitmap ExportWaterMapToPNG(uint textureId, bool isThresold = false)
        {
            float[] waterData = new float[_width * _height * 4];
            Gl.BindTexture(TextureTarget.Texture2d, textureId);
            Gl.GetTexImage(
                TextureTarget.Texture2d,
                0,
                OpenGL.PixelFormat.Rgba,
                PixelType.Float,
                waterData
            );
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            float maxR = 0f, maxG = 0f, maxB = 0f;
            for (int i = 0; i < waterData.Length; i += 4)
            {
                float r = waterData[i];
                float g = waterData[i + 1];
                float b = waterData[i + 2];

                if (!float.IsNaN(r) && !float.IsInfinity(r))
                    maxR = Math.Max(maxR, Math.Abs(r));
                if (!float.IsNaN(g) && !float.IsInfinity(g))
                    maxG = Math.Max(maxG, Math.Abs(g));
                if (!float.IsNaN(b) && !float.IsInfinity(b))
                    maxB = Math.Max(maxB, Math.Abs(b));
            }

            if (maxR < 0.0001f) maxR = 255.0f;
            if (maxG < 0.0001f) maxG = 255.0f;
            if (maxB < 0.0001f) maxB = 255.0f;

            Bitmap bmp = new Bitmap(_width, _height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            BitmapData bmpData = bmp.LockBits(
                    new Rectangle(0, 0, _width, _height),
                    ImageLockMode.WriteOnly,
                    bmp.PixelFormat
                );

            unsafe
            {
                byte* ptr = (byte*)bmpData.Scan0;
                for (int y = 0; y < _height; y++)
                {
                    for (int x = 0; x < _width; x++)
                    {
                        int srcIndex = ((_height - 1 - y) * _width + x) * 4;
                        int dstIndex = (y * _width + x) * 4;

                        float r = waterData[srcIndex];
                        float g = waterData[srcIndex + 1];
                        float b = waterData[srcIndex + 2];

                        if (float.IsNaN(r) || float.IsInfinity(r)) r = 0f;
                        if (float.IsNaN(g) || float.IsInfinity(g)) g = 0f;
                        if (float.IsNaN(b) || float.IsInfinity(b)) b = 0f;

                        byte rByte = (byte)MathF.Clamp(r / maxR * 255f, 0, 255);
                        byte gByte = (byte)MathF.Clamp(g / maxG * 255f, 0, 255);
                        byte bByte = (byte)MathF.Clamp(b / maxB * 255f, 0, 255);

                        if (isThresold)
                        {
                            rByte = (rByte > 10) ? (byte)255 : (byte)0;
                            gByte = (gByte > 10) ? (byte)255 : (byte)0;
                            bByte = (bByte > 10) ? (byte)255 : (byte)0;
                        }

                        ptr[dstIndex + 0] = bByte;  // B
                        ptr[dstIndex + 1] = gByte;  // G
                        ptr[dstIndex + 2] = rByte;  // R
                        ptr[dstIndex + 3] = 255;    // A
                    }
                }
            }
            bmp.UnlockBits(bmpData);
            return bmp;
        }
    }
}
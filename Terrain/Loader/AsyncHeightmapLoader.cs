using System;
using System.Runtime.InteropServices;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Model3d;

namespace Terrain
{
    /// <summary>
    /// 비동기 하이트맵 로더 (프레임 락 없음)
    /// </summary>
    public class AsyncHeightmapLoader
    {
        private readonly TileFormat _format;
        private readonly int _maxCacheSize;
        private readonly int _maxUploadsPerFrame;
        private readonly string _tileFileSuffix;

        private readonly ArrayPool<byte> _bytePool = ArrayPool<byte>.Shared;
        private readonly ArrayPool<float> _floatPool = ArrayPool<float>.Shared;

        // 로딩 큐
        private ConcurrentQueue<LoadRequest> _loadQueue = new ConcurrentQueue<LoadRequest>();
        private ConcurrentQueue<UploadRequest> _uploadQueue = new ConcurrentQueue<UploadRequest>();

        // 캐시 (LRU)
        private Dictionary<(int, int), CachedTile> _tileCache = new Dictionary<(int, int), CachedTile>();
        private LinkedList<(int, int)> _lruList = new LinkedList<(int, int)>();

        // 워커 스레드
        private Thread _loaderThread;
        private bool _isRunning = false;

        // 도움 변수
        private bool _wasLoading = false;
        private bool _uploadJustCompleted = false;
        private readonly bool _keepCpuData;

        // PBO 업로드 대기 큐 (미사용, 향후 PBO 업로드 구현 시 활용 가능)
        private Queue<(uint pbo, uint texture, int regionX, int regionY, AABB3f aabb, float[] data)> _pboReadyQueue
            = new Queue<(uint, uint, int, int, AABB3f, float[])>();

        // 통계
        private LoaderStatistics _stats = new LoaderStatistics();

        #region Nested Types

        private class LoadRequest
        {
            public string FilePath;
            public int RegionX;
            public int RegionY;
            public int Priority;
        }

        private class UploadRequest
        {
            public float[] Data;
            public byte[] ByteData;  // 추가 (feature용 1채널 정수)
            public int RegionX;
            public int RegionY;
            public AABB3f AABB;
        }

        private class CachedTile
        {
            public uint TextureId;
            public int RegionX;
            public int RegionY;
            public DateTime LastAccess;
            public float[] CpuData;
            public AABB3f AABB;
        }

        public class LoaderStatistics
        {
            public int LoadedCount;
            public int CacheHits;
            public int CacheMisses;

            public void Reset()
            {
                LoadedCount = 0;
                CacheHits = 0;
                CacheMisses = 0;
            }
        }

        #endregion

        /// <summary>
        /// 생성자
        /// </summary>
        public AsyncHeightmapLoader(string tileFileSuffix, TileFormat format, int maxCacheSize = 128, int maxUploadsPerFrame = 1, bool keepCpuData = false)
        {
            _format = format;
            _maxCacheSize = maxCacheSize;
            _maxUploadsPerFrame = maxUploadsPerFrame;
            _keepCpuData = keepCpuData;
            _tileFileSuffix = tileFileSuffix;
        }

        /// <summary>
        /// 로더 시작
        /// </summary>
        public void Start(string typeName = "")
        {
            if (_isRunning) return;

            _isRunning = true;
            _loaderThread = new Thread(LoaderThreadFunc)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal
            };
            _loaderThread.Start();

            Console.WriteLine($"[Raw 파일 비동기 Loader {typeName}] 시작됨");
        }

        /// <summary>
        /// 로더 중지
        /// </summary>
        public void Stop()
        {
            _isRunning = false;
            _loaderThread?.Join();
            Console.WriteLine("[Raw 파일 비동기 Loader] 중지됨");
        }

        public float? SampleHeightByUV(int regionX, int regionY, float u, float v)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((regionX, regionY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize;

                // 셰이더: texture(heightMapHighRes, texCoord).r
                // OpenGL 텍셀 중심 보정 (-0.5)
                float texelX = u * size - 0.5f;
                float texelY = v * size - 0.5f;

                int ix = (int)Math.Floor(texelX);
                int iy = (int)Math.Floor(texelY);
                float s = texelX - ix;
                float t = texelY - iy;

                // 경계 클램프
                ix = Math.Max(0, Math.Min(ix, size - 2));
                iy = Math.Max(0, Math.Min(iy, size - 2));

                // 셰이더 texture() bilinear와 동일
                float h00 = tile.CpuData[iy * size + ix];
                float h10 = tile.CpuData[iy * size + (ix + 1)];
                float h01 = tile.CpuData[(iy + 1) * size + ix];
                float h11 = tile.CpuData[(iy + 1) * size + (ix + 1)];

                float h0 = h00 * (1f - s) + h10 * s;
                float h1 = h01 * (1f - s) + h11 * s;
                return h0 * (1f - t) + h1 * t;
            }
        }

        public bool HasCachedTile(int regionX, int regionY)
        {
            lock (_tileCache)
            {
                return _tileCache.ContainsKey((regionX, regionY));
            }
        }

        /// <summary>
        /// 타일 내 로컬 좌표로 높이 샘플링 (bilinear 보간, OpenGL 텍셀 중심 규칙)
        /// localX, localY: 0.0 ~ TileSize 범위의 실수 좌표
        /// </summary>
        public float? SampleHeight(int regionX, int regionY, float localX, float localY)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((regionX, regionY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize;

                // OpenGL 텍셀 중심 보정 (-0.5)
                float texelX = localX - 0.5f;
                float texelY = localY - 0.5f;

                int ix = (int)Math.Floor(texelX);
                int iy = (int)Math.Floor(texelY);
                float s = texelX - ix;
                float t = texelY - iy;

                // 경계 체크
                if (ix < 0 || iy < 0 || ix >= size - 1 || iy >= size - 1)
                    return null;

                // Bilinear interpolation (TerrainData.InterpolateHeightOpenGLStyle와 동일)
                float h00 = tile.CpuData[iy * size + ix];
                float h10 = tile.CpuData[iy * size + (ix + 1)];
                float h01 = tile.CpuData[(iy + 1) * size + ix];
                float h11 = tile.CpuData[(iy + 1) * size + (ix + 1)];

                float h0 = h00 * (1.0f - s) + h10 * s;
                float h1 = h01 * (1.0f - s) + h11 * s;

                return h0 * (1.0f - t) + h1 * t;  // 0~1 정규화값
            }
        }

        /// <summary>
        /// 업로드 완료 체크
        /// </summary>
        public bool CheckUploadCompleted()
        {
            bool result = _uploadJustCompleted;
            if (result)
            {
                _uploadJustCompleted = false;
            }
            return result;
        }

        /// <summary>
        /// 타일 로드 요청 (비동기)
        /// </summary>
        public void RequestLoad(string filePath, int regionX, int regionY, int priority = 0)
        {
            var key = (regionX, regionY);

            // 캐시 확인
            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    _stats.CacheHits++;
                    _tileCache[key].LastAccess = DateTime.Now;
                    UpdateLRU(key);
                    return;
                }
            }

            _stats.CacheMisses++;

            // 로딩 큐에 추가
            _loadQueue.Enqueue(new LoadRequest
            {
                FilePath = filePath,
                RegionX = regionX,
                RegionY = regionY,
                Priority = priority
            });
        }

        /// <summary>
        /// 타일 언로드
        /// </summary>
        public void UnloadTile(int regionX, int regionY)
        {
            var key = (regionX, regionY);

            lock (_tileCache)
            {
                if (_tileCache.TryGetValue(key, out CachedTile tile))
                {
                    Gl.DeleteTextures(tile.TextureId);
                    tile.CpuData = null;  // GC 해제
                    _tileCache.Remove(key);
                    _lruList.Remove(key);
                }
            }
        }

        /// <summary>
        /// 타일 텍스처 ID 가져오기
        /// </summary>
        public uint? GetTileTexture(int regionX, int regionY)
        {
            var key = (regionX, regionY);

            lock (_tileCache)
            {
                if (_tileCache.TryGetValue(key, out CachedTile tile))
                {
                    tile.LastAccess = DateTime.Now;
                    UpdateLRU(key);
                    return tile.TextureId;
                }
            }

            return null;
        }

        private uint CreateTextureRawInt(float[] data)
        {
            byte[] bytes = new byte[data.Length];
            for (int i = 0; i < data.Length; i++)
                bytes[i] = (byte)data[i];       // NormalizeValue=1이므로 그대로 캐스팅

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                _format.InternalFormat,         // Rgb8ui 또는 R8ui
                (int)_format.TileSize,
                (int)_format.TileSize,
                0,
                _format.PixelFormat,
                PixelType.UnsignedByte,         // ← Float 아닌 UnsignedByte
                bytes
            );

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }

        /// <summary>
        /// 메인 스레드에서 호출 (GPU 업로드 처리)
        /// </summary>
        public void ProcessUploads()
        {
            // ── 1단계: uploadQueue → PBO 복사 (CPU→PBO, 논블로킹) ──
            int uploadCount = 0;
            while (uploadCount < _maxUploadsPerFrame && _uploadQueue.TryDequeue(out UploadRequest req))
            {
                var key = (req.RegionX, req.RegionY);
                lock (_tileCache)
                {
                    if (_tileCache.ContainsKey(key)) { uploadCount++; continue; }
                }

                // PBO 생성 & 데이터 복사 (즉시 리턴)
                uint pbo = Gl.GenBuffer();
                Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, pbo);
                Gl.BufferData(BufferTarget.PixelUnpackBuffer,
                    (uint)(req.Data.Length * sizeof(float)), req.Data, BufferUsage.StreamDraw);
                Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);

                // 텍스처 오브젝트 생성 (데이터 없이)
                uint texture = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, texture);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.BindTexture(TextureTarget.Texture2d, 0);

                // 다음 프레임 처리 예약
                _pboReadyQueue.Enqueue((pbo, texture, req.RegionX, req.RegionY, req.AABB, req.Data));
                uploadCount++;
            }

            // ── 2단계: PBO → 텍스처 (GPU가 처리, 논블로킹) ──
            if (_pboReadyQueue.Count > 0)
            {
                var (pbo, texture, rx, ry, aabb, data) = _pboReadyQueue.Dequeue();
                var key = (rx, ry);

                // 디버깅을 위해서 aabb를 출력한다.
                //Console.WriteLine($"[AsyncLoader] PBO → 텍스처 업로드: Region({rx}, {ry}), AABB({aabb.Min.z}, {aabb.Max.z})");

                Gl.BindTexture(TextureTarget.Texture2d, texture);
                Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, pbo);

                Gl.TexImage2D(
                    TextureTarget.Texture2d, 0,
                    _format.InternalFormat,
                    (int)_format.TileSize, (int)_format.TileSize,
                    0, _format.PixelFormat, PixelType.Float,
                    IntPtr.Zero);  // ← PBO에서 읽음

                Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
                Gl.DeleteBuffers(pbo);  // PBO 해제

                lock (_tileCache)
                {
                    if (!_tileCache.ContainsKey(key))
                    {
                        if (_tileCache.Count >= _maxCacheSize)
                            EvictOldestTile();

                        _tileCache[key] = new CachedTile
                        {
                            TextureId = texture,
                            RegionX = rx,
                            RegionY = ry,
                            LastAccess = DateTime.Now,
                            CpuData = _keepCpuData ? data : null, 
                            AABB = aabb
                        };
                        _lruList.AddFirst(key);
                        _stats.LoadedCount++;
                    }
                    else
                    {
                        Gl.DeleteTextures(texture);
                    }
                }
            }

            // ── 로딩 완료 감지 ──
            bool isLoading = !_loadQueue.IsEmpty || !_uploadQueue.IsEmpty || _pboReadyQueue.Count > 0;
            if (_wasLoading && !isLoading)
                _uploadJustCompleted = true;
            _wasLoading = isLoading;
        }

        private float[] DecodeMapboxRGB(byte[] rawBytes, uint size)
        {
            float[] result = new float[size * size];
            for (uint i = 0; i < size * size; i++)
            {
                byte r = rawBytes[i * 3 + 0];
                byte g = rawBytes[i * 3 + 1];
                byte b = rawBytes[i * 3 + 2];
                // Mapbox 공식: height = -10000 + (R*65536 + G*256 + B) * 0.1
                float height = -10000f + (r * 65536 + g * 256 + b) * 0.1f;
                result[i] = height;
            }
            return result;
        }

        /// <summary>
        /// 워커 스레드 (RAW 파일 읽기)
        /// </summary>
        private void LoaderThreadFunc()
        {
            while (_isRunning)
            {
                if (_loadQueue.TryDequeue(out LoadRequest req))
                {
                    try
                    {
                        // ====================================================================================
                        // 메타 정보에서 AABB박스를 로드한다. (height 범위 정보)
                        // ====================================================================================
                        AABB3f aabb = (req.FilePath.EndsWith("_rgb3u8_elev_low.raw"))?
                            LoadAABB(req.FilePath, req.RegionX, req.RegionY):
                            aabb = LoadDefaultAABB(req.RegionX, req.RegionY);

                        if (_format.InternalFormat == InternalFormat.R8ui)
                        {
                            // feature: byte 그대로 유지
                            byte[] byteData = LoadRawFileAsBytes(req.FilePath); 
                            if (byteData != null)
                            {
                                // byteData가 제대로 채워지는지 확인
                                Console.WriteLine($"[Feature] IO완료: nonZero={byteData.Count(b => b > 0)}");

                                _uploadQueue.Enqueue(new UploadRequest
                                {
                                    ByteData = byteData,
                                    RegionX = req.RegionX,
                                    RegionY = req.RegionY,
                                    AABB = aabb
                                });
                            }
                        }
                        else
                        {
                            // ====================================================================================
                            // 높이맵(고,저해상도): Mapbox RGB → float 디코딩 (height = -10000 + (R*65536 + G*256 + B) * 0.1 공식)
                            // ====================================================================================
                            float[] data;
                            if (_tileFileSuffix == "_rgb3u8_elev" || _tileFileSuffix == "_rgb3u8_elev_low")
                            {
                                byte[] rawBytes = File.ReadAllBytes(req.FilePath);
                                data = DecodeMapboxRGB(rawBytes, _format.TileSize);
                            }
                            // ====================================================================================
                            // 노말맵(고,저해상도): RGB8 → float3 디코딩 (normal = texture * 2.0 - 1.0 언패킹)
                            // ====================================================================================
                            else if (_tileFileSuffix == "_rgb3u8_normal" || _tileFileSuffix == "_rgb3u8_normal_low")
                            {
                                data = LoadRawFile(req.FilePath);
                            }
                            // ====================================================================================
                            // 특징맵: byte 그대로 유지 (R8ui) → 셰이더에서 언패킹
                            // ====================================================================================
                            else if (_tileFileSuffix == "_feature" )
                            {
                                data = LoadRawFile(req.FilePath);
                            }
                            // ====================================================================================
                            // 알 수 없는 형식
                            // ====================================================================================
                            else
                            {
                                Console.WriteLine($"[AsyncLoader] 알 수 없는 타일 형식: {req.FilePath}");
                                data = null;
                            }

                            if (data != null)
                            {
                                _uploadQueue.Enqueue(new UploadRequest
                                { 
                                    Data = data,
                                    RegionX = req.RegionX,
                                    RegionY = req.RegionY,
                                    AABB = aabb
                                });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        //Console.WriteLine($"[AsyncLoader] 로드 실패: {ex.Message}");
                    }
                }
                else
                {
                    Thread.Sleep(10);
                }
            }
        }

        private byte[] LoadRawFileAsBytes(string filePath)
        {
            if (!File.Exists(filePath)) return null;

            int expectedSize = _format.GetExpectedFileSize(); // TileSize * TileSize * 1

            byte[] result = new byte[expectedSize];
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
            {
                int bytesRead = fs.Read(result, 0, expectedSize);
                if (bytesRead != expectedSize)
                {
                    Console.WriteLine($"[AsyncLoader] Feature 크기 오류: {bytesRead} != {expectedSize}");
                    return null;
                }
            }
            return result;
        }

        /// <summary>
        /// RAW 파일 읽기 (형식에 따라 처리)
        /// </summary>
        private float[] LoadRawFile(string filePath)
        {
            if (!File.Exists(filePath))
                return null;

            int expectedSize = _format.GetExpectedFileSize();

            // Pool에서 빌림
            byte[] rawBytes = _bytePool.Rent(expectedSize);

            try
            {
                // 직접 읽기
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                {
                    int bytesRead = fs.Read(rawBytes, 0, expectedSize);
                    if (bytesRead != expectedSize)
                    {
                        Console.WriteLine($"[AsyncLoader] 크기 오류: {bytesRead} != {expectedSize}");
                        return null;
                    }
                }

                // 처리
                if (_format.ChannelCount == 1)
                    return LoadSingleChannel(rawBytes, expectedSize);
                else if (_format.ChannelCount == 3)
                    return LoadTripleChannel(rawBytes);

                return null;
            }
            finally
            {
                // Pool에 반환 (중요!)
                _bytePool.Return(rawBytes);
            }
        }

        /// <summary>
        /// 단일 채널 로드 (Heightmap)
        /// </summary>
        private float[] LoadSingleChannel(byte[] rawBytes, int length)
        {
            uint size = _format.TileSize;

            // float 배열도 풀링 가능
            float[] normalizedData = _floatPool.Rent((int)(size * size));

            if (_format.BytesPerChannel == 2) // ushort
            {
                // Span 사용으로 추가 할당 방지
                Span<ushort> heightData = MemoryMarshal.Cast<byte, ushort>(
                    rawBytes.AsSpan(0, length));

                for (uint y = 0; y < size; y++)
                {
                    for (uint x = 0; x < size; x++)
                    {
                        uint srcIdx = y * size + x;
                        uint dstIdx = y * size + x;
                        normalizedData[dstIdx] = heightData[(int)srcIdx] / _format.NormalizeValue;
                    }
                }
            }
            else if (_format.BytesPerChannel == 1) // byte ← 추가
            {
                for (uint i = 0; i < size * size; i++)
                    normalizedData[i] = rawBytes[i] / _format.NormalizeValue;  // NormalizeValue=1이면 그대로
            }

            // 정확한 크기로 복사 (Pool은 더 큰 배열을 줄 수 있음)
            float[] result = new float[size * size];
            Array.Copy(normalizedData, result, result.Length);

            _floatPool.Return(normalizedData);

            return result;
        }

        /// <summary>
        /// 3채널 로드 (Normal map) - 16비트 대응 수정 버전
        /// </summary>
        private float[] LoadTripleChannel(byte[] rawBytes)
        {
            uint size = _format.TileSize;
            int totalElements = (int)(size * size * 3);
            float[] normalData = new float[totalElements];

            if (_format.BytesPerChannel == 2) // 16bit (ushort)
            {
                // 바이트 배열을 ushort(2바이트) 스팬으로 캐스팅
                ReadOnlySpan<ushort> srcData = MemoryMarshal.Cast<byte, ushort>(rawBytes.AsSpan());

                for (int i = 0; i < totalElements; i++)
                {
                    // 65535.0f로 나누어 0.0 ~ 1.0 범위로 정규화
                    normalData[i] = srcData[i] / _format.NormalizeValue;
                }
            }
            else // 8bit (byte)
            {
                for (int i = 0; i < totalElements; i++)
                {
                    normalData[i] = rawBytes[i] / _format.NormalizeValue;
                }
            }
            
            return normalData;
        }

        private uint CreateTextureFeature(float[] floatData)
        {
            // 0~255 → 0.0~1.0 정규화
            float[] normalized = new float[floatData.Length];
            for (int i = 0; i < floatData.Length; i++)
                normalized[i] = floatData[i] / 255.0f;

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                InternalFormat.R8,
                (int)_format.TileSize,
                (int)_format.TileSize,
                0,
                PixelFormat.Red,
                PixelType.Float,
                normalized
            );

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }

        /// <summary>
        /// OpenGL 텍스처 생성
        /// </summary>
        private uint CreateTexture(float[] data)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);

            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                _format.InternalFormat,
                (int)_format.TileSize,
                (int)_format.TileSize,
                0,
                _format.PixelFormat,
                PixelType.Float,
                data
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

            return texture;
        }

        /// <summary>
        /// LRU 캐시 업데이트
        /// </summary>
        private void UpdateLRU((int, int) key)
        {
            _lruList.Remove(key);
            _lruList.AddFirst(key);
        }

        /// <summary>
        /// 가장 오래된 타일 제거
        /// </summary>
        private void EvictOldestTile()
        {
            if (_lruList.Count == 0) return;

            var oldestKey = _lruList.Last.Value;
            _lruList.RemoveLast();

            if (_tileCache.TryGetValue(oldestKey, out CachedTile tile))
            {
                Gl.DeleteTextures(tile.TextureId);
                tile.CpuData = null;  // GC 해제
                _tileCache.Remove(oldestKey);
                //Console.WriteLine($"[AsyncLoader] LRU 제거: Region({tile.RegionX}, {tile.RegionY})");
            }
        }

        /// <summary>
        /// AABB상자를 가시성 테스트에서 폐기할 수 있도록 무효한 범위로 설정한다. (예: 완전히 평평한 타일)
        /// </summary>
        /// <param name="regionX"></param>
        /// <param name="regionY"></param>
        /// <returns></returns>
        private AABB3f LoadDefaultAABB(int regionX, int regionY)
        {
            int tileSize = 1024;
            float worldX = regionX * tileSize;
            float worldY = regionY * tileSize;
            return new AABB3f(
                new Vertex3f(worldX, worldY, float.MinValue),
                new Vertex3f(worldX + tileSize, worldY + tileSize, float.MinValue + 1)
            );
        }

        private AABB3f LoadAABB(string rawFilePath, int regionX, int regionY)
        {
            int tileSize = 1024;
            float worldX = regionX * tileSize;
            float worldY = regionY * tileSize;

            string metaPath = rawFilePath.Replace("_rgb3u8_elev_low.raw", "_meta.txt");
            
            float minHeight = 0f, maxHeight = 1f;

            if (File.Exists(metaPath))
            {
                string[] lines = System.IO.File.ReadAllLines(metaPath);
                if (lines.Length >= 3)
                {
                    minHeight = float.Parse(lines[1].Replace("minHeight=", ""));
                    maxHeight = float.Parse(lines[2].Replace("maxHeight=", ""));
                    //_adjTileAABBs[(rx, ry)] = new Vertex2f(minHeight, maxHeight);

                    //Console.WriteLine($"AABB for tile ({regionX},{regionY}): min={minHeight}, max={maxHeight}");

                    // 높이 범위가 너무 좁으면 AABB를 무효화한다. (예: 완전히 평평한 타일)
                    if (maxHeight - minHeight > 0.01f)
                    {
                        //_adjTileAABBs[(rx, ry)] = new Vertex2f(float.MinValue, float.MinValue + 1);
                    }
                }
                else
                {
                    Console.WriteLine($"메타 파일 형식 오류: {metaPath}");
                }
            }
            else
            {
                //Console.WriteLine("메타 파일 없음: " + filename);
            }

            //Console.WriteLine($"({regionX},{regionY}) minHeight={minHeight}, maxHeight={maxHeight}");

            return new AABB3f(
                new Vertex3f(worldX, worldY, minHeight),
                new Vertex3f(worldX + tileSize, worldY + tileSize, maxHeight)
            );
        }

        public void SetTileAABBColor(int regionX, int regionY, Vertex4f color)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((regionX, regionY), out CachedTile tile))
                {
                    tile.AABB.Color = color;
                    _tileCache[(regionX, regionY)] = tile; // struct이므로 다시 저장
                }
            }
        }

        public AABB3f GetTileAABB(int regionX, int regionY)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((regionX, regionY), out CachedTile tile))
                    return tile.AABB;
                return new AABB3f(new Vertex3f(0, 0, 0), new Vertex3f(100, 100, 100));
            }
        }

        /// <summary>
        /// 통계 조회
        /// </summary>
        public LoaderStatistics GetStatistics() => _stats;

        /// <summary>
        /// 통계 출력
        /// </summary>
        public void PrintStats()
        {
            Console.WriteLine("═══════════════════════════════════");
            Console.WriteLine($"로드된 타일: {_stats.LoadedCount}");
            Console.WriteLine($"캐시 크기: {_tileCache.Count}/{_maxCacheSize}");
            Console.WriteLine($"캐시 히트: {_stats.CacheHits}");
            Console.WriteLine($"캐시 미스: {_stats.CacheMisses}");
            Console.WriteLine($"대기 중 로드: {_loadQueue.Count}");
            Console.WriteLine($"대기 중 업로드: {_uploadQueue.Count}");
            Console.WriteLine("═══════════════════════════════════");
        }

        /// <summary>
        /// 정리
        /// </summary>
        public void Cleanup()
        {
            Stop();

            lock (_tileCache)
            {
                foreach (var tile in _tileCache.Values)
                {
                    Gl.DeleteTextures(tile.TextureId);
                }
                _tileCache.Clear();
                _lruList.Clear();
            }

            Console.WriteLine("[AsyncLoader] 정리 완료");
        }
    }
}
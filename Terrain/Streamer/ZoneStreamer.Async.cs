using Common;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    public partial class ZoneStreamer
    {
        /// <summary>
        /// 백그라운드 스레드가 pack 읽기를 완료한 뒤
        /// 메인스레드에게 GPU 업로드를 위해 건네주는 데이터 묶음.
        /// 생성(백그라운드) → ConcurrentQueue → 소비(메인스레드) → 소멸
        /// </summary>
        private class ZoneLoadPayload
        {
            // ── 식별 ──────────────────────────────────────────────────
            public int Zx;           // 존 X 좌표
            public int Zy;           // 존 Y 좌표
            public ZonePriority Priority;     // High or Normal

            // ── 파일 데이터 (GPU 업로드용) ────────────────────────────
            public byte[] ElevBuf;           // 필수, 업로드 후 ArrayPool 반납
            public byte[] NormalBuf;         // 없으면 null, ArrayPool 반납
            public byte[] FeatureBuf;        // 없으면 null, ArrayPool 반납

            // ── CPU 보관용 ────────────────────────────────────────────
            public float[] ElevCpuData;       // 고도 배열 → _cache 에 보관
            public AABB3f AABB;              // 높이 범위 → _cache 에 보관

            // ── 논밭 ──────────────────────────────────────────────────
            public int LandVersion;          // 땅을 닦은 논밭의 버전 (0 = 논밭 없음)
            public TexelRect LandRect;       // 닦은 범위

            // ── 길 ────────────────────────────────────────────────────
            public RoadBake Road;            // 놓은 길과 지운 길을 합친 것 (null = 고칠 것 없음)
        }

        // ── 백그라운드 테스트 ──────────────────────────
        private static int _bgCount = 0;
        private int _lastPrintedBgCount = 0;
        private readonly ConcurrentQueue<int> _testQueue = new ConcurrentQueue<int>();

        // ── 프레임당 업로드 상한 ──────────────────────────────────────
        private const int UPLOAD_PER_FRAME_HIGH = 2;
        private const int UPLOAD_PER_FRAME_NORMAL = 1;

        // ── 요청 큐 (메인 → 백그라운드) ──────────────────────────────
        private readonly ConcurrentQueue<(int Zx, int Zy)> _requestQueueHigh = new ConcurrentQueue<(int Zx, int Zy)>();
        private readonly ConcurrentQueue<(int Zx, int Zy)> _requestQueueNormal = new ConcurrentQueue<(int Zx, int Zy)>();

        // ── 업로드 큐 (백그라운드 → 메인) ────────────────────────────
        private readonly ConcurrentQueue<ZoneLoadPayload> _uploadQueueHigh = new ConcurrentQueue<ZoneLoadPayload>();
        private readonly ConcurrentQueue<ZoneLoadPayload> _uploadQueueNormal = new ConcurrentQueue<ZoneLoadPayload>();

        // ── 중복 요청 방지 (메인스레드 전용) ─────────────────────────
        private readonly HashSet<(int, int)> _pendingLoads = new HashSet<(int, int)>();

        //private ZoneQueueBarShader _queueBarShader;


        // ── 속성 ─────────────────────────
        public int RequestQueueHighCount => _requestQueueHigh.Count;
        public int RequestQueueNormalCount => _requestQueueNormal.Count;
        public int UploadQueueHighCount => _uploadQueueHigh.Count;
        public int UploadQueueNormalCount => _uploadQueueNormal.Count;
        public int UploadQueueCount => _uploadQueueHigh.Count + _uploadQueueNormal.Count;

        private void StartBackgroundThread()
        {
            Task.Run(() =>
            {
                while (true)
                {
                    // ── High 큐 우선 처리 ─────────────────────────────
                    if (_requestQueueHigh.TryDequeue(out var highKey))
                    {
                        ProcessRequest(highKey.Zx, highKey.Zy, ZonePriority.High);
                        continue;
                    }

                    // ── Normal 큐 처리 ────────────────────────────────
                    if (_requestQueueNormal.TryDequeue(out var normalKey))
                    {
                        ProcessRequest(normalKey.Zx, normalKey.Zy, ZonePriority.Normal);
                        continue;
                    }

                    // ── 둘 다 비어있으면 대기 ─────────────────────────
                    Thread.Sleep(1);
                }
            });
        }

        /// <summary>
        /// 백그라운드 스레드에서 pack을 읽어 ZoneLoadPayload 를 생성,
        /// 해당 우선순위 업로드 큐에 적재한다.
        /// </summary>
        private void ProcessRequest(int zx, int zy, ZonePriority priority)
        {
            // elev pack에 없으면 스킵
            if (_elevPackReader == null || !_elevPackReader.HasTile(zx, zy)) return;

            // elev 읽기
            int elevSize = _elevFormat.GetExpectedFileSize();
            byte[] elevBuf = _elevPackReader.RentAndRead(zx, zy);
            if (elevBuf == null) return;

            // CPU 고도 배열 변환 (모든 우선순위 유지)
            var elevCpuData = new float[elevSize / 4];
            System.Buffer.BlockCopy(elevBuf, 0, elevCpuData, 0, elevSize);

            // 강의 수면과 일군 땅에 맞춰 닦는다 (ZoneStreamer.Land.cs)
            TexelRect landRect = ShapeGround(zx, zy, elevCpuData, out int landVersion);
            if (!landRect.IsEmpty) System.Buffer.BlockCopy(elevCpuData, 0, elevBuf, 0, elevSize);

            // normal / feature 읽기 (없으면 null)
            byte[] normalBuf = ReadPackOptional(_normalPackReader, zx, zy);
            byte[] featureBuf = ReadPackOptional(_featurePackReader, zx, zy);

            // AABB 계산 (높이 범위는 방금 읽은 고도에서 구한다)
            AABB3f aabb = MakeAABB(zx, zy, elevBuf, elevSize);

            // Payload 생성 후 업로드 큐에 적재
            var payload = new ZoneLoadPayload
            {
                Zx = zx,
                Zy = zy,
                Priority = priority,
                ElevBuf = elevBuf,
                NormalBuf = normalBuf,
                FeatureBuf = featureBuf,
                ElevCpuData = elevCpuData,
                AABB = aabb,
                LandVersion = landVersion,
                LandRect = landRect,
                Road = Road != null ? BakeRoad(zx, zy, null) : null,
            };

            if (priority == ZonePriority.High)
                _uploadQueueHigh.Enqueue(payload);
            else
                _uploadQueueNormal.Enqueue(payload);

            //Console.WriteLine($"[백그라운드] 읽기 완료: zone=({zx},{zy}) priority={priority}");
        }

        /// <summary>
        /// pack 리더가 null이거나 타일이 없으면 null, 있으면 ArrayPool 버퍼 반환.
        /// </summary>
        private static byte[] ReadPackOptional(TilePackReader packReader, int zx, int zy)
        {
            if (packReader == null || !packReader.HasTile(zx, zy)) return null;
            return packReader.RentAndRead(zx, zy);
        }

        /// <summary>
        /// 업로드 큐에서 payload 를 꺼내 GPU 에 올린다.
        /// Update() 첫머리에서 매 프레임 호출.
        /// </summary>
        private void DrainUploadQueue()
        {
            // ── High 큐 ───────────────────────────────────────────────
            for (int i = 0; i < UPLOAD_PER_FRAME_HIGH; i++)
            {
                if (!_uploadQueueHigh.TryDequeue(out var payload)) break;
                UploadPayload(payload);
            }

            // ── Normal 큐 ─────────────────────────────────────────────
            for (int i = 0; i < UPLOAD_PER_FRAME_NORMAL; i++)
            {
                if (!_uploadQueueNormal.TryDequeue(out var payload)) break;
                UploadPayload(payload);
            }
        }

        /// <summary>
        /// payload 의 버퍼를 GPU 에 업로드하고 _cache 에 등록한다.
        /// 범위 밖이거나 이미 캐시에 있으면 버퍼만 반납하고 스킵.
        /// </summary>
        private void UploadPayload(ZoneLoadPayload payload)
        {
            var key = (payload.Zx, payload.Zy);

            // 범위 밖 → 버퍼 반납, 스킵
            if (!IsInRange(key))
            {
                ReturnPayloadBuffers(payload);
                _pendingLoads.Remove(key);
                return;
            }

            // 이미 캐시에 있음 → 버퍼 반납, 스킵 (중복 방지)
            if (_cache.ContainsKey(key))
            {
                ReturnPayloadBuffers(payload);
                _pendingLoads.Remove(key);
                return;
            }

            // ── GPU 업로드 ────────────────────────────────────────────
            uint elevTexId = _elevTexPool.Count > 0
                ? _elevTexPool.Dequeue()
                : CreateTexture(_elevFormat);

            UploadToGpu(elevTexId, payload.ElevBuf, _elevFormat);

            ArrayPool<byte>.Shared.Return(payload.ElevBuf);
            payload.ElevBuf = null;

            ulong elevHandle = MakeResident(elevTexId);
            if (elevHandle == 0)
            {
                Console.WriteLine($"[DrainUploadQueue] elev 핸들 생성 실패: zone={key}");
                _elevTexPool.Enqueue(elevTexId);
                ReturnPayloadBuffers(payload);
                _pendingLoads.Remove(key);
                return;
            }

            uint normalTexId = UploadOptionalBuf(payload.NormalBuf, _normalFormat, _normalTexPool);
            ulong normalHandle = normalTexId != 0 ? MakeResident(normalTexId) : 0UL;

            uint featureTexId = UploadOptionalBuf(payload.FeatureBuf, _featureFormat, _featureTexPool);
            ulong featureHandle = featureTexId != 0 ? MakeResident(featureTexId) : 0UL;

            // ── _cache 등록 ───────────────────────────────────────────
            _cache[key] = new ZoneCachedTile
            {
                ElevTexId = elevTexId,
                ElevHandle = elevHandle,
                NormalTexId = normalTexId,
                NormalHandle = normalHandle,
                FeatureTexId = featureTexId,
                FeatureHandle = featureHandle,
                ElevCpuData = payload.ElevCpuData,
                AABB = payload.AABB,
                BlendFactor = 0f,    // 저해상도에서 시작
                FadeSpeed = payload.Priority == ZonePriority.High ? 2.0f : 1.0f,
            };

            RegisterGround(payload.Zx, payload.Zy, _cache[key], payload.LandVersion, payload.LandRect);   // 닦은 땅의 법선 (ZoneStreamer.Land.cs)
            ApplyEditsOnLoad(payload.Zx, payload.Zy, _cache[key], null);   // 저장된 지형 편집 반영 (ZoneStreamer.Edit.cs)
            PatchSharedEdgesOnLoad(payload.Zx, payload.Zy, _cache[key]);   // 이웃 편집이 닿은 가장자리 법선 (ZoneStreamer.NormalPatch.cs)
            ApplyRoad(_cache[key], payload.Road);                          // 놓은 길 (ZoneStreamer.Road.cs)

            _pendingLoads.Remove(key);
            OnTileGpuUploaded(key);

            EnqueueErrorMap(key);

            //Console.WriteLine($"[DrainUploadQueue] GPU 업로드 완료: zone={key} priority={payload.Priority}");
        }

        private void OnTileGpuUploaded((int, int) key)
        {
            if (_isGpuReady || !IsInRange(key)) return;
            _gpuReadyCount++;
            if (_gpuReadyCount >= _gpuReadyTarget)
                _isGpuReady = true;
        }

        /// <summary>optional 버퍼를 GPU 에 올리고 텍스처 ID 반환. 버퍼 없으면 0.</summary>
        private uint UploadOptionalBuf(byte[] buf, ZoneFormat fmt, Queue<uint> pool)
        {
            if (buf == null) return 0;
            uint texId = pool.Count > 0 ? pool.Dequeue() : CreateTexture(fmt);
            UploadToGpu(texId, buf, fmt);
            ArrayPool<byte>.Shared.Return(buf);
            return texId;
        }

        /// <summary>payload 의 남은 ArrayPool 버퍼를 모두 반납한다.</summary>
        private void ReturnPayloadBuffers(ZoneLoadPayload payload)
        {
            if (payload.ElevBuf != null) { ArrayPool<byte>.Shared.Return(payload.ElevBuf); payload.ElevBuf = null; }
            if (payload.NormalBuf != null) { ArrayPool<byte>.Shared.Return(payload.NormalBuf); payload.NormalBuf = null; }
            if (payload.FeatureBuf != null) { ArrayPool<byte>.Shared.Return(payload.FeatureBuf); payload.FeatureBuf = null; }
        }
    }
}
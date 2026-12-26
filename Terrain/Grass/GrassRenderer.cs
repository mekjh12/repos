using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Terrain.Grass
{
    /// <summary>
    /// 근거리(존) 지형 위 풀 렌더링.
    /// <para>
    /// 흐름 : 명령 리셋 → 존마다 컴퓨트(풀잎 생성 + 버킷 분류) → 배리어
    ///        → 뎁스 프리패스(앞→뒤) → 본 패스 GL_EQUAL(앞→뒤)
    /// </para>
    /// <para>
    /// LOD : 마디 5 (~Lod1) / 3 (~Lod2) / 2 (~Lod3) / 1 (그 너머)
    /// </para>
    /// <para>
    /// 컴퓨트는 terrain_near.tes 와 같은 높이 체인을 쓰므로 존·윈도우 유니폼은 지형과 같은 값을 올린다.
    /// <b>지형을 그리기 전에 <see cref="PrepareFrame"/> 을 호출할 것</b> (풀밭 지면색 UBO).
    /// </para>
    /// </summary>
    public class GrassRenderer : IDisposable
    {
        // ── LOD (inc_grass_common.glsl 과 같아야 한다) ───────────────
        public const int LOD_COUNT = 4;
        private static readonly int[] LOD_SEGS = { 4, 3, 2, 1 };

        // ── 버킷 · 버퍼 ──────────────────────────────────────────────
        public const int BUCKET_MAX = 8;                     // GRASS_BUCKET_MAX
        public const int GROUP_MAX = 32;                     // GRASS_GROUP_MAX (인스턴스 하나 = 풀잎 32장)
        public const uint TOTAL_CAPACITY = 4 * 131072;       // 블레이드 버퍼 전체 (×48B ≈ 25MB)
        private const uint MIN_BUCKET_CAP = 4096;

        private const int CMD_UINTS = 5;                                            // DrawElementsIndirectCommand
        private const int CMD_BYTES = CMD_UINTS * sizeof(uint);                     // 20B
        private const int COUNT_OFFSET = CMD_BYTES * BUCKET_MAX;                    // 명령 뒤 버킷별 풀잎 수
        private const int CMD_BUFFER_BYTES = COUNT_OFFSET + sizeof(uint) * BUCKET_MAX;
        private const uint BLADE_BYTES = 48;                                        // vec4 × 3

        private const int SSBO_CMD = 12;
        private const int SSBO_BLADES = 13;
        private const int SSBO_CLEAR_RECTS = 14;
        private const int CLEAR_RECT_FLOATS = 8;             // 구조물 자리 하나의 float 수 (GrassClearRect)
        private const int MAX_CLEAR_RECTS = 2048;            // 한 프레임에 올리는 구조물 자리의 최대 수

        // ── 존 ───────────────────────────────────────────────────────
        private const float OUTER_BLEND_WIDTH = 160.0f;      // NearTerrainRenderer 와 같게
        private const int R = ZoneStreamer.RADIUS_NORMAL;
        private const int ZONES_PER_TILE = Constants.TERRAIN_TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;
        private const int ZONE_COUNT = (2 * R + 1) * (2 * R + 1);
        private const int GRASS_CELL_DIM = 16;               // 존 = 16×16 셀
        private const float GRASS_CELL_SIZE_M = (float)Constants.TERRAIN_ZONE_SIZE / GRASS_CELL_DIM;

        // ── G-buffer 출력 ───────────────────────────────────────────
        // 풀은 G-buffer 3장(알베도 / 법선+모델 / 선형 깊이)을 모두 쓴다.
        // 드로우 버퍼는 GBuffer.Bind() 가 설정한 그대로 쓰므로 여기서 바꾸지 않는다.

        // ══════════════════════════════════════════════════════════════
        //  조절값
        // ══════════════════════════════════════════════════════════════

        // ── 기본 ─────────────────────────────────────────────────────
        public bool Enabled { get; set; } = false;           // 옛 방식의 풀잎. 새 풀(들판)을 만드는 동안 꺼 둔다. 땅의 풀밭 색은 이것과 상관없이 칠한다
        public bool FrustumCull { get; set; } = true;
        public float MaxDistance { get; set; } = 25.0f;
        public int PerCellSide { get; set; } = 128;           // 셀(16m)당 한 변 풀잎 수 → 40² = 1600장/셀
        public float Sink { get; set; } = 0.02f;             // 뿌리 묻는 깊이 (m)
        public float BladeHeight { get; set; } = 0.5f;
        public float BladeWidth { get; set; } = 0.035f;
        public float ViewLean { get; set; } = 0.65f;   // 위에서 볼 때 더 눕히는 양 (0 = 끔)

        // ── 거리 솎아내기 : keep = max(ThinMin, (d0/d)^ThinPower), d0 = MaxDistance × ThinStart ──
        public float ThinStart { get; set; } = 0.3f;
        public float ThinPower { get; set; } = 2.0f;
        public float ThinMin { get; set; } = 0.04f;
        public float WidthCompMax { get; set; } = 5.0f;      // 솎아낸 만큼 폭 넓히기 상한

        // ── LOD ──────────────────────────────────────────────────────
        public float Lod1Distance { get; set; } = 10f;       // 여기부터 마디 3
        public float Lod2Distance { get; set; } = 15f;       // 여기부터 마디 2
        public float Lod3Distance { get; set; } = 20f;       // 여기부터 마디 1
        public float LodDither { get; set; } = 2f;           // 경계 흔들기 (m)
        public float ShrinkStart { get; set; } = 0.8f;       // MaxDistance 의 이 비율부터 높이 → 0
        public bool DebugLod { get; set; } = false;          // 초록 5 / 노랑 3 / 주황 2 / 빨강 1

        /// <summary>LOD0 구간을 더 잘게 나누는 고리 끝 거리 (앞→뒤 정렬용). Lod1 이상은 무시, 최대 4개.</summary>
        public float[] RingEnds { get; set; } = { 3f, 7f, 14f };

        // ── 밀도 마스크 ──────────────────────────────────────────────
        public float[] LayerWeights { get; set; } = { 1f, 1f, 1f, 0.5f, 0f };   // 고도 레이어 0~4 별 밀도
        public float MinZ { get; set; } = 1.5f;              // 이 아래는 바다
        public float SlopeShift { get; set; } = 0.0f;        // + 면 경사에서 더 빨리 줄어듦
        public float FeatureJitter { get; set; } = 0.8f;     // 도로·물 경계 지터 (m)
        public float BankClear { get; set; } = 1.0f;         // 강변 제거 강도
        public float PathKeep { get; set; } = 0.0f;          // 소로 위 남길 비율
        public float ClumpScale { get; set; } = 0.08f;       // 군락 주파수 (1/m)
        public float ClumpStrength { get; set; } = 0.7f;     // 0 = 균일

        // ── 풀밭 지면색 (near·mid 지형이 칠한다) ──────────────────────
        public bool GroundTint { get; set; } = true;
        public Vertex3f GroundColor { get; set; } = new Vertex3f(0.17f, 0.27f, 0.06f);
        public float GroundNear { get; set; } = 0.6f;        // 풀잎 있는 거리의 칠 강도 (풀잎을 끄면 GroundFar 를 쓴다)
        public float GroundFar { get; set; } = 1.0f;         // 풀잎 사라진 뒤 칠 강도
        public float GroundFadeStart { get; set; } = 800f;   // 이 거리부터 칠 빼기 (m)
        public float GroundFadeEnd { get; set; } = 2000f;    // 이 거리에서 칠 없음 (m)

        // ── 캐릭터 ───────────────────────────────────────────────────
        public Vertex3f ActorPosition { get; set; }          // 캐릭터 발 위치 (월드)
        public float ActorRadius { get; set; } = 0f;         // 이 반경의 풀을 비운다 (m), 0 = 끔

        // ── 구조물 ───────────────────────────────────────────────────
        public IGroundCover GroundCover { get; set; }        // 풀을 비울 자리를 알려 주는 것 (null = 비우지 않음)

        // ── 바람 ─────────────────────────────────────────────────────
        public float WindDirectionDeg { get; set; } = 30f;
        public float WindStrength { get; set; } = 0.9f;
        public float WindSpeed { get; set; } = 3.0f;         // m/s
        public float WindScale { get; set; } = 0.06f;        // 1/m
        public float WindFlutter { get; set; } = 0.08f;

        // ── 셰이딩 ───────────────────────────────────────────────────
        public Vertex3f MidColor { get; set; } = new Vertex3f(0.16f, 0.27f, 0.06f);
        public Vertex3f TipColor { get; set; } = new Vertex3f(0.32f, 0.45f, 0.11f);
        public Vertex3f DryColor { get; set; } = new Vertex3f(0.42f, 0.37f, 0.17f);
        public float RootAO { get; set; } = 0.4f;
        public float NormalUp { get; set; } = 0.5f;          // 법선을 위로 섞는 비율 (지면과 밝기 맞춤)
        public float RootInherit { get; set; } = 1.0f;       // 뿌리 지면색 상속
        public float DryAmount { get; set; } = 1.0f;
        public float Translucency { get; set; } = 0.6f;      // 법선 버퍼 B = 투과 세기 (셰이딩 모델 GM_FOLIAGE)

        // ── 토글 ─────────────────────────────────────────────────────
        public bool DepthPrepass { get; set; } = false;// 효과가 별로 없음.
        /// <summary>뎁스 프리패스를 적용할 마지막 버킷 번호 (포함). -1 = 전체. 기본 0 = LOD0 버킷만.</summary>
        public int DepthPrepassBuckets { get; set; } = 0;

        public bool ToggleEnabled() => Enabled = !Enabled;
        public bool ToggleFrustumCull() => FrustumCull = !FrustumCull;
        public bool ToggleDebugLod() => DebugLod = !DebugLod;
        public bool ToggleGroundTint() => GroundTint = !GroundTint;
        public bool ToggleTranslucency() { Translucency = Translucency > 0f ? 0f : 0.6f; return Translucency > 0f; }
        public bool ToggleDepthPrepass() => DepthPrepass = !DepthPrepass;

        // ── 측정용 ───────────────────────────────────────────────────
        /// <summary>
        /// 생성 고정 (실험용). 켜면 첫 생성 결과를 그대로 다시 그린다 → 오른 fps = 컴퓨트 몫.
        /// 카메라를 움직이면 풀이 어긋나고 바람도 멈춘다 (바람은 생성 때 굽기 때문).
        /// </summary>
        public bool FreezeGenerate { get; set; } = false;
        public bool ToggleFreezeGenerate() => FreezeGenerate = !FreezeGenerate;
        private bool _hasGenerated;

        // ══════════════════════════════════════════════════════════════
        //  리소스
        // ══════════════════════════════════════════════════════════════
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly GrassComputeShader _genShader;
        private readonly GrassDepthShader _depthShader;
        private readonly GrassDrawShader _drawShader;
        private readonly GrassMaskBlock _maskBlock;

        private uint _cmdBuffer;
        private uint _bladeBuffer;
        private uint _indexBuffer;
        private uint _clearBuffer;                           // 구조물 자리 (GrassClearRect)
        private readonly List<GroundRect> _clearRects = new List<GroundRect>();     // 이번 프레임의 구조물 자리 (재사용)
        private float[] _clearData = new float[CLEAR_RECT_FLOATS * 32];             // 올릴 내용 (재사용)
        private uint _vao;

        private Vertex3f _center;   // 거리 기준 중심 (카메라 피봇 = 캐릭터)
        private Vertex3f _eyePos;   // 카메라 눈 위치. 중심과 가까운 쪽 거리를 쓴다

        // mid 타일 유니폼 캐시
        private bool _lowTileValid;
        private int _lowTileX, _lowTileY;
        private ulong _lowElev, _lowNormal;

        // 공용 IBO 안의 LOD 메시 위치
        private readonly int[] _meshFirstIndex = new int[LOD_COUNT];
        private readonly int[] _meshIndexCount = new int[LOD_COUNT];

        // 버킷 표
        private int _bkCount;
        private readonly float[] _bkEnd = new float[BUCKET_MAX];
        private readonly int[] _bkSegs = new int[BUCKET_MAX];
        private readonly int[] _bkMesh = new int[BUCKET_MAX];
        private readonly uint[] _bkBase = new uint[BUCKET_MAX];
        private readonly uint[] _bkCap = new uint[BUCKET_MAX];
        private readonly string[] _bkLabel = new string[BUCKET_MAX];
        private readonly float[] _tmpEst = new float[BUCKET_MAX];
        private readonly uint[] _cmdInit = new uint[CMD_UINTS * BUCKET_MAX + BUCKET_MAX];
        private int _bkKey;
        private bool _bkKeyValid;

        // 존 디스패치 순서
        private readonly int[] _zoneDx = new int[ZONE_COUNT];
        private readonly int[] _zoneDy = new int[ZONE_COUNT];
        private readonly float[] _zoneDist = new float[ZONE_COUNT];

        // ══════════════════════════════════════════════════════════════
        //  생성
        // ══════════════════════════════════════════════════════════════
        public GrassRenderer(TerrainStreamingManager2 streamingManager)
        {
            _streamingManager = streamingManager;

            _genShader = new GrassComputeShader(StrRes.PROJECT_PATH);
            _depthShader = new GrassDepthShader(StrRes.PROJECT_PATH);
            _drawShader = new GrassDrawShader(StrRes.PROJECT_PATH);
            _maskBlock = new GrassMaskBlock();

            CreateBuffers();
        }

        private void CreateBuffers()
        {
            // 공용 IBO : LOD 메시마다 풀잎 GROUP_MAX 장분 인덱스 (k 번째 풀잎은 정점 k × (2S+1) 부터)
            var indices = new List<ushort>(1024);
            for (int lod = 0; lod < LOD_COUNT; lod++)
            {
                int segs = LOD_SEGS[lod];
                _meshFirstIndex[lod] = indices.Count;
                for (int k = 0; k < GROUP_MAX; k++)
                {
                    int before = indices.Count;
                    AppendBladeIndices(indices, segs, k * (2 * segs + 1));
                    if (k == 0) _meshIndexCount[lod] = indices.Count - before;   // 27 / 15 / 9 / 3
                }
            }

            // 간접 드로우 명령 + 버킷별 풀잎 수
            _cmdBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)CMD_BUFFER_BYTES, _cmdInit, BufferUsage.DynamicCopy);

            // 블레이드 레코드
            _bladeBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _bladeBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, TOTAL_CAPACITY * BLADE_BYTES, IntPtr.Zero, BufferUsage.DynamicCopy);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            _clearBuffer = Gl.GenBuffer();

            // VAO : 정점 속성 없음 (gl_VertexID), 인덱스 버퍼만
            ushort[] idx = indices.ToArray();
            _indexBuffer = Gl.GenBuffer();
            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _indexBuffer);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, sizeof(ushort) * (uint)idx.Length, idx, BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
        }

        /// <summary>마디 segs 개 풀잎 인덱스. 정점 id = row×2 + (0 왼 / 1 오른), 끝점 = 2×segs (grass.vert 와 같은 규칙).</summary>
        private static void AppendBladeIndices(List<ushort> dst, int segs, int o)
        {
            for (int q = 0; q < segs - 1; q++)
            {
                ushort a = (ushort)(o + q * 2), b = (ushort)(o + q * 2 + 1);
                ushort c = (ushort)(o + q * 2 + 2), d = (ushort)(o + q * 2 + 3);
                dst.Add(a); dst.Add(b); dst.Add(c);
                dst.Add(c); dst.Add(b); dst.Add(d);
            }
            dst.Add((ushort)(o + (segs - 1) * 2));
            dst.Add((ushort)(o + (segs - 1) * 2 + 1));
            dst.Add((ushort)(o + segs * 2));
        }

        // ══════════════════════════════════════════════════════════════
        //  0. 프레임 준비 — 지형보다 먼저
        // ══════════════════════════════════════════════════════════════
        public void PrepareFrame()
        {
            _maskBlock.SetMask(LayerWeights, MinZ, SlopeShift, BankClear,
                               PathKeep, ClumpScale, ClumpStrength, FeatureJitter);
            _maskBlock.SetGround(GroundTint, GroundColor.x, GroundColor.y, GroundColor.z,
                                 Enabled ? GroundNear : GroundFar, GroundFar, MaxDistance, ShrinkStart,
                                 GroundFadeStart, GroundFadeEnd);
            _maskBlock.SetCenter(_center.x, _center.y);
            _maskBlock.Upload();   // 바뀐 경우만 올린다
            _maskBlock.Bind();
        }

        // ══════════════════════════════════════════════════════════════
        //  1. 생성 — 근거리 지형 직후
        // ══════════════════════════════════════════════════════════════
        public void Generate(Camera camera)
        {
            if (!Enabled) return;

            // 생성 고정 : 블레이드 버퍼·명령 버퍼를 지난 결과 그대로 둔다
            if (FreezeGenerate && _hasGenerated)
                return;

            _center = camera.PivotPosition;   // 캐릭터 중심 (풀 LOD·밀도 기준)
            _eyePos = camera.Position;        // 카메라 눈 (중심과 가까운 쪽 거리를 쓴다)

            UpdateBuckets();
            ResetCommand();

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_CMD, _cmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_BLADES, _bladeBuffer);

            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;
            var streamer = _streamingManager.NearZoneStreamer;
            int px = streamer.PrevZoneX;
            int py = streamer.PrevZoneY;
            float rawT = streamer.WindowLerp;
            float t = rawT * rawT * (3f - 2f * rawT);    // NearTerrainRenderer 와 같은 이징
            float zs = Constants.TERRAIN_ZONE_SIZE;

            _genShader.Bind();
            _genShader.LoadWindowBounds((cx - R) * zs, (cy - R) * zs, (cx + R + 1) * zs, (cy + R + 1) * zs);
            _genShader.LoadPrevWindowBounds((px - R) * zs, (py - R) * zs, (px + R + 1) * zs, (py + R + 1) * zs);
            _genShader.LoadWindowLerp(t);
            _genShader.LoadOuterBlendWidth(OUTER_BLEND_WIDTH);
            _genShader.LoadGrassParams(MaxDistance, PerCellSide, Sink, TOTAL_CAPACITY, BladeHeight, BladeWidth);
            _genShader.LoadFrustumCull(FrustumCull);
            _genShader.LoadThinParams(ThinStart, ThinPower, ThinMin, WidthCompMax);
            _genShader.LoadLodParams(LodDither, ShrinkStart);
            _genShader.LoadBuckets(_bkCount, _bkEnd, _bkBase, _bkCap);
            _genShader.LoadGroup(GROUP_MAX);
            _genShader.LoadWind(WindDirectionDeg * (float)(Math.PI / 180.0),
                                WindStrength, WindSpeed, WindScale, WindFlutter);
            _genShader.LoadViewLean(ViewLean);
            _genShader.LoadActor(ActorPosition.x, ActorPosition.y, ActorRadius);
            _genShader.LoadCenter(_center);
            _genShader.LoadClearCount(UploadClearRects());
            PrepareFrame();   // 그 사이 바인딩 5 가 바뀌었어도 컴퓨트가 올바른 UBO 를 읽게

            _lowTileValid = false;

            // 가까운 존부터 디스패치 → 가까운 풀잎이 버킷 앞자리를 받는 경향 (Early-Z 에 유리)
            int n = 0;
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    _zoneDx[n] = dx;
                    _zoneDy[n] = dy;
                    _zoneDist[n] = ZoneDistanceXY(cx + dx, cy + dy, zs);
                    n++;
                }
            SortZones(n);

            for (int i = 0; i < n; i++)
                DispatchZone(cx + _zoneDx[i], cy + _zoneDy[i]);

            _genShader.Unbind();

            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.CommandBarrierBit);
            _hasGenerated = true;
        }

        /// <summary>캐릭터와 카메라 둘레의 구조물 자리를 올리고 그 수를 돌려준다.</summary>
        private int UploadClearRects()
        {
            _clearRects.Clear();
            if (GroundCover != null)
            {
                GroundCover.CollectBases(_center.x, _center.y, MaxDistance, _clearRects);

                // 풀은 카메라 둘레에도 난다. 두 곳이 떨어져 있을 때만 따로 모은다 (겹친 것이 두 번 들어와도 결과는 같다)
                float dx = _eyePos.x - _center.x, dy = _eyePos.y - _center.y;
                if (dx * dx + dy * dy > 1f) GroundCover.CollectBases(_eyePos.x, _eyePos.y, MaxDistance, _clearRects);
            }

            int count = Math.Min(_clearRects.Count, MAX_CLEAR_RECTS);
            if (_clearData.Length < count * CLEAR_RECT_FLOATS) _clearData = new float[count * 2 * CLEAR_RECT_FLOATS];
            for (int i = 0; i < count; i++)
            {
                GroundRect rect = _clearRects[i];
                int k = i * CLEAR_RECT_FLOATS;
                _clearData[k] = rect.X;
                _clearData[k + 1] = rect.Y;
                _clearData[k + 2] = rect.Cos;
                _clearData[k + 3] = rect.Sin;
                _clearData[k + 4] = rect.HalfX;
                _clearData[k + 5] = rect.HalfY;
            }

            // 비어 있어도 버퍼는 묶어 둔다 (셰이더가 선언한 버퍼이므로)
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _clearBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(Math.Max(count, 1) * CLEAR_RECT_FLOATS * sizeof(float)), _clearData, BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_CLEAR_RECTS, _clearBuffer);
            return count;
        }

        private void DispatchZone(int zx, int zy)
        {
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            if (elevHandle == 0) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
            if (ZoneDistanceXY(aabb) > MaxDistance) return;

            _genShader.LoadWorldBounds(aabb.Min.x, aabb.Min.y, aabb.Min.z, aabb.Max.x, aabb.Max.y, aabb.Max.z);
            _genShader.LoadHeightHandle(elevHandle);
            _genShader.LoadBlendFactor(blendFactor);
            _genShader.LoadZoneMaskHandles(_streamingManager.NearZoneStreamer.GetFeatureHandle(zx, zy),
                                           _streamingManager.GetZoneNormalHandle(zx, zy));
            _genShader.LoadEditMaskHandle(_streamingManager.NearZoneStreamer.GetEditMaskHandle(zx, zy));
            _genShader.LoadYardMaskHandle(_streamingManager.NearZoneStreamer.GetYardMaskHandle(zx, zy));
            UploadLowTile(FloorDiv(zx, ZONES_PER_TILE), FloorDiv(zy, ZONES_PER_TILE));

            Gl.DispatchCompute(GRASS_CELL_DIM, GRASS_CELL_DIM, 1);   // 워크그룹 = 셀 하나
        }

        private void UploadLowTile(int tileX, int tileY)
        {
            ulong elev = _streamingManager.GetElevHandle(tileX, tileY);
            ulong normal = _streamingManager.GetNormalHandle(tileX, tileY);

            if (_lowTileValid && _lowTileX == tileX && _lowTileY == tileY
                && _lowElev == elev && _lowNormal == normal)
                return;

            AABB3f a = _streamingManager.GetTileAABB(tileX, tileY);
            _genShader.LoadLowTile(elev, normal, a.Min.x, a.Min.y, a.Max.x - a.Min.x, a.Max.y - a.Min.y);

            _lowTileValid = true;
            _lowTileX = tileX; _lowTileY = tileY;
            _lowElev = elev; _lowNormal = normal;
        }

        // ══════════════════════════════════════════════════════════════
        //  2. 드로우 — G-buffer FBO 바인딩 상태에서
        // ══════════════════════════════════════════════════════════════
        public void Draw()
        {
            if (!Enabled) return;

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_BLADES, _bladeBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_CMD, _cmdBuffer);
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _cmdBuffer);

            Gl.Disable(EnableCap.CullFace);     // 양면

            // ── 1. 뎁스 프리패스 ─────────────────────────────────────
            int prepassEnd = DepthPrepass
                ? (DepthPrepassBuckets < 0 ? _bkCount : Math.Min(DepthPrepassBuckets + 1, _bkCount))
                : 0;

            if (prepassEnd > 0)
            {
                Gl.ColorMask(false, false, false, false);
                Gl.DepthMask(true);
                Gl.DepthFunc(DepthFunction.Less);

                _depthShader.Bind();
                for (int b = 0; b < prepassEnd; b++)
                {
                    _depthShader.LoadMaxPerLod(_bkCap[b]);
                    _depthShader.LoadLod(_bkBase[b], _bkSegs[b]);
                    _depthShader.LoadGroup(GROUP_MAX, b);
                    Gl.DrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedShort, (IntPtr)(b * CMD_BYTES));
                }
                _depthShader.Unbind();

                Gl.ColorMask(true, true, true, true);
                Gl.DepthMask(false);
                Gl.DepthFunc(DepthFunction.Equal);
            }

            // ── 2. 본 패스 (G-버퍼) ──────────────────────────────────
            // 블렌딩이 켜져 있으면 법선 버퍼의 A(셰이딩 모델 2/3)가 알파로 쓰여 아래 지형 법선과 섞인다.
            Gl.Disable(EnableCap.Blend);

            _drawShader.Bind();
            _drawShader.LoadDebugLod(DebugLod);
            _drawShader.LoadShading(MidColor, TipColor, DryColor, RootAO, RootInherit, DryAmount, Translucency);
            _drawShader.LoadNormalUp(NormalUp);

            for (int b = 0; b < _bkCount; b++)
            {
                // 프리패스를 거친 버킷 : GL_EQUAL (이미 깊이가 써진 픽셀만 실행)
                // 프리패스 없는 버킷   : GL_LESS  (이전과 동일)
                if (b == prepassEnd)
                {
                    Gl.DepthMask(true);
                    Gl.DepthFunc(DepthFunction.Less);
                }

                _drawShader.LoadMaxPerLod(_bkCap[b]);
                _drawShader.LoadLod(_bkBase[b], _bkSegs[b]);
                _drawShader.LoadGroup(GROUP_MAX, b);
                Gl.DrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedShort, (IntPtr)(b * CMD_BYTES));
            }
            _drawShader.Unbind();

            // ── 복원 ─────────────────────────────────────────────────
            if (prepassEnd > 0)
            {
                Gl.DepthMask(true);
                Gl.DepthFunc(DepthFunction.Less);
            }
            Gl.Enable(EnableCap.CullFace);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);
        }

        // ══════════════════════════════════════════════════════════════
        //  내부
        // ══════════════════════════════════════════════════════════════

        /// <summary>instanceCount 와 버킷별 풀잎 수만 0 으로. ClearBufferSubData 는 CPU 대기가 없다.</summary>
        private void ResetCommand()
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            for (int b = 0; b < _bkCount; b++)
            {
                Gl.ClearBufferSubData((int)BufferTarget.ShaderStorageBuffer, InternalFormat.R32ui,
                                      (IntPtr)(b * CMD_BYTES + sizeof(uint)), sizeof(uint),
                                      PixelFormat.RedInteger, PixelType.UnsignedInt, IntPtr.Zero);
            }
            Gl.ClearBufferSubData((int)BufferTarget.ShaderStorageBuffer, InternalFormat.R32ui,
                                  (IntPtr)COUNT_OFFSET, sizeof(uint) * BUCKET_MAX,
                                  PixelFormat.RedInteger, PixelType.UnsignedInt, IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>
        /// 버킷 표 : [RingEnds] / Lod1 (마디5) / Lod2 (마디3) / Lod3 (마디2) / 그 너머 (마디1).
        /// 용량은 고리별 예상 풀잎 수로 배분. 표가 바뀔 때만 명령 버퍼를 다시 쓴다.
        /// </summary>
        private void UpdateBuckets()
        {
            float lod1 = Lod1Distance;
            float lod2 = Math.Max(Lod2Distance, lod1);
            float lod3 = Math.Max(Lod3Distance, lod2);

            // ── 경계 ─────────────────────────────────────────────────
            int n = 0;
            if (RingEnds != null)
            {
                float prev = 0f;
                foreach (float e in RingEnds)
                {
                    if (n >= BUCKET_MAX - LOD_COUNT) break;
                    if (e <= prev || e >= lod1 - 0.5f) continue;
                    _bkEnd[n] = e; _bkMesh[n] = 0; n++;
                    prev = e;
                }
            }
            _bkEnd[n] = lod1; _bkMesh[n] = 0; n++;
            _bkEnd[n] = lod2; _bkMesh[n] = 1; n++;
            _bkEnd[n] = lod3; _bkMesh[n] = 2; n++;
            _bkEnd[n] = 1e9f; _bkMesh[n] = 3; n++;
            _bkCount = n;
            for (int b = n; b < BUCKET_MAX; b++) { _bkEnd[b] = 1e9f; _bkMesh[b] = LOD_COUNT - 1; }

            // ── 용량 ─────────────────────────────────────────────────
            float sum = 0f, start = 0f;
            for (int b = 0; b < n; b++)
            {
                _tmpEst[b] = EstimateBlades(start, Math.Min(_bkEnd[b], MaxDistance + LodDither));
                sum += _tmpEst[b];
                start = _bkEnd[b];
            }
            uint used = 0;
            int largest = 0;
            for (int b = 0; b < n; b++)
            {
                uint cap = sum > 0f ? (uint)(TOTAL_CAPACITY * (_tmpEst[b] / sum)) : TOTAL_CAPACITY / (uint)n;
                _bkCap[b] = Math.Max(cap, MIN_BUCKET_CAP);
                used += _bkCap[b];
                if (_bkCap[b] > _bkCap[largest]) largest = b;
            }
            if (used > TOTAL_CAPACITY) _bkCap[largest] -= used - TOTAL_CAPACITY;

            uint baseRec = 0;
            for (int b = 0; b < BUCKET_MAX; b++)
            {
                if (b >= n) _bkCap[b] = 0u;
                _bkBase[b] = b < n ? baseRec : 0u;
                baseRec += _bkCap[b];
                _bkSegs[b] = LOD_SEGS[_bkMesh[b]];
            }

            // ── 바뀌었을 때만 명령 버퍼 갱신 ────────────────────────
            int key = n;
            unchecked
            {
                for (int b = 0; b < n; b++)
                {
                    key = key * 31 + (int)(Math.Min(_bkEnd[b], 1e6f) * 100f);
                    key = key * 31 + (int)_bkCap[b];
                }
            }
            if (_bkKeyValid && key == _bkKey) return;
            _bkKey = key;
            _bkKeyValid = true;

            for (int b = 0; b < BUCKET_MAX; b++)
            {
                int m = _bkMesh[b];
                _cmdInit[b * CMD_UINTS + 0] = (uint)(_meshIndexCount[m] * GROUP_MAX);   // count
                _cmdInit[b * CMD_UINTS + 1] = 0u;                                       // instanceCount (컴퓨트가 채움)
                _cmdInit[b * CMD_UINTS + 2] = (uint)_meshFirstIndex[m];                 // firstIndex
                _cmdInit[b * CMD_UINTS + 3] = 0u;
                _cmdInit[b * CMD_UINTS + 4] = 0u;
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, (uint)CMD_BUFFER_BYTES, _cmdInit);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            float s0 = 0f;
            for (int b = 0; b < n; b++)
            {
                string range = b == n - 1 ? $"{s0:0}m~" : $"{s0:0}~{_bkEnd[b]:0}m";
                _bkLabel[b] = $"{range}(마디{_bkSegs[b]})";
                s0 = _bkEnd[b];
            }

            Console.WriteLine("[Grass] 버킷 : " + string.Join(" / ", BucketSummary(n)));
        }

        private IEnumerable<string> BucketSummary(int n)
        {
            for (int b = 0; b < n; b++) yield return $"{_bkLabel[b]} {_bkCap[b]:N0}";
        }

        /// <summary>거리 [a, b) 고리의 예상 풀잎 수 (grass_gen.comp 의 솎아내기와 같은 식).</summary>
        private float EstimateBlades(float a, float b)
        {
            if (b <= a) return 0f;
            float side = PerCellSide / GRASS_CELL_SIZE_M;
            float density = side * side;
            float d0 = Math.Max(MaxDistance * ThinStart, 1f);
            const int STEPS = 32;
            float dr = (b - a) / STEPS, sum = 0f;
            for (int i = 0; i < STEPS; i++)
            {
                float r = a + (i + 0.5f) * dr;
                float keep = Math.Max(ThinMin, (float)Math.Pow(d0 / Math.Max(r, d0), ThinPower));
                sum += 2f * (float)Math.PI * r * keep * dr;
            }
            return sum * density;
        }

        /// <summary>_zoneDist 오름차순 삽입 정렬.</summary>
        private void SortZones(int n)
        {
            for (int i = 1; i < n; i++)
            {
                float d = _zoneDist[i]; int x = _zoneDx[i], y = _zoneDy[i];
                int j = i - 1;
                while (j >= 0 && _zoneDist[j] > d)
                {
                    _zoneDist[j + 1] = _zoneDist[j]; _zoneDx[j + 1] = _zoneDx[j]; _zoneDy[j + 1] = _zoneDy[j];
                    j--;
                }
                _zoneDist[j + 1] = d; _zoneDx[j + 1] = x; _zoneDy[j + 1] = y;
            }
        }

        /// <summary>중심·카메라 중 가까운 쪽 → 존 (zx, zy) 사각형 XY 최단 거리.</summary>
        private float ZoneDistanceXY(int zx, int zy, float zs)
        {
            float minX = zx * zs, minY = zy * zs;
            return Math.Min(RectDistanceXY(minX, minY, minX + zs, minY + zs, _center),
                            RectDistanceXY(minX, minY, minX + zs, minY + zs, _eyePos));
        }

        /// <summary>중심·카메라 중 가까운 쪽 → AABB XY 최단 거리.</summary>
        private float ZoneDistanceXY(AABB3f aabb)
        {
            return Math.Min(RectDistanceXY(aabb.Min.x, aabb.Min.y, aabb.Max.x, aabb.Max.y, _center),
                            RectDistanceXY(aabb.Min.x, aabb.Min.y, aabb.Max.x, aabb.Max.y, _eyePos));
        }

        /// <summary>점 p → 사각형 XY 최단 거리 (안이면 0).</summary>
        private static float RectDistanceXY(float minX, float minY, float maxX, float maxY, Vertex3f p)
        {
            float dx = Math.Max(Math.Max(minX - p.x, 0f), p.x - maxX);
            float dy = Math.Max(Math.Max(minY - p.y, 0f), p.y - maxY);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;

        public void Dispose()
        {
            if (_cmdBuffer != 0) Gl.DeleteBuffers(_cmdBuffer);
            if (_bladeBuffer != 0) Gl.DeleteBuffers(_bladeBuffer);
            if (_indexBuffer != 0) Gl.DeleteBuffers(_indexBuffer);
            if (_clearBuffer != 0) Gl.DeleteBuffers(_clearBuffer);
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);

            _maskBlock?.Dispose();
            _genShader?.Dispose();
            _depthShader?.Dispose();
            _drawShader?.Dispose();
        }
    }
}
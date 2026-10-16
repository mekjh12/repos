using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Loader2
{
    // ════════════════════════════════════════════════════════════════════════════
    //  TerrainTexturePaths
    //  지형 텍스처에 필요한 파일 경로들을 하나의 묶음으로 관리한다.
    //  TerrainTextureSet.Load()에 통째로 넘겨 한 번에 초기화하는 데이터 전용 클래스.
    //
    //  ▸ Root       : 모든 상대 경로의 기준 디렉터리 (절대 경로를 넣어도 무방)
    //  ▸ GroundLevels : TerrainTextureSet.GROUND_COUNT 개수와 반드시 일치해야 한다
    //  ▸ null / 빈 문자열 : "사용 안 함" — 해당 텍스처 슬롯은 핸들 0으로 남는다
    // ════════════════════════════════════════════════════════════════════════════
    public sealed class TerrainTexturePaths
    {
        /// <summary>모든 상대 경로의 기준 디렉터리. 빈 문자열이면 절대 경로로 간주한다.</summary>
        public string Root = string.Empty;

        /// <summary>
        /// 지형 블렌딩 레벨 텍스처 배열.
        /// 길이는 <see cref="TerrainTextureSet.GROUND_COUNT"/>와 정확히 일치해야 한다.
        /// </summary>
        public string[] GroundLevels = Array.Empty<string>();

        /// <summary>암석 텍스처 경로.</summary>
        public string Rock;

        /// <summary>이끼 낀 암석 텍스처 경로 (현재 예약 슬롯, 셰이더에서는 핸들만 전달).</summary>
        public string MossRock;

        /// <summary>도로 텍스처 경로.</summary>
        public string Road;

        /// <summary>강·수면 아래 지형 텍스처 경로.</summary>
        public string River;

        /// <summary>지형 세부 오버레이 텍스처 경로.</summary>
        public string Detail;

        /// <summary>물 표면 노멀맵 경로 (현재 예약 슬롯, 셰이더에서는 핸들만 전달).</summary>
        public string WaterNormal;
    }


    // ════════════════════════════════════════════════════════════════════════════
    //  TerrainTextureSet
    //
    //  지형 공통 텍스처의 로드 → bindless 핸들 레지던시 → UBO 업로드를
    //  한 곳에서 일괄 담당하는 클래스.
    //
    //  ── 사용 흐름 ──────────────────────────────────────────────────────────
    //
    //  1. TerrainTexturePaths paths = new() { Root = "...", ... };
    //  2. textureSet.Load(paths);          // 파일 로드 + UBO 업로드 완료
    //  3. (필요 시) textureSet.Fault = proceduralTex;
    //     textureSet.Refresh();            // 속성 교체 후 UBO 재업로드
    //  4. textureSet.BindUBO();            // 렌더링 전 UBO 바인딩
    //  5. textureSet.Dispose();            // 종료 시 해제
    //
    //  ── 셰이더 측 선언 예시 (std140, binding = UBO_BINDING) ────────────────
    //
    //  #extension GL_ARB_bindless_texture : require
    //
    //  layout(std140, binding = 7) uniform TerrainTextureUBO
    //  {
    //      uvec2 uTexHandles[12];   // SLOT_COUNT = 12
    //  };
    //
    //  #define SLOT_ROCK          5
    //  #define SLOT_MOSS_ROCK     6
    //  #define SLOT_ROAD          7
    //  #define SLOT_RIVER         8
    //  #define SLOT_FAULT         9
    //  #define SLOT_DETAIL       10
    //  #define SLOT_WATER_NORMAL 11
    //
    //  sampler2D TerrainSampler(int slot) { return sampler2D(uTexHandles[slot]); }
    //
    //  ── std140 패딩 규칙 ────────────────────────────────────────────────────
    //  uvec2(8 bytes)는 std140 배열에서 16 bytes 단위로 패딩된다.
    //  따라서 _uboData는 ulong[SLOT_COUNT * 2]이며 WriteSlot은 짝수 인덱스에만 쓴다.
    //  GPU 측 핸들은 slot * 16 바이트 오프셋에 위치한다.
    // ════════════════════════════════════════════════════════════════════════════
    public sealed class TerrainTextureSet : IDisposable
    {
        // ── 레이아웃 상수 ─────────────────────────────────────────────────────
        //  셰이더의 define 값과 반드시 동기화해야 한다.
        //  슬롯을 추가하면 ① 이 상수 ② BuildHandleTable() ③ 셰이더 define 을 함께 수정한다.

        /// <summary>지형 블렌딩 레벨 텍스처 수 (슬롯 0 ~ GROUND_COUNT-1 점유).</summary>
        public const int GROUND_COUNT = 5;

        // 추가 텍스처 슬롯 번호 — GROUND_COUNT(5) 이후부터 순차 배정
        public const int SLOT_ROCK = 5;
        public const int SLOT_MOSS_ROCK = 6;   // 예약: 셰이더에서 핸들만 전달, 미사용
        public const int SLOT_ROAD = 7;
        public const int SLOT_RIVER = 8;
        public const int SLOT_FAULT = 9;   // 절차적 생성 텍스처 (파일 로드 없음)
        public const int SLOT_DETAIL = 10;
        public const int SLOT_WATER_NORMAL = 11;  // 예약: 셰이더에서 핸들만 전달, 미사용

        /// <summary>UBO에 담기는 전체 슬롯 수 (= 셰이더 uTexHandles 배열 길이).</summary>
        public const int SLOT_COUNT = 12;

        /// <summary>UBO 바인딩 포인트. 셰이더의 layout(binding = N) 값과 일치해야 한다.</summary>
        public const uint UBO_BINDING = 7;

        // std140 배열은 원소 크기와 무관하게 16 bytes 정렬이므로
        // uvec2(8 bytes)를 담아도 슬롯 하나가 16 bytes를 차지한다.
        private const int SLOT_STRIDE_BYTES = 16;


        // ── 텍스처 필드 / 프로퍼티 ──────────────────────────────────────────
        //  _ground : Load()에서 배열로 일괄 로드, SetGroundTexture()로 개별 교체 가능
        //  나머지  : public 프로퍼티로 외부에서 직접 교체 후 Refresh() 호출

        private readonly Texture[] _ground = new Texture[GROUND_COUNT]; // 인덱스 = 블렌딩 레벨

        /// <summary>암석 표면 텍스처 (슬롯 SLOT_ROCK).</summary>
        public Texture Rock { get; set; }

        /// <summary>이끼 낀 암석 텍스처 (슬롯 SLOT_MOSS_ROCK, 현재 예약).</summary>
        public Texture MossRock { get; set; }

        /// <summary>도로 텍스처 (슬롯 SLOT_ROAD).</summary>
        public Texture Road { get; set; }

        /// <summary>강·수면 아래 지형 텍스처 (슬롯 SLOT_RIVER).</summary>
        public Texture River { get; set; }

        /// <summary>단층선·절벽 텍스처 (슬롯 SLOT_FAULT). 절차적 생성이므로 Load()에서 건드리지 않는다.</summary>
        public Texture Fault { get; set; }

        /// <summary>세부 오버레이 텍스처 (슬롯 SLOT_DETAIL).</summary>
        public Texture Detail { get; set; }

        /// <summary>물 표면 노멀맵 (슬롯 SLOT_WATER_NORMAL, 현재 예약).</summary>
        public Texture WaterNormal { get; set; }

        /// <summary>블렌딩 레벨 텍스처 읽기 전용 뷰 (인덱스 = 레벨).</summary>
        public IReadOnlyList<Texture> GroundTextures => _ground;

        /// <summary>블렌딩 레벨 텍스처 개수 (= <see cref="GROUND_COUNT"/>).</summary>
        public int GroundCount => GROUND_COUNT;


        // ── bindless 핸들 캐시 ──────────────────────────────────────────────
        //  텍스처 ID(uint) → bindless 핸들(ulong) 매핑.
        //  텍스처를 삭제하지 않는 정책이므로 캐시가 안전하다.
        //  한번 레지던트 상태가 된 핸들은 Dispose()까지 유지된다.
        private readonly Dictionary<uint, ulong> _handleCache = new Dictionary<uint, ulong>();


        // ── UBO ─────────────────────────────────────────────────────────────
        private uint _ubo; // OpenGL UBO 오브젝트 ID (0이면 미생성)

        // _uboData 레이아웃:
        //   index = slot * 2  → GPU로 전송할 핸들 (하위 ulong)
        //   index = slot * 2 + 1 → 패딩 (항상 0, std140 16바이트 정렬 충족)
        private readonly ulong[] _uboData = new ulong[SLOT_COUNT * (SLOT_STRIDE_BYTES / sizeof(ulong))];

        /// <summary>Refresh() 또는 Load()가 성공적으로 완료되면 true.</summary>
        public bool IsUploaded { get; private set; }


        // ── 일괄 로드 ────────────────────────────────────────────────────────

        /// <summary>
        /// 경로 묶음에 따라 모든 텍스처를 파일에서 로드하고,
        /// bindless 핸들 레지던시와 UBO 업로드까지 한 번에 완료한다.
        /// <para>
        /// <b>Fault는 절차적 생성</b>이므로 Load() 이전에 미리 할당해두면
        /// 내부에서 호출하는 <see cref="Refresh"/>가 함께 UBO에 올려준다.
        /// </para>
        /// </summary>
        /// <param name="paths">로드할 텍스처 경로 묶음. null 불가.</param>
        /// <exception cref="ArgumentNullException">paths가 null인 경우.</exception>
        /// <exception cref="ArgumentException">GroundLevels 길이가 GROUND_COUNT와 다른 경우.</exception>
        public void Load(TerrainTexturePaths paths)
        {
            if (paths == null) throw new ArgumentNullException(nameof(paths));

            // GroundLevels 길이 검증 — 셰이더 슬롯 인덱스와 1:1 대응이므로 엄격히 체크한다.
            if (paths.GroundLevels == null || paths.GroundLevels.Length != GROUND_COUNT)
                throw new ArgumentException(
                    $"지형 레벨 텍스처 개수는 {GROUND_COUNT}개여야 합니다. " +
                    $"현재: {paths.GroundLevels?.Length ?? 0}",
                    nameof(paths));

            // 블렌딩 레벨 텍스처 일괄 로드
            for (int i = 0; i < GROUND_COUNT; i++)
                _ground[i] = LoadOrNull(paths.Root, paths.GroundLevels[i]);

            // 개별 텍스처 로드 (null/빈 경로면 LoadOrNull이 null 반환 → 슬롯 핸들 = 0)
            Rock = LoadOrNull(paths.Root, paths.Rock);
            MossRock = LoadOrNull(paths.Root, paths.MossRock);
            Road = LoadOrNull(paths.Root, paths.Road);
            River = LoadOrNull(paths.Root, paths.River);
            Detail = LoadOrNull(paths.Root, paths.Detail);
            WaterNormal = LoadOrNull(paths.Root, paths.WaterNormal);
            // Fault : 파일 경로가 없으므로 여기서 건드리지 않는다. 호출자가 미리 주입해야 함.

            Refresh(); // 핸들 레지던시 + UBO 업로드
        }

        /// <summary>
        /// 현재 보유한 텍스처들의 핸들을 레지던트 상태로 만들고 UBO를 다시 업로드한다.
        /// <see cref="Load"/> 이후 프로퍼티를 직접 교체했을 때 반드시 호출해야 한다.
        /// </summary>
        public void Refresh()
        {
            EnsureUbo();        // UBO 오브젝트가 없으면 생성
            BuildHandleTable(); // 텍스처 → 핸들 → _uboData 기록
            UploadUbo();        // _uboData → GPU UBO 전송
            IsUploaded = true;
        }

        // ── 내부 헬퍼 ────────────────────────────────────────────────────────

        /// <summary>
        /// 파일 경로로 Texture를 생성해 반환한다.
        /// file이 null/빈 문자열이면 null을 반환한다 (슬롯 핸들 = 0).
        /// </summary>
        private static Texture LoadOrNull(string root, string file)
        {
            if (string.IsNullOrEmpty(file)) return null;

            string fullPath = Path.IsPathRooted(file) || string.IsNullOrEmpty(root)
                ? file
                : Path.Combine(root, file);

            if (!File.Exists(fullPath))
            {
                Console.WriteLine($"[TerrainTextureSet] 텍스처 파일 없음: {fullPath}");
                return null;   // 핸들 0 → 셰이더가 안전하게 건너뜀
            }

            return new Texture(fullPath);
        }


        // ── 개별 레벨 텍스처 접근 ────────────────────────────────────────────

        /// <summary>
        /// 특정 블렌딩 레벨 텍스처를 교체한다.
        /// 교체 후에는 <see cref="Refresh"/>를 호출해야 UBO가 갱신된다.
        /// </summary>
        /// <param name="level">0 이상 GROUND_COUNT 미만.</param>
        /// <param name="texture">교체할 텍스처. null이면 해당 슬롯 핸들이 0이 된다.</param>
        public void SetGroundTexture(int level, Texture texture)
        {
            if (level < 0 || level >= GROUND_COUNT)
                throw new ArgumentOutOfRangeException(nameof(level),
                    $"레벨은 0 ~ {GROUND_COUNT - 1} 범위여야 합니다.");

            _ground[level] = texture;
        }

        /// <summary>특정 블렌딩 레벨 텍스처를 반환한다. null이면 미로드 상태.</summary>
        public Texture GetGroundTexture(int level) => _ground[level];


        // ── bindless 핸들 관리 ───────────────────────────────────────────────

        /// <summary>
        /// 텍스처 ID에 대한 bindless 핸들을 얻는다.
        /// 처음 요청 시 <see cref="Gl.GetTextureHandleARB"/>로 생성하고
        /// <see cref="Gl.MakeTextureHandleResidentARB"/>로 레지던트 상태로 만든다.
        /// 이후 요청은 캐시에서 즉시 반환한다 (텍스처 삭제 없는 정책 전제).
        /// </summary>
        /// <param name="texId">OpenGL 텍스처 ID. 0이면 핸들 0을 반환한다.</param>
        public ulong GetOrCreateHandle(uint texId)
        {
            if (texId == 0) return 0; // 빈 슬롯 → 셰이더에서 유효하지 않은 핸들로 인식

            if (_handleCache.TryGetValue(texId, out ulong cached)) return cached;

            ulong handle = Gl.GetTextureHandleARB(texId);
            if (handle == 0 || Gl.GetError() != ErrorCode.NoError)
            {
                Console.WriteLine($"[TerrainTextureSet] 핸들 생성 실패: texId={texId}");
                return 0;
            }
            Gl.MakeTextureHandleResidentARB(handle);
            _handleCache[texId] = handle;
            return handle;
        }

        // Texture 오브젝트를 받는 편의 오버로드 (null이면 texId = 0)
        private ulong GetOrCreateHandle(Texture texture) =>
            GetOrCreateHandle(texture?.TextureID ?? 0);

        /// <summary>특정 슬롯에 현재 올라간 핸들 값을 반환한다 (디버그·검증용).</summary>
        public ulong GetSlotHandle(int slot) => _uboData[slot * 2];


        // ── UBO 내부 구현 ────────────────────────────────────────────────────

        /// <summary>UBO가 아직 없으면 생성하고 크기를 할당한다 (이후 재할당 없음).</summary>
        private void EnsureUbo()
        {
            if (_ubo != 0) return; // 이미 생성됨

            _ubo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferData(
                BufferTarget.UniformBuffer,
                (uint)(SLOT_COUNT * SLOT_STRIDE_BYTES), // 12 슬롯 × 16 bytes = 192 bytes
                IntPtr.Zero,
                BufferUsage.DynamicDraw);               // 매 Refresh()마다 SubData 업로드
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>
        /// 모든 텍스처 슬롯의 핸들을 _uboData 배열에 기록한다.
        /// <b>슬롯을 추가할 때는 ① 이 메서드 ② 슬롯 상수 ③ 셰이더 define 을 함께 수정한다.</b>
        /// </summary>
        private void BuildHandleTable()
        {
            Array.Clear(_uboData, 0, _uboData.Length); // 이전 핸들 초기화

            // Ground 레벨 텍스처 (슬롯 0 ~ GROUND_COUNT-1)
            for (int i = 0; i < GROUND_COUNT; i++)
                WriteSlot(i, GetOrCreateHandle(_ground[i]));

            // 개별 텍스처 슬롯
            WriteSlot(SLOT_ROCK, GetOrCreateHandle(Rock));
            WriteSlot(SLOT_MOSS_ROCK, GetOrCreateHandle(MossRock));    // 예약: 핸들만 전달
            WriteSlot(SLOT_ROAD, GetOrCreateHandle(Road));
            WriteSlot(SLOT_RIVER, GetOrCreateHandle(River));
            WriteSlot(SLOT_FAULT, GetOrCreateHandle(Fault));       // 절차적 생성
            WriteSlot(SLOT_DETAIL, GetOrCreateHandle(Detail));
            WriteSlot(SLOT_WATER_NORMAL, GetOrCreateHandle(WaterNormal)); // 예약: 핸들만 전달
        }

        /// <summary>
        /// _uboData 배열의 slot 위치에 핸들을 기록한다.
        /// std140 16바이트 정렬: ulong 2칸(=16 bytes) 단위로 슬롯 1개가 할당되며
        /// 짝수 인덱스(slot * 2)에만 유효한 값을 쓰고 홀수 인덱스는 패딩으로 0을 유지한다.
        /// </summary>
        private void WriteSlot(int slot, ulong handle) =>
            _uboData[slot * 2] = handle;

        /// <summary>_uboData 내용을 GPU UBO에 SubData로 전송한다.</summary>
        private void UploadUbo()
        {
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferSubData(
                BufferTarget.UniformBuffer,
                IntPtr.Zero,
                (uint)(SLOT_COUNT * SLOT_STRIDE_BYTES),
                _uboData);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>UBO를 <see cref="UBO_BINDING"/> 포인트에 바인딩한다. 렌더링 직전에 호출한다.</summary>
        public void BindUBO() => Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, _ubo);

        /// <summary>UBO 바인딩 포인트를 해제한다.</summary>
        public void UnbindUBO() => Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, 0);


        // ── 진단 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 핸들이 0인 슬롯(= 로드 실패이거나 지정되지 않은 슬롯)의 이름을 열거한다.
        /// MossRock / WaterNormal은 예약 슬롯이므로 누락 목록에서 제외된다.
        /// </summary>
        public IEnumerable<string> GetMissingSlots()
        {
            for (int i = 0; i < GROUND_COUNT; i++)
                if (GetSlotHandle(i) == 0) yield return $"Ground[{i}]";

            // 예약 슬롯(MossRock, WaterNormal)은 의도적으로 비워두는 경우가 있으므로 제외
            if (GetSlotHandle(SLOT_ROCK) == 0) yield return nameof(Rock);
            if (GetSlotHandle(SLOT_ROAD) == 0) yield return nameof(Road);
            if (GetSlotHandle(SLOT_RIVER) == 0) yield return nameof(River);
            if (GetSlotHandle(SLOT_FAULT) == 0) yield return nameof(Fault);
            if (GetSlotHandle(SLOT_DETAIL) == 0) yield return nameof(Detail);
        }


        // ── 해제 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 모든 bindless 핸들을 Non-Resident 상태로 변경하고,
        /// UBO와 텍스처 오브젝트를 전부 해제한다.
        /// </summary>
        public void Dispose()
        {
            // 1) 모든 핸들을 GPU 상주 해제 (레지던트 상태인 핸들은 반드시 해제해야 한다)
            foreach (ulong handle in _handleCache.Values)
                Gl.MakeTextureHandleNonResidentARB(handle);
            _handleCache.Clear();

            // 2) UBO 해제
            if (_ubo != 0)
            {
                Gl.DeleteBuffers(_ubo);
                _ubo = 0;
            }

            // 3) Ground 레벨 텍스처 해제
            for (int i = 0; i < _ground.Length; i++)
                DisposeTexture(ref _ground[i]);

            // 4) 개별 텍스처 해제 (프로퍼티 null 처리도 함께)
            DisposeTexture(Rock); Rock = null;
            DisposeTexture(MossRock); MossRock = null;
            DisposeTexture(Road); Road = null;
            DisposeTexture(River); River = null;
            DisposeTexture(Fault); Fault = null;
            DisposeTexture(Detail); Detail = null;
            DisposeTexture(WaterNormal); WaterNormal = null;

            IsUploaded = false;
        }

        // ref 버전: 배열 원소 해제 후 null 대입 (배열 항목에 직접 ref 전달 가능)
        private static void DisposeTexture(ref Texture tex) { DisposeTexture(tex); tex = null; }

        // 값 버전: Texture가 IDisposable을 구현하는 경우에만 Dispose 호출
        private static void DisposeTexture(Texture tex) => (tex as IDisposable)?.Dispose();
    }
}
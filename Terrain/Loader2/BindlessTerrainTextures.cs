using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Terrain.Loader2
{
    // ── 예약 슬롯 어트리뷰트 ─────────────────────────────────────────────────
    /// <summary>GetMissingSlots() 누락 체크에서 제외할 슬롯에 표시한다.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ReservedSlotAttribute : Attribute { }


    // ── 슬롯 열거형 ──────────────────────────────────────────────────────────
    /// <summary>
    /// 지형 텍스처 슬롯. 값 = UBO 슬롯 인덱스.
    ///
    /// ★ 슬롯 추가 방법 : 여기에 멤버 하나 추가.
    ///   예약 슬롯(텍스처 없어도 되는 것)은 [ReservedSlot] 어트리뷰트를 달 것.
    ///   Ground0~4 는 고정이며 반드시 연속·최하단에 위치해야 한다.
    ///   이후 BuildHandleTable / GetMissingSlots / GenerateGlslHeader 는 자동 반영.
    /// </summary>
    public enum TerrainTextureSlot
    {
        Ground0 = 0,
        Ground1 = 1,
        Ground2 = 2,
        Ground3 = 3,
        Ground4 = 4,
        Rock = 5,
        [ReservedSlot] MossRock = 6,
        Road = 7,
        River = 8,
        Fault = 9,   // 절차적 생성 — Load()에서 건드리지 않음
        Detail = 10,
        [ReservedSlot] WaterNormal = 11,
        [ReservedSlot] Gravel = 12,  // 물가의 자갈. 코드로 만든다 (GravelTexture)
    }


    // ── 경로 묶음 ─────────────────────────────────────────────────────────────
    /// <summary>
    /// 지형 텍스처 파일 경로 묶음.
    /// 슬롯을 추가했다면 여기에 경로도 추가한다.
    /// </summary>
    public sealed class TerrainTexturePaths
    {
        /// <summary>상대 경로 기준 디렉터리. 비워두면 절대 경로로 간주한다.</summary>
        public string Root = string.Empty;

        /// <summary>슬롯 → 파일 경로 매핑. Fault 는 절차적 생성이므로 생략해도 된다.</summary>
        public readonly Dictionary<TerrainTextureSlot, string> Paths =
            new Dictionary<TerrainTextureSlot, string>();

        /// <summary>슬롯 인덱서 — 오브젝트 이니셜라이저에서 사용.</summary>
        public string this[TerrainTextureSlot slot]
        {
            get => Paths.TryGetValue(slot, out string v) ? v : null;
            set => Paths[slot] = value;
        }

        /// <summary>Ground0~4 파일을 순서대로 지정하는 편의 메서드.</summary>
        public void SetGrounds(params string[] files)
        {
            int min = BindlessTerrainTextures.GROUND_MIN;
            for (int i = 0; i < files.Length; i++)
                Paths[(TerrainTextureSlot)(min + i)] = files[i];
        }

        /// <summary>SetGrounds 의 체이닝 버전. 이니셜라이저 끝에 .WithGrounds(...) 로 사용.</summary>
        public TerrainTexturePaths WithGrounds(params string[] files)
        {
            SetGrounds(files);
            return this;
        }
    }


    // ── 메인 클래스 ───────────────────────────────────────────────────────────
    /// <summary>
    /// 지형 공통 텍스처 로드 → bindless 핸들 레지던시 → UBO 업로드를 일괄 담당한다.
    ///
    /// 사용 흐름:
    ///   GenerateGlslHeader() — 앱 시작 시 한 번 (셰이더 컴파일 전)
    ///   Load(paths)          — 파일 로드 + UBO 업로드
    ///   this[Fault] = tex;   — 절차적 텍스처 주입 후
    ///   Refresh()            — UBO 재업로드
    ///   BindUBO()            — 렌더링 직전 딱 한 번
    ///   Dispose()            — 종료 시
    ///
    /// 셰이더 선언:
    ///   #include "inc_terrain_slots.glsl"
    ///   layout(std140, binding = 7) uniform TerrainTextureUBO
    ///   {
    ///       uvec2 uTexHandles[H_SLOT_COUNT];
    ///   };
    /// </summary>
    public sealed class BindlessTerrainTextures : IDisposable
    {
        // ── Ground 범위 상수 (고정) ──────────────────────────────────────
        public const int GROUND_MIN = (int)TerrainTextureSlot.Ground0;
        public const int GROUND_MAX = (int)TerrainTextureSlot.Ground4;
        public const int GROUND_COUNT = GROUND_MAX - GROUND_MIN + 1;
        public const uint UBO_BINDING = 7;

        private const int SLOT_STRIDE_BYTES = 16; // std140: uvec2 → 16B 정렬

        // ── 앱 시작 시 한 번만 계산 (박싱 없는 순회용) ──────────────────
        public static readonly TerrainTextureSlot[] AllSlots;
        public static readonly int SlotCount;
        private static readonly HashSet<TerrainTextureSlot> _reservedSlots;

        static BindlessTerrainTextures()
        {
            // Enum.GetValues() 는 여기서 딱 한 번만 호출한다.
            var values = (TerrainTextureSlot[])Enum.GetValues(typeof(TerrainTextureSlot));
            AllSlots = values;
            SlotCount = values.Length;

            _reservedSlots = new HashSet<TerrainTextureSlot>();
            var type = typeof(TerrainTextureSlot);
            foreach (var slot in values)
            {
                var member = type.GetField(slot.ToString());
                if (member?.GetCustomAttribute<ReservedSlotAttribute>() != null)
                    _reservedSlots.Add(slot);
            }
        }

        public static bool IsReserved(TerrainTextureSlot slot) =>
            _reservedSlots.Contains(slot);

        // ── 텍스처 배열 ──────────────────────────────────────────────────
        // 열거형 값 = 배열 인덱스 → Dictionary 없이 O(1) 접근, GC 없음.
        private readonly Texture[] _textures;

        /// <summary>슬롯 인덱서. 설정 후 Refresh() 를 호출해야 UBO에 반영된다.</summary>
        public Texture this[TerrainTextureSlot slot]
        {
            get => _textures[(int)slot];
            set => _textures[(int)slot] = value;
        }

        // ── bindless 핸들 캐시 ───────────────────────────────────────────
        // texId → handle. 텍스처 삭제 없는 정책이므로 캐시가 안전하다.
        private readonly Dictionary<uint, ulong> _handleCache;

        // ── UBO ──────────────────────────────────────────────────────────
        private uint _ubo;
        // std140: uvec2(8B) → 16B 정렬, 짝수 인덱스에 핸들·홀수는 패딩(0)
        private readonly ulong[] _uboData;

        public bool IsUploaded { get; private set; }

        // ── 생성자 ───────────────────────────────────────────────────────
        public BindlessTerrainTextures()
        {
            _textures = new Texture[SlotCount];
            _uboData = new ulong[SlotCount * (SLOT_STRIDE_BYTES / sizeof(ulong))];
            _handleCache = new Dictionary<uint, ulong>(SlotCount);
        }


        // ── 일괄 로드 ────────────────────────────────────────────────────

        /// <summary>
        /// 경로 딕셔너리로 모든 텍스처를 로드하고 UBO 업로드까지 완료한다.
        /// Fault 는 절차적 생성이므로 Paths 에 없어도 기존 값을 유지한다.
        /// </summary>
        public void Load(TerrainTexturePaths paths)
        {
            if (paths == null) throw new ArgumentNullException(nameof(paths));

            foreach (TerrainTextureSlot slot in AllSlots)
            {
                if (slot == TerrainTextureSlot.Fault) continue; // 절차적 생성 — 건드리지 않음

                if (paths.Paths.TryGetValue(slot, out string file))
                    _textures[(int)slot] = LoadOrNull(paths.Root, file);
            }

            Refresh();
        }

        /// <summary>현재 텍스처 상태로 핸들을 갱신하고 UBO 를 재업로드한다.</summary>
        public void Refresh()
        {
            EnsureUbo();
            BuildHandleTable();
            UploadUbo();
            IsUploaded = true;
        }


        // ── Ground 편의 접근 ─────────────────────────────────────────────
        public Texture GetGround(int level) => _textures[GROUND_MIN + level];
        public void SetGround(int level, Texture tex)
        {
            if ((uint)level >= GROUND_COUNT) throw new ArgumentOutOfRangeException(nameof(level));
            _textures[GROUND_MIN + level] = tex;
        }


        // ── bindless 핸들 관리 ───────────────────────────────────────────

        public ulong GetOrCreateHandle(uint texId)
        {
            if (texId == 0) return 0;
            if (_handleCache.TryGetValue(texId, out ulong cached)) return cached;

            // 앞에서 남은 오류를 비운다. 두면 다른 곳의 오류(셰이더 컴파일 실패 등)를 이 텍스처의 실패로 잘못 안다
            for (int i = 0; i < 16 && Gl.GetError() != ErrorCode.NoError; i++) { }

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

        private ulong GetOrCreateHandle(Texture tex) =>
            GetOrCreateHandle(tex?.TextureID ?? 0);

        /// <summary>슬롯의 현재 핸들 값을 반환한다 (디버그용).</summary>
        public ulong GetSlotHandle(TerrainTextureSlot slot) =>
            _uboData[(int)slot * 2];


        // ── UBO ──────────────────────────────────────────────────────────

        private void EnsureUbo()
        {
            if (_ubo != 0) return;

            _ubo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferData(BufferTarget.UniformBuffer,
                (uint)(SlotCount * SLOT_STRIDE_BYTES),
                IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>
        /// 열거형 루프로 전체 슬롯 핸들을 자동 기록한다.
        /// ★ 슬롯 추가 시 이 메서드는 건드리지 않아도 된다.
        /// </summary>
        private void BuildHandleTable()
        {
            Array.Clear(_uboData, 0, _uboData.Length);
            foreach (TerrainTextureSlot slot in AllSlots)
                _uboData[(int)slot * 2] = GetOrCreateHandle(_textures[(int)slot]);
        }

        private void UploadUbo()
        {
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)(SlotCount * SLOT_STRIDE_BYTES), _uboData);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>렌더링 직전 딱 한 번 호출. 이 한 줄로 전체 텍스처 바인딩 완료.</summary>
        public void BindUBO() => Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, _ubo);
        public void UnbindUBO() => Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, 0);


        // ── 진단 ─────────────────────────────────────────────────────────

        /// <summary>
        /// 핸들이 0인 슬롯 이름을 열거한다.
        /// [ReservedSlot] 슬롯은 자동 제외.
        /// ★ 슬롯 추가 시 이 메서드는 건드리지 않아도 된다.
        /// </summary>
        public IEnumerable<string> GetMissingSlots()
        {
            foreach (TerrainTextureSlot slot in AllSlots)
            {
                if (_reservedSlots.Contains(slot)) continue;
                if (GetSlotHandle(slot) == 0) yield return slot.ToString();
            }
        }


        // ── GLSL 헤더 자동 생성 ──────────────────────────────────────────

        /// <summary>
        /// 열거형으로부터 inc_terrain_slots.glsl 을 자동 생성한다.
        /// 셰이더 컴파일 전에 한 번만 호출하면 된다.
        /// ★ 슬롯 추가 시 이 메서드는 건드리지 않아도 된다.
        /// </summary>
        public static void GenerateGlslHeader(string shaderDir)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("// AUTO-GENERATED by TerrainTextureSet.GenerateGlslHeader()");
            sb.AppendLine("// 소스 오브 트루스: TerrainTextureSlot 열거형 (TerrainTextureSet.cs)");
            sb.AppendLine("// 이 파일을 직접 수정하지 마세요 — 앱 재시작 시 덮어씁니다.");
            sb.AppendLine("#ifndef INC_TERRAIN_SLOTS_GLSL");
            sb.AppendLine("#define INC_TERRAIN_SLOTS_GLSL");
            sb.AppendLine();

            foreach (TerrainTextureSlot slot in AllSlots)
                sb.AppendLine($"#define H_{slot.ToString().ToUpperInvariant(),-20} {(int)slot}");

            sb.AppendLine();
            sb.AppendLine($"#define H_SLOT_COUNT                 {SlotCount}");
            sb.AppendLine($"#define H_GROUND_MIN                 {GROUND_MIN}");
            sb.AppendLine($"#define H_GROUND_MAX                 {GROUND_MAX}");
            sb.AppendLine();
            sb.AppendLine("#endif // INC_TERRAIN_SLOTS_GLSL");

            string outPath = Path.Combine(shaderDir, "inc_terrain_slots.glsl");
            string newContent = sb.ToString();

            if (!File.Exists(outPath) || File.ReadAllText(outPath, System.Text.Encoding.UTF8) != newContent)
            {
                File.WriteAllText(outPath, newContent, System.Text.Encoding.UTF8);
                Console.WriteLine($"[TerrainTextureSet] 셰이더 헤더 생성: {outPath}");
            }
        }


        // ── 해제 ─────────────────────────────────────────────────────────

        public void Dispose()
        {
            foreach (ulong handle in _handleCache.Values)
                Gl.MakeTextureHandleNonResidentARB(handle);
            _handleCache.Clear();

            if (_ubo != 0) { Gl.DeleteBuffers(_ubo); _ubo = 0; }

            for (int i = 0; i < _textures.Length; i++)
            {
                (_textures[i] as IDisposable)?.Dispose();
                _textures[i] = null;
            }

            IsUploaded = false;
        }


        // ── 내부 헬퍼 ────────────────────────────────────────────────────

        private static Texture LoadOrNull(string root, string file)
        {
            if (string.IsNullOrEmpty(file)) return null;

            string fullPath = Path.IsPathRooted(file) || string.IsNullOrEmpty(root)
                ? file
                : Path.Combine(root, file);

            if (!File.Exists(fullPath))
            {
                Console.WriteLine($"[TerrainTextureSet] 파일 없음: {fullPath}");
                return null;
            }

            return new Texture(fullPath);
        }
    }
}
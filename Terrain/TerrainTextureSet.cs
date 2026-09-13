using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Terrain
{
    /// <summary>
    /// 지형 렌더링에 사용되는 텍스처들을 한 곳에서 관리한다.
    /// 바인드리스 핸들을 UBO로 묶어 셰이더에 전달한다.
    /// </summary>
    public class TerrainTextureSet : IDisposable
    {
        // ── 바인드리스 UBO 바인딩 포인트 ────────────────────────
        public const int UBO_BINDING = 7;

        // ── 텍스처 ───────────────────────────────────────────────
        private const int GroundTextureCount = 5;
        private readonly Texture[] _groundTextures = new Texture[GroundTextureCount];

        public Texture Detail { get; set; }
        public Texture Rock { get; set; }
        public Texture Fault { get; set; }
        public Texture River { get; set; }
        public Texture MossRock { get; set; }
        public Texture Road { get; set; }
        public Texture WaterNormal { get; set; }

        /// <summary>노멀맵 — GPU에 직접 로드되어 ID만 보관</summary>
        public uint NormalTextureId { get; set; }

        // ── 바인드리스 UBO ───────────────────────────────────────
        private uint _uboHandle = 0;

        // uvec2 핸들 10개 = 80 bytes
        // std140: uvec2는 8바이트 정렬, 배열 원소는 16바이트 정렬
        // → 각 uvec2를 vec4(16 bytes) 슬롯에 배치
        private const int HANDLE_COUNT = 10;
        private const int UBO_SIZE = HANDLE_COUNT * 16; // 각 핸들 16바이트(std140)

        // 핸들 인덱스 상수
        private const int IDX_GROUND0 = 0;
        private const int IDX_GROUND1 = 1;
        private const int IDX_GROUND2 = 2;
        private const int IDX_GROUND3 = 3;
        private const int IDX_GROUND4 = 4;
        private const int IDX_ROCK = 5;
        private const int IDX_ROAD = 6;
        private const int IDX_RIVER = 7;
        private const int IDX_FAULT = 8;
        private const int IDX_DETAIL = 9;

        // ── 속성 ─────────────────────────────────────────────────
        public IReadOnlyList<Texture> GroundTextures => _groundTextures;
        public int GroundCount => GroundTextureCount;

        // ── 생성 / 설정 ──────────────────────────────────────────

        public void SetGroundTexture(int index, Texture texture)
        {
            if (index < 0 || index >= GroundTextureCount)
                throw new ArgumentOutOfRangeException(nameof(index),
                    $"블렌딩 텍스처 인덱스는 0~{GroundTextureCount - 1} 범위여야 합니다.");
            _groundTextures[index] = texture;
        }

        public void SetGroundTextures(params Texture[] textures)
        {
            int count = Math.Min(textures.Length, GroundTextureCount);
            for (int i = 0; i < count; i++)
                _groundTextures[i] = textures[i];
        }

        public Texture GetGroundTexture(int index)
        {
            if (index < 0 || index >= GroundTextureCount) return null;
            return _groundTextures[index];
        }

        // ── UBO ──────────────────────────────────────────────────

        /// <summary>
        /// UBO 버퍼를 생성한다. 텍스처 로드 완료 후 1회 호출.
        /// </summary>
        public void CreateUBO()
        {
            if (_uboHandle != 0) return;

            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferData(BufferTarget.UniformBuffer, UBO_SIZE, IntPtr.Zero, BufferUsage.StaticDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>
        /// 바인드리스 핸들 10개를 UBO에 업로드한다.
        /// 텍스처가 교체될 때마다 호출.
        /// </summary>
        /// <param name="handleCache">TerrainRenderer의 MakeResident 캐시</param>
        public void UploadHandles(Dictionary<uint, ulong> handleCache)
        {
            if (_uboHandle == 0) CreateUBO();

            ulong[] handles = new ulong[HANDLE_COUNT];
            handles[IDX_GROUND0] = GetHandle(_groundTextures[0], handleCache);
            handles[IDX_GROUND1] = GetHandle(_groundTextures[1], handleCache);
            handles[IDX_GROUND2] = GetHandle(_groundTextures[2], handleCache);
            handles[IDX_GROUND3] = GetHandle(_groundTextures[3], handleCache);
            handles[IDX_GROUND4] = GetHandle(_groundTextures[4], handleCache);
            handles[IDX_ROCK] = GetHandle(Rock, handleCache);
            handles[IDX_ROAD] = GetHandle(Road, handleCache);
            handles[IDX_RIVER] = GetHandle(River, handleCache);
            handles[IDX_FAULT] = GetHandle(Fault, handleCache);
            handles[IDX_DETAIL] = GetHandle(Detail, handleCache);

            // std140: uvec2 → 16바이트 슬롯에 배치
            byte[] uboData = new byte[UBO_SIZE];
            for (int i = 0; i < HANDLE_COUNT; i++)
            {
                ulong h = handles[i];
                byte[] bytes = BitConverter.GetBytes(h);
                System.Buffer.BlockCopy(bytes, 0, uboData, i * 16, 8);
                // 나머지 8바이트는 패딩(0)
            }

            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            GCHandle pin = GCHandle.Alloc(uboData, GCHandleType.Pinned);
            try
            {
                Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, UBO_SIZE, pin.AddrOfPinnedObject());
            }
            finally
            {
                pin.Free();
            }
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>
        /// UBO를 셰이더 바인딩 포인트에 연결한다. DrawCall 직전 호출.
        /// </summary>
        public void BindUBO()
        {
            if (_uboHandle == 0) return;
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, _uboHandle);
        }

        /// <summary>
        /// UBO 바인딩을 해제한다.
        /// </summary>
        public void UnbindUBO()
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_BINDING, 0);
        }

        // ── 헬퍼 ─────────────────────────────────────────────────

        private static ulong GetHandle(Texture tex, Dictionary<uint, ulong> cache)
        {
            if (tex == null || tex.TextureID == 0) return 0;
            return cache.TryGetValue(tex.TextureID, out ulong h) ? h : 0;
        }

        // ── 진단 ─────────────────────────────────────────────────

        public bool Validate(out string missing)
        {
            var notSet = new List<string>();

            for (int i = 0; i < GroundTextureCount; i++)
                if (_groundTextures[i] == null) notSet.Add($"Ground{i}");

            if (Detail == null) notSet.Add(nameof(Detail));
            if (Rock == null) notSet.Add(nameof(Rock));
            if (Fault == null) notSet.Add(nameof(Fault));
            if (River == null) notSet.Add(nameof(River));
            if (MossRock == null) notSet.Add(nameof(MossRock));
            if (Road == null) notSet.Add(nameof(Road));
            if (WaterNormal == null) notSet.Add(nameof(WaterNormal));
            if (NormalTextureId == 0) notSet.Add(nameof(NormalTextureId));

            missing = string.Join(", ", notSet);
            return notSet.Count == 0;
        }

        // ── 정리 ─────────────────────────────────────────────────

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_uboHandle != 0)
            {
                Gl.DeleteBuffers(_uboHandle);
                _uboHandle = 0;
            }

            for (int i = 0; i < GroundTextureCount; i++)
            {
                _groundTextures[i]?.Dispose();
                _groundTextures[i] = null;
            }

            Detail?.Dispose();
            Rock?.Dispose();
            Fault?.Dispose();
            River?.Dispose();
            MossRock?.Dispose();
            Road?.Dispose();
            WaterNormal?.Dispose();

            Detail = Rock = Fault = River = MossRock = Road = WaterNormal = null;

            if (NormalTextureId != 0)
            {
                Gl.DeleteTextures(NormalTextureId);
                NormalTextureId = 0;
            }
        }
    }
}
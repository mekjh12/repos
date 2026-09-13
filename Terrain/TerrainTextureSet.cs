using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Terrain
{
    /// <summary>
    /// 지형 렌더링에 사용되는 텍스처들을 한 곳에서 관리한다.
    /// 셰이더 유니폼 바인딩과 생명주기(Dispose)를 함께 책임진다.
    /// </summary>
    public class TerrainTextureSet : IDisposable
    {
        // ── 텍스처 유닛 슬롯 번호 ────────────────────────────────
        // 셰이더의 sampler2D 유니폼과 1:1로 대응한다.
        public static class Slot
        {
            public const int Ground0 = 0;   // 높이 블렌딩 0
            public const int Ground1 = 1;
            public const int Ground2 = 2;
            public const int Ground3 = 3;
            public const int Ground4 = 4;
            public const int Detail = 4;
            public const int Normal = 5;
            public const int Rock = 6;
            public const int Fault = 7;
            public const int River = 8;
            public const int MossRock = 9;
            public const int Road = 10;
            public const int WaterNormal = 11;
        }

        private const int GroundTextureCount = 5;

        // ── 텍스처 ───────────────────────────────────────────────
        private readonly Texture[] _groundTextures = new Texture[GroundTextureCount];

        public Texture Detail { get; set; }   // 세부 디테일
        public Texture Rock { get; set; }   // 바위
        public Texture Fault { get; set; }   // 단층
        public Texture River { get; set; }   // 강
        public Texture MossRock { get; set; }   // 이끼 낀 바위
        public Texture Road { get; set; }   // 도로
        public Texture WaterNormal { get; set; }   // 수면 노멀맵

        /// <summary>노멀맵 — GPU에 직접 로드되어 ID만 보관</summary>
        public uint NormalTextureId { get; set; }

        // ── 속성 ─────────────────────────────────────────────────

        /// <summary>높이에 따른 블렌딩 텍스처 (읽기 전용 뷰)</summary>
        public IReadOnlyList<Texture> GroundTextures => _groundTextures;

        public int GroundCount => GroundTextureCount;

        // ── 생성 / 설정 ──────────────────────────────────────────

        /// <summary>
        /// 높이 블렌딩 텍스처를 슬롯 단위로 설정한다.
        /// index: 0=최저고도 … 3=최고고도
        /// </summary>
        public void SetGroundTexture(int index, Texture texture)
        {
            if (index < 0 || index >= GroundTextureCount)
                throw new ArgumentOutOfRangeException(nameof(index),
                    $"블렌딩 텍스처 인덱스는 0~{GroundTextureCount - 1} 범위여야 합니다.");

            _groundTextures[index] = texture;
        }

        /// <summary>높이 블렌딩 텍스처를 한 번에 설정한다.</summary>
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

        // ── 바인딩 ───────────────────────────────────────────────

        /// <summary>
        /// 모든 텍스처를 정해진 유닛에 바인딩한다.
        /// 셰이더 Bind() 이후, DrawCall 직전에 호출한다.
        /// </summary>
        public void BindAll()
        {
            for (int i = 0; i < GroundTextureCount; i++)
                BindTexture(Slot.Ground0 + i, _groundTextures[i]?.TextureID ?? 0);

            BindTexture(Slot.Detail, Detail?.TextureID ?? 0);
            BindTexture(Slot.Normal, NormalTextureId);
            BindTexture(Slot.Rock, Rock?.TextureID ?? 0);
            BindTexture(Slot.Fault, Fault?.TextureID ?? 0);
            BindTexture(Slot.River, River?.TextureID ?? 0);
            BindTexture(Slot.MossRock, MossRock?.TextureID ?? 0);
            BindTexture(Slot.Road, Road?.TextureID ?? 0);
            BindTexture(Slot.WaterNormal, WaterNormal?.TextureID ?? 0);
        }

        /// <summary>바인딩 해제 — 상태 누수를 막기 위해 Draw 이후 호출한다.</summary>
        public void UnbindAll()
        {
            for (int unit = Slot.Ground0; unit <= Slot.WaterNormal; unit++)
                BindTexture(unit, 0);

            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        private static void BindTexture(int unit, uint texId)
        {
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // ── 진단 ─────────────────────────────────────────────────

        /// <summary>비어 있는 슬롯이 있는지 확인한다. 초기화 검증용.</summary>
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

            // GPU에 직접 로드된 노멀맵은 직접 삭제
            if (NormalTextureId != 0)
            {
                Gl.DeleteTextures(NormalTextureId);
                NormalTextureId = 0;
            }
        }
    }
}
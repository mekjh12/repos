using OpenGL;
using System;

namespace BillBoard
{
    /// <summary>
    /// 구운 임포스터 한 개 (CPU 측). GPU 로는 ImpostorAtlasArray 가 올린다.
    ///
    /// 픽셀: RGBA 바이트, GL 순서 (아래 행부터) — TexSubImage 에 그대로 올릴 수 있다.
    ///   Albedo      : rgb = 기본색 (투명 픽셀도 주변 색으로 채워짐), a = 덮임 정도
    ///   NormalDepth : rgb = 모델 공간 법선 × 0.5 + 0.5, a = 깊이 (0 = 앞, 1 = 뒤)
    ///
    /// 굽고 나면 Compress() 로 압축한다 → 위의 두 배열은 null 이 되고 아래 둘만 남는다.
    ///   AlbedoBlocks : 색 + 덮임 (BC3), 모든 밉
    ///   NormalBlocks : 법선 (BC1), 모든 밉. 깊이는 버린다 (그리는 셰이더가 쓰지 않음)
    /// </summary>
    public sealed class ImpostorData
    {
        /// <summary>캐시 키 (파일 이름).</summary>
        public string Key;
        public string SourceName;
        public ImpostorSettings Settings;

        /// <summary>바운딩 구 중심 (모델 공간).</summary>
        public float CenterX, CenterY, CenterZ;
        /// <summary>바운딩 구 반지름 (여유 포함). 런타임 사각형 반폭 = Radius × 인스턴스 스케일.</summary>
        public float Radius;

        public int Width;
        public int Height;
        public byte[] Albedo;           // 압축하기 전의 색 + 덮임 (압축하면 null)
        public byte[] NormalDepth;      // 압축하기 전의 법선 + 깊이 (압축하면 null)
        public byte[] AlbedoBlocks;     // 압축한 색 + 덮임 (BC3, 큰 밉부터)
        public byte[] NormalBlocks;     // 압축한 법선 (BC1, 큰 밉부터)

        public Vertex3f Center => new Vertex3f(CenterX, CenterY, CenterZ);

        /// <summary>압축해 두었는가.</summary>
        public bool IsCompressed => AlbedoBlocks != null && NormalBlocks != null;

        /// <summary>GPU 에 올렸을 때의 바이트 수 (압축한 두 그림, 모든 밉).</summary>
        public int GpuBytes => IsCompressed ? AlbedoBlocks.Length + NormalBlocks.Length : 0;

        /// <summary>밉을 만들어 압축하고, 압축하기 전의 픽셀은 버린다 (메모리). 이미 압축했으면 아무 일도 하지 않는다.</summary>
        public void Compress()
        {
            if (IsCompressed) return;
            Validate();

            int levels = Settings.MipLevels;
            AlbedoBlocks = ImpostorBlockCompressor.CompressColorAlpha(Albedo, Width, Height, levels);
            NormalBlocks = ImpostorBlockCompressor.CompressColor(NormalDepth, Albedo, Width, Height, levels);
            Albedo = null;
            NormalDepth = null;
        }

        /// <summary>크기·배열이 설정과 맞는지 확인.</summary>
        public void Validate()
        {
            if (Settings == null) throw new InvalidOperationException("[Impostor] Settings 가 없습니다.");
            if (Width != Settings.AtlasWidth || Height != Settings.AtlasHeight)
                throw new InvalidOperationException($"[Impostor] 아틀라스 크기 불일치: {Width}x{Height} ≠ {Settings.AtlasWidth}x{Settings.AtlasHeight}");
            if (IsCompressed)
            {
                if (AlbedoBlocks.Length != ImpostorBlockCompressor.GetTotalBytes(Width, Height, Settings.MipLevels, ImpostorBlockCompressor.COLOR_ALPHA_BLOCK)
                    || NormalBlocks.Length != ImpostorBlockCompressor.GetTotalBytes(Width, Height, Settings.MipLevels, ImpostorBlockCompressor.COLOR_BLOCK))
                    throw new InvalidOperationException("[Impostor] 압축한 배열의 크기가 맞지 않습니다.");
                return;
            }
            int bytes = Width * Height * 4;
            if (Albedo == null || Albedo.Length != bytes || NormalDepth == null || NormalDepth.Length != bytes)
                throw new InvalidOperationException("[Impostor] 픽셀 배열 크기가 맞지 않습니다.");
        }

        public override string ToString()
            => $"Impostor[{Key}] {Width}x{Height} center=({CenterX:F2},{CenterY:F2},{CenterZ:F2}) R={Radius:F2}";
    }
}
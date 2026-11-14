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
        public byte[] Albedo;
        public byte[] NormalDepth;

        public Vertex3f Center => new Vertex3f(CenterX, CenterY, CenterZ);

        /// <summary>크기·배열이 설정과 맞는지 확인.</summary>
        public void Validate()
        {
            if (Settings == null) throw new InvalidOperationException("[Impostor] Settings 가 없습니다.");
            if (Width != Settings.AtlasWidth || Height != Settings.AtlasHeight)
                throw new InvalidOperationException($"[Impostor] 아틀라스 크기 불일치: {Width}x{Height} ≠ {Settings.AtlasWidth}x{Settings.AtlasHeight}");
            int bytes = Width * Height * 4;
            if (Albedo == null || Albedo.Length != bytes || NormalDepth == null || NormalDepth.Length != bytes)
                throw new InvalidOperationException("[Impostor] 픽셀 배열 크기가 맞지 않습니다.");
        }

        public override string ToString()
            => $"Impostor[{Key}] {Width}x{Height} center=({CenterX:F2},{CenterY:F2},{CenterZ:F2}) R={Radius:F2}";
    }
}

using System;
using Terrain.Edit;

namespace Terrain.Edit
{
    /// <summary>
    /// 법선 재계산에 필요한 존 고도와 이웃 존 고도 묶음.
    /// 이웃이 없으면(null) 그 방향 가장자리는 한쪽 차분으로 계산한다.
    /// </summary>
    public struct ZoneHeightNeighbors
    {
        public float[] Center;  // 대상 존 고도 (필수)
        public float[] Left;    // 왼쪽 존 (zx-1) 고도, 없으면 null
        public float[] Right;   // 오른쪽 존 (zx+1) 고도, 없으면 null
        public float[] Down;    // 아래 존 (zy-1) 고도, 없으면 null
        public float[] Up;      // 위 존 (zy+1) 고도, 없으면 null
    }

    /// <summary>
    /// 고도에서 존 법선을 다시 계산해 near_normal 과 같은 인코딩으로 출력한다.
    ///
    /// ※ 미확인: ZoneFormat.NormalMapZone() 포맷과 베이커의 법선 계산 방식
    ///    (차분 방식, 높이 스케일, 0~255 매핑, Z축 방향). 확인 후 상수와 EncodeNormal 을 맞춘다.
    ///    베이커와 다르면 편집 영역 경계에 조명 이음새가 보인다.
    /// </summary>
    public static class ZoneNormalBuilder
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int TILE_SIZE = 257;           // 존 한 변 텍셀 수
        public const int BYTES_PER_PIXEL = 4;       // 법선 픽셀 크기 (미확인: RGB8=3 / RGBA8=4)
        private const float TEXEL_SPACING = 1.0f;   // 텍셀 간격 (m) = 존 크기 256m / 256

        // ── 공개 정적 함수 ───────────────────────────────────────────
        /// <summary>
        /// rect 영역 법선을 계산해 dst 에 rect 크기로 빽빽하게(행 우선) 쓴다.
        /// 편집 중 부분 업로드용. dst 는 최소 GetPackedBytes(rect) 크기.
        /// </summary>
        public static void BuildPacked(ZoneHeightNeighbors heights, TexelRect rect, byte[] dst)
        {
        }

        /// <summary>
        /// rect 영역 법선을 계산해 존 전체 법선 버퍼(257×257)의 해당 위치에 덮어쓴다.
        /// 로드 시 pack 법선 버퍼에 편집 영역만 덮어쓸 때 사용.
        /// </summary>
        public static void BuildIntoTile(ZoneHeightNeighbors heights, TexelRect rect, byte[] tileNormal)
        {
        }

        /// <summary>BuildPacked 출력에 필요한 바이트 수.</summary>
        public static int GetPackedBytes(TexelRect rect)
        {
            throw new NotImplementedException();
        }

        // ── 비공개 정적 함수 ─────────────────────────────────────────
        /// <summary>
        /// (x, y) 텍셀 고도. 범위 밖이면 이웃 존 고도를, 이웃이 없으면 가장자리 값을 쓴다.
        /// 공유 가장자리(257px)를 고려해 이웃 인덱스는 한 칸 안쪽(1 / 255)을 읽는다.
        /// </summary>
        private static float SampleHeight(ZoneHeightNeighbors heights, int x, int y)
        {
            throw new NotImplementedException();
        }

        /// <summary>(x, y) 텍셀의 법선을 중앙차분으로 계산해 dst[offset] 에 인코딩한다.</summary>
        private static void ComputeAndEncode(ZoneHeightNeighbors heights, int x, int y, byte[] dst, int offset)
        {
        }

        /// <summary>단위 법선을 바이트로 인코딩한다. (미확인: 베이커 매핑에 맞출 것)</summary>
        private static void EncodeNormal(float nx, float ny, float nz, byte[] dst, int offset)
        {
        }
    }
}
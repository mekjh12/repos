using System.Collections.Generic;

namespace BillBoard
{
    /// <summary>
    /// CPU 픽셀 처리: 슈퍼샘플 축소, 투명 픽셀 색 채우기.
    /// 모든 배열은 RGBA 바이트, GL 순서 (아래 행부터).
    /// </summary>
    public static class ImpostorPixels
    {
        /// <summary>
        /// 굽기 FBO 결과(한 변 src) → 아틀라스 칸(한 변 src / factor) 으로 줄여서 써 넣는다.
        ///
        /// 색·법선·깊이는 알파로 가중 평균 → 투명 픽셀의 검은색이 가장자리에 섞이지 않는다.
        /// 알파는 단순 평균 → 알파 테스트로 굽힌 0/1 이 부드러운 덮임 정도가 된다.
        /// 완전히 투명한 픽셀은 rgb = 0, 법선 = (0.5, 0.5, 0.5), 깊이 = 1 (나중에 Dilate 가 채움).
        /// </summary>
        public static void DownsampleInto(
            byte[] srcAlbedo, byte[] srcNormalDepth, int srcSize, int factor,
            byte[] dstAlbedo, byte[] dstNormalDepth, int dstWidth, int dstX, int dstY)
        {
            int cell = srcSize / factor;
            int n = factor * factor;

            for (int y = 0; y < cell; y++)
            {
                for (int x = 0; x < cell; x++)
                {
                    long sumA = 0, r = 0, g = 0, b = 0, nx = 0, ny = 0, nz = 0, d = 0;

                    for (int sy = 0; sy < factor; sy++)
                    {
                        int row = (y * factor + sy) * srcSize;
                        for (int sx = 0; sx < factor; sx++)
                        {
                            int i = (row + x * factor + sx) * 4;
                            int a = srcAlbedo[i + 3];
                            if (a == 0) continue;
                            sumA += a;
                            r += srcAlbedo[i] * a; g += srcAlbedo[i + 1] * a; b += srcAlbedo[i + 2] * a;
                            nx += srcNormalDepth[i] * a; ny += srcNormalDepth[i + 1] * a;
                            nz += srcNormalDepth[i + 2] * a; d += srcNormalDepth[i + 3] * a;
                        }
                    }

                    int o = ((dstY + y) * dstWidth + dstX + x) * 4;
                    if (sumA == 0)
                    {
                        dstAlbedo[o] = 0; dstAlbedo[o + 1] = 0; dstAlbedo[o + 2] = 0; dstAlbedo[o + 3] = 0;
                        dstNormalDepth[o] = 128; dstNormalDepth[o + 1] = 128; dstNormalDepth[o + 2] = 128; dstNormalDepth[o + 3] = 255;
                        continue;
                    }

                    long half = sumA / 2;   // 반올림
                    dstAlbedo[o] = (byte)((r + half) / sumA);
                    dstAlbedo[o + 1] = (byte)((g + half) / sumA);
                    dstAlbedo[o + 2] = (byte)((b + half) / sumA);
                    dstAlbedo[o + 3] = (byte)((sumA + n / 2) / n);
                    dstNormalDepth[o] = (byte)((nx + half) / sumA);
                    dstNormalDepth[o + 1] = (byte)((ny + half) / sumA);
                    dstNormalDepth[o + 2] = (byte)((nz + half) / sumA);
                    dstNormalDepth[o + 3] = (byte)((d + half) / sumA);
                }
            }
        }

        /// <summary>
        /// 알파 0 픽셀에 가장 가까운 보이는 픽셀의 색·법선·깊이를 복사한다 (알파는 0 그대로).
        /// 칸 단위로 처리해서 이웃 칸의 색이 넘어오지 않는다. 보이는 픽셀이 없는 칸은 그대로 둔다.
        /// → 밉맵·바이리니어 필터에서 가장자리가 검게 번지지 않는다.
        /// </summary>
        public static void Dilate(byte[] albedo, byte[] normalDepth, int width, int height, int frameSize)
        {
            int cellsX = width / frameSize, cellsY = height / frameSize;
            var queue = new Queue<int>(frameSize * frameSize);
            var known = new bool[frameSize * frameSize];

            for (int cy = 0; cy < cellsY; cy++)
                for (int cx = 0; cx < cellsX; cx++)
                    DilateCell(albedo, normalDepth, width, cx * frameSize, cy * frameSize, frameSize, queue, known);
        }

        /// <summary>칸 하나: 보이는 픽셀에서 시작하는 너비 우선 탐색 (4방향).</summary>
        private static void DilateCell(byte[] albedo, byte[] normalDepth, int width,
            int x0, int y0, int size, Queue<int> queue, bool[] known)
        {
            queue.Clear();
            int knownCount = 0;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int local = y * size + x;
                    bool k = albedo[((y0 + y) * width + x0 + x) * 4 + 3] > 0;
                    known[local] = k;
                    if (k) { queue.Enqueue(local); knownCount++; }
                }
            }
            if (knownCount == 0 || knownCount == size * size) return;

            while (queue.Count > 0)
            {
                int local = queue.Dequeue();
                int x = local % size, y = local / size;
                int src = ((y0 + y) * width + x0 + x) * 4;

                if (x > 0) Spread(local - 1);
                if (x < size - 1) Spread(local + 1);
                if (y > 0) Spread(local - size);
                if (y < size - 1) Spread(local + size);

                void Spread(int nLocal)
                {
                    if (known[nLocal]) return;
                    known[nLocal] = true;
                    int nx = nLocal % size, ny = nLocal / size;
                    int dst = ((y0 + ny) * width + x0 + nx) * 4;
                    albedo[dst] = albedo[src];
                    albedo[dst + 1] = albedo[src + 1];
                    albedo[dst + 2] = albedo[src + 2];
                    // albedo 알파는 0 그대로
                    normalDepth[dst] = normalDepth[src];
                    normalDepth[dst + 1] = normalDepth[src + 1];
                    normalDepth[dst + 2] = normalDepth[src + 2];
                    normalDepth[dst + 3] = normalDepth[src + 3];
                    queue.Enqueue(nLocal);
                }
            }
        }
    }
}

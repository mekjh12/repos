using System;

namespace UiText2
{
    /// <summary>
    /// 문자열 → 버텍스 데이터 변환기.
    /// Line/Word 구조 없이 문자를 직접 순회하며
    /// Text 의 사전 할당된 float[] 버퍼에 직접 기록한다. (힙 할당 없음)
    /// </summary>
    public class TextMeshCreator
    {
        public const double LINE_HEIGHT = 0.03;
        public const int SPACE_ASCII = 32;

        private MetaFile metaData;

        public TextMeshCreator(string metaFile, float aspectRatio)
        {
            metaData = new MetaFile(metaFile, aspectRatio);
        }

        public void ReLoad(string metaFile, float aspectRatio)
        {
            metaData = new MetaFile(metaFile, aspectRatio);
        }

        // ─────────────────────────────────────────────────────────────
        //  핵심: Text 의 버퍼에 직접 버텍스를 기록한다.
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// text.CharBuffer 를 순회하여 text.VertexData 에 버텍스를 채우고
        /// ActiveVertexCount, Width, Height 를 설정한다.
        /// </summary>
        public void FillText(Text text, float boundsH = 1.0f)
        {
            float fontSize = text.FontSize * boundsH;  // ← 그룹 높이 비율 반영
            float cursorX = 0f;
            int written = 0;      // 실제 기록된 문자 수
            int maxChars = text.MaxChars;

            float lowerX = float.MaxValue, lowerY = float.MaxValue;
            float upperX = float.MinValue, upperY = float.MinValue;

            float[] buf = text.VertexData;

            for (int i = 0; i < text.CharCount && written < maxChars; i++)
            {
                int ascii = (int)text.CharBuffer[i];

                if (ascii == SPACE_ASCII)
                {
                    cursorX += (float)(metaData.SpaceWidth * fontSize);
                    continue;
                }

                Character ch = metaData.GetCharacter(ascii);
                if (ch == null) continue;

                // 스크린-스페이스 NDC 좌표 계산
                float x = cursorX + (float)(ch.OffsetX * fontSize);
                float y = (float)(ch.OffsetY * fontSize);
                float maxX = x + (float)(ch.SizeX * fontSize);
                float maxY = y + (float)(ch.SizeY * fontSize);

                float px = (2f * x) - 1f;
                float py = (-2f * y) + 1f;
                float pmaxX = (2f * maxX) - 1f;
                float pmaxY = (-2f * maxY) + 1f;

                float tx = (float)ch.TextureCoordX;
                float ty = (float)ch.TextureCoordY;
                float tMaxX = (float)ch.MaxTextureCoordX;
                float tMaxY = (float)ch.MaxTextureCoordY;

                // 문자 1개 = 버텍스 6개 × stride 4 = 24 float
                int o = written * 24;

                // 삼각형 1: (px,py) → (px,pmaxY) → (pmaxX,pmaxY)
                buf[o + 0] = px; buf[o + 1] = py; buf[o + 2] = tx; buf[o + 3] = ty;
                buf[o + 4] = px; buf[o + 5] = pmaxY; buf[o + 6] = tx; buf[o + 7] = tMaxY;
                buf[o + 8] = pmaxX; buf[o + 9] = pmaxY; buf[o + 10] = tMaxX; buf[o + 11] = tMaxY;

                // 삼각형 2: (pmaxX,pmaxY) → (pmaxX,py) → (px,py)
                buf[o + 12] = pmaxX; buf[o + 13] = pmaxY; buf[o + 14] = tMaxX; buf[o + 15] = tMaxY;
                buf[o + 16] = pmaxX; buf[o + 17] = py; buf[o + 18] = tMaxX; buf[o + 19] = ty;
                buf[o + 20] = px; buf[o + 21] = py; buf[o + 22] = tx; buf[o + 23] = ty;

                // 바운딩 박스 추적
                if (px < lowerX) lowerX = px;
                if (pmaxX > upperX) upperX = pmaxX;
                if (pmaxY < lowerY) lowerY = pmaxY;
                if (py > upperY) upperY = py;

                cursorX += (float)(ch.Advance * fontSize);
                written++;
            }

            text.ActiveVertexCount = written * 6;
            text.BoundsWidth = written > 0 ? 0.5f * (upperX - lowerX) : 0f;
            text.BoundsHeight = written > 0 ? 0.5f * (upperY - lowerY) : 0f;
        }
    }
}
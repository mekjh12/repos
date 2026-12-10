using System;

namespace UiText2
{
    /// <summary>
    /// 문자열 → 버텍스 데이터 변환기.
    /// Text 의 사전 할당된 float[] 버퍼에 em 단위 좌표를 직접 기록한다. (힙 할당 없음)
    /// em 단위: 줄 높이 = 1.0, X 오른쪽 +, Y 아래쪽 +.
    /// 화면 크기·글자 크기·화면 비율은 셰이더 uniform 이 처리한다.
    /// </summary>
    public class TextMeshCreator
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const double LINE_HEIGHT = 0.03;   // FontSize 1.0 일 때 줄 높이 (기준 높이 대비 비율)
        public const int SPACE_ASCII = 32;        // 공백 문자 코드

        private const float LINE_EM = 1f;         // 줄 높이 (em)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private MetaFile metaData;   // 글리프 정보 (em 단위)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>폰트 메타파일을 정상적으로 읽었는지 여부. false 면 아무것도 그리지 않는다.</summary>
        public bool IsValid => metaData != null && metaData.IsValid;

        // ── 생성자 ───────────────────────────────────────────────────

        /// <summary>aspectRatio 는 호환을 위해 받기만 하고 쓰지 않는다.</summary>
        public TextMeshCreator(string metaFile, float aspectRatio)
        {
            metaData = new MetaFile(metaFile, aspectRatio);
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        public void ReLoad(string metaFile, float aspectRatio)
        {
            metaData = new MetaFile(metaFile, aspectRatio);
        }

        /// <summary>
        /// text.CharBuffer 를 순회하여 text.VertexData 에 em 단위 버텍스를 채우고
        /// ActiveVertexCount, EmWidth, EmHeight 를 설정한다.
        /// EmWidth 는 잉크 폭이 아니라 advance 합이다. (글자가 바뀔 때 정렬 위치가 떨리지 않게)
        /// </summary>
        public void FillText(Text text)
        {
            text.EmHeight = LINE_EM;

            if (!IsValid)
            {
                text.ActiveVertexCount = 0;
                text.EmWidth = 0f;
                return;
            }

            float cursorX = 0f;
            int written = 0;      // 실제 기록된 문자 수
            int maxChars = text.MaxChars;
            float[] buf = text.VertexData;

            for (int i = 0; i < text.CharCount && written < maxChars; i++)
            {
                int ascii = (int)text.CharBuffer[i];

                if (ascii == SPACE_ASCII)
                {
                    cursorX += (float)metaData.SpaceWidth;
                    continue;
                }

                Character ch = metaData.GetCharacter(ascii);
                if (ch == null) continue;

                // em 단위 좌표 (Y 는 아래쪽이 +)
                float x = cursorX + (float)ch.OffsetX;
                float y = (float)ch.OffsetY;
                float maxX = x + (float)ch.SizeX;
                float maxY = y + (float)ch.SizeY;

                float tx = (float)ch.TextureCoordX;
                float ty = (float)ch.TextureCoordY;
                float tMaxX = (float)ch.MaxTextureCoordX;
                float tMaxY = (float)ch.MaxTextureCoordY;

                // 문자 1개 = 버텍스 6개 × stride 4 = 24 float
                int o = written * 24;

                // 삼각형 1: 좌상 → 좌하 → 우하
                buf[o + 0] = x; buf[o + 1] = y; buf[o + 2] = tx; buf[o + 3] = ty;
                buf[o + 4] = x; buf[o + 5] = maxY; buf[o + 6] = tx; buf[o + 7] = tMaxY;
                buf[o + 8] = maxX; buf[o + 9] = maxY; buf[o + 10] = tMaxX; buf[o + 11] = tMaxY;

                // 삼각형 2: 우하 → 우상 → 좌상
                buf[o + 12] = maxX; buf[o + 13] = maxY; buf[o + 14] = tMaxX; buf[o + 15] = tMaxY;
                buf[o + 16] = maxX; buf[o + 17] = y; buf[o + 18] = tMaxX; buf[o + 19] = ty;
                buf[o + 20] = x; buf[o + 21] = y; buf[o + 22] = tx; buf[o + 23] = ty;

                cursorX += (float)ch.Advance;
                written++;
            }

            text.ActiveVertexCount = written * 6;
            text.EmWidth = cursorX;
        }
    }
}
using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// # GL 오류 기록 (GlErrorLog)
    /// OpenGL 은 오류를 물어볼 때까지 남겨 둔다. 그대로 두면 한참 뒤의 엉뚱한 곳에서 나온 것처럼 보인다
    /// 텍스처나 큰 버퍼를 올린 뒤마다 `Check` 를 불러, 어디까지 괜찮았는지 콘솔에 남긴다
    /// > 드라이버를 기다릴 수 있으므로 불러올 때만 쓴다. 매 프레임 부르지 않는다
    /// </summary>
    public static class GlErrorLog
    {
        private const int MAX_ERRORS = 16;      // 한 번에 꺼내는 오류의 최대 수. 컨텍스트를 잃으면 오류가 끝없이 나온다

        /// <summary>남아 있는 오류를 모두 꺼내 콘솔에 쓴다. 오류가 없었으면 true.</summary>
        /// <param name="place">방금 끝낸 일의 이름</param>
        public static bool Check(string place)
        {
            bool isClean = true;
            for (int i = 0; i < MAX_ERRORS; i++)
            {
                ErrorCode error = Gl.GetError();
                if (error == ErrorCode.NoError) break;

                Console.WriteLine($"[GL 오류] {place}: {error}");
                isClean = false;
            }
            return isClean;
        }
    }
}
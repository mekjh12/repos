using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// # 행렬 곱셈의 순서 확인 (MatrixOrder)
    /// `OpenGL.Net.Math` 0.8.4 의 `Matrix4x4f` 곱셈은 SIMD 를 쓸 때 **앞뒤가 바뀐다**. `a * b` 가 `b * a` 를 돌려준다
    ///
    /// | 실행 | SIMD | `a * b` |
    /// |---|---|---|
    /// | 32비트 | 쓰지 않음 | 맞음 |
    /// | 64비트, 새 컴파일러 (RyuJIT) | 씀 | {빨강:거꾸로}. 화면이 검게 나온다 |
    /// | 64비트, 옛 컴파일러 | 쓰지 않음 | 맞음 |
    ///
    /// ---
    /// ! `App.config` 의 `useLegacyJit` 이 옛 컴파일러를 고른다. 이 줄을 지우면 64비트에서 화면이 검게 나온다
    /// > 라이브러리를 고친 것으로 바꾸면 `useLegacyJit` 은 필요 없다. 이 확인은 남겨 둔다
    /// </summary>
    public static class MatrixOrder
    {
        private const float TOLERANCE = 1e-3f;      // 같다고 보는 차이

        /// <summary>`a * b` 가 셰이더와 같은 순서(b 를 먼저 적용)로 곱해지는가.</summary>
        public static bool IsCorrect()
        {
            // 곱하는 순서에 따라 이동량이 달라지는 두 행렬. 이동 (1, 2, 3) x 확대 2배
            Matrix4x4f move = new Matrix4x4f(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1);
            Matrix4x4f scale = new Matrix4x4f(2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 1);
            Matrix4x4f product = move * scale;

            // 확대를 먼저 하면 이동량은 그대로이다. 거꾸로이면 (2, 4, 6) 이 된다
            return Math.Abs(product[3, 0] - 1.0f) < TOLERANCE
                && Math.Abs(product[3, 1] - 2.0f) < TOLERANCE
                && Math.Abs(product[3, 2] - 3.0f) < TOLERANCE;
        }
    }
}
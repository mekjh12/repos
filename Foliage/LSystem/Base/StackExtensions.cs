using System.Collections.Generic;
using System.Linq;

namespace Foliage.LSystem
{
    /// <summary>
    /// Stack 확장 메서드 모음
    /// </summary>
    public static class StackExtensions
    {
        /// <summary>
        /// Stack&lt;MChar&gt;의 알파벳을 위→아래 순서로 이어붙여 문자열로 반환한다.
        /// LSystemUnif.Generate()의 leftContext 추적에 사용된다.
        /// </summary>
        public static string String(this Stack<MChar> stack)
        {
            return string.Join("", stack.Select(c => c.Alphabet));
        }
    }
}
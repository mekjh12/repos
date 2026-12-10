using Common;

namespace UiText2
{
    public static class TextGLConfig
    {
        /// <summary>
        /// 화면 가로세로 비율. UiScreen 값을 읽는다.
        /// [호환] setter 는 UiScreen 의 현재 높이를 유지한 채 비율에 맞춰 너비를 바꾼다.
        /// 새 코드는 UiScreen.Resize(너비, 높이) 를 사용할 것.
        /// </summary>
        public static float Aspect
        {
            get { return UiScreen.Aspect; }
            set
            {
                if (value > 0f)
                    UiScreen.Resize((int)(UiScreen.Height * value + 0.5f), UiScreen.Height);
            }
        }

        public static string ProjectPath { get; set; } = StrRes.PROJECT_PATH;
    }
}
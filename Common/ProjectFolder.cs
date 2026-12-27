using System.IO;

namespace Common
{
    /// <summary>
    /// # 프로젝트의 폴더 (ProjectFolder)
    /// 파일을 어디에 두는지 여기에서만 정한다. 다른 곳에 폴더의 경로를 적지 않는다
    ///
    /// | 폴더 | 내용 | git |
    /// |---|---|---|
    /// | `Res` | 원본 리소스 | 넣는다 (`Res/Terrain` 은 커서 뺀다) |
    /// | `Saves` | 게임에서 만든 것. 지형마다 폴더 하나 | 넣는다 |
    /// | `Cache` | 다시 만들 수 있는 것. 지워도 된다 | 뺀다 |
    ///
    /// ! `bin` 에는 프로그램만 둔다. 빌드를 정리하면 사라진다
    /// </summary>
    public static class ProjectFolder
    {
        /// <summary>원본 리소스</summary>
        public static string Resources { get; } = Path.Combine(StrRes.PROJECT_PATH, "Res");

        /// <summary>테마. 지역마다 폴더 하나이고, 함께 쓰는 것은 `Common` 에 있다</summary>
        public static string Themes { get; } = Path.Combine(Resources, "Themes");

        /// <summary>월드 파일 (`{지형 이름}.json`)</summary>
        public static string Worlds { get; } = Path.Combine(Resources, "Worlds");

        /// <summary>지형의 타일. 지형마다 폴더 하나</summary>
        public static string Terrain { get; } = Path.Combine(Resources, "Terrain");

        /// <summary>캐릭터의 모션. 뼈대마다 폴더 하나</summary>
        public static string Motions { get; } = Path.Combine(Resources, "Action");

        /// <summary>글꼴</summary>
        public static string Fonts { get; } = Path.Combine(Resources, "Fonts");

        /// <summary>화면의 커서 같은 그림</summary>
        public static string Ui { get; } = Path.Combine(Resources, "UI");

        /// <summary>게임에서 만든 것</summary>
        public static string Saves { get; } = Path.Combine(StrRes.PROJECT_PATH, "Saves");

        /// <summary>구운 임포스터. 지우면 다시 굽는다</summary>
        public static string ImpostorCache { get; } = Path.Combine(StrRes.PROJECT_PATH, "Cache", "Impostor");

        /// <summary>구름의 노이즈. 지우면 다시 만든다</summary>
        public static string CloudCache { get; } = Path.Combine(StrRes.PROJECT_PATH, "Cache", "Cloud");

        /// <summary>강의 지도. 지우면 다시 만든다</summary>
        public static string RiverCache { get; } = Path.Combine(StrRes.PROJECT_PATH, "Cache", "River");

        /// <summary>만든 절벽의 메시. 지형마다 폴더 하나이고, 지우면 다시 만든다</summary>
        public static string CliffCache { get; } = Path.Combine(StrRes.PROJECT_PATH, "Cache", "Cliff");

        /// <summary>예전에 지형을 두던 곳. 옮기지 않은 것이 남아 있는지 볼 때만 쓴다</summary>
        public static string OldTerrain { get; } = Path.Combine(StrRes.PROJECT_PATH, "csgl3d", "bin", "Debug", "Res", "Terrain");

        /// <summary>두 지역 이상이 함께 쓰는 파일의 경로.</summary>
        /// <param name="kind">종류의 폴더 (`Ground`, `Trees`, `Actors`)</param>
        /// <param name="file">파일 이름</param>
        public static string GetCommonFile(string kind, string file) => Path.Combine(Themes, "Common", kind, file);
    }
}

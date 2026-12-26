using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Common
{
    /// <summary>
    /// # 셰이더 바이너리 저장소 (ShaderBinaryCache)
    /// 컴파일한 셰이더를 파일로 두었다가 다음에 켤 때 그대로 읽는다
    ///
    /// ## 다시 컴파일하는 때
    /// | 달라진 것 | 까닭 |
    /// |---|---|
    /// | 32비트와 64비트 | 드라이버가 서로 다른 파일이다. 폴더를 나눈다 (`ShaderBinaries/x86`, `x64`) |
    /// | 그래픽 카드나 드라이버 | 바이너리는 만든 드라이버에서만 쓸 수 있다 |
    /// | 셰이더 파일과 include 파일 | 내용이 바뀌었다 |
    ///
    /// ---
    /// ! 드라이버는 다른 비트에서 만든 바이너리를 거절하지 않을 수 있다. 읽기는 성공하고 그림만 나오지 않는다
    /// > 바이너리 옆에 `이름.info` 를 둔다. 첫 줄 형식 번호, 둘째 줄 드라이버, 셋째 줄 셰이더 파일의 지문
    /// </summary>
    public static class ShaderBinaryCache
    {
        private const string ROOT_FOLDER = "ShaderBinaries";        // 저장 폴더 (실행 폴더 기준)
        private const string BINARY_EXTENSION = ".bin";             // 바이너리 파일의 확장자
        private const string INFO_EXTENSION = ".info";              // 정보 파일의 확장자
        private const int INFO_LINES = 3;                           // 정보 파일의 줄 수
        private const int LOG_LENGTH = 512;                         // 링크 로그의 최대 길이

        private static readonly string s_folder = Path.Combine(ROOT_FOLDER, Environment.Is64BitProcess ? "x64" : "x86");    // 이 프로세스가 쓰는 폴더
        private static string s_driver;                             // 지금 드라이버의 이름과 버전 (null = 아직 묻지 않음)

        /// <summary>셰이더 파일들의 지문. 이름, 크기, 고친 시각으로 만든다. 순서가 달라도 같다.</summary>
        /// <param name="files">셰이더 파일과 그것이 include 하는 파일. 빈 이름과 없는 파일은 건너뛴다</param>
        public static string MakeStamp(IEnumerable<string> files)
        {
            SortedSet<string> lines = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) continue;

                FileInfo info = new FileInfo(file);
                lines.Add($"{info.Name.ToLowerInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}");
            }

            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        /// <summary>저장된 바이너리로 프로그램을 만든다. 쓸 수 없으면 false 이고, 그때는 컴파일해야 한다.</summary>
        /// <param name="name">셰이더 이름</param>
        /// <param name="stamp">지금 셰이더 파일의 지문 (`MakeStamp`)</param>
        /// <param name="program">만든 프로그램. false 이면 0</param>
        /// <param name="reason">쓸 수 없는 까닭. 저장된 것이 없으면 null</param>
        public static bool TryLoad(string name, string stamp, out uint program, out string reason)
        {
            program = 0;
            reason = null;

            string path = Path.Combine(s_folder, name);
            if (!File.Exists(path + BINARY_EXTENSION) || !File.Exists(path + INFO_EXTENSION)) return false;

            try
            {
                string[] info = File.ReadAllLines(path + INFO_EXTENSION);
                if (info.Length < INFO_LINES || !int.TryParse(info[0], out int format)) reason = "정보 파일이 깨짐";
                else if (info[1] != GetDriver()) reason = "드라이버가 바뀜";
                else if (info[2] != stamp) reason = "셰이더 파일이 바뀜";
                else
                {
                    byte[] binary = File.ReadAllBytes(path + BINARY_EXTENSION);
                    program = Gl.CreateProgram();
                    Gl.ProgramBinary(program, format, binary, binary.Length);
                    Gl.GetProgram(program, ProgramProperty.LinkStatus, out int status);
                    if (status == Gl.TRUE) return true;

                    StringBuilder log = new StringBuilder(LOG_LENGTH);
                    Gl.GetProgramInfoLog(program, LOG_LENGTH, out _, log);
                    reason = $"드라이버가 거절함 {log}";
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message;
            }

            if (program != 0) Gl.DeleteProgram(program);
            program = 0;
            return false;
        }

        /// <summary>링크한 프로그램을 저장한다. 저장했으면 true.</summary>
        /// <param name="name">셰이더 이름</param>
        /// <param name="stamp">셰이더 파일의 지문 (`MakeStamp`)</param>
        /// <param name="program">링크에 성공한 프로그램</param>
        /// <param name="reason">저장하지 못한 까닭</param>
        public static bool TrySave(string name, string stamp, uint program, out string reason)
        {
            reason = null;
            try
            {
                Gl.GetProgram(program, ProgramProperty.ProgramBinaryLength, out int length);
                if (length <= 0)
                {
                    reason = "드라이버가 바이너리를 주지 않음";
                    return false;
                }

                byte[] binary = new byte[length];
                Gl.GetProgramBinary(program, length, out _, out int format, binary);

                Directory.CreateDirectory(s_folder);
                string path = Path.Combine(s_folder, name);
                File.WriteAllBytes(path + BINARY_EXTENSION, binary);
                File.WriteAllLines(path + INFO_EXTENSION, new[] { format.ToString(), GetDriver(), stamp });
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        private static string GetDriver()
        {
            if (s_driver == null) s_driver = $"{Gl.GetString(StringName.Renderer)} | {Gl.GetString(StringName.Version)}".Replace('\n', ' ').Replace('\r', ' ');
            return s_driver;
        }
    }
}
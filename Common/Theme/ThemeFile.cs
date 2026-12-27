using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Text;

namespace Common.Theme
{
    /// <summary>
    /// # 테마와 월드 파일 읽기 (ThemeFile)
    /// JSON 을 읽는다. `//` 주석을 적어도 된다
    /// ! 잘못 적힌 파일은 파일 이름과 줄 번호를 적어 예외로 알린다. 모르는 항목 이름(오타)도 알린다
    /// </summary>
    internal static class ThemeFile
    {
        private static readonly JsonSerializer SERIALIZER = JsonSerializer.Create(new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });     // 모르는 항목을 조용히 넘기지 않는다

        /// <summary>주석을 건너뛰는 읽개</summary>
        private sealed class CommentFreeReader : JsonTextReader
        {
            public CommentFreeReader(TextReader reader) : base(reader)
            {
            }

            public override bool Read()
            {
                bool hasToken = base.Read();
                while (hasToken && TokenType == JsonToken.Comment) hasToken = base.Read();
                return hasToken;
            }
        }

        /// <summary>파일 하나를 읽는다. 없으면 null.</summary>
        /// <param name="path">전체 경로</param>
        public static JToken Read(string path)
        {
            if (!File.Exists(path)) return null;

            try
            {
                using (JsonTextReader reader = new CommentFreeReader(new StringReader(File.ReadAllText(path, Encoding.UTF8)))) return JToken.ReadFrom(reader);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path} 을 읽을 수 없음: {ex.Message}", ex);
            }
        }

        /// <summary>읽은 것을 값으로 바꾼다.</summary>
        /// <param name="token">읽은 것</param>
        /// <param name="path">오류에 적을 경로</param>
        public static T Convert<T>(JToken token, string path)
        {
            try
            {
                return token.ToObject<T>(SERIALIZER);
            }
            catch (Exception ex) when (ex is JsonException || ex is FormatException || ex is ArgumentException)
            {
                throw new InvalidDataException($"{path} 의 값이 잘못됨: {ex.Message}", ex);
            }
        }
    }
}

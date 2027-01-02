using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KoreaVillage
{
    /// <summary>
    /// # 배의 저장 (BoatStore)
    /// `Saves/{지형}/boats/boats.txt`. 한 줄에 배 하나: `Ferry X Y Z 방향`. 저절로 놓은 배는 뒤에 `auto` 가 붙는다
    ///
    /// > 수가 많지 않으므로 존으로 나누지 않고 한꺼번에 읽는다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class BoatStore
    {
        private const string FERRY = "Ferry";      // 나룻배를 적는 낱말
        private const string GENERATED = "auto";   // 저절로 놓은 배에 붙이는 낱말

        private readonly string _path;                              // 저장하는 파일
        private readonly List<Boat> _boats = new List<Boat>();      // 배

        /// <summary>
        /// 생성자. 파일이 있으면 읽는다
        /// </summary>
        /// <param name="path">저장하는 파일</param>
        public BoatStore(string path)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            if (!File.Exists(path)) return;

            foreach (string line in File.ReadAllLines(path))
            {
                Boat boat = Parse(line);
                if (boat != null) _boats.Add(boat);
                else if (line.Trim().Length > 0) Console.WriteLine($"[Boat] 잘못된 줄을 건너뜀: {line}");
            }
        }

        /// <summary>모든 배</summary>
        public IReadOnlyList<Boat> Boats => _boats;

        /// <summary>배를 더한다. 저장은 `Save` 가 한다</summary>
        public void Add(Boat boat) => _boats.Add(boat);

        /// <summary>배를 뺀다. 저장은 `Save` 가 한다</summary>
        public void Remove(Boat boat) => _boats.Remove(boat);

        /// <summary>저절로 놓은 배를 모두 뺀다. 저장은 `Save` 가 한다</summary>
        /// <returns>뺀 수</returns>
        public int RemoveGenerated() => _boats.RemoveAll(boat => boat.IsGenerated);

        /// <summary>임시 파일에 쓴 뒤 바꾼다. 저장하지 못했으면 까닭, 했으면 null</summary>
        public string Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string temporary = _path + ".tmp";
                List<string> lines = new List<string>();
                foreach (Boat boat in _boats)
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:F3} {2:F3} {3:F3} {4:R}{5}", FERRY, boat.X, boat.Y, boat.Z, boat.Yaw, boat.IsGenerated ? " " + GENERATED : ""));
                File.WriteAllLines(temporary, lines);
                if (File.Exists(_path)) File.Replace(temporary, _path, null);
                else File.Move(temporary, _path);
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[Boat] 배를 저장하지 못함: {ex.Message}");
                return ex.Message;
            }
        }

        private static Boat Parse(string line)
        {
            string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 5 || words.Length > 6 || words[0] != FERRY) return null;
            bool isGenerated = words.Length == 6;
            if (isGenerated && words[5] != GENERATED) return null;

            CultureInfo culture = CultureInfo.InvariantCulture;
            if (!double.TryParse(words[1], NumberStyles.Float, culture, out double x) || !double.TryParse(words[2], NumberStyles.Float, culture, out double y)
                || !float.TryParse(words[3], NumberStyles.Float, culture, out float z) || !float.TryParse(words[4], NumberStyles.Float, culture, out float yaw)) return null;

            return new Boat(BoatKind.Ferry, x, y, z, yaw) { IsGenerated = isGenerated };
        }
    }
}

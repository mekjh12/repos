using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽의 저장소 (RampartStore)
    /// 월드의 성벽을 모두 가진다. 바꿀 때마다 파일에 적는다
    ///
    /// ## 파일
    /// 글이다. 성벽마다 아래의 줄이 이어진다
    /// | 줄 | 뜻 |
    /// |---|---|
    /// | `Rampart Right Open 1` | 성벽의 시작. 밖이 어느 쪽인가 (`Right`, `Left`), 닫혔는가 (`Open`, `Closed`), 단계. 단계가 없으면 5 (도성) |
    /// | `Point X Y 윗길 낮은땅 종류 방향X 방향Y 문` | 점. 방향과 문의 꼴은 성문만 쓴다. 문이 없으면 세 홍예 |
    /// | `Leg 윗길 땅 바깥밑 안쪽밑 ...` | 구간. 네 값이 잰 자리마다 되풀이된다 |
    ///
    /// > 수가 많지 않으므로 존으로 나누지 않고 한꺼번에 읽는다. 1 km 가 15 KB 쯤이다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class RampartStore
    {
        private const string HEADER = "Rampart";        // 성벽을 시작하는 줄의 첫 낱말
        private const string POINT = "Point";           // 점
        private const string LEG = "Leg";               // 구간

        private readonly string _path;                                      // 저장하는 파일
        private readonly List<Rampart> _ramparts = new List<Rampart>();     // 성벽

        /// <summary>모든 성벽</summary>
        public IReadOnlyList<Rampart> Ramparts => _ramparts;

        /// <summary>
        /// 생성자. 파일이 있으면 읽는다
        /// </summary>
        /// <param name="path">저장하는 파일</param>
        public RampartStore(string path)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            if (!File.Exists(path)) return;

            List<string[]> block = new List<string[]>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) continue;
                if (words[0] == HEADER) Accept(block);
                block.Add(words);
            }
            Accept(block);
        }

        /// <summary>성벽을 다른 것으로 바꾼다. 앞의 것이 null 이면 더하기만 한다. 저장은 `Save` 가 한다</summary>
        public void Replace(Rampart old, Rampart changed)
        {
            int index = old == null ? -1 : _ramparts.IndexOf(old);
            if (index < 0) _ramparts.Add(changed);
            else _ramparts[index] = changed;
        }

        /// <summary>성벽 하나를 통째로 뺀다. 저장은 `Save` 가 한다</summary>
        public void Remove(Rampart rampart)
        {
            _ramparts.Remove(rampart);
        }

        /// <summary>구간 하나를 뺀다. 가운데를 빼면 성벽이 둘로 나뉜다. 저장은 `Save` 가 한다</summary>
        public void RemoveLeg(Rampart rampart, int leg)
        {
            if (!_ramparts.Remove(rampart)) return;
            rampart.Split(leg, _ramparts);
        }

        /// <summary>임시 파일에 쓴 뒤 바꾼다. 저장하지 못했으면 까닭, 했으면 null</summary>
        public string Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string temporary = _path + ".tmp";
                List<string> lines = new List<string>();
                foreach (Rampart rampart in _ramparts) Write(rampart, lines);
                File.WriteAllLines(temporary, lines);
                if (File.Exists(_path)) File.Replace(temporary, _path, null);
                else File.Move(temporary, _path);
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[Rampart] 성벽을 저장하지 못함: {ex.Message}");
                return ex.Message;
            }
        }

        /// <summary>모은 줄에서 성벽 하나를 만들고 줄을 비운다. 잘못되었으면 그 성벽만 건너뛴다</summary>
        private void Accept(List<string[]> block)
        {
            if (block.Count > 0)
            {
                Rampart rampart = Parse(block);
                if (rampart != null) _ramparts.Add(rampart);
                else Console.WriteLine($"[Rampart] {Path.GetFileName(_path)} 의 잘못된 성벽을 건너뜀");
            }
            block.Clear();
        }

        private static Rampart Parse(List<string[]> block)
        {
            try
            {
                string[] header = block[0];
                List<RampartPoint> points = new List<RampartPoint>();
                List<RampartLeg> legs = new List<RampartLeg>();
                if (header[0] != HEADER || header.Length < 3) return null;
                for (int i = 1; i < block.Count; i++)
                {
                    if (block[i][0] == POINT) points.Add(ParsePoint(block[i]));
                    else if (block[i][0] == LEG) legs.Add(ParseLeg(block[i]));
                }
                bool isClosed = header[2] == "Closed";
                if (legs.Count == 0 || points.Count != legs.Count + (isClosed ? 0 : 1)) return null;

                RampartProfile profile = RampartProfile.Find(header.Length > 3 ? int.Parse(header[3], CultureInfo.InvariantCulture) : RampartProfile.CAPITAL_GRADE);
                Rampart rampart = new Rampart(points[0], header[1] == "Left", profile);
                for (int i = 0; i < legs.Count; i++)
                {
                    if (i + 1 < points.Count) rampart.Append(legs[i], points[i + 1]);
                    else rampart.Close(legs[i]);
                }
                return rampart;
            }
            catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException)
            {
                return null;
            }
        }

        private static RampartPoint ParsePoint(string[] words)
        {
            return new RampartPoint(double.Parse(words[1], CultureInfo.InvariantCulture), double.Parse(words[2], CultureInfo.InvariantCulture), ToFloat(words[3]), ToFloat(words[4]),
                (RampartPointKind)Enum.Parse(typeof(RampartPointKind), words[5]), ToFloat(words[6]), ToFloat(words[7]),
                words.Length > 8 ? (RampartGateForm)Enum.Parse(typeof(RampartGateForm), words[8]) : RampartGateForm.Triple);
        }

        private static RampartLeg ParseLeg(string[] words)
        {
            int count = (words.Length - 1) / 4;
            float[][] values = { new float[count], new float[count], new float[count], new float[count] };
            for (int i = 0; i < count * 4; i++) values[i % 4][i / 4] = ToFloat(words[i + 1]);
            return new RampartLeg(values[0], values[1], values[2], values[3]);
        }

        private static void Write(Rampart rampart, List<string> lines)
        {
            // 도성과 세 홍예는 적지 않는다. 앞서 저장한 파일과 같게 남는다
            string grade = rampart.Profile.Grade == RampartProfile.CAPITAL_GRADE ? "" : " " + rampart.Profile.Grade.ToString(CultureInfo.InvariantCulture);
            lines.Add($"{HEADER} {(rampart.IsOuterLeft ? "Left" : "Right")} {(rampart.IsClosed ? "Closed" : "Open")}{grade}");
            for (int i = 0; i < rampart.PointCount; i++)
            {
                RampartPoint point = rampart.GetPoint(i);
                lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:F3} {2:F3} {3:F2} {4:F2} {5} {6:R} {7:R}", POINT, point.X, point.Y, point.Top, point.Low, point.Kind, point.GateX, point.GateY)
                    + (point.GateForm == RampartGateForm.Triple ? "" : " " + point.GateForm));
            }
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < rampart.LegCount; i++)
            {
                RampartLeg leg = rampart.GetLeg(i);
                text.Clear().Append(LEG);
                for (int k = 0; k < leg.Count; k++)
                {
                    leg.Get(k, out float top, out float ground, out float outerLow, out float innerLow);
                    text.AppendFormat(CultureInfo.InvariantCulture, " {0:F2} {1:F2} {2:F2} {3:F2}", top, ground, outerLow, innerLow);
                }
                lines.Add(text.ToString());
            }
        }

        private static float ToFloat(string word) => float.Parse(word, CultureInfo.InvariantCulture);
    }
}

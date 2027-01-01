using System;
using System.Collections.Generic;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 손으로 세운 절벽의 저장소 (CragStore)
    /// 월드에 세운 절벽을 모두 가진다. 놓거나 지울 때마다 파일에 적는다
    ///
    /// - 파일은 글이다. 절벽 하나가 한 줄이고, 순서는 `종류 X Y 땅높이 방향(도) 크기(%)` 이다
    /// - 수가 많지 않으므로 존으로 나누지 않고 한꺼번에 읽는다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class CragStore
    {
        private readonly string _path;                              // 저장하는 파일
        private readonly List<Crag> _crags = new List<Crag>();      // 세운 절벽

        /// <summary>세운 절벽의 수</summary>
        public int Count => _crags.Count;

        /// <summary>
        /// 생성자. 파일이 있으면 읽는다
        /// </summary>
        /// <param name="path">저장하는 파일</param>
        public CragStore(string path)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            if (!File.Exists(path)) return;

            foreach (string line in File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Crag crag = Crag.Parse(line);
                if (crag != null) _crags.Add(crag);
                else Console.WriteLine($"[Cliff] {Path.GetFileName(path)} 의 잘못된 줄을 건너뜀: {line}");
            }
        }

        /// <summary>절벽을 더하고 저장한다. 저장하지 못했으면 까닭, 했으면 null.</summary>
        public string Add(Crag crag)
        {
            _crags.Add(crag ?? throw new ArgumentNullException(nameof(crag)));
            return Save();
        }

        /// <summary>절벽을 빼고 저장한다. 저장하지 못했으면 까닭, 했으면 null.</summary>
        public string Remove(Crag crag)
        {
            _crags.Remove(crag);
            return Save();
        }

        /// <summary>그 자리를 덮은 절벽 가운데 가장 안쪽인 것. 없으면 null.</summary>
        public Crag Find(float worldX, float worldY)
        {
            Crag best = null;
            float deepest = 0.0f;
            foreach (Crag crag in _crags)
            {
                float inside = crag.GetInside(worldX, worldY);
                if (inside <= deepest) continue;
                deepest = inside;
                best = crag;
            }
            return best;
        }

        /// <summary>네모에 닿는 절벽을 모은다.</summary>
        /// <param name="minX">네모의 왼쪽 끝 (월드)</param>
        /// <param name="minY">네모의 아래 끝 (월드)</param>
        /// <param name="size">네모 한 변 (m)</param>
        /// <param name="output">담을 목록. 비우고 담는다</param>
        public void Collect(float minX, float minY, float size, List<Crag> output)
        {
            output.Clear();
            foreach (Crag crag in _crags)
                if (IsTouching(crag, minX, minY, size)) output.Add(crag);
        }

        /// <summary>네모에 닿는 절벽을 더하거나 빼면 달라지는 값. 하나도 없으면 0</summary>
        public int GetVersion(float minX, float minY, float size)
        {
            int version = 0;
            foreach (Crag crag in _crags)
                if (IsTouching(crag, minX, minY, size)) version = unchecked(version + GetHash(crag));
            return version;
        }

        /// <summary>자리와 크기에서 나온 값. 프로그램을 다시 켜도 같다</summary>
        internal static int GetHash(Crag crag)
        {
            unchecked
            {
                int hash = 17 * 31 + (int)crag.Kind;
                hash = hash * 486187739 + (int)Math.Round(crag.X * 10.0f);
                hash = hash * 486187739 + (int)Math.Round(crag.Y * 10.0f);
                hash = hash * 486187739 + (int)Math.Round(crag.Base * 10.0f);
                hash = hash * 486187739 + crag.YawDegree;
                return hash * 486187739 + crag.ScalePercent;
            }
        }

        /// <summary>임시 파일에 쓴 뒤 바꾼다. 쓰다가 꺼져도 앞의 파일이 남는다</summary>
        private string Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string temporary = _path + ".tmp";
                File.WriteAllLines(temporary, _crags.ConvertAll(crag => crag.ToLine()));
                if (File.Exists(_path)) File.Replace(temporary, _path, null);
                else File.Move(temporary, _path);
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[Cliff] 세운 절벽을 저장하지 못함: {ex.Message}");
                return ex.Message;
            }
        }

        private static bool IsTouching(Crag crag, float minX, float minY, float size)
        {
            float reach = crag.Radius * 1.15f;
            return crag.X + reach > minX && crag.X - reach < minX + size && crag.Y + reach > minY && crag.Y - reach < minY + size;
        }
    }
}

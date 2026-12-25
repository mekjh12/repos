using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Terrain.Edit
{
    /// <summary>
    /// # 나무 편집 저장소 (TreeEditStore)
    /// 존마다의 나무 편집을 파일에서 읽고, 바뀐 것을 저장한다. 파일은 `{폴더}\zone_{x}_{y}.trees` 이다
    ///
    /// - 시작할 때 파일 이름만 모아 둔다. 내용은 그 존을 처음 볼 때 읽는다
    /// - 마지막으로 바뀐 뒤 `SAVE_DELAY` 초가 지나면 저장한다. 고친 것이 하나도 남지 않은 존은 파일을 지운다
    /// - 내용이 잘못된 파일은 `.bad` 로 이름을 바꾼다. 열리지 않는 파일은 그대로 두고, 이번 실행에서는 그 존을 저장하지 않는다
    ///
    /// > 파일 하나가 몇 KB 라 메인 스레드에서 바로 읽고 쓴다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class TreeEditStore
    {
        private const string PREFIX = "zone_";          // 파일 이름의 앞부분
        private const string EXTENSION = ".trees";      // 확장자
        private const double SAVE_DELAY = 2.0;          // 마지막으로 바뀐 뒤 저장할 때까지 (초)

        private readonly string _folder;                // 저장 폴더. 처음 저장할 때 만든다
        private readonly HashSet<(int, int)> _files = new HashSet<(int, int)>();        // 아직 읽지 않은 파일이 있는 존
        private readonly HashSet<(int, int)> _blocked = new HashSet<(int, int)>();      // 파일을 지키려고 저장하지 않는 존
        private readonly Dictionary<(int, int), TreeZoneEdit> _edits = new Dictionary<(int, int), TreeZoneEdit>();      // 읽었거나 새로 만든 편집
        private readonly Dictionary<(int, int), double> _changed = new Dictionary<(int, int), double>();        // 저장할 존과 마지막으로 바뀐 시각 (초)
        private readonly List<(int, int)> _keys = new List<(int, int)>();       // 이번에 저장할 존 (재사용)
        private readonly Stopwatch _clock = Stopwatch.StartNew();               // 저장 시각을 재는 시계

        /// <summary>
        /// 생성자. 폴더의 파일 이름을 모은다.
        /// </summary>
        /// <param name="folder">저장 폴더. 없어도 된다</param>
        public TreeEditStore(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("저장 폴더가 없습니다", nameof(folder));

            _folder = folder;
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (string path in Directory.GetFiles(folder, PREFIX + "*" + EXTENSION))
                {
                    string[] parts = Path.GetFileNameWithoutExtension(path).Split('_');
                    if (parts.Length == 3 && int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int zoneX)
                        && int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int zoneY)) _files.Add((zoneX, zoneY));
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Tree] 나무 편집 폴더를 읽지 못함: {folder}  {ex.Message}");
            }
        }

        /// <summary>존의 편집. 고친 적이 없으면 null.</summary>
        public TreeZoneEdit Find(int zoneX, int zoneY)
        {
            if (_edits.TryGetValue((zoneX, zoneY), out TreeZoneEdit edit)) return edit;
            if (!_files.Remove((zoneX, zoneY))) return null;

            edit = Read(zoneX, zoneY);
            if (edit != null) _edits.Add((zoneX, zoneY), edit);
            return edit;
        }

        /// <summary>존의 편집. 없으면 빈 것을 만든다.</summary>
        public TreeZoneEdit GetOrAdd(int zoneX, int zoneY)
        {
            TreeZoneEdit edit = Find(zoneX, zoneY);
            if (edit != null) return edit;

            edit = new TreeZoneEdit();
            _edits.Add((zoneX, zoneY), edit);
            return edit;
        }

        /// <summary>편집이 있는 존을 모두 모은다. 아직 읽지 않은 파일의 존도 들어간다.</summary>
        public void CollectZones(List<(int x, int y)> output)
        {
            output.AddRange(_files);
            output.AddRange(_edits.Keys);
        }

        /// <summary>존을 고쳤다고 알린다. 조금 뒤에 저장한다.</summary>
        public void MarkChanged(int zoneX, int zoneY)
        {
            _changed[(zoneX, zoneY)] = _clock.Elapsed.TotalSeconds;
        }

        /// <summary>바뀐 존을 저장한다.</summary>
        /// <param name="isAll">기다리지 않고 모두 저장하는가. 닫을 때 쓴다</param>
        public void SaveChanged(bool isAll)
        {
            if (_changed.Count == 0) return;

            double now = _clock.Elapsed.TotalSeconds;
            _keys.Clear();
            foreach (KeyValuePair<(int, int), double> pair in _changed)
                if (isAll || now - pair.Value >= SAVE_DELAY) _keys.Add(pair.Key);

            foreach ((int x, int y) key in _keys)
            {
                if (Write(key.x, key.y)) _changed.Remove(key);
                else _changed[key] = now;       // 쓰지 못했다. SAVE_DELAY 뒤에 다시 해 본다
            }
        }

        private TreeZoneEdit Read(int zoneX, int zoneY)
        {
            string path = GetPath(zoneX, zoneY);
            try
            {
                TreeZoneEdit edit = TreeZoneEdit.Decode(File.ReadAllBytes(path), zoneX, zoneY, out string error);
                if (edit != null) return edit;

                Console.WriteLine($"[Tree] 읽을 수 없는 파일: {path}  {error}");
                File.Delete(path + ".bad");
                File.Move(path, path + ".bad");
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Tree] 읽기 실패. 이번에는 이 존의 나무를 저장하지 않음: {path}  {ex.Message}");
                _blocked.Add((zoneX, zoneY));
            }
            return null;
        }

        /// <summary>존 하나를 저장한다. 임시 파일에 쓴 뒤 바꾼다. 쓰지 못했으면 false.</summary>
        private bool Write(int zoneX, int zoneY)
        {
            if (_blocked.Contains((zoneX, zoneY)) || !_edits.TryGetValue((zoneX, zoneY), out TreeZoneEdit edit)) return true;

            string path = GetPath(zoneX, zoneY);
            try
            {
                if (edit.IsEmpty)
                {
                    File.Delete(path);
                    return true;
                }
                Directory.CreateDirectory(_folder);
                string temp = path + ".tmp";
                File.WriteAllBytes(temp, edit.Encode(zoneX, zoneY));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Tree] 저장 실패: {path}  {ex.Message}");
                return false;
            }
        }

        private string GetPath(int zoneX, int zoneY)
        {
            return Path.Combine(_folder, string.Format(CultureInfo.InvariantCulture, "{0}{1}_{2}{3}", PREFIX, zoneX, zoneY, EXTENSION));
        }

        private static bool IsFileError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException;
        }
    }
}
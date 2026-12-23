using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Structures
{
    /// <summary>
    /// # 도면 목록 (BlueprintCatalog)
    /// 저장한 도면을 켤 때 모두 읽어 두고, 새 도면을 파일로 저장한다
    ///
    /// - 파일은 도면마다 하나이다: `{폴더}\0001.blueprint`. 이름의 숫자가 도면 번호이다
    /// - 마지막으로 쓴 번호를 `last_id.txt` 에 적어 둔다. 도면 파일을 지워도 그 번호를 다시 쓰지 않는다
    /// - 읽지 못한 파일은 경고하고 건너뛴다. 파일은 그대로 두고, 그 번호는 다시 쓰지 않는다
    ///
    /// ! 도면 번호를 바꾸거나 다시 쓰면 안 된다. 저장된 건물이 다른 것으로 바뀐다
    /// > `Find` 는 어느 스레드에서나 부를 수 있다. 나머지는 메인 스레드에서 부른다
    /// </summary>
    public sealed class BlueprintCatalog
    {
        private const string EXTENSION = ".blueprint";      // 확장자
        private const string LAST_ID_FILE = "last_id.txt";  // 마지막으로 쓴 번호를 적는 파일

        private readonly string _folder;                                        // 도면 폴더
        private readonly List<Blueprint> _blueprints = new List<Blueprint>();   // 번호 순서의 도면
        private readonly ConcurrentDictionary<int, Blueprint> _byId
            = new ConcurrentDictionary<int, Blueprint>();                       // 번호 -> 도면 (파일 스레드도 읽는다)
        private int _nextId = 1;                                                // 다음에 저장할 도면의 번호

        /// <summary>도면 (번호 순서)</summary>
        public IReadOnlyList<Blueprint> All => _blueprints;

        /// <summary>
        /// 생성자. 폴더의 도면을 모두 읽는다. 폴더가 없으면 비어 있다.
        /// </summary>
        /// <param name="folder">도면 폴더</param>
        public BlueprintCatalog(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("도면 폴더가 없습니다", nameof(folder));

            _folder = folder;
            LoadAll();
        }

        /// <summary>
        /// 도면에 번호와 이름을 붙여 파일로 저장하고 목록에 넣는다.
        /// </summary>
        /// <param name="blueprint">`BlueprintCollector` 가 만든 도면</param>
        /// <param name="isNew">새로 저장했으면 true. 똑같은 도면이 이미 있으면 false</param>
        /// <returns>저장한 도면이나 이미 있던 도면. 파일에 쓰지 못했으면 null</returns>
        public Blueprint Save(Blueprint blueprint, out bool isNew)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));

            isNew = false;
            for (int i = 0; i < _blueprints.Count; i++)
                if (_blueprints[i].HasSamePieces(blueprint)) return _blueprints[i];

            Blueprint saved = blueprint.WithId(_nextId, $"도면 {_nextId}");
            if (!StructureZoneFile.Write(GetPath(saved.Id), BlueprintFile.Encode(saved))) return null;

            // 이 파일을 쓰지 못해도 도면은 저장되었다. 도면 파일을 지웠을 때만 문제가 되므로 경고(Write 안에서)로 끝낸다
            StructureZoneFile.Write(Path.Combine(_folder, LAST_ID_FILE), Encoding.ASCII.GetBytes(saved.Id.ToString(CultureInfo.InvariantCulture)));

            _nextId++;
            _blueprints.Add(saved);
            _byId[saved.Id] = saved;
            isNew = true;
            return saved;
        }

        /// <summary>번호로 도면을 찾는다. 없으면 null. 어느 스레드에서나 부를 수 있다.</summary>
        public Blueprint Find(int id)
        {
            return _byId.TryGetValue(id, out Blueprint blueprint) ? blueprint : null;
        }

        /// <summary>목록에서의 자리. 없으면 -1.</summary>
        public int IndexOf(Blueprint blueprint)
        {
            return _blueprints.IndexOf(blueprint);
        }

        private void LoadAll()
        {
            if (!Directory.Exists(_folder)) return;

            try
            {
                string lastIdPath = Path.Combine(_folder, LAST_ID_FILE);
                if (File.Exists(lastIdPath) && int.TryParse(File.ReadAllText(lastIdPath).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int lastId))
                    _nextId = Math.Max(_nextId, lastId + 1);

                foreach (string path in Directory.GetFiles(_folder, "*" + EXTENSION))
                {
                    if (!int.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0) continue;

                    _nextId = Math.Max(_nextId, id + 1);
                    Load(path, id);
                }
            }
            catch (Exception ex) when (StructureZoneFile.IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 도면 폴더를 읽지 못함: {_folder}  {ex.Message}");
            }
            _blueprints.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        private void Load(string path, int id)
        {
            string error;
            try
            {
                Blueprint blueprint = BlueprintFile.Decode(File.ReadAllBytes(path), id, out error);
                if (blueprint != null)
                {
                    _blueprints.Add(blueprint);
                    _byId[id] = blueprint;
                }
            }
            catch (Exception ex) when (StructureZoneFile.IsFileError(ex))
            {
                error = ex.Message;
            }
            if (error != null) Console.WriteLine($"[Structure] 도면을 읽지 못함: {path}  {error}");
        }

        private string GetPath(int id)
        {
            return Path.Combine(_folder, id.ToString("0000", CultureInfo.InvariantCulture) + EXTENSION);
        }
    }
}
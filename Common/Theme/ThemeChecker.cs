using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Common.Theme
{
    /// <summary>
    /// # 테마 검사 (ThemeChecker)
    /// 모든 월드와 테마를 한꺼번에 살핀다. 켜 보지 않은 지역의 잘못도 찾는다
    ///
    /// ## 잘못
    /// - 읽을 수 없는 파일, 모르는 항목 이름, 목록에 없는 이름
    /// - 없는 파일 (땅, 나무, 캐릭터, 모션)
    /// - 겹친 나무 번호. 번호는 온 세계에서 하나이다
    ///
    /// ## 알림
    /// - 아무 테마도 쓰지 않는 것, `theme.json` 이 없는 지역 폴더, 지형이 없는 월드, 파일이 모자라 켤 수 없는 지형
    /// </summary>
    public sealed class ThemeChecker
    {
        private readonly List<string> _problems = new List<string>();       // 고쳐야 하는 것
        private readonly List<string> _notices = new List<string>();        // 알아 두면 되는 것
        private readonly HashSet<string> _used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);        // 테마들이 쓰는 파일 (전체 경로)

        /// <summary>고쳐야 하는 것</summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>알아 두면 되는 것</summary>
        public IReadOnlyList<string> Notices => _notices;

        /// <summary>살핀 테마의 수</summary>
        public int ThemeCount { get; private set; }

        /// <summary>살핀 월드의 수</summary>
        public int WorldCount { get; private set; }

        private ThemeChecker()
        {
        }

        /// <summary>모두 살핀다.</summary>
        public static ThemeChecker Check()
        {
            ThemeChecker checker = new ThemeChecker();
            string[] folders = Directory.Exists(ProjectFolder.Themes) ? Directory.GetDirectories(ProjectFolder.Themes) : new string[0];
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);

            foreach (string folder in folders) checker.CheckTheme(folder);
            checker.CheckLists(folders);
            checker.CheckWorlds();
            return checker;
        }

        private void CheckTheme(string folder)
        {
            string name = Path.GetFileName(folder);
            if (name == ThemeProfile.COMMON_NAME) return;
            if (!File.Exists(Path.Combine(folder, ThemeProfile.THEME_FILE)))
            {
                _notices.Add($"{name}: {ThemeProfile.THEME_FILE} 이 없어 아직 쓸 수 없는 지역");
                return;
            }

            Try(() =>
            {
                ThemeProfile theme = ThemeProfile.Load(name);
                ThemeCount++;
                GroundTextures ground = theme.Ground;
                if (ground.Levels == null || ground.Levels.Length != 5) _problems.Add($"{name}: 땅(levels)은 다섯 장이어야 함");
                string[] grounds = (ground.Levels ?? new string[0]).Concat(new[] { ground.Rock, ground.Boulder, ground.MossRock, ground.Road, ground.River, ground.Detail, ground.WaterNormal }).ToArray();
                foreach (string item in grounds)
                    if (string.IsNullOrEmpty(item)) _problems.Add($"{name}: 땅 텍스처의 이름이 빠짐");
                    else Use(name, theme.FindGround(item));

                if (!string.IsNullOrEmpty(ground.Boulder)) Use(name, theme.FindGround(ground.Boulder + "_normal"));
                foreach (TreeModel tree in theme.TreeTable.Where(tree => tree != null).Distinct()) Use(name, tree.FilePath);
                foreach (ActorModel actor in theme.Actors)
                {
                    Use(name, actor.FilePath);
                    if (string.IsNullOrEmpty(actor.Motions) || !Directory.Exists(actor.MotionFolder)) _problems.Add($"{name}: 모션 폴더가 없음 {actor.MotionFolder}");
                }
                foreach (ClothModel cloth in theme.Clothes) Use(name, cloth.FilePath);
            });
        }

        /// <summary>목록의 번호가 겹치는지, 아무도 쓰지 않는 것이 있는지 본다.</summary>
        private void CheckLists(string[] folders)
        {
            Dictionary<int, string> numbers = new Dictionary<int, string>();
            foreach (string folder in folders)
            {
                string name = Path.GetFileName(folder);
                Try(() =>
                {
                    TreeModel[] trees = ThemeProfile.ReadItems<TreeModel>(folder, ThemeProfile.TREE_FOLDER, ThemeProfile.TREE_FILE);
                    CheckKeys(name, ThemeProfile.TREE_FILE, trees);
                    foreach (TreeModel tree in trees)
                    {
                        string place = $"{name}/{tree.Key}";
                        if (tree.Id < ThemeProfile.FOREST_NUMBERS || tree.Id > byte.MaxValue) _problems.Add($"{place}: 나무의 번호 {tree.Id} 는 쓸 수 없음 ({ThemeProfile.FOREST_NUMBERS} ~ {byte.MaxValue})");
                        else if (numbers.TryGetValue(tree.Id, out string other)) _problems.Add($"{place}: 나무의 번호 {tree.Id} 가 {other} 와 겹침");
                        else numbers.Add(tree.Id, place);
                    }
                });
                Try(() => CheckKeys(name, ThemeProfile.ACTOR_FILE, ThemeProfile.ReadItems<ActorModel>(folder, ThemeProfile.ACTOR_FOLDER, ThemeProfile.ACTOR_FILE)));
                Try(() => CheckKeys(name, ThemeProfile.CLOTH_FILE, ThemeProfile.ReadItems<ClothModel>(folder, ThemeProfile.ACTOR_FOLDER, ThemeProfile.CLOTH_FILE)));

                string ground = Path.Combine(folder, ThemeProfile.GROUND_FOLDER);
                if (!Directory.Exists(ground)) continue;
                foreach (string file in Directory.GetFiles(ground, "*" + ThemeProfile.GROUND_EXTENSION))
                    if (!_used.Contains(file)) _notices.Add($"{name}: 쓰지 않는 땅 {Path.GetFileName(file)}");
            }
        }

        private void CheckKeys(string name, string file, IEnumerable<ThemeItem> items)
        {
            HashSet<string> keys = new HashSet<string>();
            foreach (ThemeItem item in items)
            {
                if (string.IsNullOrEmpty(item.Key) || !keys.Add(item.Key)) _problems.Add($"{name}/{file}: 이름이 비었거나 겹침 '{item.Key}'");
                if (!item.IsRetired && !_used.Contains(item.FilePath)) _notices.Add($"{name}: 쓰지 않는 {item.Title ?? item.Key}");
            }
        }

        private void CheckWorlds()
        {
            if (Directory.Exists(ProjectFolder.Terrain))
                foreach (string name in Directory.GetDirectories(ProjectFolder.Terrain).Select(Path.GetFileName))
                {
                    string[] missing = WorldProfile.FindMissingFiles(ProjectFolder.Terrain, name);
                    if (missing.Length > 0) _notices.Add($"지형 {name}: 켤 수 없음. 없는 파일 {string.Join(", ", missing)}");
                }

            if (!Directory.Exists(ProjectFolder.Worlds)) return;
            foreach (string path in Directory.GetFiles(ProjectFolder.Worlds, "*.json"))
                Try(() =>
                {
                    WorldProfile world = WorldProfile.Load(Path.GetFileNameWithoutExtension(path));
                    WorldCount++;
                    if (!File.Exists(Path.Combine(ProjectFolder.Themes, world.ThemeName ?? "", ThemeProfile.THEME_FILE))) _problems.Add($"월드 {world.Name}: 테마가 없음 {world.ThemeName}");
                    if (!Directory.Exists(Path.Combine(ProjectFolder.Terrain, world.Name))) _notices.Add($"월드 {world.Name}: 지형 폴더가 없음");
                });
        }

        /// <summary>파일을 쓴다고 적고, 없으면 알린다.</summary>
        private void Use(string name, string path)
        {
            if (!File.Exists(path)) _problems.Add($"{name}: 파일이 없음 {path}");
            _used.Add(path);
        }

        private void Try(Action check)
        {
            try
            {
                check();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                _problems.Add(ex.Message);
            }
        }
    }
}

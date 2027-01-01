using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Common.Theme
{
    /// <summary>
    /// # 테마 (ThemeProfile)
    /// 지역의 모습. 지역마다 폴더 하나(`Res/Themes/{이름}`)에 그 지역의 파일을 모두 모으고, 무엇을 쓸지는 `theme.json` 에 **이름만** 적는다
    ///
    /// ## 찾는 차례
    /// 1. 지역 폴더
    /// 2. 바탕 테마(`base`)의 폴더. 새 지역은 다른 것만 적으면 된다
    /// 3. `Common`. 두 지역 이상이 함께 쓰는 것
    /// > 이름으로 찾으므로 파일을 `Common` 으로 옮겨도 `theme.json` 은 그대로이다
    /// > `base` 위에 덮을 때 목록(땅 다섯 장, 나무)은 통째로 바뀐다. 섞이지 않는다
    ///
    /// ## 나무의 번호
    /// | 번호 | 무엇 |
    /// |---|---|
    /// | 0 ~ 3 | 숲의 자리. 숲의 원본(`near_trees.pack`)이 쓰고, 무슨 나무인지 테마의 `forest` 가 정한다 |
    /// | 4 ~ | `trees.json` 의 번호. 손으로 심은 나무와 마을의 나무가 쓴다. 테마가 바뀌어도 같은 나무이다 |
    /// </summary>
    public sealed class ThemeProfile
    {
        public const string DEFAULT_NAME = "Korea";         // 월드에 테마가 적혀 있지 않을 때
        public const string COMMON_NAME = "Common";         // 함께 쓰는 것을 모은 폴더
        public const string PLAYER = "player";              // 캐릭터의 이름: 주인공
        public const string ANIMAL = "animal";              // 캐릭터의 이름: 짐승
        public const string WOMAN = "woman";                // 캐릭터의 이름: 여자
        public const int FOREST_NUMBERS = 4;                // 숲의 원본이 쓰는 번호의 수 (0 ~ 3)

        internal const string THEME_FILE = "theme.json";    // 테마 파일
        internal const string GROUND_FOLDER = "Ground";     // 땅 텍스처의 폴더
        internal const string GROUND_EXTENSION = ".png";    // 땅 텍스처의 확장자
        internal const string TREE_FOLDER = "Trees";        // 나무의 폴더
        internal const string TREE_FILE = "trees.json";     // 나무의 목록
        internal const string ACTOR_FOLDER = "Actors";      // 캐릭터의 폴더
        internal const string ACTOR_FILE = "actors.json";   // 캐릭터의 목록
        internal const string CLOTH_FILE = "clothes.json";  // 옷의 목록 (캐릭터의 폴더에 둔다)
        private const string BASE_KEY = "base";             // 바탕 테마를 적는 항목

        [JsonProperty("actors")] private readonly Dictionary<string, string> _actorKeys = new Dictionary<string, string>();     // 맡은 일(주인공, 짐승)마다의 캐릭터
        [JsonProperty("trees")] private readonly List<string> _treeKeys = new List<string>();       // 심을 수 있는 나무
        [JsonProperty("forest")] private readonly List<string> _forestKeys = new List<string>();    // 숲의 자리 0 ~ 3 의 나무
        private readonly Dictionary<string, ActorModel> _actors = new Dictionary<string, ActorModel>();     // 맡은 일마다 찾은 캐릭터
        private string[] _folders;                          // 찾는 차례의 폴더 (전체 경로)
        private ClothModel[] _clothes;                      // 이 테마의 옷
        private TreeModel[] _treeTable;                     // 데이터 수종 번호마다의 나무 (null = 이 테마에 없다)
        private int[] _plantNumbers;                        // 핫바에 나올 나무의 번호

        /// <summary>폴더 이름</summary>
        [JsonIgnore] public string Name { get; private set; }

        /// <summary>화면에 보이는 이름</summary>
        [JsonProperty("title")] public string Title { get; private set; } = "";

        /// <summary>땅 텍스처의 이름들</summary>
        [JsonProperty("ground")] public GroundTextures Ground { get; private set; } = new GroundTextures();

        /// <summary>데이터 수종 번호마다의 나무. 이 테마에 없는 번호는 null 이다</summary>
        [JsonIgnore] public IReadOnlyList<TreeModel> TreeTable => _treeTable;

        /// <summary>핫바에 나올 나무의 데이터 수종 번호. 테마에 적은 차례이다</summary>
        [JsonIgnore] public IReadOnlyList<int> PlantNumbers => _plantNumbers;

        /// <summary>이 테마가 쓰는 캐릭터</summary>
        [JsonIgnore] public IEnumerable<ActorModel> Actors => _actors.Values;

        /// <summary>이 테마의 옷. 목록에 적은 차례이다</summary>
        [JsonIgnore] public IReadOnlyList<ClothModel> Clothes => _clothes;

        private ThemeProfile()
        {
        }

        /// <summary>테마를 읽는다. 파일이 없거나 잘못되었으면 예외를 던진다.</summary>
        /// <param name="name">테마 이름 (`Res/Themes` 아래의 폴더)</param>
        public static ThemeProfile Load(string name)
        {
            List<string> names = new List<string>();
            JObject merged = ReadMerged(name, names);
            merged.Remove(BASE_KEY);

            ThemeProfile theme = ThemeFile.Convert<ThemeProfile>(merged, GetPath(name));
            theme.Name = name;
            names.Add(COMMON_NAME);
            theme._folders = names.Select(folder => Path.Combine(ProjectFolder.Themes, folder)).ToArray();
            theme.FindActors();
            theme.FindClothes();
            theme.BuildTreeTable();
            return theme;
        }

        /// <summary>맡은 일로 캐릭터를 찾는다. 없으면 null.</summary>
        /// <param name="role">맡은 일 (`PLAYER`, `ANIMAL`, `WOMAN`)</param>
        public ActorModel GetActor(string role) => _actors.TryGetValue(role, out ActorModel actor) ? actor : null;

        /// <summary>데이터 수종 번호의 나무. 표 밖의 번호는 숲을 그릴 때처럼 접고, 이 테마에 없는 나무는 숲의 첫 나무로 본다.</summary>
        public TreeModel GetTree(int number) => _treeTable[number % _treeTable.Length] ?? _treeTable[0];

        /// <summary>땅 텍스처의 전체 경로. 어디에도 없으면 지역 폴더 쪽의 경로를 돌려준다. 이름이 비어 있으면 null.</summary>
        /// <param name="name">그림의 이름 (확장자를 뺀 것)</param>
        public string FindGround(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string[] paths = Array.ConvertAll(_folders, folder => Path.Combine(folder, GROUND_FOLDER, name + GROUND_EXTENSION));
            return Array.Find(paths, File.Exists) ?? paths[0];
        }

        /// <summary>폴더 하나의 목록을 읽는다. 목록이 없으면 빈 배열.</summary>
        /// <param name="folder">지역 폴더 (전체 경로)</param>
        /// <param name="kind">종류의 폴더</param>
        /// <param name="file">목록의 파일 이름</param>
        internal static T[] ReadItems<T>(string folder, string kind, string file) where T : ThemeItem
        {
            string path = Path.Combine(folder, kind, file);
            JToken token = ThemeFile.Read(path);
            if (token == null) return new T[0];

            T[] items = ThemeFile.Convert<T[]>(token, path);
            foreach (T item in items) item.Folder = Path.Combine(folder, kind);
            return items;
        }

        /// <summary>찾는 차례의 목록을 모두 읽는다. 이름이 같으면 앞의 폴더의 것을 쓴다.</summary>
        private Dictionary<string, T> CollectItems<T>(string kind, string file) where T : ThemeItem
        {
            Dictionary<string, T> items = new Dictionary<string, T>();
            foreach (string folder in _folders)
                foreach (T item in ReadItems<T>(folder, kind, file))
                    if (!string.IsNullOrEmpty(item.Key) && !items.ContainsKey(item.Key)) items.Add(item.Key, item);
            return items;
        }

        private void FindActors()
        {
            Dictionary<string, ActorModel> items = CollectItems<ActorModel>(ACTOR_FOLDER, ACTOR_FILE);
            foreach (KeyValuePair<string, string> pair in _actorKeys) _actors.Add(pair.Key, Pick(items, pair.Value, ACTOR_FILE));
        }

        /// <summary>옷의 목록을 읽고, 캐릭터가 입는다고 적은 옷이 있는지 본다.</summary>
        private void FindClothes()
        {
            Dictionary<string, ClothModel> items = CollectItems<ClothModel>(ACTOR_FOLDER, CLOTH_FILE);
            foreach (ActorModel actor in _actors.Values)
                foreach (string key in actor.Wears) Pick(items, key, CLOTH_FILE);
            _clothes = items.Values.Where(cloth => !cloth.IsRetired).ToArray();
        }

        /// <summary>번호마다의 나무를 정한다.</summary>
        private void BuildTreeTable()
        {
            if (_forestKeys.Count != FOREST_NUMBERS) throw new InvalidDataException($"{GetPath(Name)} 의 forest 는 {FOREST_NUMBERS}개여야 함 (지금 {_forestKeys.Count}개)");

            Dictionary<string, TreeModel> items = CollectItems<TreeModel>(TREE_FOLDER, TREE_FILE);
            TreeModel[] plants = _treeKeys.Select(key => Pick(items, key, TREE_FILE)).ToArray();
            _treeTable = new TreeModel[Math.Max(FOREST_NUMBERS, plants.Length == 0 ? 0 : plants.Max(tree => tree.Id) + 1)];
            for (int i = 0; i < FOREST_NUMBERS; i++) _treeTable[i] = Pick(items, _forestKeys[i], TREE_FILE);
            foreach (TreeModel tree in plants)
            {
                if (tree.Id < FOREST_NUMBERS || tree.Id > byte.MaxValue) throw new InvalidDataException($"{tree.Folder}: 나무의 번호는 {FOREST_NUMBERS} ~ {byte.MaxValue} 이어야 함 ({tree.Key} {tree.Id})");
                if (_treeTable[tree.Id] != null) throw new InvalidDataException($"{GetPath(Name)}: 나무의 번호가 겹치거나 두 번 적힘 ({_treeTable[tree.Id].Key}, {tree.Key}: {tree.Id})");
                _treeTable[tree.Id] = tree;
            }
            _plantNumbers = Array.ConvertAll(plants, tree => tree.Id);
        }

        /// <summary>목록에서 이름으로 고른다. 없거나 쓰지 않는 것이면 예외를 던진다.</summary>
        private T Pick<T>(Dictionary<string, T> items, string key, string file) where T : ThemeItem
        {
            if (key == null || !items.TryGetValue(key, out T item)) throw new InvalidDataException($"{GetPath(Name)} 에 적힌 이름이 {file} 에 없음: {key}");
            if (item.IsRetired) throw new InvalidDataException($"{GetPath(Name)} 이 쓰지 않기로 한 것을 씀: {key}");
            return item;
        }

        /// <summary>바탕 테마 위에 덮은 것을 돌려준다.</summary>
        /// <param name="names">읽은 테마의 이름. 덮는 쪽부터 쌓는다</param>
        private static JObject ReadMerged(string name, List<string> names)
        {
            string path = GetPath(name);
            if (names.Contains(name)) throw new InvalidDataException($"{path}: 바탕 테마가 서로를 가리킴");
            names.Add(name);

            JToken token = ThemeFile.Read(path) ?? throw new FileNotFoundException($"테마 파일이 없음: {path}");
            if (!(token is JObject theme)) throw new InvalidDataException($"{path} 은 {{ }} 로 묶여 있어야 함");

            string parent = (string)theme[BASE_KEY];
            if (string.IsNullOrEmpty(parent)) return theme;

            JObject merged = ReadMerged(parent, names);
            merged.Merge(theme, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
            return merged;
        }

        private static string GetPath(string name) => Path.Combine(ProjectFolder.Themes, name, THEME_FILE);
    }
}

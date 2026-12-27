using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Common.Theme
{
    /// <summary>
    /// # 월드 (WorldProfile)
    /// 지형 하나. 어느 지역(테마)의 모습을 쓰는지와 그곳만의 값을 갖는다 (`Res/Worlds/{지형 이름}.json`)
    /// > 파일이 없는 지형은 기본값으로 켜진다
    /// </summary>
    public sealed class WorldProfile
    {
        private static readonly string[] REQUIRED_FILES =               // 하나라도 없으면 켤 수 없는 지형이다
        {
            "Tiles/near_elev.pack",                 // 가까운 땅의 높이
            "Tiles/region_feature_sdf_8192.raw"     // 먼 땅의 길과 물
        };

        /// <summary>지형 이름 (`Res/Terrain` 아래의 폴더). 저장 폴더의 이름도 된다</summary>
        [JsonIgnore] public string Name { get; private set; }

        /// <summary>쓰는 테마</summary>
        [JsonProperty("theme")] public string ThemeName { get; private set; } = ThemeProfile.DEFAULT_NAME;

        /// <summary>위도 (도). 해의 높이를 정한다. null 이면 기본값을 쓴다</summary>
        [JsonProperty("latitude")] public float? Latitude { get; private set; }

        /// <summary>골짜기 안개의 바닥 높이 (m). null 이면 기본값을 쓴다</summary>
        [JsonProperty("hazeBase")] public float? HazeBase { get; private set; }

        /// <summary>처음 서는 자리 (월드 x, y). 그 뒤에는 마지막에 있던 곳에서 시작한다</summary>
        [JsonProperty("start")] public float[] Start { get; private set; } = { 0.0f, 0.0f };

        private WorldProfile()
        {
        }

        /// <summary>월드를 읽는다. 파일이 없으면 기본값이고, 잘못되었으면 예외를 던진다.</summary>
        /// <param name="name">지형 이름</param>
        public static WorldProfile Load(string name)
        {
            string path = Path.Combine(ProjectFolder.Worlds, name + ".json");
            JToken token = ThemeFile.Read(path);
            WorldProfile world = token == null ? new WorldProfile() : ThemeFile.Convert<WorldProfile>(token, path);
            if (world.Start == null || world.Start.Length != 2) throw new InvalidDataException($"{path} 의 start 는 [x, y] 여야 함");

            world.Name = name;
            if (token == null) Console.WriteLine($"[월드] {name}: 월드 파일이 없어 기본값을 씀 ({path})");
            return world;
        }

        /// <summary>지형에 꼭 있어야 하는데 없는 파일들. 다 있으면 빈 배열.</summary>
        /// <param name="terrainFolder">지형들이 든 폴더</param>
        /// <param name="name">지형 이름</param>
        public static string[] FindMissingFiles(string terrainFolder, string name) => REQUIRED_FILES.Where(file => !File.Exists(Path.Combine(terrainFolder, name, file))).ToArray();

        /// <summary>쓸 수 있는 지형의 이름들. 이름 차례이다. 파일이 모자란 지형은 뺀다.</summary>
        /// <param name="terrainFolder">지형들이 든 폴더</param>
        public static string[] FindNames(string terrainFolder)
        {
            if (!Directory.Exists(terrainFolder)) return new string[0];
            IEnumerable<string> names = Directory.GetDirectories(terrainFolder).Select(Path.GetFileName).Where(name => FindMissingFiles(terrainFolder, name).Length == 0);
            return names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
}

using Common;
using Common.Theme;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using ZetaExt;

namespace csgl3d
{
    // 월드(지형)와 테마를 고른다. 무엇을 쓸지는 Res\Worlds 와 Res\Themes 의 파일에 적혀 있다
    // 지형은 메뉴의 "지형 바꾸기" 로 고른다. 게임 도중에는 바꾸지 않고, 다음에 켤 때 바뀐다
    // 카메라의 자리는 지형마다 따로 기억한다 (설정 파일의 camera_{지형 이름})
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string DEFAULT_WORLD = "Andong";           // 고른 지형이 없을 때
        private const string INI_WORLD = "world";                // 설정 파일의 묶음
        private const string INI_CAMERA = "camera";              // 카메라의 자리를 적는 묶음. GlControl3 이 읽고 쓴다
        private const string DEFAULT_CAMERA_DISTANCE = "20";     // 처음 가는 지형의 카메라 거리 (m)
        private const string DEFAULT_CAMERA_PITCH = "20";        // 처음 가는 지형의 카메라 기울기 (도)
        private static readonly string[] CAMERA_KEYS = { "x", "y", "z", "yaw", "pitch", "dist" };      // 카메라의 자리를 적는 항목

        // ── 멤버변수 ─────────────────────────────────────────────────
        private WorldProfile _world;                             // 지형 하나의 값
        private ThemeProfile _theme;                             // 그 지형의 테마
        private string _nextWorldName;                           // 다음에 켤 때 나올 지형

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>
        /// 지형과 테마를 정한다. 설정 파일의 이름이 정해진 뒤, 카메라의 자리를 읽기 전에 한 번 부른다 (생성자).
        /// </summary>
        private void LoadWorld()
        {
            string name = IniFile.GetPrivateProfileString(INI_WORLD, "name", DEFAULT_WORLD);
            string[] missing = WorldProfile.FindMissingFiles(ProjectFolder.Terrain, name);
            if (missing.Length > 0 && name != DEFAULT_WORLD)
            {
                Console.WriteLine($"[월드] {name} 지형을 켤 수 없어 {DEFAULT_WORLD} 으로 켬. 없는 파일: {string.Join(", ", missing)}");
                name = DEFAULT_WORLD;
                IniFile.WritePrivateProfileString(INI_WORLD, "name", name);
            }
            if (!Directory.Exists(Path.Combine(ProjectFolder.Terrain, name)))
            {
                string[] folders = Directory.Exists(ProjectFolder.Terrain) ? Array.ConvertAll(Directory.GetDirectories(ProjectFolder.Terrain), Path.GetFileName) : new string[0];
                throw new DirectoryNotFoundException($"지형 {name} 이 없음: {ProjectFolder.Terrain} (있는 것: {string.Join(", ", folders)}). 지형 폴더를 여기에 넣을 것");
            }
            if (Directory.Exists(ProjectFolder.OldTerrain) && Directory.GetFiles(ProjectFolder.OldTerrain, "*.pack", SearchOption.AllDirectories).Length > 0)
                Console.WriteLine($"[월드] 옮기지 않은 지형이 남아 있음: {ProjectFolder.OldTerrain}. 판 자국(edits)도 그 안에 있을 수 있다. 지형은 Res\\Terrain 으로, edits 는 Saves\\{{지형}} 으로 옮길 것");

            _world = WorldProfile.Load(name);
            _theme = ThemeProfile.Load(_world.ThemeName);
            _nextWorldName = name;
            if (_world.Latitude.HasValue) _clock.Latitude = _world.Latitude.Value;
            RestoreCamera();
            Console.WriteLine($"[월드] 지형 {_world.Name}  테마 {_theme.Title} ({_theme.Name})  위도 {_clock.Latitude}도  심을 나무 {_theme.PlantNumbers.Count}종");
            WriteThemeProblems(ThemeChecker.Check());
        }

        /// <summary>다른 지형에서 저장한 카메라의 자리이면 따로 적어 두고, 이 지형의 것으로 바꾼다.</summary>
        private void RestoreCamera()
        {
            string owner = IniFile.GetPrivateProfileString(INI_WORLD, INI_CAMERA, DEFAULT_WORLD);
            IniFile.WritePrivateProfileString(INI_WORLD, INI_CAMERA, _world.Name);
            if (owner == _world.Name) return;

            string[] first = { _world.Start[0].ToString(CultureInfo.InvariantCulture), _world.Start[1].ToString(CultureInfo.InvariantCulture), "0", "0", DEFAULT_CAMERA_PITCH, DEFAULT_CAMERA_DISTANCE };
            for (int i = 0; i < CAMERA_KEYS.Length; i++)
            {
                IniFile.WritePrivateProfileString($"{INI_CAMERA}_{owner}", CAMERA_KEYS[i], IniFile.GetPrivateProfileString(INI_CAMERA, CAMERA_KEYS[i], first[i]));
                IniFile.WritePrivateProfileString(INI_CAMERA, CAMERA_KEYS[i], IniFile.GetPrivateProfileString($"{INI_CAMERA}_{_world.Name}", CAMERA_KEYS[i], first[i]));
            }
        }

        /// <summary>다음에 켤 때 나올 지형을 바꾼다. (메뉴)</summary>
        private void CycleWorld()
        {
            string[] names = WorldProfile.FindNames(ProjectFolder.Terrain);
            if (names.All(name => name == _nextWorldName))
            {
                _hudGroup.SetText("culled", $"바꿀 수 있는 다른 지형이 없음 ({_nextWorldName}). 까닭은 메뉴의 테마 검사와 콘솔에 나옴");
                return;
            }

            _nextWorldName = names[(Array.IndexOf(names, _nextWorldName) + 1) % names.Length];
            IniFile.WritePrivateProfileString(INI_WORLD, "name", _nextWorldName);
            _hudGroup.SetText("culled", _nextWorldName == _world.Name ? $"지형: {_nextWorldName} (지금 그대로)" : $"다음에 켤 때의 지형: {_nextWorldName}");
        }

        /// <summary>모든 월드와 테마를 살펴 결과를 알린다. (메뉴)</summary>
        private void CheckThemes()
        {
            ThemeChecker checker = ThemeChecker.Check();
            WriteThemeProblems(checker);
            foreach (string notice in checker.Notices) Console.WriteLine($"[테마] 알림: {notice}");
            _hudGroup.SetText("culled", $"테마 {checker.ThemeCount}개, 월드 {checker.WorldCount}개: 잘못 {checker.Problems.Count}, 알림 {checker.Notices.Count} (자세한 것은 콘솔)");
        }

        /// <summary>이 지형에서 만든 것을 저장하는 폴더.</summary>
        /// <param name="folder">종류마다의 폴더 이름</param>
        private string GetSaveFolder(string folder) => Path.Combine(ProjectFolder.Saves, _world.Name, folder);

        private static void WriteThemeProblems(ThemeChecker checker)
        {
            foreach (string problem in checker.Problems) Console.WriteLine($"[테마] 잘못: {problem}");
        }
    }
}

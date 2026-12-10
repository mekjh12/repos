using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace UiText2
{
    /// <summary>
    /// 여러 FontFamily 를 이름으로 등록·조회하는 전역 저장소
    /// </summary>
    public static class FontFamilySet
    {
        private static readonly Dictionary<string, FontFamily> _fonts
            = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);

        private static FontFamily _firstRegistered;
        private static bool _fallbackWarned;

        public static IReadOnlyDictionary<string, FontFamily> Fonts => _fonts;
        public static int Count => _fonts.Count;

        // ── 편의 접근자 ───────────────────────────────────────────────
        public static FontFamily Default => Font("default");
        public static FontFamily Hangul => Font("hangul");
        public static FontFamily D2Coding => Font("d2coding");
        public static FontFamily Consalas => Font("consalas");

        /// <summary>
        /// 폰트를 지정하지 않은 컨트롤이 사용할 폰트.
        /// "default" → 최초 등록 폰트 순으로 찾는다.
        /// null 이 반환되면 텍스트가 조용히 사라지므로 한 번만 경고를 찍는다.
        /// </summary>
        public static FontFamily Fallback
        {
            get
            {
                FontFamily f = Default ?? _firstRegistered;
                if (f == null && !_fallbackWarned)
                {
                    _fallbackWarned = true;
                    Console.WriteLine("[TextGL] 등록된 폰트가 없습니다. 텍스트가 렌더링되지 않습니다.");
                }
                return f;
            }
        }

        // ─────────────────────────────────────────────────────────────

        public static FontFamily Font(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            _fonts.TryGetValue(name, out FontFamily f);
            return f;
        }

        public static bool Contains(string name) => name != null && _fonts.ContainsKey(name);

        /// <summary>
        /// 폰트 목록 파일을 읽어 일괄 등록한다.
        /// 파일 형식: 한 줄에 "이름, png파일, fnt파일, aspectRatio"
        /// </summary>
        public static void AddFromFile(string listFileName)
        {
            if (!File.Exists(listFileName))
            {
                Console.WriteLine($"[TextGL] 폰트 목록 파일 없음: {listFileName}");
                return;
            }

            // 파일명만 넘어온 경우 GetDirectoryName 이 "" 를 돌려주므로 절대경로화 후 처리
            string dir = Path.GetDirectoryName(Path.GetFullPath(listFileName));

            using (StreamReader sr = new StreamReader(listFileName))
                while (!sr.EndOfStream)
                {
                    string txt = sr.ReadLine();
                    if (string.IsNullOrWhiteSpace(txt) || txt.StartsWith("//")) continue;

                    string[] items = txt.Split(',');
                    if (items.Length != 4) continue;

                    string name = items[0].Trim();
                    string pngFile = Path.Combine(dir, items[1].Trim());
                    string fntFile = Path.Combine(dir, items[2].Trim());

                    // 설정 파일 숫자는 항상 InvariantCulture 로 파싱한다.
                    // (ko-KR 등에서 "1.777" 이 1777 로 읽히거나 예외가 나는 것을 방지)
                    if (!float.TryParse(items[3].Trim(), NumberStyles.Float,
                                        CultureInfo.InvariantCulture, out float aspectRatio))
                    {
                        Console.WriteLine($"[TextGL] aspectRatio 파싱 실패: {name} ({items[3].Trim()})");
                        continue;
                    }

                    Add(name, pngFile, fntFile, aspectRatio);
                }
        }

        public static bool Add(string name, string pngFile, string fntFile, float aspectRatio)
        {
            FontFamily family = Create(pngFile, fntFile, aspectRatio);
            if (family == null)
            {
                Console.WriteLine($"[TextGL] 폰트 등록 실패: {name}");
                return false;
            }

            // 같은 이름 재등록 시 기존 텍스처를 먼저 해제한다 (GPU 누수 방지)
            if (_fonts.TryGetValue(name, out FontFamily old) && old != null && !ReferenceEquals(old, family))
            {
                if (ReferenceEquals(old, _firstRegistered)) _firstRegistered = family;
                old.Dispose();
            }

            _fonts[name] = family;
            if (_firstRegistered == null) _firstRegistered = family;

            Console.WriteLine($"[TextGL] 폰트 등록: {name}");
            return true;
        }

        public static bool Remove(string name)
        {
            if (!_fonts.TryGetValue(name, out FontFamily f)) return false;
            _fonts.Remove(name);
            if (ReferenceEquals(f, _firstRegistered)) _firstRegistered = null;
            f?.Dispose();
            return true;
        }

        /// <summary>앱 종료 시 모든 폰트 텍스처를 해제한다.</summary>
        public static void Clear()
        {
            foreach (FontFamily f in _fonts.Values) f?.Dispose();
            _fonts.Clear();
            _firstRegistered = null;
        }

        private static FontFamily Create(string pngFile, string fntFile, float aspectRatio)
        {
            if (!File.Exists(pngFile))
            {
                Console.WriteLine($"[TextGL] PNG 없음: {pngFile}");
                return null;
            }
            if (!File.Exists(fntFile))
            {
                Console.WriteLine($"[TextGL] FNT 없음: {fntFile}");
                return null;
            }

            uint tex = LoaderFont.LoadTexture(pngFile.Replace("\\", "/"));
            if (tex == 0)
            {
                Console.WriteLine($"[TextGL] 텍스처 로드 실패: {pngFile}");
                return null;
            }

            return new FontFamily(
                textureAtlas: tex,
                fontMetaFile: fntFile.Replace("\\", "/"),
                aspectRatio: aspectRatio);
        }
    }
}
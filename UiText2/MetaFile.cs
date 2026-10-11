using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace UiText2
{
    /// <summary>
    /// .fnt 파일을 파싱하여 각 문자의 픽셀 데이터를 스크린 좌표로 변환·저장한다.
    /// </summary>
    public class MetaFile
    {
        private static readonly int PAD_TOP = 0;
        private static readonly int PAD_LEFT = 1;
        private static readonly int PAD_BOTTOM = 2;
        private static readonly int PAD_RIGHT = 3;

        private const int DESIRED_PADDING = 3;

        private static readonly char[] SPLITTER = { ' ' };
        private static readonly char[] NUMBER_SEPARATOR = { ',' };

        private readonly double aspectRatio;
        private double verticalPerPixelSize;
        private double horizontalPerPixelSize;
        private double spaceWidth;
        private int[] padding = { 0, 0, 0, 0 };
        private int paddingWidth;
        private int paddingHeight;
        private int lineHeightPixels;

        private readonly Dictionary<int, Character> metaData = new Dictionary<int, Character>();

        private StreamReader reader;
        private readonly Dictionary<string, string> values = new Dictionary<string, string>();

        /// <summary>파싱이 정상적으로 끝났는지. false 면 이 폰트로는 아무것도 그릴 수 없다.</summary>
        public bool IsValid { get; private set; }

        public double SpaceWidth => spaceWidth;
        public int CharacterCount => metaData.Count;

        public MetaFile(string file, float aspectRatio)
        {
            this.aspectRatio = aspectRatio <= 0f ? 1.0 : aspectRatio;

            if (!OpenFile(file)) return;

            try
            {
                if (!LoadPaddingData()) return;
                if (!LoadLineSizes()) return;

                // 비정사각 아틀라스를 위해 scaleW / scaleH 를 각각 읽는다.
                // (scaleW 하나로 Y 까지 나누면 세로 텍스처 좌표가 틀어진다)
                int imageWidth = GetInt("scaleW", 0);
                int imageHeight = GetInt("scaleH", imageWidth);
                if (imageWidth <= 0 || imageHeight <= 0)
                {
                    Console.WriteLine($"[TextGL] scaleW/scaleH 를 읽지 못했습니다: {file}");
                    return;
                }

                LoadCharacterData(imageWidth, imageHeight);

                // space 글리프가 없는 폰트 대비 (SpaceWidth 0 이면 단어가 전부 붙어버린다)
                if (spaceWidth <= 0.0)
                    spaceWidth = 0.3 * lineHeightPixels * horizontalPerPixelSize;

                IsValid = metaData.Count > 0;
                if (!IsValid)
                    Console.WriteLine($"[TextGL] 글리프를 하나도 읽지 못했습니다: {file}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"[TextGL] 폰트 메타파일 파싱 실패: {file} — {e.Message}");
                IsValid = false;
            }
            finally
            {
                Close();
            }
        }

        public Character GetCharacter(int ascii)
        {
            metaData.TryGetValue(ascii, out Character c);
            return c;
        }

        // ──────────────────────────────────────────────────────────────
        //  내부 파싱
        // ──────────────────────────────────────────────────────────────

        private bool ProcessNextLine()
        {
            values.Clear();
            if (reader == null) return false;

            string line;
            try { line = reader.ReadLine(); }
            catch { return false; }

            if (line == null) return false;

            string[] parts = line.Split(SPLITTER, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0 && eq < parts[i].Length - 1)
                    values[parts[i].Substring(0, eq)] = parts[i].Substring(eq + 1);
            }
            return true;
        }

        private bool Has(string variable) => values.ContainsKey(variable);

        /// <summary>없거나 숫자가 아니면 fallback 을 반환한다.</summary>
        private int GetInt(string variable, int fallback = 0)
        {
            if (!values.TryGetValue(variable, out string raw)) return fallback;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : fallback;
        }

        private int[] GetValuesOfVariable(string variable)
        {
            if (!values.TryGetValue(variable, out string raw)) return null;

            string[] numbers = raw.Split(NUMBER_SEPARATOR);
            int[] result = new int[numbers.Length];
            for (int i = 0; i < result.Length; i++)
                int.TryParse(numbers[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out result[i]);
            return result;
        }

        private void Close()
        {
            try { reader?.Dispose(); }
            catch (IOException e) { Console.WriteLine(e.Message); }
            finally { reader = null; }
        }

        private bool OpenFile(string file)
        {
            if (!File.Exists(file))
            {
                Console.WriteLine($"[TextGL] 폰트 메타파일이 없습니다: {file}");
                return false;
            }
            try
            {
                reader = new StreamReader(file);
                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[TextGL] 폰트 메타파일을 열 수 없습니다: {file} — {e.Message}");
                return false;
            }
        }

        private bool LoadPaddingData()
        {
            // padding 이 나올 때까지 읽는다 (파일 앞에 주석/BOM 줄이 있어도 안전)
            while (ProcessNextLine())
            {
                if (!Has("padding")) continue;

                int[] p = GetValuesOfVariable("padding");
                if (p == null || p.Length < 4) continue;

                padding = p;
                paddingWidth = padding[PAD_LEFT] + padding[PAD_RIGHT];
                paddingHeight = padding[PAD_TOP] + padding[PAD_BOTTOM];
                return true;
            }

            Console.WriteLine("[TextGL] .fnt 에서 padding 을 찾지 못했습니다.");
            return false;
        }

        private bool LoadLineSizes()
        {
            // lineHeight 가 있는 common 라인까지 읽는다
            while (ProcessNextLine())
            {
                if (!Has("lineHeight")) continue;

                lineHeightPixels = GetInt("lineHeight") - paddingHeight;
                if (lineHeightPixels <= 0)
                {
                    Console.WriteLine("[TextGL] lineHeight 가 padding 보다 작습니다.");
                    return false;
                }

                verticalPerPixelSize = TextMeshCreator.LINE_HEIGHT / lineHeightPixels;
                horizontalPerPixelSize = verticalPerPixelSize / aspectRatio;
                return true;
            }

            Console.WriteLine("[TextGL] .fnt 에서 lineHeight 를 찾지 못했습니다.");
            return false;
        }

        private void LoadCharacterData(int imageWidth, int imageHeight)
        {
            // 기존 코드는 ProcessNextLine() 2회로 page/chars 줄을 건너뛰고
            // 이후 모든 줄을 char 로 간주했다. BMFont 가 kernings 를 함께 export 하면
            // "kerning first=.. second=.." 줄에서 values["id"] 가 없어 터진다.
            // → id 키가 있는 줄만 글리프로 처리한다.
            while (ProcessNextLine())
            {
                if (!Has("id") || !Has("xadvance")) continue;   // page / chars / kernings 방어

                Character c = LoadCharacter(imageWidth, imageHeight);
                if (c != null) metaData[c.ID] = c;
            }
        }

        private Character LoadCharacter(int imageWidth, int imageHeight)
        {
            int id = GetInt("id", -1);
            if (id < 0) return null;

            if (id == TextMeshCreator.SPACE_ASCII)
            {
                spaceWidth = (GetInt("xadvance") - paddingWidth) * horizontalPerPixelSize;
                return null;
            }

            double xTex = (GetInt("x") + (padding[PAD_LEFT] - DESIRED_PADDING)) / (double)imageWidth;
            double yTex = (GetInt("y") + (padding[PAD_TOP] - DESIRED_PADDING)) / (double)imageHeight;

            int width = GetInt("width") - (paddingWidth - (2 * DESIRED_PADDING));
            int height = GetInt("height") - (paddingHeight - (2 * DESIRED_PADDING));
            if (width <= 0 || height <= 0) return null;

            double quadW = width * horizontalPerPixelSize;
            double quadH = height * verticalPerPixelSize;
            double xTexSize = width / (double)imageWidth;
            double yTexSize = height / (double)imageHeight;   // ← scaleH 기준

            double xOff = (GetInt("xoffset") + padding[PAD_LEFT] - DESIRED_PADDING) * horizontalPerPixelSize;
            double yOff = (GetInt("yoffset") + padding[PAD_TOP] - DESIRED_PADDING) * verticalPerPixelSize;
            double xAdv = (GetInt("xadvance") - paddingWidth) * horizontalPerPixelSize;

            return new Character(id, xTex, yTex, xTexSize, yTexSize, xOff, yOff, quadW, quadH, xAdv);
        }
    }
}
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ZetaExt
{
    public class IniFile
    {
        public static string s_PATH_ROOT = "";
        private static string s_FILENAME = "";

        // GetPrivateProfileString 이 돌려줄 수 있는 최대 글자 수
        private const int BUFFER_SIZE = 512;

        [DllImport("kernel32")]
        private static extern long WritePrivateProfileString(string section, string key, string val, string filePath);

        [DllImport("kernel32")]
        private static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder retVal, int size, string filePath);


        public static void SetFileName(string fileName)
        {
            Console.WriteLine("----------------------------------------------------");
            Console.WriteLine("                  게임엔진");
            Console.WriteLine("----------------------------------------------------");
            s_PATH_ROOT = Application.StartupPath;
            s_PATH_ROOT = Directory.GetParent(s_PATH_ROOT).FullName;
            s_PATH_ROOT = Directory.GetParent(s_PATH_ROOT).FullName;

            IniFile.s_FILENAME = IniFile.s_PATH_ROOT + @"\" + fileName;

            Console.WriteLine("s_PATH_ROOT=" + IniFile.s_PATH_ROOT);
            Console.WriteLine("s_FILENAME=" + IniFile.s_FILENAME);
            Console.WriteLine("----------------------------------------------------");

            if (!File.Exists(IniFile.s_FILENAME))
            {
                File.Create(IniFile.s_FILENAME).Dispose();   // 핸들을 닫지 않으면 파일이 잠긴다
                System.Console.WriteLine($"{IniFile.s_FILENAME}을 생성하였습니다.");
            }
        }

        public static void WritePrivateProfileString(string section, string key, int value)
        {
            WritePrivateProfileString(section, key, value.ToString(CultureInfo.InvariantCulture), IniFile.s_FILENAME);
        }

        public static void WritePrivateProfileString(string section, string key, float value)
        {
            // 로케일과 무관하게 '.' 소수점으로 저장한다 (읽기와 짝을 맞춘다)
            WritePrivateProfileString(section, key, value.ToString(CultureInfo.InvariantCulture), IniFile.s_FILENAME);
        }

        public static void WritePrivateProfileString(string section, string key, string value)
        {
            WritePrivateProfileString(section, key, value, IniFile.s_FILENAME);
        }

        public static string GetPrivateProfileString(string section, string key, string defalut)
        {
            StringBuilder sb = new StringBuilder(BUFFER_SIZE);
            GetPrivateProfileString(section, key, defalut, sb, BUFFER_SIZE, IniFile.s_FILENAME);
            return sb.ToString();
        }

        /// <summary>
        /// ini 실수 읽기. 로케일과 무관하게 '.' 소수점으로 해석한다.
        /// 키가 없거나 값을 실수로 읽을 수 없으면 기본값을 돌려준다.
        /// </summary>
        public static float GetPrivateProfileFloat(string section, string key, float defalut = 0.0f)
        {
            StringBuilder sb = new StringBuilder(BUFFER_SIZE);
            GetPrivateProfileString(section, key, "", sb, BUFFER_SIZE, IniFile.s_FILENAME);
            string res = sb.ToString().Trim();
            return float.TryParse(res, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : defalut;
        }

        /// <summary>
        /// 쉼표로 구분된 실수 배열 읽기. 키가 없으면 빈 배열을 돌려주고,
        /// 실수로 읽을 수 없는 항목은 건너뛴다.
        /// </summary>
        public static float[] GetPrivateProfileFloatArray(string section, string key)
        {
            StringBuilder sb = new StringBuilder(BUFFER_SIZE);
            GetPrivateProfileString(section, key, "", sb, BUFFER_SIZE, IniFile.s_FILENAME);
            string[] cols = sb.ToString().Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            List<float> result = new List<float>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (float.TryParse(cols[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    result.Add(v);
            }
            return result.ToArray();
        }
    }
}
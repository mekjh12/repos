using Common;
using Common.Abstractions;
using System;
using System.IO;
using System.Collections.Generic;

namespace Common
{
    // 셰이더 매니저 구현
    public class ShaderManager
    {
        private static ShaderManager _instance;
        private static List<string> _compileMessages = new List<string>();
        private static List<string> _linkedFiles = new List<string>();
        private static bool _isPrintedCompileMessages = false;

        /// <summary>
        /// 세이더 컴파일 메시지를 추가하는 메서드입니다. 셰이더 컴파일 과정에서 발생하는 로그나 오류 메시지를 저장하여 나중에 출력할 수 있도록 도와줍니다.
        /// </summary>
        /// <param name="message"></param>
        public static void AddCompileMessage(string message)
        {
            _compileMessages.Add(message);
        }

        /// <summary>
        /// 세이더가 링크된 파일 경로를 추가하는 메서드입니다. 셰이더 컴파일 과정에서 어떤 파일이 링크되었는지 추적할 수 있도록 도와줍니다.
        /// </summary>
        /// <param name="filePath"></param>
        public static void AddLinkedFile(string filePath)
        {
            _linkedFiles.Add(filePath);
        }

        public static void PrintCompileMessages()
        {
            if (_isPrintedCompileMessages) return;

            // 컴파일 메시지를 출력하기 전에 구분선을 추가하여 가독성을 높입니다.
            Console.WriteLine("\n" + new string('=', 60));
            Console.WriteLine("{0, -10} | {1}", "유형", "셰이더 컴파일 메시지");
            Console.WriteLine(new string('-', 60));

            foreach (var msg in _compileMessages)
            {
                Console.WriteLine($"  LOG      | {msg}");
            }
            Console.WriteLine(new string('=', 60) + "\n");

            Console.WriteLine("\n" + new string('=', 60));
            Console.WriteLine("{0, -10} | {1}", "유형", "셰이더 링크된 파일 현황");
            Console.WriteLine(new string('-', 60));
            foreach (var msg in _linkedFiles)
            {
                Console.WriteLine($"  Linked      | {msg}");
            }
            Console.WriteLine(new string('=', 60) + "\n");

            _isPrintedCompileMessages = true;
        }

        /// <summary>
        /// 지정된 프로젝트 경로에서 임시 셰이더 파일(*.tmp)을 삭제하고 결과를 콘솔에 출력합니다.
        /// </summary>
        public static void CleanupTempShaderFiles()
        {
            string shaderPath = StrRes.PROJECT_PATH;

            try
            {
                if (!Directory.Exists(shaderPath))
                {
                    Console.WriteLine($"[ShaderCleanup] 대상 경로가 존재하지 않습니다: {shaderPath}");
                    return;
                }

                var files = Directory.GetFiles(shaderPath, "*.tmp", SearchOption.AllDirectories);
                int successCount = 0;
                int failCount = 0;

                foreach (var file in files)
                {
                    try
                    {
                        File.Delete(file);
                        Console.WriteLine($"[ShaderCleanup] 삭제 성공: {file}");
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[ShaderCleanup] 삭제 실패 ({file}): {ex.Message}");
                        failCount++;
                    }
                }

                Console.WriteLine($"[ShaderCleanup] 임시 파일 정리 완료 - 성공: {successCount}개, 실패: {failCount}개");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ShaderCleanup] 폴더 접근 실패 ({shaderPath}): {ex.Message}");
            }
        }

        public static ShaderManager Instance
        {
            get
            {
                if (_instance == null)
                    _instance = new ShaderManager();
                return _instance;
            }
        }

        // 인터페이스를 통해 모든 셰이더 타입 저장 가능
        private Dictionary<string, IShaderProgram> _shaders = new Dictionary<string, IShaderProgram>();

        // 셰이더 추가
        public void AddShader(IShaderProgram shader)
        {
            string shaderName = shader.Name;
            if (!_shaders.ContainsKey(shaderName))
            {
                _shaders[shaderName] = shader;
            }
            else
            {
                ShaderManager.AddCompileMessage($"---> 셰이더 이미 존재: {shaderName}");
            }
        }

        public bool HasShader(string shaderName)
        {
            return _shaders.ContainsKey(shaderName);
        }

        // 셰이더 가져오기 (제네릭 사용)
        public T GetShader<T>(string shaderName = null) where T : class, IShaderProgram
        {
            if (string.IsNullOrEmpty(shaderName))
                shaderName = typeof(T).Name;

            if (_shaders.ContainsKey(shaderName))
            {
                return _shaders[shaderName] as T;
            }

            Console.WriteLine($"! 셰이더 찾을 수 없음: {shaderName}");
            return null;
        }

        // 모든 셰이더 해제
        public void CleanupAll()
        {
            foreach (var shader in _shaders.Values)
            {
                shader.CleanUp();
            }
            _shaders.Clear();
            Console.WriteLine("* 모든 셰이더 정리됨");
        }
    }
}
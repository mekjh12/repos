using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ZetaExt;

namespace Common
{
    /// <summary>
    /// Zero-allocation 셰이더 프로그램 베이스 클래스
    /// Enum 제네릭 제약을 제거하여 GC 압력을 없앰
    /// </summary>
    public abstract class ShaderProgramBase : IShaderProgram, IDisposable
    {
        const string ERROR_COMPILE_PATH = "쉐이더를 사용하기 위해서는 실행 위치의 \\Shader\\{PATH}\\에 소스 코드를 넣어주세요.";
        private const string SHADER_BINARY_FOLDER = "ShaderBinaries";

        /// <summary>glGetUniformLocation 실패값. 이 값으로 Uniform* 호출 시 드라이버/래퍼에 따라 크래시.</summary>
        protected const int INVALID_UNIFORM_LOCATION = -1;

        private bool _disposed = false;

        protected string _name;
        protected uint _programID;
        private uint _vertexShaderID;
        private uint _geometryShaderID;
        private uint _fragmentShaderID;
        private uint _tcsShaderID;
        private uint _tesShaderID;
        private uint _computeShaderID;

        protected string _vertFilename = "";
        protected string _geomFilename = "";
        protected string _tcsFilename = "";
        protected string _tesFilename = "";
        protected string _fragFilename = "";
        protected string _compFilename = "";

        private bool _isInitialized = false;

        // ✅ 재사용 버퍼 (Zero-allocation)
        private float[] _matrixBuffer = new float[16];
        private float[] _matrix3Buffer = new float[9];

        public string Name => _name;
        public uint ProgramID => _programID;

        public string ComputeFileName
        {
            get => _compFilename;
            set => _compFilename = value;
        }

        public string VertFileName
        {
            set => _vertFilename = value;
        }

        public string GeomFileName
        {
            set => _geomFilename = value;
        }

        public string FragFileName
        {
            set => _fragFilename = value;
        }

        public string TcsFileName
        {
            set => _tcsFilename = value;
        }

        public string TesFileName
        {
            set => _tesFilename = value;
        }

        /// <summary>
        /// 유니폼 위치를 초기화하는 추상 메서드
        /// 각 셰이더는 이 메서드에서 필요한 유니폼 위치를 캐싱해야 함
        /// </summary>
        protected abstract void GetAllUniformLocations();

        /// <summary>
        /// 어트리뷰트 바인딩을 위한 추상 메서드
        /// </summary>
        protected abstract void BindAttributes();

        #region Zero-allocation Uniform Helpers

        /// <summary>
        /// 유니폼 위치를 가져옴 (내부 사용용).
        /// 셰이더에 선언이 없거나 컴파일러가 제거한 유니폼은 -1을 반환한다.
        /// 반환값을 Uniform* 에 그대로 넘기면 안 되며, 아래 Load* 헬퍼를 사용할 것.
        /// </summary>
        protected int GetUniformLocation(string uniformName)
        {
            return Gl.GetUniformLocation(_programID, uniformName);
        }

        /// <summary>
        /// 유니폼 위치가 유효한지 확인. -1이면 해당 유니폼이 프로그램에 없음.
        /// </summary>
        protected static bool IsValidLocation(int location)
            => location != INVALID_UNIFORM_LOCATION;

        /// <summary>
        /// int 유니폼 로드
        /// </summary>
        protected void LoadUniform1i(int location, int value)
        {
            if (location < 0) return;
            Gl.Uniform1i<int>(location, 1, value);
        }

        /// <summary>
        /// float 유니폼 로드
        /// </summary>
        protected void LoadUniform1f(int location, float value)
        {
            if (location < 0) return;
            Gl.Uniform1f<float>(location, 1, value);
        }

        /// <summary>
        /// bool 유니폼 로드
        /// </summary>
        protected void LoadUniformBool(int location, bool value)
        {
            if (location < 0) return;
            Gl.Uniform1i<bool>(location, 1, value);
        }

        /// <summary>
        /// Bindless 텍스처 핸들(uvec2) 유니폼 로드.
        /// ulong 핸들을 uvec2로 분해해 전달한다.
        /// </summary>
        protected void LoadUniformHandle(int location, ulong handle)
        {
            if (location < 0) return;
            Gl.Uniform2ui(location, 1, handle);
        }

        /// <summary>
        /// vec2 유니폼 로드 (Vertex2f)
        /// </summary>
        protected void LoadUniform2f(int location, Vertex2f vec)
        {
            if (location < 0) return;
            Gl.Uniform2f(location, 1, vec);
        }

        /// <summary>
        /// ivec2 유니폼 로드
        /// </summary>
        protected void LoadUniform2i(int location, int x, int y)
        {
            if (location < 0) return;
            Gl.Uniform2i(location, x, y);
        }

        /// <summary>
        /// ivec2 유니폼 로드 (Vertex2i)
        /// </summary>
        protected void LoadUniform2i(int location, Vertex2i value)
        {
            if (location < 0) return;  // 유니폼이 없으면 스킵

            Gl.Uniform2i(location, value.x, value.y);

            // ✅ 에러 체크
            ErrorCode error = Gl.GetError();
            if (error != ErrorCode.NoError)
            {
                throw new InvalidOperationException($"Uniform2i 설정 실패: {error}");
            }
        }

        /// <summary>
        /// vec3 유니폼 로드 (Vertex3f)
        /// </summary>
        protected void LoadUniform3f(int location, Vertex3f vec)
        {
            if (location < 0) return;
            Gl.Uniform3f(location, 1, vec);
        }

        /// <summary>
        /// vec4 유니폼 로드 (Vertex4f)
        /// </summary>
        protected void LoadUniform4f(int location, Vertex4f vec)
        {
            if (location < 0) return;
            Gl.Uniform4f(location, 1, vec);
        }

        /// <summary>
        /// mat4 유니폼 로드 (재사용 버퍼 사용)
        /// </summary>
        protected void LoadUniformMatrix4(int location, in Matrix4x4f matrix)
        {
            if (location < 0) return;

            _matrixBuffer[0] = matrix[0, 0];
            _matrixBuffer[1] = matrix[0, 1];
            _matrixBuffer[2] = matrix[0, 2];
            _matrixBuffer[3] = matrix[0, 3];
            _matrixBuffer[4] = matrix[1, 0];
            _matrixBuffer[5] = matrix[1, 1];
            _matrixBuffer[6] = matrix[1, 2];
            _matrixBuffer[7] = matrix[1, 3];
            _matrixBuffer[8] = matrix[2, 0];
            _matrixBuffer[9] = matrix[2, 1];
            _matrixBuffer[10] = matrix[2, 2];
            _matrixBuffer[11] = matrix[2, 3];
            _matrixBuffer[12] = matrix[3, 0];
            _matrixBuffer[13] = matrix[3, 1];
            _matrixBuffer[14] = matrix[3, 2];
            _matrixBuffer[15] = matrix[3, 3];

            Gl.UniformMatrix4(location, false, _matrixBuffer);
        }

        /// <summary>
        /// mat3 유니폼 로드 (재사용 버퍼 사용)
        /// </summary>
        protected void LoadUniformMatrix3(int location, in Matrix3x3f matrix)
        {
            if (location < 0) return;

            _matrix3Buffer[0] = matrix[0, 0];
            _matrix3Buffer[1] = matrix[0, 1];
            _matrix3Buffer[2] = matrix[0, 2];
            _matrix3Buffer[3] = matrix[1, 0];
            _matrix3Buffer[4] = matrix[1, 1];
            _matrix3Buffer[5] = matrix[1, 2];
            _matrix3Buffer[6] = matrix[2, 0];
            _matrix3Buffer[7] = matrix[2, 1];
            _matrix3Buffer[8] = matrix[2, 2];

            Gl.UniformMatrix3(location, false, _matrix3Buffer);
        }

        #endregion

        #region Legacy Helper Methods (호환성 유지)

        /// <summary>
        /// [Legacy] 문자열로 유니폼 설정 (성능 저하 가능)
        /// 새 코드에서는 캐싱된 location을 사용하는 것을 권장
        /// </summary>
        public void SetInt(string name, int value)
        {
            int loc = Gl.GetUniformLocation(_programID, name);
            LoadUniform1i(loc, value);
        }

        protected void SetVec3(string uniformName, Vertex3f vec3)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniform3f(loc, vec3);
        }

        protected void SetVec2(string uniformName, Vertex2f vec2)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniform2f(loc, vec2);
        }

        protected void SetVec4(string uniformName, Vertex4f vec4)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniform4f(loc, vec4);
        }

        protected void SetFloat(string uniformName, float value)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniform1f(loc, value);
        }

        protected void SetBoolean(string uniformName, bool value)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniformBool(loc, value);
        }

        protected void SetMatrix4x4(string uniformName, Matrix4x4f value)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniformMatrix4(loc, value);
        }

        protected void SetMatrix3x3(string uniformName, Matrix3x3f value)
        {
            int loc = Gl.GetUniformLocation(_programID, uniformName);
            LoadUniformMatrix3(loc, value);
        }

        #endregion

        public ShaderProgramBase()
        {
        }

        public virtual void InitCompileShader()
        {
            string shaderName = _name;

            // ─────────────────────────────────────────────────────
            // _isInitialized 상태에 따른 분기:
            //   false              → 첫 컴파일, GPU 자원 없음, 그냥 진행
            //   true + 파일 미변경 → 재컴파일 불필요, 조기 리턴
            //   true + 파일 변경됨 → 기존 GPU 자원 해제 후 재컴파일
            // ─────────────────────────────────────────────────────

            if (_vertFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_vertFilename)}");
            if (_geomFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_geomFilename)}");
            if (_tcsFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_tcsFilename)}");
            if (_tesFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_tesFilename)}");
            if (_fragFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_fragFilename)}");
            if (_compFilename != "") ShaderManager.AddLinkedFile($"{shaderName}: {Path.GetFileName(_compFilename)}");

            // 1. 조기 리턴: 변경 사항이 없으면 아무것도 하지 않음
            if (_isInitialized && !AnyShaderFileModified())
            {
                ShaderManager.AddCompileMessage($"[재컴파일 생략] {shaderName}");
                return;
            }

            // 2. 기존 자원 정리
            if (_isInitialized) CleanUp();

            if (!AnyShaderFileModified() && LoadCompiledShaderBinary(shaderName))
            {
                FinalizeShaderSetup();
                return;
            }

            // 4. 일반 컴파일 프로세스 시작
            _programID = Gl.CreateProgram();
            int compiledCount = 0;

            // 셰이더 타입별 파일 처리 (반복 구조 개선)
            compiledCount += TryAttachShader(_vertFilename, ShaderType.VertexShader, ref _vertexShaderID);
            compiledCount += TryAttachShader(_fragFilename, ShaderType.FragmentShader, ref _fragmentShaderID);
            compiledCount += TryAttachShader(_geomFilename, ShaderType.GeometryShader, ref _geometryShaderID);
            compiledCount += TryAttachShader(_tcsFilename, ShaderType.TessControlShader, ref _tcsShaderID);
            compiledCount += TryAttachShader(_tesFilename, ShaderType.TessEvaluationShader, ref _tesShaderID);
            compiledCount += TryAttachShader(_compFilename, ShaderType.ComputeShader, ref _computeShaderID);

            BindAttributes();

            // 5. 링크 및 검증
            Gl.LinkProgram(_programID);
            bool isLinked = CheckLinkStatus(shaderName);

            if (isLinked)
            {
                Gl.ValidateProgram(_programID);
                ShaderManager.AddCompileMessage($"** 쉐이더 빌드 {shaderName}, 파일수={compiledCount}");

                // 성공 시 바이너리 저장
                SaveCompiledShaderBinary(shaderName, _programID);
            }

            // 6. 후처리 (중간 셰이더 객체 삭제 및 유니폼 로드)
            CleanupIntermediateShaders();
            FinalizeShaderSetup();
        }

        // --- 보조 메서드들 ---

        private int TryAttachShader(string filename, ShaderType type, ref uint shaderId)
        {
            if (string.IsNullOrEmpty(filename)) return 0;

            if (!File.Exists(filename))
                throw new FileNotFoundException($"{filename}이 없습니다. {ERROR_COMPILE_PATH}");

            shaderId = LoadShader(filename, type);
            if (shaderId >= 0)
            {
                Gl.AttachShader(_programID, shaderId);
                return 1;
            }
            return 0;
        }

        private bool CheckLinkStatus(string shaderName)
        {
            Gl.GetProgram(_programID, ProgramProperty.LinkStatus, out int linkStatus);
            if (linkStatus == 0)
            {
                StringBuilder sb = new StringBuilder(512);
                Gl.GetProgramInfoLog(_programID, 512, out _, sb);
                ShaderManager.AddCompileMessage($"Shader Program Linking Error ({shaderName}):\n{sb}");
                return false;
            }
            return true;
        }

        private void CleanupIntermediateShaders()
        {
            DeleteShaderAndReset(ref _vertexShaderID);
            DeleteShaderAndReset(ref _fragmentShaderID);
            DeleteShaderAndReset(ref _geometryShaderID);
            DeleteShaderAndReset(ref _tcsShaderID);
            DeleteShaderAndReset(ref _tesShaderID);
            DeleteShaderAndReset(ref _computeShaderID);
        }

        private void DeleteShaderAndReset(ref uint shaderId)
        {
            if (shaderId == 0) return;
            Gl.DeleteShader(shaderId);
            shaderId = 0;
        }

        private void FinalizeShaderSetup()
        {
            GetAllUniformLocations();
            _isInitialized = true;
        }

        private string[] LoadTextFile(string fileName)
        {
            if (!File.Exists(fileName)) return null;

            List<string> includedFunctions = new List<string>();
            List<string> includedStructs = new List<string>();
            HashSet<string> processedIncludes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            StringBuilder shaderSource = new StringBuilder();
            try
            {
                StreamReader sr = new StreamReader(fileName);
                while (!sr.EndOfStream)
                {
                    string line = sr.ReadLine();
                    line = AnalysisLine(fileName, line, processedIncludes, out List<string> funcs, out List<string> structs);
                    shaderSource.Append(line).Append("\n");

                    if (funcs.Count > 0) includedFunctions.AddRange(funcs);
                    if (structs.Count > 0) includedStructs.AddRange(structs);
                }
                sr.Close();
            }
            catch (IOException e)
            {
                ZetaExt.Debug.WriteLine("Could not read file! " + e.Message);
            }

            // 인클루드한 함수명을 찾아서 선언적 함수를 제거한다.
            if (includedFunctions.Count > 0)
            {
                for (int i = 0; i < includedFunctions.Count; i++)
                {
                    string funcLine = includedFunctions[i];
                    shaderSource.Replace(funcLine, "");
                }
            }

            // 인클루드한 구조체를 찾아서 선언적 함수를 제거한다.
            if (includedStructs.Count > 0)
            {
                for (int i = 0; i < includedStructs.Count; i++)
                {
                    string funcLine = includedStructs[i].Replace("delete", "struct");
                    shaderSource.Replace(funcLine, "");
                }
            }
            shaderSource.Replace("delete ", "struct ");

            //return new string[] { shaderSource.ToString() };

            // 줄별로 분리하여 문자열 배열로 리턴한다.
            string[] shaderSources = new string[shaderSource.Length];
            for (int i = 0; i < shaderSource.Length; i++)
            {
                shaderSources[i] = shaderSource[i].ToString();
            }

            return shaderSources;
        }

        // include 파일 경로를 수집하는 메서드 추가
        private HashSet<string> CollectIncludeFiles(string fileName)
        {
            var result = new HashSet<string>();
            if (!File.Exists(fileName)) return result;

            foreach (var line in File.ReadAllLines(fileName))
            {
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("#include")) continue;

                string relativePath = ExtractIncludePath(trimmed);
                if (relativePath == null) continue;
                string fullPath = Path.GetFullPath(
                    Path.Combine(Path.GetDirectoryName(fileName), relativePath));

                if (File.Exists(fullPath))
                {
                    result.Add(fullPath);
                    // 재귀: include 안의 include도 추적
                    foreach (var nested in CollectIncludeFiles(fullPath))
                        result.Add(nested);
                }
            }
            return result;
        }

        /// <summary>
        /// 유니폼 기본값 주석 표기를 GLSL 초기값 문법으로 치환한다.
        /// include 파일은 #version이 없어 IDE가 초기값 문법을 거부하므로 주석으로 표기하고 여기서 펼친다.
        ///   uniform float uTessMin; //= 1.0  // 설명
        ///   → uniform float uTessMin = 1.0;  // 설명
        /// 값은 "//=" 뒤부터 다음 "//" 전까지. UBO 멤버(uniform 키워드 없음)는 대상이 아니다.
        /// </summary>
        private string ApplyUniformDefault(string line)
        {
            const string TAG = "//=";

            int tagIndex = line.IndexOf(TAG, StringComparison.Ordinal);
            if (tagIndex < 0) return line;

            // 선언부: "//=" 앞쪽. 다른 주석이 먼저 오면 대상 아님
            string decl = line.Substring(0, tagIndex);
            if (decl.Contains("//")) return line;

            string head = decl.TrimStart();
            bool isUniform = head.StartsWith("uniform ")
                          || (head.StartsWith("layout") && head.Contains(" uniform "));
            if (!isUniform) return line;

            // 값과 뒤따르는 설명 주석 분리
            string rest = line.Substring(tagIndex + TAG.Length);
            string comment = "";
            int commentIndex = rest.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex >= 0)
            {
                comment = rest.Substring(commentIndex);
                rest = rest.Substring(0, commentIndex);
            }

            string value = rest.Trim();
            if (value.Length == 0)
            {
                ShaderManager.AddCompileMessage($"[경고] {_name} 유니폼 기본값이 비어 있음: {line.Trim()}");
                return line;
            }

            // 선언부 끝의 공백과 ';' 제거 (앞쪽 들여쓰기는 유지)
            string body = decl.TrimEnd();
            if (body.EndsWith(";"))
                body = body.Substring(0, body.Length - 1).TrimEnd();

            return comment.Length > 0
                ? $"{body} = {value};  {comment}"
                : $"{body} = {value};";
        }

        private static string ExtractIncludePath(string line)
        {
            int first = line.IndexOf('"');
            int last = line.LastIndexOf('"');
            if (first < 0 || last <= first) return null;
            return line.Substring(first + 1, last - first - 1).Trim();
        }

        private string AnalysisLine(string fileName, string shaderSourceOneLine,
            HashSet<string> processedIncludes,
            out List<string> funcs, out List<string> structs)
        {
            funcs = new List<string>();
            structs = new List<string>();
            string result = "";
            string txt = shaderSourceOneLine;
            string dir = Path.GetDirectoryName(fileName);

            if (txt.TrimStart().StartsWith("#include"))
            {
                string relativePath = ExtractIncludePath(txt);
                if (relativePath == null) return "";
                string includeFileName = Path.GetFullPath(Path.Combine(dir, relativePath));

                if (processedIncludes.Contains(includeFileName))
                    return "";  // 인클루드 가드 역할
                processedIncludes.Add(includeFileName);

                if (!File.Exists(includeFileName))
                {
                    Console.WriteLine($"{Path.GetFileName(fileName)}: include 파일 없음 → {includeFileName}");
                    return "";
                }

                // ✅ 기존: File.ReadAllText() 한 방에 읽기 → nested #include 미처리
                // ✅ 수정: 라인별 재귀 처리
                var sb = new StringBuilder();
                foreach (string line in File.ReadAllLines(includeFileName))
                {
                    // #version 제거
                    if (line.TrimStart().StartsWith("#version")) continue;

                    string processed = AnalysisLine(
                        includeFileName, line, processedIncludes,
                        out List<string> nestedFuncs,
                        out List<string> nestedStructs);

                    sb.Append(processed).Append("\n");
                    funcs.AddRange(nestedFuncs);
                    structs.AddRange(nestedStructs);
                }

                result = sb.ToString();

                // 구조체 처리 (기존 로직 유지)
                // ── 구조체 처리 ─────────────────────────────────────────────
                // start/end는 '원본 inc' 기준 인덱스다.
                // 가공해서 길이가 달라진 문자열의 Length를 섞어 쓰면 뒷부분이 중복으로 남는다.
                int searchFrom = 0;
                string inc = result;
                while (true)
                {
                    int start = inc.IndexOf("struct ", searchFrom, StringComparison.Ordinal);
                    if (start < 0) break;

                    int end = inc.IndexOf("};", start, StringComparison.Ordinal);   // end = '}' 위치
                    if (end <= start)
                        throw new Exception($"glsl struct 구문 오류: {includeFileName}");

                    string stc = inc.Substring(start, end - start + 1);             // "struct ... }"

                    // 멤버 이름에 struct가 들어가도 안전하도록 선두만 교체
                    string delText = "delete" + stc.Substring("struct".Length);

                    inc = inc.Substring(0, start) + delText + inc.Substring(end + 1);
                    structs.Add(delText + ";");

                    searchFrom = start + delText.Length;                            // 치환 후 위치로 갱신
                }
                result = inc;

                // 함수 선언부 수집 (기존 로직 유지)
                foreach (string line in result.Split('\n'))
                {
                    if (!line.StartsWith("\t") && !line.StartsWith(" ")
                        && !line.StartsWith("{") && !line.StartsWith("}")
                        && !line.StartsWith("//") && line.Trim() != "")
                    {
                        string funcDeclared = line.Replace("{", "").Trim();
                        if (funcDeclared != "")
                            funcs.Add(funcDeclared.Replace("  ", "") + ";");
                    }
                }
            }
            else
            {
                result = ApplyUniformDefault(txt);
            }

            return result;
        }

        private void WriteSource(string fileName, string source)
        {
            StreamWriter sw = new StreamWriter(fileName, false);
            sw.WriteLine(source);
            sw.Close();
        }

        private uint LoadShader(string fileName, ShaderType type, bool debugWrite = true)
        {
            if (!File.Exists(fileName)) return 0;

            string[] shaderSources = LoadTextFile(fileName);

            string fullSources = String.Join("", shaderSources);
            string ext = Path.GetExtension(fileName);

            if (debugWrite)
            {
                WriteSource(fileName.Replace(ext, $"_{ext}.tmp"), fullSources);
            }

            uint shaderID = Gl.CreateShader(type);
            Gl.ShaderSource(shaderID, shaderSources);
            Gl.CompileShader(shaderID);

            int param;
            Gl.GetShader(shaderID, ShaderParameterName.CompileStatus, out param);
            string shortFileName = Path.GetFileName(fileName);
            if (param == Gl.FALSE)
            {
                // ✅ 에러 로그 추가
                StringBuilder errorLog = new StringBuilder(1024);
                Gl.GetShaderInfoLog(shaderID, 1024, out _, errorLog);

                string msg = $"--->[실패] {_name} GLSL 컴파일 실패 {type} {shaderID} {fileName}";
                ShaderManager.AddCompileMessage(msg + $" Shader Program 에러");
                ShaderManager.AddCompileMessage($"GLSL 에러 내용:\n{errorLog}"); // ← 추가
                Console.WriteLine($"GLSL 에러:\n{errorLog}");                    // ← 추가
            }
            else
            {
                string shaderName = Path.GetFileName(shortFileName);
                ShaderManager.AddCompileMessage($"**성공** {_name} GLSL 빌드 {shaderName} {type} [{shaderID}]");
            }

            return shaderID;
        }


        protected void BindAttribute(uint attribute, string variableName)
        {
            Gl.BindAttribLocation(_programID, attribute, variableName);
        }

        public void Bind()
        {
            Gl.UseProgram(_programID);
        }

        public void Unbind()
        {
            Gl.UseProgram(0);
        }

        public virtual void CleanUp()
        {
            Unbind();

            // Detach 후 Delete (순서 중요)
            DetachAndReset(ref _vertexShaderID);
            DetachAndReset(ref _fragmentShaderID);
            DetachAndReset(ref _geometryShaderID);
            DetachAndReset(ref _tcsShaderID);
            DetachAndReset(ref _tesShaderID);
            DetachAndReset(ref _computeShaderID);

            if (_programID > 0)
            {
                Gl.DeleteProgram(_programID);
                _programID = 0;
            }
        }

        private void DetachAndReset(ref uint shaderId)
        {
            if (shaderId == 0) return;
            Gl.DetachShader(_programID, shaderId);
            Gl.DeleteShader(shaderId);
            shaderId = 0;
        }

        private bool AnyShaderFileModified()
        {
            bool modified = false;

            var topLevelFiles = new[]
            {
                _vertFilename, _fragFilename, _geomFilename, _tcsFilename, _tesFilename, _compFilename
            };

            foreach (var file in topLevelFiles)
            {
                if (string.IsNullOrEmpty(file)) continue;

                // 최상위 파일 체크
                if (FileHashManager.IsFileModified(file))
                    modified = true;

                // include 파일들도 재귀적으로 체크
                foreach (var includeFile in CollectIncludeFiles(file))
                {
                    if (FileHashManager.IsFileModified(includeFile))
                        modified = true;
                }
            }

            return modified;
        }

        private void SaveCompiledShaderBinary(string shaderName, uint programID)
        {
            try
            {
                Directory.CreateDirectory(SHADER_BINARY_FOLDER);

                Gl.GetProgram(programID, ProgramProperty.ProgramBinaryLength, out int length);

                if (length > 0)
                {
                    byte[] binary = new byte[length];
                    Gl.GetProgramBinary(programID, length, out int len, out int binaryFormat, binary);

                    string binaryFile = Path.Combine(SHADER_BINARY_FOLDER, shaderName + ".bin");
                    File.WriteAllBytes(binaryFile, binary);

                    File.WriteAllText(binaryFile + ".format", binaryFormat.ToString());

                    Console.WriteLine($"셰이더 바이너리 저장 완료: {shaderName}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"셰이더 바이너리 저장 실패: {ex.Message}");
            }
        }

        private bool LoadCompiledShaderBinary(string shaderName)
        {
            string binaryFile = Path.Combine(SHADER_BINARY_FOLDER, shaderName + ".bin");
            string formatFile = binaryFile + ".format";

            if (!File.Exists(binaryFile) || !File.Exists(formatFile))
                return false;

            try
            {
                byte[] binary = File.ReadAllBytes(binaryFile);
                int format = int.Parse(File.ReadAllText(formatFile));

                _programID = Gl.CreateProgram();
                Gl.ProgramBinary(_programID, format, binary, binary.Length);

                int status;
                Gl.GetProgram(_programID, ProgramProperty.LinkStatus, out status);

                if (status == Gl.TRUE)
                {
                    ShaderManager.AddCompileMessage($"* 셰이더 바이너리 로드 성공: {_name}");
                    return true;
                }
                else
                {
                    StringBuilder infoLog = new StringBuilder(256);
                    Gl.GetProgramInfoLog(_programID, 256, out int len, infoLog);
                    ShaderManager.AddCompileMessage($"! 셰이더 바이너리 로드 실패: {infoLog.ToString()}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"! 셰이더 바이너리 로드 오류: {ex.Message}");
                return false;
            }
        }

        public virtual void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CleanUp();
            GC.SuppressFinalize(this);
        }
    }
}
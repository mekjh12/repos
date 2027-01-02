using OpenGL;
using System;

namespace Animate
{
    /// <summary>
    /// UBO(Uniform Buffer Object)로 본 행렬 배열을 한 번에 GPU에 전송한다.
    /// </summary>
    public class BoneMatrixUBO : IDisposable
    {
        private const int MAX_BONES = 160; // ani.vert의 배열 크기와 같아야 함. 사람은 몸 146개에 부착용 뼈가 더 붙는다 (256개 = 16 KB 를 넘기지 않는다)
        private const uint BINDING_POINT = 10; // uniform block 바인딩 포인트 (0=카메라, 1=조명, 2=대기, 4=그림자, 5=풀)

        private uint _uboHandle; // UBO 핸들
        private bool _isInitialized = false; // 버퍼 생성 여부

        /// <summary>UBO를 생성한다. 이미 생성했으면 아무것도 하지 않는다.</summary>
        public void Initialize()
        {
            if (_isInitialized) return;

            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);

            // Matrix4x4f = float 16개 = 64바이트
            uint bufferSize = MAX_BONES * 16 * sizeof(float);
            Gl.BufferData(BufferTarget.UniformBuffer, bufferSize, IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);

            _isInitialized = true;
        }

        /// <summary>본 행렬 배열을 업로드하고 바인딩 포인트에 연결한다.</summary>
        /// <param name="boneMatrices">업로드할 본 행렬 배열</param>
        public unsafe void UploadBoneMatrices(Matrix4x4f[] boneMatrices)
        {
            if (!_isInitialized || boneMatrices == null || boneMatrices.Length == 0) return;

            int matrixCount = Math.Min(boneMatrices.Length, MAX_BONES);

            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            fixed (Matrix4x4f* matrixPtr = boneMatrices)
            {
                uint dataSize = (uint)(matrixCount * sizeof(Matrix4x4f));
                Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, dataSize, new IntPtr(matrixPtr));
            }
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);

            // 다른 UBO가 같은 바인딩 포인트를 썼을 수 있으므로 매번 다시 연결한다.
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);
        }

        /// <summary>셰이더의 uniform block을 바인딩 포인트에 연결한다.</summary>
        /// <param name="shaderProgram">셰이더 프로그램 ID</param>
        /// <param name="blockName">uniform block 이름</param>
        public void BindToShader(uint shaderProgram, string blockName = "BoneMatrices")
        {
            uint blockIndex = Gl.GetUniformBlockIndex(shaderProgram, blockName);

            if (blockIndex == Gl.INVALID_INDEX)
            {
                Console.WriteLine($"[경고] uniform block '{blockName}'이 셰이더 {shaderProgram}에 없습니다.");
                return;
            }

            Gl.UniformBlockBinding(shaderProgram, blockIndex, BINDING_POINT);
        }

        public void Dispose()
        {
            if (!_isInitialized) return;

            Gl.DeleteBuffers(_uboHandle);
            _uboHandle = 0;
            _isInitialized = false;
        }
    }
}
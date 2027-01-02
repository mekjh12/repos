using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Animate
{
    /// <summary>
    /// # 여러 사람 그리기 (CrowdRenderer)
    /// 마을 사람처럼 옷 조각을 함께 쓰는 사람들을 조각마다 **한 번의 명령**으로 그린다
    /// > 한 사람씩 그리면 조각이 열 개가 넘어, 40명에 그림자까지 천 번이 넘는 명령이 나간다. GPU 는 쉬는데 드라이버가 밀린다
    ///
    /// ## 한 프레임
    /// 1. `Begin` -> 사람마다 `Add` -> `Upload` : 모두의 뼈를 한 번만 올린다
    /// 2. 그릴 때마다(G-버퍼, 그림자 단계마다) `BeginPass` -> 사람마다 `AddParts` -> `Draw`
    ///
    /// ---
    /// ! 자세가 모두 정해진 뒤에 `Add` 한다
    /// ! 깊이, 스텐실 같은 상태는 부르는 쪽에서 정한다. 컬링은 끄고 그린 뒤 다시 켠다
    /// </summary>
    public sealed class CrowdRenderer : IDisposable
    {
        private const int BONES = 160;                              // 한 사람의 뼈 수. crowd.vert 와 같게
        private const int PERSON_MATRICES = BONES + 1;              // 한 사람의 행렬 수: 뼈, 모델 행렬
        private const int PART_FLOATS = 8;                          // 조각 하나의 크기: 물감 4, 사람 번호 1, 빈칸 3
        private const uint BINDING_PEOPLE = 10;                     // 뼈 버퍼 (SSBO)
        private const uint BINDING_PARTS = 15;                      // 조각 버퍼 (SSBO)

        // 모델 하나를 입은 사람들
        private sealed class Batch
        {
            public TexturedModel Model;                             // 그릴 모델
            public readonly List<int> People = new List<int>();     // 사람 번호
            public readonly List<Vertex4f> Dyes = new List<Vertex4f>();     // 같은 차례의 물감
        }

        private readonly CrowdShader _shader;                       // 셰이더
        private readonly Dictionary<Human, int> _slots = new Dictionary<Human, int>();      // 이번 프레임의 사람 번호
        private readonly Dictionary<TexturedModel, Batch> _batches = new Dictionary<TexturedModel, Batch>();    // 모델마다의 묶음 (재사용)
        private readonly List<Batch> _active = new List<Batch>();   // 이번에 그릴 묶음
        private Matrix4x4f[] _people = new Matrix4x4f[PERSON_MATRICES * 16];    // 올릴 행렬
        private float[] _parts = new float[PART_FLOATS * 256];      // 올릴 조각
        private uint _peopleBuffer;                                 // 뼈 버퍼
        private uint _partBuffer;                                   // 조각 버퍼

        /// <summary>이번 프레임에 나간 그리기 명령의 수 (그림자 포함)</summary>
        public int DrawCount { get; private set; }

        /// <summary>한 사람씩 그렸다면 나갔을 명령의 수</summary>
        public int PartCount { get; private set; }

        /// <summary>이번 프레임에 담은 사람의 수</summary>
        public int PersonCount => _slots.Count;

        /// <summary>셰이더와 버퍼를 만든다 (GL 컨텍스트 필요)</summary>
        /// <param name="projectPath">솔루션 폴더</param>
        public CrowdRenderer(string projectPath)
        {
            _shader = new CrowdShader(projectPath);
            _peopleBuffer = Gl.GenBuffer();
            _partBuffer = Gl.GenBuffer();
        }

        /// <summary>새 프레임을 시작한다.</summary>
        public void Begin()
        {
            _slots.Clear();
            DrawCount = 0;
            PartCount = 0;
        }

        /// <summary>한 사람의 지금 자세를 담는다.</summary>
        public void Add(Human human)
        {
            int slot = _slots.Count;
            int start = slot * PERSON_MATRICES;
            if (start + PERSON_MATRICES > _people.Length) Array.Resize(ref _people, _people.Length * 2);

            Array.Copy(human.AnimatedTransforms, 0, _people, start, Math.Min(BONES, human.AnimatedTransforms.Length));
            _people[start + BONES] = human.ModelMatrix;
            _slots.Add(human, slot);
        }

        /// <summary>담은 사람들의 뼈를 GPU 에 올린다.</summary>
        public unsafe void Upload()
        {
            if (_slots.Count == 0) return;

            uint size = (uint)(_slots.Count * PERSON_MATRICES * sizeof(Matrix4x4f));
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _peopleBuffer);
            fixed (Matrix4x4f* pointer = _people)
                Gl.BufferData(BufferTarget.ShaderStorageBuffer, size, new IntPtr(pointer), BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>이번 프레임에 담은 사람인가</summary>
        public bool Contains(Human human) => _slots.ContainsKey(human);

        /// <summary>그릴 것을 모으기 시작한다.</summary>
        public void BeginPass()
        {
            for (int i = 0; i < _active.Count; i++)
            {
                _active[i].People.Clear();
                _active[i].Dyes.Clear();
            }
            _active.Clear();
        }

        /// <summary>한 사람의 몸과 옷을 그릴 것에 넣는다. `Add` 한 사람이 아니면 아무것도 하지 않는다.</summary>
        /// <param name="human">사람</param>
        /// <param name="isFar">가벼운 모양으로 그리는가</param>
        public void AddParts(Human human, bool isFar)
        {
            Outfit outfit = human.Outfit;
            if (outfit == null || !_slots.TryGetValue(human, out int slot)) return;

            List<TexturedModel> models = isFar ? outfit.FarModels : outfit.Models;
            List<Vertex4f> dyes = isFar ? outfit.FarDyes : outfit.Dyes;
            for (int i = 0; i < models.Count; i++)
            {
                if (!_batches.TryGetValue(models[i], out Batch batch))
                {
                    batch = new Batch { Model = models[i] };
                    _batches.Add(models[i], batch);
                }
                if (batch.People.Count == 0) _active.Add(batch);
                batch.People.Add(slot);
                batch.Dyes.Add(dyes[i]);
            }
        }

        /// <summary>모은 것을 그린다.</summary>
        /// <param name="viewProj">뷰-투영 행렬. 카메라 UBO 는 미리 맞추어 둔다</param>
        public void Draw(Matrix4x4f viewProj)
        {
            if (_active.Count == 0) return;

            UploadParts();
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PEOPLE, _peopleBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PARTS, _partBuffer);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            Gl.Disable(EnableCap.CullFace);

            _shader.Bind();
            _shader.LoadVPMatrix(viewProj);
            int first = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                TexturedModel model = _active[i].Model;
                int count = _active[i].People.Count;
                Gl.BindVertexArray(model.VAO);
                Renderer3d.EnableSkinAttributes();
                _shader.LoadFirstPart(first);
                if (model.Texture != null) _shader.LoadDiffuseMap(model.Texture.TextureID);

                if (model.IsDrawElement) Gl.DrawElementsInstanced(PrimitiveType.Triangles, model.VertexCount, DrawElementsType.UnsignedInt, IntPtr.Zero, count);
                else Gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, model.VertexCount, count);
                first += count;
            }
            DrawCount += _active.Count;
            PartCount += first;
            Gl.BindVertexArray(0);
            _shader.Unbind();

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PEOPLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PARTS, 0);
            Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>셰이더와 버퍼를 지운다.</summary>
        public void Dispose()
        {
            if (_peopleBuffer != 0) Gl.DeleteBuffers(_peopleBuffer, _partBuffer);
            _peopleBuffer = 0;
            _partBuffer = 0;
            _shader.Dispose();
        }

        private void UploadParts()
        {
            int index = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                Batch batch = _active[i];
                for (int j = 0; j < batch.People.Count; j++)
                {
                    if (index + PART_FLOATS > _parts.Length) Array.Resize(ref _parts, _parts.Length * 2);
                    Vertex4f dye = batch.Dyes[j];
                    _parts[index] = dye.x;
                    _parts[index + 1] = dye.y;
                    _parts[index + 2] = dye.z;
                    _parts[index + 3] = dye.w;
                    _parts[index + 4] = batch.People[j];
                    index += PART_FLOATS;
                }
            }

            // 앞 패스가 아직 읽고 있을 수 있으므로 매번 새로 잡는다
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _partBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(index * sizeof(float)), _parts, BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }
    }
}

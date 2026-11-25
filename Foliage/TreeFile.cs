using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace Foliage.LSystem
{
    // =====================================================================
    //  .ftree — 바람 애니메이션 데이터를 보존하는 나무 메시 바이너리 포맷
    //
    //  [파일 헤더 16B]
    //    char[4] magic   = "FTRE"
    //    u16     major   = 1   (다르면 읽지 않음)
    //    u16     minor   = 0   (늘어나도 하위 호환)
    //    u32     chunkCount
    //    u32     reserved = 0
    //
    //  [청크] × chunkCount   — 모르는 청크는 건너뛴다 (앞으로 확장 가능)
    //    char[4] id
    //    u32     flags        bit0 = Deflate 압축
    //    u32     storedSize   디스크에 저장된 payload 바이트
    //    u32     rawSize      압축 해제 후 바이트
    //    byte[storedSize] payload,  4바이트 정렬 패딩
    //
    //  청크 목록 (필수 *)
    //    META *  프리셋·세대·시드·스케일·높이·바운딩박스·생성시각
    //    VFMT *  정점 레이아웃 (속성별 location / 성분 수 / 의미)
    //    VBUF *  정점 버퍼 float32 × (vertexCount × stride)   ← 바람 데이터 포함
    //    IBUF *  인덱스 버퍼 (u16 또는 u32)
    //    SUBM *  서브메시 (줄기/잎/열매/꽃 구간 + 재질 번호)   ← 1.1 부터 열매·꽃 종류 추가
    //    MATL    재질 (텍스처 번호, 알파 컷오프, 양면, UV 반복, 색조)
    //    TEXR    텍스처 원본 파일 바이트 (PNG/JPG/DDS/TGA/BMP 그대로)
    //    LSYS    L-System 문자열 (다시 생성·편집용)
    //    OPTS    TreeLoaderOptions 값 (key → float)
    //    LTEX    (웹 편집기 전용) 생성 텍스처 파라미터 — 여기서는 건너뛴다
    //
    //  LOD1 이상 (웹 편집기가 LOD0·1·2 를 한 파일에 담는다. flags bit8~11 = LOD 번호 1..15)
    //    LVBF  정점 버퍼 (VBUF 와 같은 내용)       LIBF  인덱스 버퍼 (IBUF 와 같은 내용)
    //    LSUB  서브메시 (SUBM 와 같은 내용)        LMAT  재질 (MATL, 선택 — 없으면 LOD0 재질)
    //    LTXR  추가 텍스처 (TEXR, 선택)            VFMT·META 는 LOD0 것을 함께 쓴다.
    //    LMAT 의 텍스처 번호 = [LOD0 TEXR 목록] + [이 LOD 의 LTXR 목록] 을 이은 목록의 번호.
    //    예전 로더는 이 청크를 건너뛰고 LOD0 만 읽는다.
    //
    //  모든 숫자는 little-endian. 문자열 = u16 바이트 길이 + UTF-8.
    // =====================================================================


    /// <summary>정점 속성 의미 (VFMT 청크).</summary>
    public enum VertexSemantic : byte
    {
        Position = 0,    // vec3
        Normal = 1,      // vec3
        Pivot1 = 2,      // vec4  xyz = 1차 가지 부착점, w = 1차 위상
        BranchDir1 = 3,  // vec3
        Wind = 4,        // vec3  x = 1차 가중치, y = 잎 가중치, z = 잎 위상
        Pivot2 = 5,      // vec4  xyz = 2차 가지 부착점, w = 2차 위상
        BranchDir2 = 6,  // vec4  xyz = 2차 가지 방향, w = 2차 가중치
        TexCoord = 7,    // vec2
        Unknown = 255,
    }

    public enum TextureEncoding : byte { Png = 0, Jpeg = 1, Dds = 2, Tga = 3, Bmp = 4, Unknown = 255 }
    public enum SubmeshKind : byte { Bark = 0, Leaf = 1, Fruit = 2, Flower = 3 }

    public class TreeTexture
    {
        public string Name = "";
        public TextureEncoding Encoding;
        /// <summary>원본 이미지 파일 바이트 (디코딩하지 않은 그대로).</summary>
        public byte[] Data;

        /// <summary>디코딩용 스트림. 예) new System.Drawing.Bitmap(tex.OpenStream())</summary>
        public Stream OpenStream() => new MemoryStream(Data, false);

        /// <summary>
        /// 기존 파일 기반 텍스처 로더를 쓰려면 디스크로 꺼낸다. 저장된 경로를 반환.
        /// 같은 내용의 파일이 이미 있으면 다시 쓰지 않는다 (로더가 파일을 잡고 있어도 안전).
        /// </summary>
        public string ExtractTo(string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, Path.GetFileName(Name));
            if (!SameContent(path, Data))
                File.WriteAllBytes(path, Data);
            return path;
        }

        private static bool SameContent(string path, byte[] data)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != data.Length) return false;
            byte[] old = File.ReadAllBytes(path);
            for (int i = 0; i < old.Length; i++)
                if (old[i] != data[i]) return false;
            return true;
        }
    }

    public class TreeMaterial
    {
        public string Name = "";
        /// <summary>Textures 인덱스. -1 = 텍스처 없음.</summary>
        public int DiffuseTexture = -1;
        public bool TwoSided;
        /// <summary>알파 테스트 기준값. 0 = 끔.</summary>
        public float AlphaCutoff;
        public float URepeat = 1f, VRepeat = 1f;
        public float[] Tint = { 1f, 1f, 1f, 1f };
    }

    public struct TreeSubmesh
    {
        public SubmeshKind Kind;
        public int Material;
        public int IndexStart;
        public int IndexCount;
    }

    /// <summary>.ftree 파일 한 개의 전체 내용.</summary>
    public class TreeFileData
    {
        // META
        public int PresetKind = -1;
        public string PresetName = "";
        public int Generations;
        public int LSystemSeed;
        public int MeshSeed;
        public float Scale = 0.05f;
        public float[] BoundsMin = new float[3];
        public float[] BoundsMax = new float[3];
        public DateTime CreatedUtc = DateTime.UtcNow;

        public TreeMeshData Mesh;
        public List<TreeSubmesh> Submeshes = new List<TreeSubmesh>();
        public List<TreeMaterial> Materials = new List<TreeMaterial>();
        public List<TreeTexture> Textures = new List<TreeTexture>();

        /// <summary>선택: 다시 생성·편집용 L-System 문자열.</summary>
        public string LSystem;
        /// <summary>선택: 메시 생성에 쓴 TreeLoaderOptions 값.</summary>
        public Dictionary<string, float> Options;

        /// <summary>
        /// 파일에 함께 저장된 LOD1 이상 메시 (키 = LOD 번호). 없으면 비어 있다 → 호출 측이 LSystem 으로 다시 만든다.
        /// LOD0 은 Mesh / Submeshes / Materials / Textures 그대로다.
        /// </summary>
        public Dictionary<int, TreeLodData> Lods = new Dictionary<int, TreeLodData>();
    }

    /// <summary>.ftree 에 함께 저장된 LOD 하나 (LOD1 이상).</summary>
    public class TreeLodData
    {
        public TreeMeshData Mesh = new TreeMeshData();
        public List<TreeSubmesh> Submeshes = new List<TreeSubmesh>();
        /// <summary>읽은 뒤: 이 LOD 의 재질 (LMAT 가 없으면 LOD0 재질 목록과 같은 것).</summary>
        public List<TreeMaterial> Materials = new List<TreeMaterial>();
        /// <summary>읽은 뒤: 재질의 DiffuseTexture 가 가리키는 목록 = LOD0 텍스처 + 이 LOD 의 추가 텍스처.</summary>
        public List<TreeTexture> Textures = new List<TreeTexture>();

        // 읽는 중에만 쓰는 값
        internal List<TreeTexture> ExtraTextures = new List<TreeTexture>();
        internal bool HasMaterials, HasVbuf, HasIbuf;

        /// <summary>서브메시 종류의 첫 번째 것에 연결된 텍스처 (없으면 null).</summary>
        public TreeTexture TextureOf(SubmeshKind kind)
        {
            foreach (TreeSubmesh sub in Submeshes)
            {
                if (sub.Kind != kind) continue;
                if (sub.Material < 0 || sub.Material >= Materials.Count) return null;
                int t = Materials[sub.Material].DiffuseTexture;
                return t >= 0 && t < Textures.Count ? Textures[t] : null;
            }
            return null;
        }
    }

    public static class TreeFile
    {
        public const ushort VersionMajor = 1;
        /// <summary>1 : SubmeshKind.Fruit / Flower 추가 (청크 구조는 1.0과 같음).</summary>
        public const ushort VersionMinor = 1;
        private const uint FLAG_DEFLATE = 1;

        // 기본 레이아웃(TreeLoader stride 26)의 속성 의미
        private static readonly VertexSemantic[] DefaultSemantics =
        {
            VertexSemantic.Position, VertexSemantic.Normal, VertexSemantic.Pivot1, VertexSemantic.BranchDir1,
            VertexSemantic.Wind, VertexSemantic.Pivot2, VertexSemantic.BranchDir2, VertexSemantic.TexCoord,
        };

        // =================================================================
        //  만들기 헬퍼
        // =================================================================

        /// <summary>
        /// 메시 + 텍스처 파일 경로로 기본 구성(줄기/잎/열매/꽃 서브메시, 재질, 텍스처 내장)을 만든다.
        /// 텍스처 경로가 null/없는 파일이면 해당 재질은 텍스처 없음.
        /// 열매·꽃 서브메시와 재질은 메시에 해당 구간이 있을 때만 추가된다.
        /// </summary>
        public static TreeFileData Create(TreeMeshData mesh, string barkTexturePath, string leafTexturePath,
            TreeLoaderOptions opt = null, string fruitTexturePath = null, string flowerTexturePath = null)
        {
            var d = new TreeFileData { Mesh = mesh };
            if (opt != null)
            {
                d.Scale = opt.Scale;
                d.MeshSeed = opt.Seed;
                d.Options = OptionsToDictionary(opt);
            }

            int barkTex = AddTexture(d, barkTexturePath);
            int leafTex = AddTexture(d, leafTexturePath);

            d.Materials.Add(new TreeMaterial
            {
                Name = "Bark",
                DiffuseTexture = barkTex,
                TwoSided = false,
                AlphaCutoff = 0f,
                URepeat = opt != null ? opt.BarkURepeat : 1f,
                VRepeat = opt != null ? opt.BarkVRepeat : 1f,
            });
            d.Materials.Add(new TreeMaterial
            {
                Name = "Leaf",
                DiffuseTexture = leafTex,
                TwoSided = true,
                AlphaCutoff = 0.5f,
            });

            // ── 서브메시 구간: 줄기 → 잎 → 열매 → 꽃 (전체 인덱스 수를 넘지 않게 자른다) ──
            int total = mesh.Indices.Length;
            int cursor = 0;
            int stem = Take(ref cursor, mesh.StemIndexCount, total);
            int leaf = Take(ref cursor, mesh.EffectiveLeafIndexCount, total);
            int fruit = Take(ref cursor, mesh.FruitIndexCount, total);
            int flower = Take(ref cursor, mesh.FlowerIndexCount, total);

            d.Submeshes.Add(new TreeSubmesh { Kind = SubmeshKind.Bark, Material = 0, IndexStart = 0, IndexCount = stem });
            if (leaf > 0)
                d.Submeshes.Add(new TreeSubmesh { Kind = SubmeshKind.Leaf, Material = 1, IndexStart = stem, IndexCount = leaf });

            if (fruit > 0)
            {
                d.Materials.Add(new TreeMaterial
                {
                    Name = "Fruit",
                    DiffuseTexture = AddTexture(d, fruitTexturePath),
                    TwoSided = true,
                    AlphaCutoff = 0.5f,
                });
                d.Submeshes.Add(new TreeSubmesh
                {
                    Kind = SubmeshKind.Fruit,
                    Material = d.Materials.Count - 1,
                    IndexStart = stem + leaf,
                    IndexCount = fruit,
                });
            }

            if (flower > 0)
            {
                d.Materials.Add(new TreeMaterial
                {
                    Name = "Flower",
                    DiffuseTexture = AddTexture(d, flowerTexturePath),
                    TwoSided = true,
                    AlphaCutoff = 0.5f,
                });
                d.Submeshes.Add(new TreeSubmesh
                {
                    Kind = SubmeshKind.Flower,
                    Material = d.Materials.Count - 1,
                    IndexStart = stem + leaf + fruit,
                    IndexCount = flower,
                });
            }

            ComputeBounds(mesh, d.BoundsMin, d.BoundsMax);
            return d;
        }

        /// <summary>cursor부터 count개를 잡되 total을 넘지 않게 자른다. 잡은 개수를 반환하고 cursor를 옮긴다.</summary>
        private static int Take(ref int cursor, int count, int total)
        {
            int n = Math.Max(0, Math.Min(count, total - cursor));
            cursor += n;
            return n;
        }

        /// <summary>텍스처 파일을 내장 목록에 추가하고 인덱스를 반환 (같은 이름은 한 번만).</summary>
        public static int AddTexture(TreeFileData d, string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return -1;
            string name = Path.GetFileName(path);
            for (int i = 0; i < d.Textures.Count; i++)
                if (string.Equals(d.Textures[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;

            d.Textures.Add(new TreeTexture
            {
                Name = name,
                Encoding = EncodingFromExtension(Path.GetExtension(path)),
                Data = File.ReadAllBytes(path),
            });
            return d.Textures.Count - 1;
        }

        public static void ComputeBounds(TreeMeshData mesh, float[] min, float[] max)
        {
            int stride = mesh.Stride, n = mesh.VertexCount;
            if (n == 0) { for (int k = 0; k < 3; k++) min[k] = max[k] = 0f; return; }
            for (int k = 0; k < 3; k++) { min[k] = float.MaxValue; max[k] = float.MinValue; }
            for (int i = 0; i < n; i++)
                for (int k = 0; k < 3; k++)
                {
                    float v = mesh.Vertices[i * stride + k];   // 속성 0 = 위치
                    if (v < min[k]) min[k] = v;
                    if (v > max[k]) max[k] = v;
                }
        }

        // =================================================================
        //  쓰기
        // =================================================================

        /// <param name="compress">VBUF/IBUF/LSYS를 Deflate로 압축 (보통 20~40% 감소).</param>
        public static void Write(string path, TreeFileData d, bool compress = true)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                Write(fs, d, compress);
        }

        public static void Write(Stream stream, TreeFileData d, bool compress = true)
        {
            if (d.Mesh == null || d.Mesh.Vertices == null || d.Mesh.Indices == null)
                throw new ArgumentException("Mesh(Vertices, Indices)가 비어 있습니다.");
            if (!BitConverter.IsLittleEndian)
                throw new NotSupportedException("little-endian 시스템만 지원합니다.");

            var chunks = new List<KeyValuePair<string, byte[]>>();
            var compressFlags = new List<bool>();
            void Add(string id, byte[] payload, bool deflate) { chunks.Add(new KeyValuePair<string, byte[]>(id, payload)); compressFlags.Add(deflate); }

            Add("META", BuildMeta(d), false);
            Add("VFMT", BuildVfmt(d.Mesh), false);
            Add("VBUF", BuildVbuf(d.Mesh), compress);
            Add("IBUF", BuildIbuf(d.Mesh), compress);
            Add("SUBM", BuildSubm(d), false);
            if (d.Materials.Count > 0) Add("MATL", BuildMatl(d), false);
            if (d.Textures.Count > 0) Add("TEXR", BuildTexr(d), false);   // PNG/JPG는 이미 압축됨
            if (!string.IsNullOrEmpty(d.LSystem)) Add("LSYS", BuildLsys(d), compress);
            if (d.Options != null && d.Options.Count > 0) Add("OPTS", BuildOpts(d), false);

            var w = new BinaryWriter(stream, Encoding.UTF8, true);
            w.Write(Encoding.ASCII.GetBytes("FTRE"));
            w.Write(VersionMajor);
            w.Write(VersionMinor);
            w.Write((uint)chunks.Count);
            w.Write(0u);

            for (int i = 0; i < chunks.Count; i++)
            {
                byte[] raw = chunks[i].Value;
                byte[] stored = raw;
                uint flags = 0;
                if (compressFlags[i])
                {
                    byte[] z = Deflate(raw);
                    if (z.Length < raw.Length) { stored = z; flags |= FLAG_DEFLATE; }
                }
                w.Write(Encoding.ASCII.GetBytes(chunks[i].Key));
                w.Write(flags);
                w.Write((uint)stored.Length);
                w.Write((uint)raw.Length);
                w.Write(stored);
                int pad = (4 - (stored.Length & 3)) & 3;
                for (int p = 0; p < pad; p++) w.Write((byte)0);
            }
            w.Flush();
        }

        private static byte[] BuildMeta(TreeFileData d)
        {
            return Payload(w =>
            {
                w.Write(d.PresetKind);
                w.Write(d.Generations);
                w.Write(d.LSystemSeed);
                w.Write(d.MeshSeed);
                w.Write(d.Scale);
                w.Write(d.Mesh.TreeHeight);
                for (int k = 0; k < 3; k++) w.Write(d.BoundsMin[k]);
                for (int k = 0; k < 3; k++) w.Write(d.BoundsMax[k]);
                w.Write(d.CreatedUtc.ToUniversalTime().Ticks);
                WriteStr(w, d.PresetName);
            });
        }

        private static byte[] BuildVfmt(TreeMeshData m)
        {
            return Payload(w =>
            {
                w.Write((ushort)m.Stride);
                w.Write((ushort)m.SplitOpt.Length);
                int offset = 0;
                for (int i = 0; i < m.SplitOpt.Length; i++)
                {
                    w.Write((byte)i);                       // location
                    w.Write((byte)m.SplitOpt[i]);           // 성분 수
                    w.Write((byte)(i < DefaultSemantics.Length && m.SplitOpt.Length == DefaultSemantics.Length
                        ? DefaultSemantics[i] : VertexSemantic.Unknown));
                    w.Write((byte)0);                       // 타입: 0 = float32
                    w.Write((ushort)offset);                // 정점 안 오프셋(float 단위)
                    w.Write((ushort)0);                     // 예약
                    offset += m.SplitOpt[i];
                }
            });
        }

        private static byte[] BuildVbuf(TreeMeshData m)
        {
            var bytes = new byte[8 + m.Vertices.Length * 4];
            BitConverter.GetBytes((uint)m.VertexCount).CopyTo(bytes, 0);
            BitConverter.GetBytes((uint)m.Stride).CopyTo(bytes, 4);
            Buffer.BlockCopy(m.Vertices, 0, bytes, 8, m.Vertices.Length * 4);
            return bytes;
        }

        private static byte[] BuildIbuf(TreeMeshData m)
        {
            bool small = m.VertexCount <= ushort.MaxValue + 1;
            int size = small ? 2 : 4;
            var bytes = new byte[8 + m.Indices.Length * size];
            bytes[0] = (byte)size;                                  // 1..3 = 패딩
            BitConverter.GetBytes((uint)m.Indices.Length).CopyTo(bytes, 4);
            if (small)
            {
                var tmp = new ushort[m.Indices.Length];
                for (int i = 0; i < tmp.Length; i++) tmp[i] = (ushort)m.Indices[i];
                Buffer.BlockCopy(tmp, 0, bytes, 8, tmp.Length * 2);
            }
            else Buffer.BlockCopy(m.Indices, 0, bytes, 8, m.Indices.Length * 4);
            return bytes;
        }

        private static byte[] BuildSubm(TreeFileData d)
        {
            return Payload(w =>
            {
                w.Write((ushort)d.Submeshes.Count);
                foreach (var s in d.Submeshes)
                {
                    w.Write((byte)s.Kind);
                    w.Write((byte)0);
                    w.Write((ushort)s.Material);
                    w.Write((uint)s.IndexStart);
                    w.Write((uint)s.IndexCount);
                }
            });
        }

        private static byte[] BuildMatl(TreeFileData d)
        {
            return Payload(w =>
            {
                w.Write((ushort)d.Materials.Count);
                foreach (var m in d.Materials)
                {
                    WriteStr(w, m.Name);
                    w.Write((short)m.DiffuseTexture);
                    w.Write((byte)(m.TwoSided ? 1 : 0));
                    w.Write((byte)0);
                    w.Write(m.AlphaCutoff);
                    w.Write(m.URepeat);
                    w.Write(m.VRepeat);
                    for (int k = 0; k < 4; k++) w.Write(m.Tint != null && k < m.Tint.Length ? m.Tint[k] : 1f);
                }
            });
        }

        private static byte[] BuildTexr(TreeFileData d)
        {
            return Payload(w =>
            {
                w.Write((ushort)d.Textures.Count);
                foreach (var t in d.Textures)
                {
                    WriteStr(w, t.Name);
                    w.Write((byte)t.Encoding);
                    w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
                    w.Write((uint)t.Data.Length);
                    w.Write(t.Data);
                }
            });
        }

        private static byte[] BuildLsys(TreeFileData d)
        {
            byte[] s = Encoding.UTF8.GetBytes(d.LSystem);
            return Payload(w => { w.Write((uint)s.Length); w.Write(s); });
        }

        private static byte[] BuildOpts(TreeFileData d)
        {
            return Payload(w =>
            {
                w.Write((ushort)d.Options.Count);
                foreach (var kv in d.Options) { WriteStr(w, kv.Key); w.Write(kv.Value); }
            });
        }

        // =================================================================
        //  읽기
        // =================================================================

        public static TreeFileData Read(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                return Read(fs);
        }

        public static TreeFileData Read(Stream stream)
        {
            if (!BitConverter.IsLittleEndian)
                throw new NotSupportedException("little-endian 시스템만 지원합니다.");

            var r = new BinaryReader(stream, Encoding.UTF8, true);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "FTRE")
                throw new InvalidDataException(".ftree 파일이 아닙니다.");
            ushort major = r.ReadUInt16();
            r.ReadUInt16();                                  // minor
            if (major != VersionMajor)
                throw new InvalidDataException($"지원하지 않는 버전입니다: {major}.x");
            uint chunkCount = r.ReadUInt32();
            r.ReadUInt32();

            var d = new TreeFileData { Mesh = new TreeMeshData() };
            bool hasMeta = false, hasVbuf = false, hasIbuf = false;
            float height = 0f;

            for (uint c = 0; c < chunkCount; c++)
            {
                string id = Encoding.ASCII.GetString(r.ReadBytes(4));
                uint flags = r.ReadUInt32();
                uint storedSize = r.ReadUInt32();
                uint rawSize = r.ReadUInt32();
                byte[] stored = r.ReadBytes((int)storedSize);
                if (stored.Length != storedSize) throw new EndOfStreamException($"{id} 청크가 잘렸습니다.");
                int pad = (int)((4 - (storedSize & 3)) & 3);
                if (pad > 0) r.ReadBytes(pad);

                byte[] raw = (flags & FLAG_DEFLATE) != 0 ? Inflate(stored, (int)rawSize) : stored;
                var pr = new BinaryReader(new MemoryStream(raw), Encoding.UTF8);
                int lodNo = (int)((flags >> 8) & 0xF);          // LOD1 이상 청크(LVBF…)의 LOD 번호

                switch (id)
                {
                    case "META":
                        d.PresetKind = pr.ReadInt32();
                        d.Generations = pr.ReadInt32();
                        d.LSystemSeed = pr.ReadInt32();
                        d.MeshSeed = pr.ReadInt32();
                        d.Scale = pr.ReadSingle();
                        height = pr.ReadSingle();
                        for (int k = 0; k < 3; k++) d.BoundsMin[k] = pr.ReadSingle();
                        for (int k = 0; k < 3; k++) d.BoundsMax[k] = pr.ReadSingle();
                        d.CreatedUtc = new DateTime(pr.ReadInt64(), DateTimeKind.Utc);
                        d.PresetName = ReadStr(pr);
                        hasMeta = true;
                        break;

                    case "VFMT":
                        {
                            pr.ReadUInt16();                     // stride
                            int count = pr.ReadUInt16();
                            var split = new int[count];
                            for (int i = 0; i < count; i++)
                            {
                                pr.ReadByte();                   // location
                                split[i] = pr.ReadByte();        // 성분 수
                                pr.ReadByte();                   // semantic
                                if (pr.ReadByte() != 0) throw new InvalidDataException("float32 이외 정점 타입은 아직 지원하지 않습니다.");
                                pr.ReadUInt16(); pr.ReadUInt16();
                            }
                            d.Mesh.SplitOpt = split;
                            break;
                        }

                    case "VBUF":
                        {
                            int vcount = (int)pr.ReadUInt32();
                            int stride = (int)pr.ReadUInt32();
                            var verts = new float[vcount * stride];
                            Buffer.BlockCopy(raw, 8, verts, 0, verts.Length * 4);
                            d.Mesh.Vertices = verts;
                            hasVbuf = true;
                            break;
                        }

                    case "IBUF":
                        {
                            int size = raw[0];
                            int count = (int)BitConverter.ToUInt32(raw, 4);
                            var idx = new uint[count];
                            if (size == 2)
                            {
                                var tmp = new ushort[count];
                                Buffer.BlockCopy(raw, 8, tmp, 0, count * 2);
                                for (int i = 0; i < count; i++) idx[i] = tmp[i];
                            }
                            else Buffer.BlockCopy(raw, 8, idx, 0, count * 4);
                            d.Mesh.Indices = idx;
                            hasIbuf = true;
                            break;
                        }

                    case "SUBM":
                        {
                            int n = pr.ReadUInt16();
                            for (int i = 0; i < n; i++)
                            {
                                var s = new TreeSubmesh { Kind = (SubmeshKind)pr.ReadByte() };
                                pr.ReadByte();
                                s.Material = pr.ReadUInt16();
                                s.IndexStart = (int)pr.ReadUInt32();
                                s.IndexCount = (int)pr.ReadUInt32();
                                d.Submeshes.Add(s);
                            }
                            break;
                        }

                    case "MATL":
                        {
                            int n = pr.ReadUInt16();
                            for (int i = 0; i < n; i++)
                            {
                                var m = new TreeMaterial { Name = ReadStr(pr), DiffuseTexture = pr.ReadInt16() };
                                m.TwoSided = pr.ReadByte() != 0;
                                pr.ReadByte();
                                m.AlphaCutoff = pr.ReadSingle();
                                m.URepeat = pr.ReadSingle();
                                m.VRepeat = pr.ReadSingle();
                                m.Tint = new float[4];
                                for (int k = 0; k < 4; k++) m.Tint[k] = pr.ReadSingle();
                                d.Materials.Add(m);
                            }
                            break;
                        }

                    case "TEXR":
                        {
                            int n = pr.ReadUInt16();
                            for (int i = 0; i < n; i++)
                            {
                                var t = new TreeTexture { Name = ReadStr(pr), Encoding = (TextureEncoding)pr.ReadByte() };
                                pr.ReadBytes(3);
                                int len = (int)pr.ReadUInt32();
                                t.Data = pr.ReadBytes(len);
                                d.Textures.Add(t);
                            }
                            break;
                        }

                    case "LSYS":
                        {
                            int len = (int)pr.ReadUInt32();
                            d.LSystem = Encoding.UTF8.GetString(pr.ReadBytes(len));
                            break;
                        }

                    case "OPTS":
                        {
                            int n = pr.ReadUInt16();
                            d.Options = new Dictionary<string, float>();
                            for (int i = 0; i < n; i++) d.Options[ReadStr(pr)] = pr.ReadSingle();
                            break;
                        }

                    // ── LOD1 이상 (웹 편집기가 한 파일에 함께 저장) ──
                    case "LVBF":
                        if (lodNo >= 1) { TreeLodData ld = GetLod(d, lodNo); ld.Mesh.Vertices = ParseVbuf(raw); ld.HasVbuf = true; }
                        break;

                    case "LIBF":
                        if (lodNo >= 1) { TreeLodData ld = GetLod(d, lodNo); ld.Mesh.Indices = ParseIbuf(raw); ld.HasIbuf = true; }
                        break;

                    case "LSUB":
                        if (lodNo >= 1) ParseSubm(pr, GetLod(d, lodNo).Submeshes);
                        break;

                    case "LMAT":
                        if (lodNo >= 1) { TreeLodData ld = GetLod(d, lodNo); ParseMatl(pr, ld.Materials); ld.HasMaterials = true; }
                        break;

                    case "LTXR":
                        if (lodNo >= 1) ParseTexr(pr, GetLod(d, lodNo).ExtraTextures);
                        break;

                    default:
                        break;   // 모르는 청크(LTEX 포함): 무시 (상위 버전 호환)
                }
            }

            if (!hasMeta || !hasVbuf || !hasIbuf)
                throw new InvalidDataException("필수 청크(META/VBUF/IBUF)가 없습니다.");

            d.Mesh.TreeHeight = height;
            // 구간 인덱스 수 복원 (SUBM). 1.0 파일은 Bark/Leaf만 있으므로 열매·꽃은 0.
            foreach (var s in d.Submeshes)
            {
                switch (s.Kind)
                {
                    case SubmeshKind.Bark: d.Mesh.StemIndexCount = s.IndexStart + s.IndexCount; break;
                    case SubmeshKind.Leaf: d.Mesh.LeafIndexCount = s.IndexCount; break;
                    case SubmeshKind.Fruit: d.Mesh.FruitIndexCount = s.IndexCount; break;
                    case SubmeshKind.Flower: d.Mesh.FlowerIndexCount = s.IndexCount; break;
                }
            }
            FinishLods(d, height);
            return d;
        }

        // ── LOD1 이상 읽기 보조 ─────────────────────────────────────────

        private static TreeLodData GetLod(TreeFileData d, int lod)
        {
            if (!d.Lods.TryGetValue(lod, out TreeLodData ld)) d.Lods[lod] = ld = new TreeLodData();
            return ld;
        }

        private static float[] ParseVbuf(byte[] raw)
        {
            int vcount = (int)BitConverter.ToUInt32(raw, 0);
            int stride = (int)BitConverter.ToUInt32(raw, 4);
            var verts = new float[vcount * stride];
            Buffer.BlockCopy(raw, 8, verts, 0, verts.Length * 4);
            return verts;
        }

        private static uint[] ParseIbuf(byte[] raw)
        {
            int size = raw[0];
            int count = (int)BitConverter.ToUInt32(raw, 4);
            var idx = new uint[count];
            if (size == 2)
            {
                var tmp = new ushort[count];
                Buffer.BlockCopy(raw, 8, tmp, 0, count * 2);
                for (int i = 0; i < count; i++) idx[i] = tmp[i];
            }
            else Buffer.BlockCopy(raw, 8, idx, 0, count * 4);
            return idx;
        }

        private static void ParseSubm(BinaryReader pr, List<TreeSubmesh> list)
        {
            int n = pr.ReadUInt16();
            for (int i = 0; i < n; i++)
            {
                var s = new TreeSubmesh { Kind = (SubmeshKind)pr.ReadByte() };
                pr.ReadByte();
                s.Material = pr.ReadUInt16();
                s.IndexStart = (int)pr.ReadUInt32();
                s.IndexCount = (int)pr.ReadUInt32();
                list.Add(s);
            }
        }

        private static void ParseMatl(BinaryReader pr, List<TreeMaterial> list)
        {
            int n = pr.ReadUInt16();
            for (int i = 0; i < n; i++)
            {
                var m = new TreeMaterial { Name = ReadStr(pr), DiffuseTexture = pr.ReadInt16() };
                m.TwoSided = pr.ReadByte() != 0;
                pr.ReadByte();
                m.AlphaCutoff = pr.ReadSingle();
                m.URepeat = pr.ReadSingle();
                m.VRepeat = pr.ReadSingle();
                m.Tint = new float[4];
                for (int k = 0; k < 4; k++) m.Tint[k] = pr.ReadSingle();
                list.Add(m);
            }
        }

        private static void ParseTexr(BinaryReader pr, List<TreeTexture> list)
        {
            int n = pr.ReadUInt16();
            for (int i = 0; i < n; i++)
            {
                var t = new TreeTexture { Name = ReadStr(pr), Encoding = (TextureEncoding)pr.ReadByte() };
                pr.ReadBytes(3);
                int len = (int)pr.ReadUInt32();
                t.Data = pr.ReadBytes(len);
                list.Add(t);
            }
        }

        /// <summary>읽은 LOD1+ 데이터를 정리한다: VFMT·높이는 LOD0 것을 쓰고, 재질·텍스처 목록을 채우고, 불완전한 LOD 는 버린다.</summary>
        private static void FinishLods(TreeFileData d, float height)
        {
            if (d.Lods.Count == 0) return;

            var drop = new List<int>();
            foreach (var kv in d.Lods)
            {
                TreeLodData ld = kv.Value;
                if (!ld.HasVbuf || !ld.HasIbuf || ld.Submeshes.Count == 0) { drop.Add(kv.Key); continue; }

                ld.Mesh.SplitOpt = d.Mesh.SplitOpt;
                ld.Mesh.TreeHeight = height;
                foreach (var s in ld.Submeshes)
                {
                    switch (s.Kind)
                    {
                        case SubmeshKind.Bark: ld.Mesh.StemIndexCount = s.IndexStart + s.IndexCount; break;
                        case SubmeshKind.Leaf: ld.Mesh.LeafIndexCount = s.IndexCount; break;
                        case SubmeshKind.Fruit: ld.Mesh.FruitIndexCount = s.IndexCount; break;
                        case SubmeshKind.Flower: ld.Mesh.FlowerIndexCount = s.IndexCount; break;
                    }
                }

                if (!ld.HasMaterials) ld.Materials = d.Materials;              // LMAT 없음 → LOD0 재질
                ld.Textures = new List<TreeTexture>(d.Textures);               // 번호 = LOD0 텍스처 + 이 LOD 추가분
                ld.Textures.AddRange(ld.ExtraTextures);
            }
            foreach (int k in drop) d.Lods.Remove(k);
        }

        // =================================================================
        //  TreeLoaderOptions ↔ Dictionary (숫자·bool 필드/프로퍼티만, 텍스처 ID 제외)
        // =================================================================

        public static Dictionary<string, float> OptionsToDictionary(TreeLoaderOptions opt)
        {
            var dict = new Dictionary<string, float>();
            const BindingFlags bf = BindingFlags.Public | BindingFlags.Instance;
            foreach (var f in typeof(TreeLoaderOptions).GetFields(bf))
                if (!f.Name.EndsWith("Texture") && TryToFloat(f.GetValue(opt), out float v)) dict[f.Name] = v;
            foreach (var p in typeof(TreeLoaderOptions).GetProperties(bf))
                if (p.CanRead && p.CanWrite && TryToFloat(p.GetValue(opt, null), out float v)) dict[p.Name] = v;
            return dict;
        }

        public static void ApplyOptions(Dictionary<string, float> dict, TreeLoaderOptions opt)
        {
            if (dict == null) return;
            const BindingFlags bf = BindingFlags.Public | BindingFlags.Instance;
            foreach (var kv in dict)
            {
                var f = typeof(TreeLoaderOptions).GetField(kv.Key, bf);
                if (f != null) { f.SetValue(opt, FromFloat(kv.Value, f.FieldType)); continue; }
                var p = typeof(TreeLoaderOptions).GetProperty(kv.Key, bf);
                if (p != null && p.CanWrite) p.SetValue(opt, FromFloat(kv.Value, p.PropertyType), null);
            }
        }

        private static bool TryToFloat(object o, out float v)
        {
            switch (o)
            {
                case float f: v = f; return true;
                case int i: v = i; return true;
                case bool b: v = b ? 1f : 0f; return true;
                default: v = 0f; return false;
            }
        }

        private static object FromFloat(float v, Type t)
        {
            if (t == typeof(int)) return (int)Math.Round(v);
            if (t == typeof(bool)) return v != 0f;
            return v;
        }

        // =================================================================
        //  내부 헬퍼
        // =================================================================

        private static byte[] Payload(Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) body(w);
                return ms.ToArray();
            }
        }

        private static void WriteStr(BinaryWriter w, string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? "");
            if (b.Length > ushort.MaxValue) throw new ArgumentException("문자열이 너무 깁니다.");
            w.Write((ushort)b.Length);
            w.Write(b);
        }

        private static string ReadStr(BinaryReader r)
        {
            int len = r.ReadUInt16();
            return Encoding.UTF8.GetString(r.ReadBytes(len));
        }

        private static byte[] Deflate(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
                return ms.ToArray();
            }
        }

        private static byte[] Inflate(byte[] stored, int rawSize)
        {
            var raw = new byte[rawSize];
            using (var z = new DeflateStream(new MemoryStream(stored), CompressionMode.Decompress))
            {
                int read = 0;
                while (read < rawSize)
                {
                    int n = z.Read(raw, read, rawSize - read);
                    if (n <= 0) throw new InvalidDataException("압축 데이터가 손상되었습니다.");
                    read += n;
                }
            }
            return raw;
        }

        private static TextureEncoding EncodingFromExtension(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".png": return TextureEncoding.Png;
                case ".jpg": case ".jpeg": return TextureEncoding.Jpeg;
                case ".dds": return TextureEncoding.Dds;
                case ".tga": return TextureEncoding.Tga;
                case ".bmp": return TextureEncoding.Bmp;
                default: return TextureEncoding.Unknown;
            }
        }
    }
}
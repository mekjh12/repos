using Foliage.LSystem;
using BillBoard;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Foliage
{
    /// <summary>
    /// 나무 임포스터 굽기 + 캐시.
    ///
    /// 캐시 키 = {이름}_{해시}. 해시는 메시(정점·인덱스)·텍스처 경로·타일·컷오프·굽기 설정으로 만든다.
    /// → 나무 모양·텍스처·설정 중 하나라도 바뀌면 키가 바뀌어 다시 굽는다.
    /// </summary>
    public sealed class TreeImpostorBaker : IDisposable
    {
        /// <summary>잎 알파 테스트 기준 (숲 렌더러 TreeSpeciesSource.AlphaCutoff 와 같게).</summary>
        public const float LEAF_ALPHA_CUTOFF = 0.15f;

        /// <summary>굽는 방식이 바뀌면 올린다 → 캐시 키가 바뀌어 예전 캐시를 쓰지 않는다. (cpu1 = CPU 굽기, cpu2 = 잎 텍스처의 투명한 곳을 잎 색으로 채움, cpu3 = 잎 그림의 위아래를 숲과 같게, cpu4 = 잎 가장자리의 튀는 색을 없앰)</summary>
        private const string BAKE_VERSION = "cpu4";

        private readonly TreeImpostorBakeShader _shader;

        public ImpostorCache Cache { get; }
        public ImpostorSettings Settings { get; set; } = ImpostorSettings.Tree();

        /// <param name="projectPath">셰이더 경로 기준 (StrRes.PROJECT_PATH)</param>
        /// <param name="cacheDirectory">.imp (+ 확인용 PNG) 를 저장할 폴더</param>
        public TreeImpostorBaker(string projectPath, string cacheDirectory)
        {
            _shader = new TreeImpostorBakeShader(projectPath);
            Cache = new ImpostorCache(cacheDirectory);
        }

        /// <summary>
        /// 캐시에 있으면 불러오고, 없으면 구워서 저장한다.
        /// 기본은 CPU 굽기라 GL 상태를 건드리지 않는다 (ImpostorBaker.PreferCpu = false 면 GPU 굽기 → GL 상태가 바뀜).
        /// </summary>
        public ImpostorData BakeOrLoad(string name, TreeMeshData mesh, uint vao,
            uint barkTexture, uint leafTexture, string barkTexturePath, string leafTexturePath,
            float barkTileU, float barkTileV, out bool fromCache)
        {
            ImpostorSettings settings = Settings.Clone();
            string key = MakeKey(name, mesh, barkTexturePath, leafTexturePath, barkTileU, barkTileV, settings);

            var watch = Stopwatch.StartNew();
            if (Cache.TryLoad(key, settings, out ImpostorData cached))
            {
                fromCache = true;
                Console.WriteLine($"[TreeImpostor] 캐시 사용 '{key}'  {watch.ElapsedMilliseconds} ms  ({Cache.Directory})");
                return cached;
            }

            // CPU 굽기용 픽셀: 숲의 텍스처 배열과 같은 불러오기 (없거나 못 열면 null → 단색, 숲과 같은 동작)
            byte[] barkPixels = string.IsNullOrEmpty(barkTexturePath) ? null : TreeTextureArray.LoadPixels(barkTexturePath, true, false);
            byte[] leafPixels = string.IsNullOrEmpty(leafTexturePath) ? null : TreeTextureArray.LoadPixels(leafTexturePath, false, true);

            var source = new TreeImpostorSource(name, _shader, mesh, vao,
                barkTexture, leafTexture, barkTileU, barkTileV, LEAF_ALPHA_CUTOFF,
                barkPixels, leafPixels, TreeTextureArray.LAYER_SIZE);
            ImpostorData data = ImpostorBaker.Bake(source, settings, key);

            long bakeMs = watch.ElapsedMilliseconds;
            try
            {
                Cache.Save(data);
                Console.WriteLine($"[TreeImpostor] 구움 {bakeMs} ms, 저장 {watch.ElapsedMilliseconds - bakeMs} ms: {Cache.BinaryPath(key)}");
                if (Cache.SaveDebugImages)
                    Console.WriteLine($"[TreeImpostor] 확인용: {Cache.AlbedoDebugPath(key)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TreeImpostor] 캐시 저장 실패 (굽기 결과는 사용): {ex.Message}");
            }

            fromCache = false;
            return data;
        }

        /// <summary>{이름}_{64비트 FNV-1a 해시 16자리}.</summary>
        public static string MakeKey(string name, TreeMeshData mesh, string barkPath, string leafPath,
            float barkTileU, float barkTileV, ImpostorSettings settings)
        {
            ulong h = 14695981039346656037UL;

            h = MixBytes(h, ToBytes(mesh.Vertices, mesh.Vertices.Length * sizeof(float)));
            h = MixBytes(h, ToBytes(mesh.Indices, mesh.Indices.Length * sizeof(uint)));
            h = Mix(h, (uint)mesh.StemIndexCount);

            string extra = $"{NormalizePath(barkPath)}|{NormalizePath(leafPath)}|{barkTileU:R}|{barkTileV:R}|" +
                           $"{LEAF_ALPHA_CUTOFF:R}|{settings}|{BAKE_VERSION}";
            foreach (byte b in Encoding.UTF8.GetBytes(extra)) h = MixByte(h, b);

            return $"{ImpostorCache.SafeKey(string.IsNullOrEmpty(name) ? "tree" : name)}_{h:X16}";
        }

        private static byte[] ToBytes(Array src, int byteCount)
        {
            var bytes = new byte[byteCount];
            Buffer.BlockCopy(src, 0, bytes, 0, byteCount);
            return bytes;
        }

        private static ulong MixBytes(ulong h, byte[] bytes)
        {
            foreach (byte b in bytes) h = MixByte(h, b);
            return h;
        }

        private static ulong Mix(ulong h, uint v)
        {
            h = MixByte(h, (byte)v);
            h = MixByte(h, (byte)(v >> 8));
            h = MixByte(h, (byte)(v >> 16));
            return MixByte(h, (byte)(v >> 24));
        }

        private static ulong MixByte(ulong h, byte b)
        {
            unchecked { return (h ^ b) * 1099511628211UL; }
        }

        private static string NormalizePath(string p)
            => string.IsNullOrEmpty(p) ? "" : Path.GetFullPath(p).ToLowerInvariant();

        public void Dispose() => _shader?.Dispose();
    }
}
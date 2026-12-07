using Common;
using Foliage;
using Foliage.LSystem;
using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Foliage
{
    /// <summary>
    /// .ftree 파일을 UI 없이 TreeSpeciesSource 로 읽는다.
    /// 파일에 저장된 LOD0·1·2 메시를 그대로 읽는다 (L-System 해석·프리셋 없음).
    /// GL 컨텍스트가 현재인 스레드(메인)에서 호출해야 한다.
    /// 임포스터 굽기가 FBO·뷰포트 등을 바꾸므로, 호출 측에서 뷰포트를 복구할 것.
    /// </summary>
    public static class FtreeSpeciesLoader
    {
        private const float TRUNK_BAND_RATIO = 0.05f;   // 밑동 반지름을 재는 띠 높이 = TreeHeight × 이 값 (줄기 최저점부터 위로)

        /// <param name="ftreePath">.ftree 경로</param>
        /// <param name="baker">임포스터 굽기/캐시 (null 이면 임포스터 없음)</param>
        /// <param name="optionsScale">옵션 Scale 기본값 (파일 OPTS 에 Scale 이 있으면 그 값이 우선)</param>
        /// <param name="defaultBarkPath">파일에 줄기 텍스처가 없을 때 쓸 기본 경로 (null = FormLSystemTree 기본값)</param>
        /// <param name="defaultLeafPath">파일에 잎 텍스처가 없을 때 쓸 기본 경로 (null = FormLSystemTree 기본값)</param>
        /// <returns>실패하면 null</returns>
        public static TreeSpeciesSource Load(string ftreePath, TreeImpostorBaker baker,
            float optionsScale = 0.05f, string defaultBarkPath = null, string defaultLeafPath = null)
        {
            if (string.IsNullOrEmpty(ftreePath) || !File.Exists(ftreePath))
            {
                Console.WriteLine($"[FtreeLoader] 파일 없음: {ftreePath}");
                return null;
            }

            // ── 읽기 ────────────────────────────────────────────────
            TreeFileData data;
            try
            {
                data = TreeFile.Read(ftreePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FtreeLoader] 파일 읽기 실패: {ex.Message}");
                return null;
            }

            try
            {
                // ── 옵션: 파일의 OPTS 값을 기본 옵션 위에 덮어쓴다 (프리셋 불필요) ──
                var opt = new TreeLoaderOptions { Scale = optionsScale };
                TreeFile.ApplyOptions(data.Options, opt);
                opt.BarkTexture = 0;       // GL 텍스처 ID 는 파일에 없음 → 아래에서 새로 만든다
                opt.LeafTexture = 0;

                // ── LOD0: 저장된 메시 그대로 (임포스터 굽기용 VAO 도 필요) ──
                TreeMeshData mesh0 = data.Mesh;
                RawModel3d model0 = TreeMeshUploader.Upload(mesh0);

                // ── LOD1~: 파일에 저장된 LOD 만 쓴다 (웹 편집기가 LOD0·1·2 를 한 파일에 저장) ──
                //   없는 LOD 에서 멈춘다 (렌더러는 연속된 LOD 만 받음). LOD 가 모자라면 웹에서 다시 저장할 것.
                var lods = new List<TreeMeshData> { mesh0 };
                var lodData = new List<TreeLodData> { null };      // lods 와 같은 순서 (LOD0 = null)

                for (int lod = 1; lod < TreeLoaderOptions.MESH_LOD_COUNT; lod++)
                {
                    if (!data.Lods.TryGetValue(lod, out TreeLodData stored) || stored == null) break;
                    lods.Add(stored.Mesh);
                    lodData.Add(stored);
                }
                if (lods.Count < TreeLoaderOptions.MESH_LOD_COUNT)
                    Console.WriteLine($"[FtreeLoader] 파일에 LOD {lods.Count}단만 있음 (웹 편집기에서 다시 저장하면 LOD0·1·2 가 담긴다): {ftreePath}");

                // ── 텍스처: 내장 원본을 임시 폴더로 꺼내 기존 로더로 올림 ──
                // TextureStorage.Add 는 NullTextureFileName 이 없으면 예외를 던지므로 루프 전에 지정한다
                TextureStorage.NullTextureFileName =
                    StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\tree.png";

                string barkPath = null, leafPath = null;
                string texDir = Path.Combine(Path.GetTempPath(), "ftree_textures",
                    Path.GetFileNameWithoutExtension(ftreePath));
                foreach (TreeSubmesh sub in data.Submeshes)
                {
                    if (sub.Material < 0 || sub.Material >= data.Materials.Count) continue;
                    int texIndex = data.Materials[sub.Material].DiffuseTexture;
                    if (texIndex < 0 || texIndex >= data.Textures.Count) continue;

                    try
                    {
                        string texFile = data.Textures[texIndex].ExtractTo(texDir);
                        uint texId = TextureStorage.Add(texFile).TextureID;
                        if (sub.Kind == SubmeshKind.Bark) { opt.BarkTexture = texId; barkPath = texFile; }
                        else if (sub.Kind == SubmeshKind.Leaf) { opt.LeafTexture = texId; leafPath = texFile; }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[FtreeLoader] 텍스처 실패 ({data.Textures[texIndex].Name}): {ex.Message}");
                    }
                }

                // 파일에 텍스처가 없으면 기본 텍스처 (EnsureTextures 와 같게)
                if (opt.BarkTexture == 0)
                {
                    barkPath = defaultBarkPath ?? (StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\a.png");
                    opt.BarkTexture = TextureStorage.Add(barkPath).TextureID;
                }
                if (opt.LeafTexture == 0)
                {
                    leafPath = defaultLeafPath ?? (StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\maple_leaf.png");
                    opt.LeafTexture = TextureStorage.Add(leafPath).TextureID;
                }

                // ── LOD 별 잎 텍스처가 다르면 (예: LOD2 = 잔가지 텍스처) 한 장으로 합친다 ──
                //   렌더러는 수종마다 잎 텍스처를 한 장만 받으므로, 잎 텍스처와 잔가지 텍스처를 가로로 붙이고
                //   메시의 잎 UV 를 반쪽에 맞게 바꾼다 (LOD0·1: u×0.5, 잔가지 LOD: 0.5 + u×0.5).
                try
                {
                    TreeTexture leaf0 = LeafTextureOf(data);
                    TreeTexture twig = null;
                    var useTwig = new bool[lods.Count];
                    for (int i = 1; i < lods.Count; i++)
                    {
                        if (lodData[i] == null) continue;
                        TreeTexture t = lodData[i].TextureOf(SubmeshKind.Leaf);
                        if (t == null || SameTexture(t, leaf0)) continue;
                        if (twig == null) twig = t;
                        else if (!SameTexture(t, twig)) continue;          // 서로 다른 세 번째 텍스처는 지원하지 않음 (LOD0 것으로 대신)
                        useTwig[i] = true;
                    }

                    if (twig != null && !string.IsNullOrEmpty(leafPath) && File.Exists(leafPath))
                    {
                        string merged = MergeLeafTextures(leafPath, twig, texDir);
                        uint mergedId = TextureStorage.Add(merged).TextureID;   // 여기까지 성공해야 UV 를 바꾼다

                        var twigLods = new List<int>();
                        for (int i = 0; i < lods.Count; i++)
                        {
                            RemapLeafU(lods[i], useTwig[i] ? 0.5f : 0f, 0.5f);
                            if (useTwig[i]) twigLods.Add(i);
                        }
                        leafPath = merged;
                        opt.LeafTexture = mergedId;
                        Console.WriteLine($"[FtreeLoader] 잎 텍스처 합침: {Path.GetFileName(merged)}  (잔가지 LOD: {string.Join(",", twigLods)})");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[FtreeLoader] 잎 텍스처 합치기 실패 (잔가지 LOD 는 잎 텍스처로 그려짐): {ex.Message}");
                }

                // ── 임포스터: LOD0 을 굽거나 캐시에서 불러온다 (실패해도 메시 LOD 는 동작) ──
                BillBoard.ImpostorData imp = null;
                if (baker != null)
                {
                    string name = $"ftree_{Path.GetFileNameWithoutExtension(ftreePath)}_{data.Mesh.VertexCount}";
                    try
                    {
                        imp = baker.BakeOrLoad(name, data.Mesh, model0.VAO,
                            opt.BarkTexture, opt.LeafTexture, barkPath, leafPath,
                            opt.BarkURepeat, opt.BarkVRepeat, out bool fromCache);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[FtreeLoader] 임포스터 굽기 실패 '{name}': {ex.Message}");
                        imp = null;
                    }
                    finally
                    {
                        // 굽기가 바꾼 상태 복구 (뷰포트는 호출 측에서)
                        Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                        Gl.Enable(EnableCap.DepthTest);
                        Gl.DepthMask(true);
                    }
                }

                // ── 줄기 밑동 반지름 (충돌용): LOD0 줄기 정점에서 잰다 ──
                MeasureTrunk(mesh0, out float trunkRadius, out float trunkOffsetX, out float trunkOffsetY);

                Console.WriteLine($"[FtreeLoader] {ftreePath}  높이 {data.Mesh.TreeHeight:F2}  " +
                                  $"LOD {lods.Count}단  임포스터 {(imp != null ? "있음" : "없음")}");
                Console.WriteLine($"[FtreeLoader]   줄기 반지름 {trunkRadius:F3}  중심 오프셋 ({trunkOffsetX:F3}, {trunkOffsetY:F3})  (메시 단위, 인스턴스 스케일 곱하기 전)");

                return new TreeSpeciesSource
                {
                    Lods = lods.ToArray(),
                    LodDistances = null,        // 화면 픽셀 기준 (SetViewport 가 계산)
                    MaxDistance = 0f,
                    BarkTexturePath = barkPath,
                    LeafTexturePath = leafPath,
                    BarkTileU = opt.BarkURepeat,
                    BarkTileV = opt.BarkVRepeat,
                    Impostor = imp,
                    TrunkRadius = trunkRadius,
                    TrunkOffsetX = trunkOffsetX,
                    TrunkOffsetY = trunkOffsetY,
                    TreeHeight = mesh0.TreeHeight,
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FtreeLoader] 로드 실패: {ex}");
                return null;
            }
        }

        // =================================================================
        //  잎 텍스처 합치기 (LOD 별 잎 텍스처가 다를 때)
        // =================================================================

        /// <summary>LOD0 의 잎 서브메시가 쓰는 텍스처 (없으면 null).</summary>
        private static TreeTexture LeafTextureOf(TreeFileData data)
        {
            foreach (TreeSubmesh sub in data.Submeshes)
            {
                if (sub.Kind != SubmeshKind.Leaf) continue;
                if (sub.Material < 0 || sub.Material >= data.Materials.Count) return null;
                int t = data.Materials[sub.Material].DiffuseTexture;
                return t >= 0 && t < data.Textures.Count ? data.Textures[t] : null;
            }
            return null;
        }

        /// <summary>같은 텍스처인가 (null 은 "텍스처 없음" → null 끼리만 같다). 이름과 바이트로 비교.</summary>
        private static bool SameTexture(TreeTexture a, TreeTexture b)
        {
            if (a == null || b == null) return a == b;
            if (ReferenceEquals(a, b)) return true;
            if (a.Data == null || b.Data == null || a.Data.Length != b.Data.Length) return false;
            if (!string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = 0; i < a.Data.Length; i++)
                if (a.Data[i] != b.Data[i]) return false;
            return true;
        }

        /// <summary>
        /// 잎 텍스처(왼쪽)와 다른 텍스처(오른쪽)를 가로로 붙인 PNG 를 만든다.
        /// 같은 내용이면 같은 파일 이름(내용 해시)이라 다시 쓰지 않는다. 각 칸은 두 텍스처 중 큰 한 변(S)으로 맞춘 S×S.
        /// </summary>
        private static string MergeLeafTextures(string leafPath, TreeTexture twig, string directory)
        {
            Directory.CreateDirectory(directory);

            byte[] leafBytes = File.ReadAllBytes(leafPath);
            ulong h = 14695981039346656037UL;
            unchecked
            {
                foreach (byte b in leafBytes) h = (h ^ b) * 1099511628211UL;
                foreach (byte b in twig.Data) h = (h ^ b) * 1099511628211UL;
            }
            string path = Path.Combine(directory, $"leafmerged_{h:X16}.png");
            if (File.Exists(path)) return path;

            using (var a = new System.Drawing.Bitmap(new MemoryStream(leafBytes, false)))
            using (var b = new System.Drawing.Bitmap(twig.OpenStream()))
            {
                int s = Math.Max(Math.Max(a.Width, a.Height), Math.Max(b.Width, b.Height));
                using (var merged = new System.Drawing.Bitmap(s * 2, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(merged))
                {
                    g.Clear(System.Drawing.Color.Transparent);
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(a, new System.Drawing.Rectangle(0, 0, s, s));
                    g.DrawImage(b, new System.Drawing.Rectangle(s, 0, s, s));
                    merged.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return path;
        }

        /// <summary>
        /// 잎 인덱스 구간이 쓰는 정점의 U 를 u × scale + offset 으로 바꾼다 (정점마다 한 번만).
        /// UV = 정점 속성의 마지막 2 float (TreeImpostorSource 와 같은 규칙).
        /// </summary>
        private static void RemapLeafU(TreeMeshData mesh, float offset, float scale)
        {
            int stride = mesh.Stride;
            int uvOffset = stride - mesh.SplitOpt[mesh.SplitOpt.Length - 1];
            int start = mesh.LeafIndexStart;
            int end = Math.Min(mesh.Indices.Length, start + mesh.EffectiveLeafIndexCount);
            var done = new bool[mesh.VertexCount];
            for (int i = start; i < end; i++)
            {
                int v = (int)mesh.Indices[i];
                if (done[v]) continue;
                done[v] = true;
                int o = v * stride + uvOffset;
                mesh.Vertices[o] = mesh.Vertices[o] * scale + offset;
            }
        }

        /// <summary>
        /// LOD0 줄기(Bark) 정점으로 밑동 반지름과 줄기 중심 오프셋을 잰다 (메시 좌표, 인스턴스 스케일 곱하기 전).
        /// 줄기 정점 중 가장 낮은 z 에서 TreeHeight × TRUNK_BAND_RATIO 안에 있는 정점들의
        /// XY 평균 = 중심, 중심에서 수평 거리 최댓값 = 반지름. 정점 위치는 속성 0 (정점 맨 앞 float 3개), Z-up.
        /// 측정할 수 없으면 radius = 0 (충돌 없음으로 취급).
        /// </summary>
        private static void MeasureTrunk(TreeMeshData mesh, out float radius, out float offsetX, out float offsetY)
        {
            radius = 0f;
            offsetX = 0f;
            offsetY = 0f;
            if (mesh == null || mesh.Vertices == null || mesh.Indices == null) return;

            int stride = mesh.Stride;
            int vcount = mesh.VertexCount;
            int end = Math.Min(mesh.Indices.Length, mesh.StemIndexCount);
            if (stride < 3 || vcount == 0 || end <= 0) return;

            // 1) 줄기 정점 표시 + 가장 낮은 z
            var used = new bool[vcount];
            float zMin = float.MaxValue;
            for (int i = 0; i < end; i++)
            {
                int v = (int)mesh.Indices[i];
                if ((uint)v >= (uint)vcount || used[v]) continue;
                used[v] = true;
                float z = mesh.Vertices[v * stride + 2];
                if (z < zMin) zMin = z;
            }
            if (zMin == float.MaxValue) return;

            float zTop = zMin + Math.Max(mesh.TreeHeight * TRUNK_BAND_RATIO, 0.01f);

            // 2) 띠 안 정점의 XY 평균 = 줄기 중심
            double sumX = 0, sumY = 0;
            int n = 0;
            for (int v = 0; v < vcount; v++)
            {
                if (!used[v]) continue;
                int o = v * stride;
                if (mesh.Vertices[o + 2] > zTop) continue;
                sumX += mesh.Vertices[o];
                sumY += mesh.Vertices[o + 1];
                n++;
            }
            if (n == 0) return;
            float cx = (float)(sumX / n), cy = (float)(sumY / n);

            // 3) 중심에서 수평 거리 최댓값 = 반지름
            float maxD2 = 0f;
            for (int v = 0; v < vcount; v++)
            {
                if (!used[v]) continue;
                int o = v * stride;
                if (mesh.Vertices[o + 2] > zTop) continue;
                float dx = mesh.Vertices[o] - cx, dy = mesh.Vertices[o + 1] - cy;
                float d2 = dx * dx + dy * dy;
                if (d2 > maxD2) maxD2 = d2;
            }
            radius = (float)Math.Sqrt(maxD2);

            // 중심이 반지름의 10% 넘게 벗어난 줄기만 오프셋을 쓴다 (나머지는 원점 = 0)
            if (cx * cx + cy * cy > radius * radius * 0.01f)
            {
                offsetX = cx;
                offsetY = cy;
            }
        }

    }
}
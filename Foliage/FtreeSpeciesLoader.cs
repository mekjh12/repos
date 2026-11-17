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
    /// FormLSystemTree 의 LoadFtree + BuildLods + EnsureTextures + BakeImpostor 를 그대로 따른다.
    /// GL 컨텍스트가 현재인 스레드(메인)에서 호출해야 한다.
    /// 임포스터 굽기가 FBO·뷰포트 등을 바꾸므로, 호출 측에서 뷰포트를 복구할 것.
    /// </summary>
    public static class FtreeSpeciesLoader
    {
        /// <summary>LoadFtree 의 프리셋 개수 (Palm, Bamboo, Broadleaf, Fern, HorseTail, Grass, Sedge, Shrub).</summary>
        private const int PRESET_COUNT = 8;

        /// <param name="ftreePath">.ftree 경로</param>
        /// <param name="baker">임포스터 굽기/캐시 (null 이면 임포스터 없음)</param>
        /// <param name="optionsScale">PlantPresets.Options 스케일 (FormLSystemTree._scaled = 0.05f)</param>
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
                // ── 프리셋 → 옵션 (LoadFtree 와 같게: 기본 1 = Palm) ──
                int presetIndex = 1;
                if (data.PresetKind >= 0 && data.PresetKind < PRESET_COUNT)
                    presetIndex = data.PresetKind + 1;

                PlantPresets.Kind kind = GetKind(presetIndex);
                TreeLoaderOptions opt = PlantPresets.Options(kind, optionsScale);
                TreeFile.ApplyOptions(data.Options, opt);
                opt.BarkTexture = 0;       // GL 텍스처 ID 는 파일에 없음 → 아래에서 새로 만든다
                opt.LeafTexture = 0;

                // ── LOD0: 저장된 메시 그대로 (임포스터 굽기용 VAO 도 필요) ──
                TreeMeshData mesh0 = data.Mesh;
                RawModel3d model0 = TreeLoader.Upload(mesh0);

                // ── LOD1~: L-System 문자열이 있으면 다시 생성 (없으면 LOD0 만) ──
                var lods = new List<TreeMeshData> { mesh0 };
                if (!string.IsNullOrEmpty(data.LSystem))
                {
                    MString sentence = null;
                    try { sentence = MString.Parse(data.LSystem, null); }
                    catch (Exception ex) { Console.WriteLine($"[FtreeLoader] L-System 파싱 실패: {ex.Message}"); }

                    if (sentence != null)
                    {
                        for (int lod = 1; lod < TreeLoaderOptions.MESH_LOD_COUNT; lod++)
                        {
                            TreeMeshData lodMesh = null;
                            try
                            {
                                TreeLoader.Load(sentence, opt.ForLod(lod), new GlobalParam(),
                                    out _, out int stemCount, out lodMesh);
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"[FtreeLoader] LOD{lod} 생성 실패: {ex.Message}");
                                lodMesh = null;
                            }
                            if (lodMesh == null) break;   // 렌더러는 연속된 LOD 만 받는다
                            lods.Add(lodMesh);
                        }
                    }
                }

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

                Console.WriteLine($"[FtreeLoader] {ftreePath}  높이 {data.Mesh.TreeHeight:F2}  " +
                                  $"LOD {lods.Count}단  임포스터 {(imp != null ? "있음" : "없음")}");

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
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FtreeLoader] 로드 실패: {ex}");
                return null;
            }
        }

        // FormLSystemTree.GetKind 와 같게
        private static PlantPresets.Kind GetKind(int presetIndex)
        {
            switch (presetIndex)
            {
                case 1: return PlantPresets.Kind.Palm;
                case 2: return PlantPresets.Kind.Bamboo;
                case 3: return PlantPresets.Kind.Broadleaf;
                case 4: return PlantPresets.Kind.Fern;
                case 5: return PlantPresets.Kind.HorseTail;
                case 6: return PlantPresets.Kind.Grass;
                case 7: return PlantPresets.Kind.Sedge;
                case 8: return PlantPresets.Kind.Shrub;
                case 0:
                default: return PlantPresets.Kind.Palm;
            }
        }
    }
}
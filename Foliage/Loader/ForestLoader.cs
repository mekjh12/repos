using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using Terrain.Streamer;

namespace Foliage
{
    /// <summary>
    /// <see cref="ForestLoader.Load"/> 의 결과. 숲 렌더러 · 타일 바인더 · 임포스터 베이커를 한 묶음으로 소유하며
    /// <see cref="Dispose"/> 로 함께 정리한다.
    /// </summary>
    public sealed class ForestLoadResult : IDisposable
    {
        public TreeForestRenderer Forest { get; }
        public ForestTileBinder Binder { get; }

        /// <summary>임포스터 초기화에 실패했으면 null (메시 LOD 숲만 동작).</summary>
        public TreeImpostorBaker ImpostorBaker { get; }

        internal ForestLoadResult(TreeForestRenderer forest, ForestTileBinder binder, TreeImpostorBaker baker)
        {
            Forest = forest;
            Binder = binder;
            ImpostorBaker = baker;
        }

        public void Dispose()
        {
            // ForestTileBinder 는 IDisposable 이 아니므로 정리할 것이 없다
            Forest?.Dispose();
            ImpostorBaker?.Dispose();
        }
    }

    /// <summary>
    /// 수종 카탈로그(.ftree)를 불러와 숲을 구성한다.
    /// 불러오기에 실패한 수종은 건너뛰고, 그 수종을 가리키던 데이터 번호는 첫 수종으로 대체한다.
    /// </summary>
    public static class ForestLoader
    {
        /// <summary>
        /// 숲을 불러온다. 불러올 .ftree 가 하나도 없거나 초기화에 실패하면 null 을 돌려준다 (숲 없이 계속 진행).
        /// </summary>
        /// <param name="projectPath">셰이더 등 프로젝트 루트</param>
        /// <param name="foliageDir">.ftree · 텍스처가 있는 폴더 (파일 이름만 적힌 항목의 기준)</param>
        /// <param name="impostorDir">임포스터 굽기 결과 폴더</param>
        /// <param name="catalog">수종 카탈로그. 순서 = 카탈로그 번호</param>
        /// <param name="dataSpeciesToCatalog">타일 레코드 수종 번호(u8) → 카탈로그 번호</param>
        /// <param name="terrain">나무 타일의 높이 샘플 원본</param>
        /// <param name="viewportWidth">굽기가 바꾼 뷰포트를 되돌릴 크기</param>
        public static ForestLoadResult Load(
            string projectPath, string foliageDir, string impostorDir,
            ForestSpeciesEntry[] catalog, int[] dataSpeciesToCatalog,
            TerrainStreamingManager2 terrain, int viewportWidth, int viewportHeight)
        {
            // ── 카탈로그 파일 확인 (하나도 없으면 숲 전체를 건너뜀) ──
            var ftreePaths = new string[catalog.Length];
            int existing = 0;
            for (int c = 0; c < catalog.Length; c++)
            {
                ftreePaths[c] = ResolvePath(foliageDir, catalog[c].FtreeFile);
                if (File.Exists(ftreePaths[c])) existing++;
                else Console.WriteLine($"[Forest] 수종 {c} .ftree 없음: '{ftreePaths[c]}'");
            }
            if (existing == 0)
            {
                Console.WriteLine("[Forest] 불러올 .ftree 가 없어 숲을 건너뜁니다.");
                return null;
            }

            TreeImpostorBaker baker = CreateImpostorBaker(projectPath, impostorDir);

            // ── 수종별 불러오기 → 렌더러 목록 (실패한 수종은 빠짐) ──
            var sources = new List<TreeSpeciesSource>();
            var scaleMin = new List<float>();
            var scaleMax = new List<float>();
            int[] catalogToRenderer = LoadSpecies(catalog, ftreePaths, foliageDir, baker,
                viewportWidth, viewportHeight, sources, scaleMin, scaleMax);

            if (sources.Count == 0)
            {
                baker?.Dispose();
                return null;
            }

            int[] dataToRenderer = MapDataSpecies(dataSpeciesToCatalog, catalogToRenderer);
            Console.WriteLine($"[Forest] 수종 {sources.Count}/{catalog.Length}  데이터→렌더러 [{string.Join(", ", dataToRenderer)}]");

            // ── 충돌용 수종 표 (3단계에서 나무 스트리머에 넘긴다) ──
            TreeCollisionSpecies collision = BuildCollisionSpecies(dataToRenderer, sources, scaleMin, scaleMax);
            collision.PrintSummary();

            TreeForestRenderer forest = null;
            ForestTileBinder binder = null;
            try
            {
                forest = new TreeForestRenderer(projectPath);
                forest.SetSpeciesStreaming(sources, ForestTileBinder.SLOT_COUNT, TreeTile.SLOT_CAPACITY);
                binder = new ForestTileBinder(forest, terrain,
                    dataToRenderer, scaleMin.ToArray(), scaleMax.ToArray());
                terrain.NearTreeStreamer?.SetCollisionSpecies(collision);   // 나무 충돌 수종 표
                return new ForestLoadResult(forest, binder, baker);
            }
            catch (Exception ex)
            {
                forest?.Dispose();
                baker?.Dispose();
                Console.WriteLine($"[Forest] 초기화 실패: {ex.Message}");
                return null;
            }
        }

        /// <summary>수종 소스에서 줄기 값을 모아 충돌용 수종 표를 만든다.</summary>
        private static TreeCollisionSpecies BuildCollisionSpecies(
            int[] dataToRenderer, List<TreeSpeciesSource> sources, List<float> scaleMin, List<float> scaleMax)
        {
            int n = sources.Count;
            var radius = new float[n];
            var offsetX = new float[n];
            var offsetY = new float[n];
            var height = new float[n];
            for (int s = 0; s < n; s++)
            {
                radius[s] = sources[s].TrunkRadius;
                offsetX[s] = sources[s].TrunkOffsetX;
                offsetY[s] = sources[s].TrunkOffsetY;
                height[s] = sources[s].TreeHeight;
            }
            return new TreeCollisionSpecies(dataToRenderer, scaleMin.ToArray(), scaleMax.ToArray(),
                radius, offsetX, offsetY, height);
        }

        /// <summary>임포스터 굽기 준비 (실패해도 메시 LOD 숲은 동작하므로 null 을 돌려준다).</summary>
        private static TreeImpostorBaker CreateImpostorBaker(string projectPath, string impostorDir)
        {
            try
            {
                return new TreeImpostorBaker(projectPath, impostorDir);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Forest] 임포스터 초기화 실패: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 카탈로그의 .ftree 를 차례로 불러온다.
        /// </summary>
        /// <returns>카탈로그 번호 → 렌더러 수종 번호 (불러오기 실패 = -1)</returns>
        private static int[] LoadSpecies(
            ForestSpeciesEntry[] catalog, string[] ftreePaths, string foliageDir, TreeImpostorBaker baker,
            int viewportWidth, int viewportHeight,
            List<TreeSpeciesSource> sources, List<float> scaleMin, List<float> scaleMax)
        {
            var catalogToRenderer = new int[catalog.Length];

            for (int c = 0; c < catalog.Length; c++)
            {
                catalogToRenderer[c] = -1;
                if (!File.Exists(ftreePaths[c])) continue;

                ForestSpeciesEntry e = catalog[c];
                TreeSpeciesSource src = null;
                try
                {
                    src = FtreeSpeciesLoader.Load(ftreePaths[c], baker,
                        optionsScale: e.OptionsScale,
                        defaultBarkPath: ResolvePath(foliageDir, e.BarkFile),
                        defaultLeafPath: ResolvePath(foliageDir, e.LeafFile));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Forest] 수종 {c} 불러오기 실패 '{e.FtreeFile}': {ex.Message}");
                }
                finally
                {
                    // 굽기가 바꾼 뷰포트 복구
                    Gl.Viewport(0, 0, viewportWidth, viewportHeight);
                }
                if (src == null) continue;

                catalogToRenderer[c] = sources.Count;
                sources.Add(src);
                scaleMin.Add(e.ScaleMin);
                scaleMax.Add(e.ScaleMax);
            }
            return catalogToRenderer;
        }

        /// <summary>데이터 수종 번호 → 렌더러 수종 번호. 쓸 수 없는 번호는 렌더러 수종 0 으로 대체한다.</summary>
        private static int[] MapDataSpecies(int[] dataSpeciesToCatalog, int[] catalogToRenderer)
        {
            var dataToRenderer = new int[dataSpeciesToCatalog.Length];
            for (int id = 0; id < dataToRenderer.Length; id++)
            {
                int c = dataSpeciesToCatalog[id];
                int r = (c >= 0 && c < catalogToRenderer.Length) ? catalogToRenderer[c] : -1;
                if (r < 0)
                {
                    Console.WriteLine($"[Forest] 데이터 수종 {id} → 카탈로그 {c} 를 쓸 수 없어 렌더러 수종 0 으로 대체");
                    r = 0;
                }
                dataToRenderer[id] = r;
            }
            return dataToRenderer;
        }

        /// <summary>파일 이름이면 foliageDir 기준 경로로, 전체 경로면 그대로.</summary>
        private static string ResolvePath(string foliageDir, string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            return Path.IsPathRooted(file) ? file : Path.Combine(foliageDir, file);
        }
    }
}
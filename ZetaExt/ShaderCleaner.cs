using System;
using System.IO;
using System.Linq;

namespace ZetaExt
{
    public static class ShaderCleaner
    {
        /// <summary>
        /// 지정된 폴더 및 모든 하위 폴더에서 .tmp 확장자 또는 파일명에 tmp_가 포함된 파일을 삭제합니다.
        /// </summary>
        /// <param name="rootPath">탐색할 루트 폴더 경로</param>
        /// <param name="dryRun">true이면 실제 삭제 없이 목록만 출력</param>
        /// <returns>(삭제 성공 수, 실패 수)</returns>
        public static (int deleted, int failed) DeleteTmpFilesInDirectory(string rootPath, bool dryRun = false)
        {
            if (string.IsNullOrEmpty(rootPath))
                throw new ArgumentNullException(nameof(rootPath), "경로가 null이거나 비어 있습니다.");
            if (!Directory.Exists(rootPath))
                throw new DirectoryNotFoundException($"폴더를 찾을 수 없습니다: {rootPath}");

            int deleted = 0;
            int failed = 0;

            var allFiles = Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories);

            foreach (var filePath in allFiles)
            {
                string fileName = Path.GetFileName(filePath);

                bool isTmpExt = Path.GetExtension(filePath).Equals(".tmp", StringComparison.OrdinalIgnoreCase);
                bool hasTmpPrefix = fileName.Contains("tmp_");

                if (!isTmpExt && !hasTmpPrefix)
                    continue;

                try
                {
                    if (dryRun)
                    {
                        Console.WriteLine($"[예정] {filePath}");
                    }
                    else
                    {
                        File.Delete(filePath);
                        Console.WriteLine($"[삭제] {filePath}");
                    }
                    deleted++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[오류] {filePath} → {ex.Message}");
                    failed++;
                }
            }

            return (deleted, failed);
        }
    }
}
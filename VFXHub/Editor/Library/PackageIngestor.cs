using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VFXHub
{
    // Handles .unitypackage files dropped into VFXLibrary/incoming via 入库投递.bat:
    // extracts them into library entry folders so the 收编外部文件夹 flow can index them.
    public static class PackageIngestor
    {
        public static string IncomingPath => Path.Combine(VfxLibrary.RootPath, "incoming");

        public static List<string> ListIncoming()
        {
            if (!Directory.Exists(IncomingPath)) return new List<string>();
            return Directory.GetFiles(IncomingPath, "*.unitypackage").ToList();
        }

        public static string IngestAll()
        {
            var lines = new List<string>();
            foreach (var pkg in ListIncoming())
            {
                var fileName = Path.GetFileName(pkg);
                try
                {
                    var target = UniqueTargetFolder(Path.GetFileNameWithoutExtension(pkg));
                    var entries = UnityPackageReader.Read(pkg);
                    var assetCount = 0;
                    var skipped = 0;
                    foreach (var entry in entries)
                    {
                        if (!entry.path.StartsWith("Assets/"))
                        {
                            skipped++;
                            continue;
                        }
                        var rel = entry.path.Substring("Assets/".Length).Replace('/', Path.DirectorySeparatorChar);
                        var disk = Path.Combine(target, "files", "Assets", rel);
                        if (entry.isDirectory)
                        {
                            Directory.CreateDirectory(disk);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(disk));
                            File.WriteAllBytes(disk, entry.asset ?? new byte[0]);
                            assetCount++;
                        }
                        if (entry.meta != null) File.WriteAllBytes(disk + ".meta", entry.meta);
                    }

                    if (assetCount == 0)
                    {
                        Directory.Delete(target, true);
                        lines.Add($"{fileName}：包里没有 Assets/ 资源，已跳过。");
                    }
                    else
                    {
                        MoveProcessed(pkg);
                        var note = skipped > 0 ? $"（另有 {skipped} 条非 Assets 内容未提取）" : "";
                        lines.Add($"{fileName} → 条目「{Path.GetFileName(target)}」：{assetCount} 个文件{note}");
                    }
                }
                catch (Exception e)
                {
                    lines.Add($"{fileName}：解包失败 - {e.Message}");
                }
            }
            return string.Join("\n", lines);
        }

        private static string UniqueTargetFolder(string name)
        {
            var safe = Sanitize(name);
            var target = Path.Combine(VfxLibrary.EntriesPath, safe);
            var n = 1;
            while (Directory.Exists(target))
                target = Path.Combine(VfxLibrary.EntriesPath, $"{safe}-{n++}");
            Directory.CreateDirectory(target);
            return target;
        }

        private static void MoveProcessed(string pkg)
        {
            var doneDir = Path.Combine(IncomingPath, "processed");
            Directory.CreateDirectory(doneDir);
            var moved = Path.Combine(doneDir, Path.GetFileName(pkg));
            if (File.Exists(moved)) File.Delete(moved);
            File.Move(pkg, moved);
        }

        private static string Sanitize(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
    }
}

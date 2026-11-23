using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace VFXHub
{
    // Turns a project folder (or selected prefabs) into one library entry per root prefab,
    // reusing the already-validated SaveToLibrary + thumbnail pipeline.
    public static class BatchIngestor
    {
        public static string Ingest(string[] assetPaths, string category)
        {
            var prefabs = new List<string>();
            foreach (var path in assetPaths)
            {
                if (AssetDatabase.IsValidFolder(path))
                    prefabs.AddRange(AssetDatabase.FindAssets("t:Prefab", new[] { path })
                        .Select(guid => AssetDatabase.GUIDToAssetPath(guid)));
                else if (path.EndsWith(".prefab"))
                    prefabs.Add(path);
            }
            prefabs = prefabs.Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (prefabs.Count == 0)
                return "选中的内容里没有预制体（在 Project 里选中特效文件夹或多个预制体再点本按钮）。";

            var prefabSet = new HashSet<string>(prefabs, StringComparer.OrdinalIgnoreCase);
            var nested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prefab in prefabs)
                foreach (var dep in AssetDatabase.GetDependencies(prefab, true))
                    if (dep.EndsWith(".prefab")
                        && !string.Equals(dep, prefab, StringComparison.OrdinalIgnoreCase)
                        && prefabSet.Contains(dep))
                        nested.Add(dep);

            var roots = prefabs.Where(p => !nested.Contains(p))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

            var entries = VfxLibrary.ListEntries();
            var created = new List<string>();
            var skippedExisting = 0;
            var failed = 0;
            foreach (var root in roots)
            {
                var guid = AssetDatabase.AssetPathToGUID(root);
                if (!string.IsNullOrEmpty(guid) && entries.Any(e => e.files.Any(f => f.guid == guid)))
                {
                    skippedExisting++;
                    continue;
                }
                var report = VfxPackager.SaveToLibrary(new[] { root }, category);
                if (report.warnings.Any(w => w.StartsWith("没有选中")))
                {
                    failed++;
                    continue;
                }
                VfxThumbnailCapture.Request(root, report.entryId);
                created.Add(Path.GetFileNameWithoutExtension(root));
            }

            var lines = new List<string>
            {
                $"批量入库：新建 {created.Count} 个条目，已在库跳过 {skippedExisting} 个，嵌套子预制体 {nested.Count} 个（随主特效一起入库）。"
            };
            if (created.Count > 0)
                lines.Add("新条目：" + string.Join("、", created));
            if (failed > 0)
                lines.Add($"另有 {failed} 个预制体保存失败。");
            lines.Add("预览图在后台逐张生成，稍后点「刷新」查看。");
            return string.Join("\n", lines);
        }
    }
}

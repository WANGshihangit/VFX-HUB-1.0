using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class ImportReport
    {
        public List<string> imported = new List<string>();
        public List<string> reused = new List<string>();
        public List<string> skipped = new List<string>();
        public List<string> warnings = new List<string>();
    }

    public static class VfxImporter
    {
        public static string DefaultTargetFolder(EntryManifest manifest)
        {
            var safe = string.Join("_", manifest.name.Split(Path.GetInvalidFileNameChars()));
            return "Assets/VFXHubImported/" + safe;
        }

        public static ImportReport ImportEntry(string entryId, string targetFolder, HashSet<string> selectedRelPaths = null)
        {
            var report = new ImportReport();
            var finalPaths = new Dictionary<string, string>();
            var manifest = VfxLibrary.ReadManifest(entryId);
            if (manifest == null)
            {
                report.warnings.Add($"Entry not found: {entryId}");
                return report;
            }

            var files = manifest.files
                .Where(f => selectedRelPaths == null || selectedRelPaths.Contains(f.relPath))
                .ToList();

            foreach (var file in files)
            {
                var src = Path.Combine(VfxLibrary.EntryFolder(entryId), "files", file.relPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src))
                {
                    report.warnings.Add($"Missing in library: {file.relPath}");
                    continue;
                }

                var relInTarget = file.relPath.StartsWith("Assets/") ? file.relPath.Substring("Assets/".Length) : file.relPath;
                var relDest = (targetFolder + "/" + relInTarget).Replace('\\', '/');
                var existingPath = AssetDatabase.GUIDToAssetPath(file.guid);
                if (!string.IsNullOrEmpty(existingPath) && File.Exists(Path.GetFullPath(existingPath)))
                {
                    if (VfxPackager.FilesEqual(src, Path.GetFullPath(existingPath)))
                    {
                        report.reused.Add(file.relPath);
                        finalPaths[file.relPath] = existingPath;
                    }
                    else
                    {
                        report.skipped.Add(file.relPath);
                        report.warnings.Add($"GUID conflict skipped: {file.relPath} (project already has a different asset with the same GUID at {existingPath})");
                        finalPaths[file.relPath] = existingPath;
                    }
                    continue;
                }

                var dest = Path.Combine(targetFolder, relInTarget.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(src, dest, true);
                if (File.Exists(src + ".meta")) File.Copy(src + ".meta", dest + ".meta", true);
                AssetDatabase.ImportAsset(relDest, ImportAssetOptions.ForceSynchronousImport);
                report.imported.Add(file.relPath);
                finalPaths[file.relPath] = relDest;
            }

            AssetDatabase.Refresh();

            foreach (var file in files.Where(f => f.assetType == "mat"))
            {
                if (!finalPaths.TryGetValue(file.relPath, out var path)) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null)
                    report.warnings.Add($"Material broken after import: {file.relPath}");
            }

            foreach (var root in manifest.rootAssets.Where(r => r.EndsWith(".prefab")))
            {
                if (!finalPaths.TryGetValue(root, out var path)) continue;
                if (!File.Exists(Path.GetFullPath(path)))
                {
                    report.warnings.Add($"Root prefab not present after import: {root}");
                    continue;
                }
                var go = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var missing = 0;
                    foreach (var transform in go.GetComponentsInChildren<Transform>(true))
                        missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                    if (missing > 0)
                        report.warnings.Add($"{root}: {missing} missing script reference(s) after import.");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(go);
                }
            }
            return report;
        }
    }
}

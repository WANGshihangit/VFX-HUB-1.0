using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class PackReport
    {
        public string entryId = "";
        public int copiedFiles;
        public int externalRefs;
        public List<string> warnings = new List<string>();
    }

    public static class VfxPackager
    {
        public static PackReport SaveToLibrary(string[] rootAssetPaths, string category)
        {
            var report = new PackReport();
            var roots = rootAssetPaths.Where(p => p.StartsWith("Assets/")).Distinct().ToList();
            if (roots.Count == 0)
            {
                report.warnings.Add("No Assets/ root selected.");
                return report;
            }

            var deps = roots.SelectMany(r => AssetDatabase.GetDependencies(r, true)).Distinct().ToList();
            var manifest = VfxLibrary.CreateEntry(Path.GetFileNameWithoutExtension(roots[0]), category);
            report.entryId = manifest.id;
            var filesDir = Path.Combine(VfxLibrary.EntryFolder(manifest.id), "files");
            Directory.CreateDirectory(filesDir);

            foreach (var dep in deps)
            {
                if (dep.StartsWith("Packages/"))
                {
                    manifest.externalRefs.Add(new EntryExternalRef
                    {
                        guid = AssetDatabase.AssetPathToGUID(dep),
                        sourcePath = dep,
                        package = PackageNameOf(dep)
                    });
                    continue;
                }
                if (!dep.StartsWith("Assets/")) continue;

                var dest = Path.Combine(filesDir, dep.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(dep, dest, true);
                if (File.Exists(dep + ".meta")) File.Copy(dep + ".meta", dest + ".meta", true);
                manifest.files.Add(new EntryFileRecord
                {
                    relPath = dep,
                    guid = AssetDatabase.AssetPathToGUID(dep),
                    assetType = Path.GetExtension(dep).TrimStart('.').ToLowerInvariant()
                });
            }

            manifest.rootAssets = roots;
            manifest.pipeline = PipelineDetector.Detect(
                manifest.files.Where(f => f.assetType == "mat").Select(f => f.relPath),
                manifest.files.Where(f => f.assetType == "shader").Select(f => f.relPath));

            foreach (var root in roots.Where(r => r.EndsWith(".prefab")))
                CheckMissingScripts(root, report);

            report.copiedFiles = manifest.files.Count;
            report.externalRefs = manifest.externalRefs.Count;
            report.warnings.AddRange(CheckGuidConflicts(manifest));

            VfxLibrary.WriteManifest(manifest);
            return report;
        }

        public static List<string> CheckGuidConflicts(EntryManifest manifest)
        {
            var warnings = new List<string>();
            var myGuids = manifest.files.ToDictionary(f => f.guid, f => f.relPath);
            foreach (var other in VfxLibrary.ListEntries())
            {
                if (other.id == manifest.id) continue;
                foreach (var file in other.files)
                {
                    if (!myGuids.TryGetValue(file.guid, out var myPath)) continue;
                    var a = Path.Combine(VfxLibrary.EntryFolder(manifest.id), "files", myPath.Replace('/', Path.DirectorySeparatorChar));
                    var b = Path.Combine(VfxLibrary.EntryFolder(other.id), "files", file.relPath.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(a) || !File.Exists(b) || !FilesEqual(a, b))
                        warnings.Add($"GUID conflict with entry '{other.name}': {myPath}");
                }
            }
            return warnings;
        }

        private static void CheckMissingScripts(string prefabPath, PackReport report)
        {
            var go = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var count = 0;
                foreach (var transform in go.GetComponentsInChildren<Transform>(true))
                    count += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                if (count > 0)
                    report.warnings.Add($"{prefabPath} has {count} missing script reference(s).");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(go);
            }
        }

        private static string PackageNameOf(string packagePath)
        {
            var parts = packagePath.Split('/');
            return parts.Length >= 2 ? parts[1] : "";
        }

        internal static bool FilesEqual(string a, string b)
        {
            var infoA = new FileInfo(a);
            var infoB = new FileInfo(b);
            if (infoA.Length != infoB.Length) return false;
            using (var streamA = File.OpenRead(a))
            using (var streamB = File.OpenRead(b))
            {
                var bufferA = new byte[81920];
                var bufferB = new byte[81920];
                int readA;
                while ((readA = streamA.Read(bufferA, 0, bufferA.Length)) > 0)
                {
                    streamB.Read(bufferB, 0, readA);
                    if (!bufferA.Take(readA).SequenceEqual(bufferB.Take(readA))) return false;
                }
            }
            return true;
        }
    }
}

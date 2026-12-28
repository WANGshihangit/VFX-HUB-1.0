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
        public static PackReport SaveToLibrary(string[] rootAssetPaths, string category, string existingEntryId = null)
        {
            using var libraryLock = LibraryFiles.Lock(VfxLibrary.RootPath);
            var report = new PackReport();
            var roots = rootAssetPaths.Where(p => p.StartsWith("Assets/")).Distinct().ToList();
            if (roots.Count == 0)
            {
                report.warnings.Add("没有选中 Assets/ 下的资源。");
                return report;
            }

            var deps = roots.SelectMany(r => AssetDatabase.GetDependencies(r, true)).Distinct().ToList();
            EntryManifest manifest = null;
            var isUpdate = false;
            if (!string.IsNullOrEmpty(existingEntryId))
            {
                manifest = VfxLibrary.ReadManifest(existingEntryId);
                if (manifest != null)
                {
                    isUpdate = true;
                    manifest.revision++;
                    manifest.files.Clear();
                    manifest.externalRefs.Clear();

                    manifest.savedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                    manifest.savedWithUnity = Application.unityVersion;
                }
            }
            if (manifest == null)
                manifest = VfxLibrary.CreateEntry(Path.GetFileNameWithoutExtension(roots[0]), category);
            else if (category != null && category != "uncategorized")
                manifest.category = category;
            report.entryId = manifest.id;
            var filesDir = Path.Combine(VfxLibrary.EntryFolder(manifest.id), "files");
            var stage=isUpdate?Path.Combine(VfxLibrary.RootPath,".update-"+Guid.NewGuid().ToString("N")):filesDir;
            Directory.CreateDirectory(stage);
            var changes=new List<string>();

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
                foreach(var suffix in new[]{"",".meta"}){
                    var rel=dep+suffix;
                    if(isUpdate && File.Exists(dest+suffix)&&FilesEqual(rel,dest+suffix)) continue;
                    var temp=Path.Combine(stage,rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(temp));
                    File.Copy(rel,temp,false);
                    changes.Add(rel);
                }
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

            var applied=new Stack<string>();
            var backup=stage+".previous";
            try{
                if(isUpdate) foreach(var rel in changes){
                    var live=Path.Combine(filesDir,rel);
                    var prior=Path.Combine(backup,rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(prior));
                    if(File.Exists(live)) File.Move(live,prior);
                    applied.Push(rel);
                    File.Move(Path.Combine(stage,rel),live);
                }
                VfxLibrary.WriteManifest(manifest);
            }catch{
                while(applied.Count>0){
                    var rel=applied.Pop();
                    var live=Path.Combine(filesDir,rel);
                    var prior=Path.Combine(backup,rel);
                    if(File.Exists(live)) File.Move(live,Path.Combine(stage,rel));
                    if(File.Exists(prior)) File.Move(prior,live);
                }
                throw;
            }
            if (isUpdate)
                VfxLibrary.RebuildIndex();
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
                        warnings.Add($"与条目「{other.name}」存在 GUID 冲突：{myPath}");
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
                    report.warnings.Add($"{prefabPath}：有 {count} 处脚本引用丢失。");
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
                    int readB=0;
                    while(readB<readA){
                        var chunk=streamB.Read(bufferB,readB,readA-readB);
                        if(chunk==0)return false;
                        readB+=chunk;
                    }
                    if(!bufferA.AsSpan(0,readA).SequenceEqual(bufferB.AsSpan(0,readA)))return false;
                }
            }
            return true;
        }
    }
}

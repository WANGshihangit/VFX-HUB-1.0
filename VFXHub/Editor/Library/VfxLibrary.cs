using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor.PackageManager;
using UnityEngine;

namespace VFXHub
{
    public static class VfxLibrary
    {
        public const string EntriesFolderName = "entries";
        public const string IndexFileName = "index.json";
        public const string ManifestFileName = "manifest.json";

        public static string PkgRoot
        {
            get
            {
                var info = PackageInfo.FindForAssembly(Assembly.GetExecutingAssembly());
                return info != null && !string.IsNullOrEmpty(info.resolvedPath)
                    ? info.resolvedPath
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Packages", "com.wangshihan.vfxhub"));
            }
        }

        public static string DefaultLibraryPath
        {
            get { return Path.GetFullPath(Path.Combine(PkgRoot, "..", "VFXLibrary")); }
        }

        public static string DefaultShaderSourcePath
        {
            get { return Path.GetFullPath(Path.Combine(PkgRoot, "..", "shader")); }
        }

        public static string RootPath => VfxSettings.LibraryPath;
        public static string EntriesPath => Path.Combine(RootPath, EntriesFolderName);
        public static string IndexPath => Path.Combine(RootPath, IndexFileName);

        public static void EnsureStructure()
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            Directory.CreateDirectory(EntriesPath);
            if (!File.Exists(IndexPath))
                SaveIndex(new LibraryIndex());
        }

        public static LibraryIndex LoadIndex()
        {
            if (!File.Exists(IndexPath)) return new LibraryIndex();
            return JsonUtility.FromJson<LibraryIndex>(LibraryFiles.ReadText(IndexPath));
        }

        public static void SaveIndex(LibraryIndex index)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            Directory.CreateDirectory(RootPath);
            LibraryFiles.WriteText(IndexPath, JsonUtility.ToJson(index, true));
        }

        public static string EntryFolder(string entryId) => Path.Combine(EntriesPath, entryId);

        public static EntryManifest ReadManifest(string entryId)
        {
            var path = Path.Combine(EntryFolder(entryId), ManifestFileName);
            if (!File.Exists(path)) return null;
            return JsonUtility.FromJson<EntryManifest>(LibraryFiles.ReadText(path));
        }

        public static void WriteManifest(EntryManifest manifest)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var folder = EntryFolder(manifest.id);
            Directory.CreateDirectory(folder);
            LibraryFiles.WriteText(Path.Combine(folder, ManifestFileName), JsonUtility.ToJson(manifest, true));
        }

        public static List<EntryManifest> ListEntries()
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var result = new List<EntryManifest>();
            if (!Directory.Exists(EntriesPath)) return result;
            foreach (var dir in Directory.GetDirectories(EntriesPath))
            {
                var manifest = ReadManifest(Path.GetFileName(dir));
                if (manifest != null) result.Add(manifest);
            }
            return result;
        }

        public static List<string> ListUnindexedFolders()
        {
            var result = new List<string>();
            if (!Directory.Exists(EntriesPath)) return result;
            foreach (var dir in Directory.GetDirectories(EntriesPath))
                if (!File.Exists(Path.Combine(dir, ManifestFileName)))
                    result.Add(Path.GetFileName(dir));
            return result;
        }

        public static EntryManifest CreateEntry(string name, string category)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            EnsureStructure();
            var manifest = new EntryManifest
            {
                id = Guid.NewGuid().ToString("N"),
                name = name,
                category = string.IsNullOrEmpty(category) ? "uncategorized" : category,
                savedWithUnity = Application.unityVersion,
                savedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
            };
            WriteManifest(manifest);
            var index = LoadIndex();
            index.entries.Add(new IndexEntry
            {
                id = manifest.id,
                name = manifest.name,
                category = manifest.category,
                folder = manifest.id,
                addedAt = manifest.savedAt,
                updatedAt = manifest.savedAt
            });
            SaveIndex(index);
            return manifest;
        }

        public static void RebuildIndex()
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var index = LoadIndex();
            index.entries.Clear();
            foreach (var manifest in ListEntries())
            {
                var detected = PipelineDetector.DetectOffline(manifest, EntryFolder(manifest.id));
                if (string.Join(",", detected) != string.Join(",", manifest.pipeline))
                {
                    manifest.pipeline = detected;
                    WriteManifest(manifest);
                }
                index.entries.Add(new IndexEntry
                {
                    id = manifest.id,
                    name = manifest.name,
                    category = manifest.category,
                    folder = manifest.id,
                    addedAt = manifest.savedAt,
                    updatedAt = manifest.savedAt
                });
            }
            SaveIndex(index);
        }

        public static void DeleteEntry(string entryId)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var folder = EntryFolder(entryId);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            var index = LoadIndex();
            index.entries.RemoveAll(e => e.id == entryId);
            SaveIndex(index);
        }

        public static void DeleteFiles(string entryId, IEnumerable<string> relPaths)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var manifest = ReadManifest(entryId);
            if (manifest == null) return;
            var targets = new HashSet<string>(relPaths);
            var filesRoot = Path.Combine(EntryFolder(entryId), "files");
            foreach (var rel in targets)
            {
                var disk = Path.Combine(filesRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(disk)) File.Delete(disk);
                if (File.Exists(disk + ".meta")) File.Delete(disk + ".meta");
                PruneEmptyDirs(disk, filesRoot);
            }
            manifest.files.RemoveAll(f => targets.Contains(f.relPath));
            manifest.rootAssets.RemoveAll(targets.Contains);
            WriteManifest(manifest);
        }

        private static void PruneEmptyDirs(string startDir, string stopRoot)
        {
            var dir = Path.GetDirectoryName(startDir);
            while (!string.IsNullOrEmpty(dir)
                   && dir.StartsWith(stopRoot, StringComparison.OrdinalIgnoreCase)
                   && !string.Equals(dir, stopRoot, StringComparison.OrdinalIgnoreCase)
                   && Directory.Exists(dir)
                   && Directory.GetFileSystemEntries(dir).Length == 0)
            {
                var parent = Path.GetDirectoryName(dir);
                Directory.Delete(dir);
                dir = parent;
            }
        }

        private static readonly Regex GuidRef = new Regex("guid: ([0-9a-f]{32})", RegexOptions.Compiled);

        // Offline equivalent of "which prefabs in this entry are not nested inside another prefab".
        public static List<string> DetectRootPrefabs(string entryId, List<EntryFileRecord> files)
        {
            var roots = new List<string>();
            var prefabs = files.Where(f => f.assetType == "prefab" && !string.IsNullOrEmpty(f.guid)).ToList();
            if (prefabs.Count == 0) return roots;

            var guidToRel = new Dictionary<string, string>();
            foreach (var f in prefabs)
                if (!guidToRel.ContainsKey(f.guid)) guidToRel[f.guid] = f.relPath;

            var referenced = new HashSet<string>();
            foreach (var f in prefabs)
            {
                var disk = Path.Combine(EntryFolder(entryId), "files", f.relPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(disk)) continue;
                string text;
                try { text = File.ReadAllText(disk); }
                catch { continue; }
                foreach (Match match in GuidRef.Matches(text))
                {
                    var g = match.Groups[1].Value;
                    if (g != f.guid && guidToRel.ContainsKey(g)) referenced.Add(g);
                }
            }

            foreach (var f in prefabs)
                if (!referenced.Contains(f.guid) && !roots.Contains(f.relPath)) roots.Add(f.relPath);
            return roots;
        }

        public static List<string> ListCategories()
        {
            var result = new List<string>();
            foreach (var category in LoadIndex().categories)
                if (!result.Contains(category)) result.Add(category);
            foreach (var manifest in ListEntries())
                if (!string.IsNullOrEmpty(manifest.category) && !result.Contains(manifest.category)) result.Add(manifest.category);
            return result;
        }

        public static void EnsureCategory(string name)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            if (string.IsNullOrEmpty(name)) return;
            var index = LoadIndex();
            if (!index.categories.Contains(name))
            {
                index.categories.Add(name);
                SaveIndex(index);
            }
        }

        public static void DeleteCategory(string name)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var index = LoadIndex();
            index.categories.Remove(name);
            SaveIndex(index);
            foreach (var manifest in ListEntries())
            {
                if (manifest.category != name) continue;
                manifest.category = "uncategorized";
                WriteManifest(manifest);
            }
            RebuildIndex();
        }

        public static List<string> ListTextureCategories()
        {
            var result = new List<string>();
            foreach (var category in LoadIndex().textureCategories)
                if (!string.IsNullOrEmpty(category) && !result.Contains(category)) result.Add(category);
            foreach (var manifest in ListEntries())
                foreach (var file in manifest.files)
                    if (!string.IsNullOrEmpty(file.category) && file.category != "uncategorized" && !result.Contains(file.category))
                        result.Add(file.category);
            return result;
        }

        public static void EnsureTextureCategory(string name)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            if (string.IsNullOrEmpty(name)) return;
            var index = LoadIndex();
            if (!index.textureCategories.Contains(name))
            {
                index.textureCategories.Add(name);
                SaveIndex(index);
            }
        }

        public static void DeleteTextureCategory(string name)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var index = LoadIndex();
            index.textureCategories.Remove(name);
            SaveIndex(index);
            foreach (var manifest in ListEntries())
            {
                var changed = false;
                foreach (var file in manifest.files)
                {
                    if (file.category != name) continue;
                    file.category = "uncategorized";
                    changed = true;
                }
                if (changed) WriteManifest(manifest);
            }
        }

        public static void SetFileCategory(string entryId, string relPath, string category)
        {
            using var libraryLock = LibraryFiles.Lock(RootPath);
            var manifest = ReadManifest(entryId);
            if (manifest == null) return;
            var changed = false;
            foreach (var file in manifest.files)
            {
                if (file.relPath != relPath) continue;
                file.category = category;
                changed = true;
                break;
            }
            if (changed) WriteManifest(manifest);
        }
    }
}

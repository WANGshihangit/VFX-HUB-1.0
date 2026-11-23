using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
            Directory.CreateDirectory(EntriesPath);
            if (!File.Exists(IndexPath))
                SaveIndex(new LibraryIndex());
        }

        public static LibraryIndex LoadIndex()
        {
            if (!File.Exists(IndexPath)) return new LibraryIndex();
            return JsonUtility.FromJson<LibraryIndex>(File.ReadAllText(IndexPath));
        }

        public static void SaveIndex(LibraryIndex index)
        {
            Directory.CreateDirectory(RootPath);
            File.WriteAllText(IndexPath, JsonUtility.ToJson(index, true));
        }

        public static string EntryFolder(string entryId) => Path.Combine(EntriesPath, entryId);

        public static EntryManifest ReadManifest(string entryId)
        {
            var path = Path.Combine(EntryFolder(entryId), ManifestFileName);
            if (!File.Exists(path)) return null;
            return JsonUtility.FromJson<EntryManifest>(File.ReadAllText(path));
        }

        public static void WriteManifest(EntryManifest manifest)
        {
            var folder = EntryFolder(manifest.id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ManifestFileName), JsonUtility.ToJson(manifest, true));
        }

        public static List<EntryManifest> ListEntries()
        {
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
            var folder = EntryFolder(entryId);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            var index = LoadIndex();
            index.entries.RemoveAll(e => e.id == entryId);
            SaveIndex(index);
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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;
using static VFXHub.PackageGrouping;

namespace VFXHub
{
    public static class PackageIngestor
    {
        internal const string StagedFolderName = "staged";
        internal const string CopyMarkerName = ".vfxhub-copy";
        internal const string CopyMarkerContent = "VFXHub package copy 1";

        public static string IncomingPath => Path.Combine(VfxLibrary.RootPath, "incoming");

        public static List<string> ListIncoming()
        {
            return PendingPackages()
                .Where(pkg => pkg.IsStagedCopy || !IsCompleted(pkg))
                .Select(pkg => pkg.Path).ToList();
        }

        public static string IngestAll()
        {
            using var libraryLock = LibraryFiles.Lock(VfxLibrary.RootPath);
            var lines = new List<string>();
            foreach (var pkg in PendingPackages().ToList())
            {
                var name = Path.GetFileName(pkg.Path);
                var work = Path.Combine(IncomingPath, ".w-" + pkg.Key.Substring(0, 24));
                try
                {
                    if (!IsCompleted(pkg))
                    {
                        using var source = new FileStream(pkg.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        if (new PendingPackage(pkg.Path, pkg.IsStagedCopy).Key != pkg.Key)
                            throw new IOException("投递文件已变动，请刷新后重试。");

                        var files = UnityPackageReader.Read(pkg.Path)
                            .Where(e => !e.isDirectory && e.asset != null && e.path.StartsWith("Assets/", StringComparison.Ordinal))
                            .ToList();
                        if (files.Count == 0)
                            throw new InvalidDataException("包里没有可入库的 Assets/ 资源。");

                        var groups = SplitGroups(Path.GetFileNameWithoutExtension(name), files);
                        Publish(pkg, work, groups, VfxLibrary.LoadIndex());
                        lines.Add($"{name}：已入库 {groups.Count} 个条目。");
                    }
                    else if (!pkg.IsStagedCopy)
                    {
                        continue;
                    }
                    else
                    {
                        lines.Add($"{name}：条目已入库。");
                    }
                }
                catch (Exception error)
                {
                    lines.Add($"{name}：入库失败，包已保留供重试。{error.Message}");
                    continue;
                }

                try
                {
                    MarkCompleted(pkg);
                    ClearWorkFolder(work);
                    if (pkg.IsStagedCopy)
                    {
                        DeleteStagedCopy(pkg);
                        lines.Add($"{name}：已清理投递脚本生成的临时副本。");
                    }
                    else
                    {
                        lines.Add($"{name}：原包保留在原位置。");
                    }
                }
                catch (Exception error)
                {
                    lines.Add($"{name}：条目已入库，清理临时文件失败。{error.Message}");
                }
            }
            return string.Join("\n", lines);
        }

        private static void Publish(PendingPackage pkg, string work, List<Group> groups, LibraryIndex index)
        {
            ClearWorkFolder(work);
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(VfxLibrary.EntriesPath);
            if (!IsOrdinaryDirectory(VfxLibrary.EntriesPath))
                throw new IOException("无法确认库内条目目录。");
            var staged = new List<(EntryManifest Manifest, string Folder)>();
            var published = new List<(EntryManifest Manifest, string Folder)>();
            try
            {
                for (var i = 0; i < groups.Count; i++)
                {
                    var id = Hash(pkg.Key + ":" + i.ToString(CultureInfo.InvariantCulture)).Substring(0, 32);
                    // A completed folder may survive an editor exit before the index was written.
                    var manifest = VfxLibrary.ReadManifest(id);
                    if (manifest == null)
                    {
                        var folder = Path.Combine(work, i.ToString(CultureInfo.InvariantCulture));
                        manifest = ExtractGroup(groups[i], id, Path.GetFileName(pkg.Path), folder);
                        staged.Add((manifest, folder));
                    }
                    if (!index.entries.Any(entry => entry.id == id))
                        index.entries.Add(new IndexEntry
                        {
                            id = id,
                            name = manifest.name,
                            category = manifest.category,
                            folder = id,
                            addedAt = manifest.savedAt,
                            updatedAt = manifest.savedAt
                        });
                }

                foreach (var entry in staged)
                {
                    MoveEntryFolder(entry.Folder, VfxLibrary.EntryFolder(entry.Manifest.id));
                    published.Add(entry);
                }
                VfxLibrary.SaveIndex(index);
            }
            catch
            {
                foreach (var entry in published)
                    MoveEntryFolder(VfxLibrary.EntryFolder(entry.Manifest.id), entry.Folder);
                ClearWorkFolder(work);
                throw;
            }
        }

        private static void MoveEntryFolder(string source, string destination)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Move(source, destination);
                    return;
                }
                catch (Exception error) when (attempt < 2 && !Directory.Exists(destination)
                    && (error is IOException || error is UnauthorizedAccessException))
                {
                    // Windows scanners may briefly hold a newly written file open.
                    Thread.Sleep(40 * (attempt + 1));
                }
            }
        }

        private static EntryManifest ExtractGroup(Group group, string id, string sourceName, string entryFolder)
        {
            var manifest = new EntryManifest
            {
                id = id,
                name = group.name,
                category = "unindexed",
                savedWithUnity = "unknown",
                savedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                sourcePackage = sourceName
            };
            if (group.root != null)
                manifest.rootAssets.Add(group.root.path);

            var assets = Path.Combine(entryFolder, "files", "Assets");
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in group.files)
            {
                var relative = file.path.Substring("Assets/".Length);
                if (relative.Split('/').Any(part => part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal)
                    || part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || part.Contains("\\") || part.Contains(":"))
                    || relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || !paths.Add(relative))
                    throw new InvalidDataException($"包内资源路径无效或重复：{file.path}");

                var disk = Path.Combine(assets, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(disk));
                File.WriteAllBytes(disk, file.asset);
                if (file.meta != null)
                    File.WriteAllBytes(disk + ".meta", file.meta);
                manifest.files.Add(new EntryFileRecord
                {
                    relPath = file.path,
                    guid = GuidOf(file),
                    assetType = Path.GetExtension(file.path).TrimStart('.').ToLowerInvariant()
                });
            }

            manifest.pipeline = PipelineDetector.DetectOffline(manifest, entryFolder);
            LibraryFiles.WriteText(Path.Combine(entryFolder, VfxLibrary.ManifestFileName), JsonUtility.ToJson(manifest, true));
            return manifest;
        }

        private static IEnumerable<PendingPackage> PendingPackages()
        {
            if (!IsOrdinaryDirectory(IncomingPath)) yield break;
            foreach (var file in Directory.EnumerateFiles(IncomingPath, "*.unitypackage").Where(IsOrdinaryFile))
                yield return new PendingPackage(file, false);

            var staged = Path.Combine(IncomingPath, StagedFolderName);
            if (!IsOrdinaryDirectory(staged)) yield break;
            foreach (var folder in Directory.EnumerateDirectories(staged).Where(IsOrdinaryDirectory))
            {
                var marker = Path.Combine(folder, CopyMarkerName);
                if (!IsOrdinaryFile(marker) || File.ReadAllText(marker).Trim() != CopyMarkerContent)
                    continue;
                var files = Directory.EnumerateFiles(folder, "*.unitypackage").Where(IsOrdinaryFile).Take(2).ToList();
                if (files.Count == 1) yield return new PendingPackage(files[0], true);
            }
        }

        private static string ReceiptFolder => Path.Combine(IncomingPath, ".completed");

        private static bool IsCompleted(PendingPackage pkg) =>
            IsOrdinaryDirectory(ReceiptFolder) && IsOrdinaryFile(Path.Combine(ReceiptFolder, pkg.Key));

        private static void MarkCompleted(PendingPackage pkg)
        {
            if (IsCompleted(pkg)) return;
            Directory.CreateDirectory(ReceiptFolder);
            if (!IsOrdinaryDirectory(IncomingPath) || !IsOrdinaryDirectory(ReceiptFolder))
                throw new IOException("无法确认投递记录目录。");
            // If the editor exits before this receipt is written, Publish will reuse its completed entry IDs.
            LibraryFiles.WriteText(Path.Combine(ReceiptFolder, pkg.Key), "");
        }

        private static void DeleteStagedCopy(PendingPackage pkg)
        {
            var folder = Path.GetDirectoryName(pkg.Path);
            var marker = Path.Combine(folder, CopyMarkerName);
            if (!IsOrdinaryDirectory(IncomingPath) || !IsOrdinaryDirectory(Path.GetDirectoryName(folder))
                || !IsOrdinaryDirectory(folder) || !IsOrdinaryFile(marker) || !IsOrdinaryFile(pkg.Path)
                || File.ReadAllText(marker).Trim() != CopyMarkerContent
                || new PendingPackage(pkg.Path, true).Key != pkg.Key)
                throw new IOException("投递副本已变动，已保留。");

            File.Delete(pkg.Path);
            File.Delete(marker);
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }

        private static void ClearWorkFolder(string path)
        {
            if (!Directory.Exists(path)) return;
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(IncomingPath), StringComparison.Ordinal)
                || !IsOrdinaryDirectory(IncomingPath) || !IsOrdinaryDirectory(path))
                throw new IOException("无法确认入库工作目录。");
            Directory.Delete(path, true);
        }

        private static bool IsOrdinaryDirectory(string path) =>
            Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

        private static bool IsOrdinaryFile(string path) =>
            File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

        private static string Hash(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }

        private sealed class PendingPackage
        {
            internal string Path { get; }
            internal bool IsStagedCopy { get; }
            internal string Key { get; }

            internal PendingPackage(string path, bool isStagedCopy)
            {
                Path = path;
                IsStagedCopy = isStagedCopy;
                var info = new FileInfo(path);
                var name = isStagedCopy ? info.Directory.Name + "/" + info.Name : info.Name;
                if (System.IO.Path.DirectorySeparatorChar == '\\') name = name.ToUpperInvariant();
                Key = Hash(FormattableString.Invariant($"{isStagedCopy}:{name}:{info.Length}:{info.CreationTimeUtc.Ticks}:{info.LastWriteTimeUtc.Ticks}"));
            }
        }
    }
}

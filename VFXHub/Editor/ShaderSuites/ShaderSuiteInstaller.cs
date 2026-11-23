using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class ShaderSuiteInstaller
    {
        [Serializable]
        public class SuiteState
        {
            public string suiteId;
            public string installedAt;
            public string installedPath = "";
            public List<string> files = new List<string>();
        }

        [Serializable]
        public class ProjectState
        {
            public string projectPath;
            public List<SuiteState> suites = new List<SuiteState>();
        }

        [Serializable]
        public class ShaderState
        {
            public List<ProjectState> projects = new List<ProjectState>();
        }

        public enum Status { NotInstalled, Installed, PresentUnmanaged }

        private static readonly Regex MetaGuid = new Regex("guid: ([0-9a-f]+)", RegexOptions.Compiled);

        private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
        private static string StatePath => Path.Combine(VfxLibrary.RootPath, "shader-state.json");

        public static string StatusLabel(Status status)
        {
            switch (status)
            {
                case Status.Installed: return "已安装（本工具）";
                case Status.PresentUnmanaged: return "已存在（手动安装，未收编）";
                default: return "未安装";
            }
        }

        private static ShaderState LoadState()
        {
            if (File.Exists(StatePath))
                return JsonUtility.FromJson<ShaderState>(File.ReadAllText(StatePath));
            return new ShaderState();
        }

        private static void SaveState(ShaderState state)
        {
            Directory.CreateDirectory(VfxLibrary.RootPath);
            File.WriteAllText(StatePath, JsonUtility.ToJson(state, true));
        }

        private static ProjectState CurrentProject(ShaderState state)
        {
            var root = ProjectRoot;
            foreach (var project in state.projects)
                if (string.Equals(project.projectPath, root, StringComparison.OrdinalIgnoreCase))
                    return project;
            var created = new ProjectState { projectPath = root };
            state.projects.Add(created);
            return created;
        }

        public static SuiteState FindRecord(string suiteId)
        {
            var state = LoadState();
            var project = CurrentProject(state);
            var record = project.suites.FirstOrDefault(s => s.suiteId == suiteId);
            if (record != null && !RecordExists(record))
            {
                project.suites.Remove(record);
                SaveState(state);
                return null;
            }
            return record;
        }

        private static bool RecordExists(SuiteState record)
        {
            if (!string.IsNullOrEmpty(record.installedPath))
                return Directory.Exists(record.installedPath);
            return record.files.Any(f => DiskPath(f) != null);
        }

        private static string DiskPath(string projectRelativePath)
        {
            var disk = Path.Combine(ProjectRoot, projectRelativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(disk) || Directory.Exists(disk) ? disk : null;
        }

        public static Status GetStatus(ShaderSuite suite)
        {
            if (FindRecord(suite.id) != null) return Status.Installed;
            return ManagedPathExists(suite) ? Status.PresentUnmanaged : Status.NotInstalled;
        }

        private static bool ManagedPathExists(ShaderSuite suite)
        {
            return ManagedPath(suite) != null;
        }

        private static string ManagedPath(ShaderSuite suite)
        {
            switch (suite.kind)
            {
                case ShaderSuiteKind.EmbeddedPackage:
                    if (!string.IsNullOrEmpty(suite.sourcePath))
                    {
                        var target = Path.Combine(ProjectRoot, "Packages", Path.GetFileName(suite.sourcePath));
                        if (Directory.Exists(target)) return target;
                    }
                    return null;
                case ShaderSuiteKind.LooseFiles:
                    if (!string.IsNullOrEmpty(suite.sourcePath))
                    {
                        var target = Path.Combine(Application.dataPath, Path.GetFileName(suite.sourcePath));
                        if (Directory.Exists(target)) return target;
                    }
                    return null;
                default:
                    foreach (var entry in PackageEntries(suite))
                    {
                        var disk = DiskPath(entry.path);
                        if (disk != null) return disk;
                    }
                    if (!string.IsNullOrEmpty(suite.manualInstallGuess))
                    {
                        var target = Path.Combine(Application.dataPath, suite.manualInstallGuess.Substring("Assets/".Length));
                        if (Directory.Exists(target)) return target;
                    }
                    return null;
            }
        }

        private static readonly Dictionary<string, List<UnityPackageEntry>> PackageCache = new Dictionary<string, List<UnityPackageEntry>>();

        internal static List<UnityPackageEntry> PackageEntries(ShaderSuite suite)
        {
            if (suite.kind != ShaderSuiteKind.UnityPackage || !suite.found || !File.Exists(suite.sourcePath))
                return new List<UnityPackageEntry>();
            var key = suite.sourcePath + "|" + File.GetLastWriteTimeUtc(suite.sourcePath);
            if (!PackageCache.TryGetValue(key, out var entries))
            {
                try { entries = UnityPackageReader.Read(suite.sourcePath); }
                catch (Exception e)
                {
                    Debug.LogWarning($"[VFXHub] 解析 unitypackage 失败 {suite.sourcePath}: {e.Message}");
                    entries = new List<UnityPackageEntry>();
                }
                PackageCache[key] = entries;
            }
            return entries;
        }

        public static string Install(ShaderSuite suite)
        {
            if (!suite.found || (!Directory.Exists(suite.sourcePath) && !File.Exists(suite.sourcePath)))
                return "找不到源文件，请检查 Shader 源路径。";
            var record = new SuiteState
            {
                suiteId = suite.id,
                installedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
            };

            switch (suite.kind)
            {
                case ShaderSuiteKind.EmbeddedPackage:
                {
                    var folderName = Path.GetFileName(suite.sourcePath);
                    var target = Path.Combine(ProjectRoot, "Packages", folderName);
                    if (Directory.Exists(target)) return $"Packages/{folderName} 已存在，无需重复安装。";
                    CopyTree(suite.sourcePath, target);
                    record.installedPath = target;
                    break;
                }
                case ShaderSuiteKind.LooseFiles:
                {
                    var folderName = Path.GetFileName(suite.sourcePath);
                    var target = Path.Combine(Application.dataPath, folderName);
                    if (Directory.Exists(target)) return $"Assets/{folderName} 已存在，无需重复安装。";
                    CopyTree(suite.sourcePath, target);
                    record.installedPath = target;
                    AssetDatabase.Refresh();
                    break;
                }
                default:
                {
                    var entries = UnityPackageReader.Read(suite.sourcePath);
                    foreach (var entry in entries)
                    {
                        var disk = Path.Combine(ProjectRoot, entry.path.Replace('/', Path.DirectorySeparatorChar));
                        if (entry.isDirectory)
                        {
                            Directory.CreateDirectory(disk);
                            if (entry.meta != null) File.WriteAllBytes(disk + ".meta", entry.meta);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(disk));
                            File.WriteAllBytes(disk, entry.asset);
                            if (entry.meta != null) File.WriteAllBytes(disk + ".meta", entry.meta);
                        }
                        record.files.Add(entry.path);
                    }
                    if (record.files.Count == 0) return "包里没有任何资源。";
                    AssetDatabase.Refresh();
                    break;
                }
            }

            var state = LoadState();
            CurrentProject(state).suites.Add(record);
            SaveState(state);
            AssetDatabase.Refresh();
            return null;
        }

        public static string Uninstall(ShaderSuite suite)
        {
            var state = LoadState();
            var project = CurrentProject(state);
            var record = project.suites.FirstOrDefault(s => s.suiteId == suite.id);

            if (record != null)
            {
                if (!string.IsNullOrEmpty(record.installedPath) && Directory.Exists(record.installedPath))
                {
                    Directory.Delete(record.installedPath, true);
                    var meta = record.installedPath + ".meta";
                    if (File.Exists(meta)) File.Delete(meta);
                }
                foreach (var file in record.files)
                {
                    var disk = Path.Combine(ProjectRoot, file.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(disk)) File.Delete(disk);
                    else if (Directory.Exists(disk)) Directory.Delete(disk, true);
                    if (File.Exists(disk + ".meta")) File.Delete(disk + ".meta");
                    PruneEmptyDirsUpToAssets(Path.GetDirectoryName(disk));
                }
                project.suites.Remove(record);
            }
            else
            {
                if (suite.kind == ShaderSuiteKind.UnityPackage)
                    return "没有卸载记录。若文件已在项目里，先点「收编手动安装」再卸载。";
                var managed = ManagedPath(suite);
                if (managed == null) return "没有可卸载的记录。";
                Directory.Delete(managed, true);
                var meta = managed + ".meta";
                if (File.Exists(meta)) File.Delete(meta);
            }

            SaveState(state);
            AssetDatabase.Refresh();
            return null;
        }

        public static string Adopt(ShaderSuite suite)
        {
            var record = new SuiteState
            {
                suiteId = suite.id,
                installedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
            };
            if (suite.kind == ShaderSuiteKind.UnityPackage)
            {
                foreach (var entry in PackageEntries(suite))
                    if (DiskPath(entry.path) != null) record.files.Add(entry.path);
                if (record.files.Count == 0) return "项目里没有检测到该套件的文件。";
            }
            else
            {
                var managed = ManagedPath(suite);
                if (managed == null) return "项目里没有检测到该套件的安装位置。";
                record.installedPath = managed;
            }
            var state = LoadState();
            CurrentProject(state).suites.Add(record);
            SaveState(state);
            return null;
        }

        public static void ForgetRecord(string suiteId)
        {
            var state = LoadState();
            var project = CurrentProject(state);
            project.suites.RemoveAll(s => s.suiteId == suiteId);
            SaveState(state);
        }

        public static List<string> FindUsers(ShaderSuite suite)
        {
            var guids = SuiteGuids(suite);
            var result = new List<string>();
            if (guids.Count == 0) return result;

            var ownRoot = suite.kind == ShaderSuiteKind.UnityPackage ? null : ManagedPath(suite);
            var ownPaths = OwnPaths(suite);
            var textAssets = Directory.GetFiles(Application.dataPath, "*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".mat" || ext == ".unity" || ext == ".prefab" || ext == ".asset" || ext == ".controller";
                })
                .Where(f => ownRoot == null || !f.StartsWith(ownRoot, StringComparison.OrdinalIgnoreCase));

            foreach (var file in textAssets)
            {
                if (file.EndsWith(".meta")) continue;
                var rel = "Assets" + file.Substring(Application.dataPath.Length).Replace('\\', '/');
                if (ownPaths.Contains(rel)) continue;
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }
                foreach (Match match in MetaGuid.Matches(text))
                {
                    if (guids.Contains(match.Groups[1].Value))
                    {
                        result.Add(rel);
                        break;
                    }
                }
            }
            return result;
        }

        private static HashSet<string> OwnPaths(ShaderSuite suite)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var record = FindRecord(suite.id);
            if (record != null)
            {
                foreach (var f in record.files) result.Add(f);
            }
            foreach (var entry in PackageEntries(suite)) result.Add(entry.path);
            return result;
        }

        private static HashSet<string> SuiteGuids(ShaderSuite suite)
        {
            var guids = new HashSet<string>();
            var record = FindRecord(suite.id);
            var metaFiles = new List<string>();

            if (record != null && !string.IsNullOrEmpty(record.installedPath) && Directory.Exists(record.installedPath))
                metaFiles.AddRange(Directory.GetFiles(record.installedPath, "*.meta", SearchOption.AllDirectories));
            else if (record != null)
                metaFiles.AddRange(record.files.Select(f => Path.Combine(ProjectRoot, f.Replace('/', Path.DirectorySeparatorChar)) + ".meta"));
            else
            {
                var managed = ManagedPath(suite);
                if (managed != null && Directory.Exists(managed))
                    metaFiles.AddRange(Directory.GetFiles(managed, "*.meta", SearchOption.AllDirectories));
                foreach (var entry in PackageEntries(suite))
                {
                    var disk = DiskPath(entry.path);
                    if (disk != null && File.Exists(disk + ".meta")) metaFiles.Add(disk + ".meta");
                }
            }

            foreach (var meta in metaFiles)
            {
                if (!File.Exists(meta)) continue;
                var match = MetaGuid.Match(File.ReadAllText(meta));
                if (match.Success) guids.Add(match.Groups[1].Value);
            }
            return guids;
        }

        private static void CopyTree(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(dir) == ".git") continue;
                var rel = Path.GetRelativePath(source, dir);
                if (rel.Split(Path.DirectorySeparatorChar).Any(p => p == ".git")) continue;
                Directory.CreateDirectory(Path.Combine(target, rel));
            }
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(source, file);
                if (rel.Split(Path.DirectorySeparatorChar).Any(p => p == ".git")) continue;
                if (Path.GetFileName(file) == ".DS_Store") continue;
                var dest = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest, true);
            }
        }

        private static void PruneEmptyDirsUpToAssets(string dir)
        {
            var assetsRoot = Application.dataPath;
            while (!string.IsNullOrEmpty(dir)
                   && !string.Equals(dir, assetsRoot, StringComparison.OrdinalIgnoreCase)
                   && dir.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase)
                   && Directory.Exists(dir)
                   && Directory.GetFileSystemEntries(dir).Length == 0)
            {
                var parent = Path.GetDirectoryName(dir);
                Directory.Delete(dir);
                var meta = dir + ".meta";
                if (File.Exists(meta)) File.Delete(meta);
                dir = parent;
            }
        }
    }
}

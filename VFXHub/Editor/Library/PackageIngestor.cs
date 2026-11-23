using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VFXHub
{
    // Handles .unitypackage files dropped into VFXLibrary/incoming via 入库投递.bat:
    // extracts them into library entry folders so the 收编外部文件夹 flow can index them.
    // Packages containing multiple root prefabs are split into one entry per effect
    // (dependency closure); unreferenced files land in a "<pkg>_其他" entry.
    public static class PackageIngestor
    {
        private static readonly Regex GuidPattern = new Regex("guid: ([0-9a-f]{32})", RegexOptions.Compiled);

        private static readonly HashSet<string> TextRefExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "prefab", "unity", "mat", "controller", "overrideController", "playable",
            "asset", "anim", "mask", "preset"
        };

        private const long MaxParseSize = 8L * 1024 * 1024;

        public static string IncomingPath => Path.Combine(VfxLibrary.RootPath, "incoming");

        public static List<string> ListIncoming()
        {
            if (!Directory.Exists(IncomingPath)) return new List<string>();
            return Directory.GetFiles(IncomingPath, "*.unitypackage").ToList();
        }

        private class Group
        {
            public string name;
            public List<UnityPackageEntry> files = new List<UnityPackageEntry>();
        }

        public static string IngestAll()
        {
            var lines = new List<string>();
            foreach (var pkg in ListIncoming())
            {
                var fileName = Path.GetFileName(pkg);
                try
                {
                    var pkgName = Path.GetFileNameWithoutExtension(pkg);
                    var entries = UnityPackageReader.Read(pkg);
                    var files = entries
                        .Where(e => !e.isDirectory && e.asset != null && e.path.StartsWith("Assets/"))
                        .ToList();

                    if (files.Count == 0)
                    {
                        lines.Add($"{fileName}：包里没有 Assets/ 资源，已跳过。");
                    }
                    else
                    {
                        var groups = SplitGroups(pkgName, files);
                        foreach (var group in groups)
                            ExtractGroup(group);

                        if (groups.Count == 1 && groups[0].name == Sanitize(pkgName))
                        {
                            lines.Add($"{fileName} → 条目「{groups[0].name}」：{files.Count} 个文件（没有根预制体，整包作为一个条目）");
                        }
                        else
                        {
                            var other = groups.FirstOrDefault(g => g.name == Sanitize(pkgName) + "_其他");
                            var rootCount = groups.Count - (other != null ? 1 : 0);
                            var tail = other != null ? $"，{other.files.Count} 个未挂接文件归入「{other.name}」" : "";
                            lines.Add($"{fileName} → 按根预制体拆出 {rootCount} 个特效条目{tail}");
                        }
                    }
                    MoveProcessed(pkg);
                }
                catch (Exception e)
                {
                    lines.Add($"{fileName}：解包失败 - {e.Message}");
                }
            }
            return string.Join("\n", lines);
        }

        private static List<Group> SplitGroups(string pkgName, List<UnityPackageEntry> files)
        {
            var guidToEntry = new Dictionary<string, UnityPackageEntry>();
            var refsByGuid = new Dictionary<string, List<string>>();
            foreach (var file in files)
            {
                var guid = GuidOf(file);
                if (string.IsNullOrEmpty(guid) || guidToEntry.ContainsKey(guid)) continue;
                guidToEntry[guid] = file;
                if (TextRefExtensions.Contains(Ext(file.path)) && file.asset.LongLength <= MaxParseSize)
                    refsByGuid[guid] = Matches(file).ToList();
            }

            var referenced = new HashSet<string>();
            foreach (var pair in refsByGuid)
            {
                // Only prefab→prefab nesting disqualifies a root; demo scenes reference
                // every effect prefab and must not, or nothing would ever be a root.
                if (Ext(guidToEntry[pair.Key].path) != "prefab") continue;
                foreach (var r in pair.Value)
                    if (r != pair.Key && guidToEntry.ContainsKey(r)) referenced.Add(r);
            }

            var roots = guidToEntry
                .Where(p => Ext(p.Value.path) == "prefab" && !referenced.Contains(p.Key))
                .OrderBy(p => p.Value.path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (roots.Count == 0)
                return new List<Group> { new Group { name = Sanitize(pkgName), files = files } };

            var covered = new HashSet<string>();
            var groups = new List<Group>();
            foreach (var root in roots)
            {
                var group = new Group { name = Sanitize(Path.GetFileNameWithoutExtension(root.Value.path)) };
                var visited = new HashSet<string>();
                var queue = new Queue<string>();
                queue.Enqueue(root.Key);
                while (queue.Count > 0)
                {
                    var guid = queue.Dequeue();
                    if (!visited.Add(guid)) continue;
                    if (!guidToEntry.TryGetValue(guid, out var entry)) continue;
                    group.files.Add(entry);
                    if (refsByGuid.TryGetValue(guid, out var refs))
                        foreach (var r in refs)
                            if (guidToEntry.ContainsKey(r)) queue.Enqueue(r);
                }
                covered.UnionWith(visited);
                groups.Add(group);
            }

            var leftovers = guidToEntry.Where(p => !covered.Contains(p.Key)).Select(p => p.Value).ToList();
            if (leftovers.Count > 0)
                groups.Add(new Group { name = Sanitize(pkgName) + "_其他", files = leftovers });
            return groups;
        }

        private static void ExtractGroup(Group group)
        {
            var target = UniqueTargetFolder(group.name);
            foreach (var entry in group.files)
            {
                var rel = entry.path.Substring("Assets/".Length).Replace('/', Path.DirectorySeparatorChar);
                var disk = Path.Combine(target, "files", "Assets", rel);
                Directory.CreateDirectory(Path.GetDirectoryName(disk));
                File.WriteAllBytes(disk, entry.asset ?? new byte[0]);
                if (entry.meta != null) File.WriteAllBytes(disk + ".meta", entry.meta);
            }
        }

        private static string GuidOf(UnityPackageEntry entry)
        {
            if (entry.meta == null) return "";
            var match = GuidPattern.Match(Encoding.UTF8.GetString(entry.meta));
            return match.Success ? match.Groups[1].Value : "";
        }

        private static IEnumerable<string> Matches(UnityPackageEntry entry)
        {
            return GuidPattern.Matches(Encoding.UTF8.GetString(entry.asset))
                .Cast<Match>()
                .Select(m => m.Groups[1].Value);
        }

        private static string Ext(string path)
        {
            var dot = path.LastIndexOf('.');
            return dot < 0 ? "" : path.Substring(dot + 1);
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

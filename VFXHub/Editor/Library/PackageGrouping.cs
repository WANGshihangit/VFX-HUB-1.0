using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VFXHub
{
    internal static class PackageGrouping
    {
        private static readonly Regex GuidPattern = new Regex(@"guid:\s*([0-9a-fA-F]{32})", RegexOptions.Compiled);

        private static readonly HashSet<string> TextRefExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "prefab", "unity", "mat", "controller", "overrideController", "playable",
            "asset", "anim", "mask", "preset", "shadergraph", "shadersubgraph"
        };

        private const long MaxParseSize = 8L * 1024 * 1024;

        internal sealed class Group
        {
            public string name;
            public UnityPackageEntry root;
            public List<UnityPackageEntry> files = new List<UnityPackageEntry>();
        }

        internal static List<Group> SplitGroups(string pkgName, List<UnityPackageEntry> files, bool everyPrefab = false)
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
                .Where(p => Ext(p.Value.path) == "prefab" && (everyPrefab || !referenced.Contains(p.Key)))
                .OrderBy(p => p.Value.path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (roots.Count == 0)
                return new List<Group> { new Group { name = Sanitize(pkgName), files = files } };

            var covered = new HashSet<string>();
            var groups = new List<Group>();
            foreach (var root in roots)
            {
                var group = new Group { root = root.Value, name = Sanitize(Path.GetFileNameWithoutExtension(root.Value.path)) };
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

            var leftovers = files.Where(file => !covered.Contains(GuidOf(file))).ToList();
            if (leftovers.Count > 0)
                groups.Add(new Group { name = Sanitize(pkgName) + "_其他", files = leftovers });
            return groups;
        }

        internal static string GuidOf(UnityPackageEntry entry)
        {
            if (entry.meta == null) return "";
            var match = GuidPattern.Match(Encoding.UTF8.GetString(entry.meta));
            return match.Success ? match.Groups[1].Value.ToLowerInvariant() : "";
        }

        private static IEnumerable<string> Matches(UnityPackageEntry entry)
        {
            var text = Encoding.UTF8.GetString(entry.asset);
            // Graph nodes embed escaped JSON, including subgraph and texture references.
            var ext = Ext(entry.path);
            if (ext == "shadergraph" || ext == "shadersubgraph")
                text = Regex.Replace(text.Replace("\\\"", "\""), @"""guid""\s*:\s*""", "guid: ",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return GuidPattern.Matches(text)
                .Cast<Match>()
                .Select(m => m.Groups[1].Value.ToLowerInvariant());
        }

        private static string Ext(string path)
        {
            var dot = path.LastIndexOf('.');
            return dot < 0 ? "" : path.Substring(dot + 1).ToLowerInvariant();
        }

        internal static string Sanitize(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
    }
}

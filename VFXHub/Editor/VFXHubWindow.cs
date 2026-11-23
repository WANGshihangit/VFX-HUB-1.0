using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class VFXHubWindow : EditorWindow
    {
        private const float CardWidth = 150f;
        private const float ThumbSize = 128f;

        private List<EntryManifest> _entries = new List<EntryManifest>();
        private List<string> _unindexed = new List<string>();
        private readonly Dictionary<string, Texture2D> _thumbs = new Dictionary<string, Texture2D>();
        private Vector2 _gridScroll;
        private Vector2 _detailScroll;
        private Vector2 _catScroll;
        private string _search = "";
        private string _selectedCategory = "All";
        private string _selectedEntryId;
        private HashSet<string> _importSelection = new HashSet<string>();
        private string _targetFolder = "Assets/VFXHubImported";
        private string _lastReport = "";

        [MenuItem("Window/VFX Hub")]
        public static void Open()
        {
            var window = GetWindow<VFXHubWindow>("VFX Hub");
            window.minSize = new Vector2(720f, 480f);
        }

        private void OnEnable() => Reload();

        private void Reload()
        {
            VfxLibrary.EnsureStructure();
            _entries = VfxLibrary.ListEntries();
            _unindexed = VfxLibrary.ListUnindexedFolders();
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (_unindexed.Count > 0)
                EditorGUILayout.HelpBox($"{_unindexed.Count} unindexed folder(s) detected in library (added outside Unity). Use 'Adopt Unindexed' after reviewing.", MessageType.Warning);
            EditorGUILayout.BeginHorizontal();
            DrawCategories();
            DrawGrid();
            DrawDetails();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(60f))) Reload();
            if (GUILayout.Button("Rebuild Index", EditorStyles.toolbarButton, GUILayout.Width(90f)))
            {
                VfxLibrary.RebuildIndex();
                Reload();
            }
            if (_unindexed.Count > 0 && GUILayout.Button("Adopt Unindexed", EditorStyles.toolbarButton, GUILayout.Width(110f)))
                AdoptUnindexed();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Save Selection to Library", EditorStyles.toolbarButton, GUILayout.Width(160f)))
                SaveSelection();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Library path", GUILayout.Width(70f));
            var newPath = EditorGUILayout.TextField(VfxSettings.LibraryPath);
            if (newPath != VfxSettings.LibraryPath)
            {
                VfxSettings.LibraryPath = newPath;
                Reload();
            }
            EditorGUILayout.LabelField("Target folder", GUILayout.Width(80f));
            _targetFolder = EditorGUILayout.TextField(_targetFolder);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawCategories()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(140f));
            EditorGUILayout.LabelField("Categories", EditorStyles.boldLabel);
            _search = EditorGUILayout.TextField(_search);
            _catScroll = EditorGUILayout.BeginScrollView(_catScroll);
            var categories = new List<string> { "All" };
            categories.AddRange(_entries.Select(e => e.category).Distinct().OrderBy(c => c));
            foreach (var category in categories)
            {
                var selected = _selectedCategory == category;
                var style = new GUIStyle(EditorStyles.label)
                {
                    fontStyle = selected ? FontStyle.Bold : FontStyle.Normal,
                    normal = { textColor = selected ? Color.white : new Color(0.75f, 0.75f, 0.75f) }
                };
                if (GUILayout.Button($"{category} ({CountIn(category)})", style))
                    _selectedCategory = category;
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private int CountIn(string category)
        {
            return Filtered().Count(e => category == "All" || e.category == category);
        }

        private List<EntryManifest> Filtered()
        {
            return _entries.Where(e =>
                (_selectedCategory == "All" || e.category == _selectedCategory) &&
                (string.IsNullOrEmpty(_search) || e.name.ToLowerInvariant().Contains(_search.ToLowerInvariant()) || e.tags.Any(t => t.ToLowerInvariant().Contains(_search.ToLowerInvariant()))))
                .ToList();
        }

        private void DrawGrid()
        {
            _gridScroll = EditorGUILayout.BeginScrollView(_gridScroll);
            var list = Filtered();
            if (list.Count == 0)
                GUILayout.Label("No entries. Select assets in Project window and click 'Save Selection to Library'.", EditorStyles.wordWrappedLabel);
            int perRow = Mathf.Max(1, (int)((position.width - 460f) / CardWidth));
            for (int i = 0; i < list.Count; i += perRow)
            {
                EditorGUILayout.BeginHorizontal();
                foreach (var entry in list.Skip(i).Take(perRow))
                    DrawCard(entry);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawCard(EntryManifest entry)
        {
            var selected = entry.id == _selectedEntryId;
            var style = new GUIStyle("box") { fixedWidth = CardWidth - 8f, padding = new RectOffset(6, 6, 6, 6) };
            if (selected) style.normal.background = EditorGUIUtility.whiteTexture;
            EditorGUILayout.BeginVertical(style);
            var rect = GUILayoutUtility.GetRect(ThumbSize, ThumbSize, GUILayout.Width(ThumbSize));
            GUI.DrawTexture(rect, GetThumb(entry));
            if (selected) GUI.Box(rect, "", new GUIStyle("SelectionRect") { fixedWidth = ThumbSize, fixedHeight = ThumbSize });
            EditorGUILayout.LabelField(entry.name, EditorStyles.boldLabel, GUILayout.Width(CardWidth - 20f));
            var compat = VfxCompatibility.Evaluate(entry);
            var prevColor = GUI.contentColor;
            GUI.contentColor = LevelColor(compat.level);
            EditorGUILayout.LabelField($"{string.Join("/", entry.pipeline)} · {compat.level}", EditorStyles.miniLabel, GUILayout.Width(CardWidth - 20f));
            GUI.contentColor = prevColor;
            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                _selectedEntryId = entry.id;
                _importSelection = new HashSet<string>(entry.files.Select(f => f.relPath));
                Repaint();
            }
            EditorGUILayout.EndVertical();
        }

        private static Color LevelColor(string level)
        {
            switch (level)
            {
                case "compatible": return new Color(0.4f, 0.85f, 0.4f);
                case "warning": return new Color(0.95f, 0.75f, 0.2f);
                case "incompatible": return new Color(0.95f, 0.35f, 0.3f);
                default: return new Color(0.7f, 0.7f, 0.7f);
            }
        }

        private Texture2D GetThumb(EntryManifest entry)
        {
            if (string.IsNullOrEmpty(entry.thumbnail)) return EditorGUIUtility.whiteTexture;
            var path = Path.Combine(VfxLibrary.EntryFolder(entry.id), entry.thumbnail);
            if (!File.Exists(path)) return EditorGUIUtility.whiteTexture;
            var key = path + File.GetLastWriteTimeUtc(path);
            if (_thumbs.TryGetValue(key, out var cached)) return cached;
            var tex = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path)))
            {
                _thumbs[key] = tex;
                return tex;
            }
            return EditorGUIUtility.whiteTexture;
        }

        private void DrawDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(300f));
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            var entry = _entries.FirstOrDefault(e => e.id == _selectedEntryId);
            if (entry == null)
            {
                GUILayout.Label("Select an entry to see details.", EditorStyles.wordWrappedLabel);
            }
            else
            {
                EditorGUILayout.LabelField(entry.name, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Category", entry.category);
                EditorGUILayout.LabelField("Saved with", entry.savedWithUnity);
                EditorGUILayout.LabelField("Saved at", entry.savedAt);
                EditorGUILayout.LabelField("Pipeline", string.Join(", ", entry.pipeline));
                EditorGUILayout.LabelField("Files", entry.files.Count.ToString());
                EditorGUILayout.LabelField("External refs", entry.externalRefs.Count.ToString());

                var compat = VfxCompatibility.Evaluate(entry);
                var prev = GUI.contentColor;
                GUI.contentColor = LevelColor(compat.level);
                EditorGUILayout.LabelField("Compatibility: " + compat.level, EditorStyles.boldLabel);
                GUI.contentColor = prev;
                foreach (var message in compat.messages)
                    EditorGUILayout.HelpBox(message, MessageType.Warning);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Files (tick to include in import)", EditorStyles.boldLabel);
                foreach (var file in entry.files)
                {
                    var on = _importSelection.Contains(file.relPath);
                    var next = EditorGUILayout.ToggleLeft(file.relPath, on, EditorStyles.miniLabel);
                    if (next != on)
                    {
                        if (next) _importSelection.Add(file.relPath);
                        else _importSelection.Remove(file.relPath);
                    }
                }

                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Import All")) DoImport(entry, null);
                if (GUILayout.Button("Import Selected")) DoImport(entry, _importSelection);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(_lastReport))
                EditorGUILayout.HelpBox(_lastReport, MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        private void DoImport(EntryManifest entry, HashSet<string> selection)
        {
            var report = VfxImporter.ImportEntry(entry.id, _targetFolder + "/" + Sanitize(entry.name), selection);
            _lastReport = $"imported={report.imported.Count} reused={report.reused.Count} skipped={report.skipped.Count}\n" +
                          (report.warnings.Count == 0 ? "no warnings" : string.Join("\n", report.warnings));
            AssetDatabase.Refresh();
        }

        private void SaveSelection()
        {
            var paths = Selection.objects
                .Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith("Assets/"))
                .ToArray();
            if (paths.Length == 0)
            {
                EditorUtility.DisplayDialog("VFX Hub", "Select assets (prefabs) in the Project window first.", "OK");
                return;
            }
            var category = _selectedCategory == "All" ? "uncategorized" : _selectedCategory;
            var report = VfxPackager.SaveToLibrary(paths, category);
            foreach (var root in paths.Where(p => p.EndsWith(".prefab")))
                VfxThumbnailCapture.Request(root, report.entryId);
            _lastReport = $"saved files={report.copiedFiles} externalRefs={report.externalRefs}\n" +
                          (report.warnings.Count == 0 ? "no warnings" : string.Join("\n", report.warnings));
            Reload();
        }

        private void AdoptUnindexed()
        {
            foreach (var folder in _unindexed.ToList())
            {
                var manifestPath = Path.Combine(VfxLibrary.EntriesPath, folder, VfxLibrary.ManifestFileName);
                if (File.Exists(manifestPath)) continue;
                var manifest = new EntryManifest
                {
                    id = folder,
                    name = folder,
                    category = "unindexed",
                    savedWithUnity = "unknown",
                    savedAt = System.DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
                };
                var filesRoot = Path.Combine(VfxLibrary.EntriesPath, folder, "files");
                if (Directory.Exists(filesRoot))
                {
                    foreach (var file in Directory.GetFiles(filesRoot, "*", SearchOption.AllDirectories))
                    {
                        if (file.EndsWith(".meta")) continue;
                        var rel = "Assets/" + Path.GetRelativePath(filesRoot, file).Replace('\\', '/');
                        var meta = file + ".meta";
                        var guid = File.Exists(meta)
                            ? System.Text.RegularExpressions.Regex.Match(File.ReadAllText(meta), "guid: ([0-9a-f]+)").Groups[1].Value
                            : "";
                        manifest.files.Add(new EntryFileRecord
                        {
                            relPath = rel,
                            guid = guid,
                            assetType = Path.GetExtension(file).TrimStart('.').ToLowerInvariant()
                        });
                    }
                }
                VfxLibrary.WriteManifest(manifest);
            }
            VfxLibrary.RebuildIndex();
            Reload();
        }

        private static string Sanitize(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
    }
}

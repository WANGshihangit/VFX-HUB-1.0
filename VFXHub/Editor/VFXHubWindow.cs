using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class VFXHubWindow : EditorWindow
    {
        private const float CardWidth = 150f;
        private const float ThumbSize = 128f;
        private const float TexCardWidth = 120f;
        private const float TexThumb = 96f;

        private static readonly string[] GroupOrder = { "预制体", "材质", "贴图", "着色器", "动画", "模型", "音频", "其他" };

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
        private float _leftWidth = 140f;
        private float _rightWidth = 300f;
        private int _dragSplitter;
        private float _dragStartX;
        private float _dragStartWidth;
        private bool _showNewCat;
        private string _newCatName = "";
        private bool _textureMode;
        private string _selectedTextureKey;
        private string _selectedTextureCategory = "All";
        private bool _shaderMode;
        private string _selectedSuiteId;
        private List<ShaderSuite> _shaderSuites = new List<ShaderSuite>();
        private List<string> _shaderUsers = new List<string>();
        private string _shaderUsersFor;
        private List<string> _incomingPackages = new List<string>();
        private readonly Dictionary<string, Texture2D> _previewCache = new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, string> _shaderPipeCache = new Dictionary<string, string>();
        private string _guidMapEntryId;
        private Dictionary<string, EntryFileRecord> _guidMap = new Dictionary<string, EntryFileRecord>();
        private static readonly Regex MainTexGuid = new Regex("m_MainTex:\\s*\\{[^}]*guid:\\s*([0-9a-f]+)", RegexOptions.Compiled);

        [MenuItem("Window/VFX Hub/打开窗口", false, 0)]
        public static void Open()
        {
            var window = GetWindow<VFXHubWindow>("VFX 资源库");
            window.minSize = new Vector2(720f, 480f);
        }

        private void OnEnable()
        {
            VfxThumbnailCapture.OnCaptured += OnThumbCaptured;
            Reload();
        }

        private void OnDisable() => VfxThumbnailCapture.OnCaptured -= OnThumbCaptured;

        private void OnThumbCaptured()
        {
            Reload();
            Repaint();
        }

        private void Reload()
        {
            VfxLibrary.EnsureStructure();
            _entries = VfxLibrary.ListEntries();
            _unindexed = VfxLibrary.ListUnindexedFolders();
            _incomingPackages = PackageIngestor.ListIncoming();
            _shaderSuites = ShaderSuiteCatalog.Discover();
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (_unindexed.Count > 0)
                EditorGUILayout.HelpBox($"检测到 {_unindexed.Count} 个库内未索引文件夹（在 Unity 之外拷入）。确认内容后可点「收编外部文件夹」。", MessageType.Warning);
            if (_incomingPackages.Count > 0)
                EditorGUILayout.HelpBox($"检测到 {_incomingPackages.Count} 个投递进来的 .unitypackage（在库的 incoming 文件夹里）。点「解包unitypackage入库」直接解成库条目；一个包含多个特效时会自动按预制体拆成多个条目。", MessageType.Info);
            EditorGUILayout.BeginHorizontal();
            if (_shaderMode)
            {
                DrawShaderList();
            }
            else
            {
                DrawCategories();
                DrawSplitter(1, ref _leftWidth, 100f, 1f);
                if (_textureMode) DrawTextureGrid();
                else DrawGrid();
            }
            DrawSplitter(2, ref _rightWidth, 220f, -1f);
            if (_shaderMode) DrawShaderDetails();
            else if (_textureMode) DrawTextureDetails();
            else DrawDetails();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawSplitter(int id, ref float width, float min, float direction)
        {
            var rect = GUILayoutUtility.GetRect(4f, 0f, GUILayout.Width(4f), GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(rect, new Color(0.16f, 0.16f, 0.16f));
            var e = Event.current;
            if (e.type == EventType.MouseDown && rect.Contains(e.mousePosition))
            {
                _dragSplitter = id;
                _dragStartX = e.mousePosition.x;
                _dragStartWidth = width;
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _dragSplitter == id)
            {
                width = Mathf.Max(min, _dragStartWidth + direction * (e.mousePosition.x - _dragStartX));
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp && _dragSplitter == id)
            {
                _dragSplitter = 0;
            }
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("刷新", EditorStyles.toolbarButton, GUILayout.Width(50f))) Reload();
            if (GUILayout.Button("重建索引", EditorStyles.toolbarButton, GUILayout.Width(70f)))
            {
                VfxLibrary.RebuildIndex();
                Reload();
            }
            if (_unindexed.Count > 0 && GUILayout.Button("收编外部文件夹", EditorStyles.toolbarButton, GUILayout.Width(110f)))
                AdoptUnindexed();
            if (_incomingPackages.Count > 0 && GUILayout.Button("解包unitypackage入库", EditorStyles.toolbarButton, GUILayout.Width(150f)))
                IngestPackages();
            if (DrawModeTab("特效库", !_textureMode && !_shaderMode)) { _textureMode = false; _shaderMode = false; }
            if (DrawModeTab("纹理墙", _textureMode && !_shaderMode)) { _textureMode = true; _shaderMode = false; }
            if (DrawModeTab("Shader库", _shaderMode)) { _shaderMode = true; _textureMode = false; }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("批量入库", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                BatchSave();
            if (GUILayout.Button("保存选中到资源库", EditorStyles.toolbarButton, GUILayout.Width(130f)))
                SaveSelection();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (_shaderMode)
            {
                EditorGUILayout.LabelField("Shader 源路径", GUILayout.Width(72f));
                var newSrc = EditorGUILayout.TextField(VfxSettings.ShaderSourcePath);
                if (newSrc != VfxSettings.ShaderSourcePath)
                {
                    VfxSettings.ShaderSourcePath = newSrc;
                    Reload();
                }
                if (GUILayout.Button("默认", EditorStyles.miniButton, GUILayout.Width(40f)))
                {
                    VfxSettings.ShaderSourcePath = VfxLibrary.DefaultShaderSourcePath;
                    Reload();
                }
            }
            else
            {
                EditorGUILayout.LabelField("资源库路径", GUILayout.Width(62f));
                var newPath = EditorGUILayout.TextField(VfxSettings.LibraryPath);
                if (newPath != VfxSettings.LibraryPath)
                {
                    VfxSettings.LibraryPath = newPath;
                    Reload();
                }
                if (GUILayout.Button("默认", EditorStyles.miniButton, GUILayout.Width(40f)))
                {
                    VfxSettings.LibraryPath = VfxLibrary.DefaultLibraryPath;
                    Reload();
                }
                EditorGUILayout.LabelField("导入到", GUILayout.Width(42f));
                _targetFolder = EditorGUILayout.TextField(_targetFolder);
                if (GUILayout.Button("默认", EditorStyles.miniButton, GUILayout.Width(40f)))
                    _targetFolder = "Assets/VFXHubImported";
            }
            EditorGUILayout.EndHorizontal();
        }

        private bool DrawModeTab(string label, bool active)
        {
            var style = new GUIStyle(EditorStyles.toolbarButton)
            {
                fontStyle = active ? FontStyle.Bold : FontStyle.Normal,
                normal = { textColor = active ? new Color(0.4f, 0.85f, 1f) : new Color(0.8f, 0.8f, 0.8f) }
            };
            return GUILayout.Button(label, style, GUILayout.Width(60f));
        }

        private void DrawCategories()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_leftWidth));
            EditorGUILayout.LabelField(_textureMode ? "贴图分类" : "分类", EditorStyles.boldLabel);
            _search = EditorGUILayout.TextField(_search);
            _catScroll = EditorGUILayout.BeginScrollView(_catScroll);
            if (_selectedCategory == "uncategorized") _selectedCategory = "All";
            var categories = new List<string> { "All" };
            if (_textureMode) categories.AddRange(VfxLibrary.ListTextureCategories());
            else categories.AddRange(VfxLibrary.ListCategories().Where(c => c != "uncategorized"));
            var current = _textureMode ? _selectedTextureCategory : _selectedCategory;
            foreach (var category in categories)
            {
                var selected = current == category;
                var style = new GUIStyle(EditorStyles.label)
                {
                    fontStyle = selected ? FontStyle.Bold : FontStyle.Normal,
                    normal = { textColor = selected ? Color.white : new Color(0.75f, 0.75f, 0.75f) }
                };
                if (GUILayout.Button($"{CategoryLabel(category)} ({CountIn(category)})", style))
                {
                    if (_textureMode) _selectedTextureCategory = category;
                    else _selectedCategory = category;
                }
            }
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("＋ 新建分类", EditorStyles.miniButton))
                _showNewCat = !_showNewCat;
            if (_showNewCat)
            {
                EditorGUILayout.BeginHorizontal();
                _newCatName = EditorGUILayout.TextField(_newCatName);
                if (GUILayout.Button("创建", EditorStyles.miniButton, GUILayout.Width(40f)))
                {
                    if (_textureMode) VfxLibrary.EnsureTextureCategory(_newCatName.Trim());
                    else VfxLibrary.EnsureCategory(_newCatName.Trim());
                    _newCatName = "";
                    _showNewCat = false;
                    Reload();
                }
                EditorGUILayout.EndHorizontal();
            }
            if (current != "All" && GUILayout.Button("删除" + (_textureMode ? "贴图" : "") + "分类「" + CategoryLabel(current) + "」", EditorStyles.miniButton))
            {
                if (EditorUtility.DisplayDialog("删除分类", "删除后该分类下的" + (_textureMode ? "贴图" : "条目") + "会移到「未分类」。继续？", "删除", "取消"))
                {
                    if (_textureMode)
                    {
                        VfxLibrary.DeleteTextureCategory(_selectedTextureCategory);
                        _selectedTextureCategory = "All";
                    }
                    else
                    {
                        VfxLibrary.DeleteCategory(_selectedCategory);
                        _selectedCategory = "All";
                    }
                    Reload();
                }
            }
            EditorGUILayout.EndVertical();
        }

        private static string CategoryLabel(string category)
        {
            if (category == "All") return "全部";
            if (category == "uncategorized") return "未分类";
            if (category == "unindexed") return "未索引";
            return category;
        }

        private int CountIn(string category)
        {
            if (_textureMode) return TextureItems(category).Count;
            return SearchFiltered().Count(e => category == "All" || e.category == category);
        }

        private List<EntryManifest> SearchFiltered()
        {
            return _entries.Where(e =>
                string.IsNullOrEmpty(_search) || e.name.ToLowerInvariant().Contains(_search.ToLowerInvariant()) || e.tags.Any(t => t.ToLowerInvariant().Contains(_search.ToLowerInvariant())))
                .ToList();
        }

        private List<EntryManifest> Filtered()
        {
            return SearchFiltered().Where(e => _selectedCategory == "All" || e.category == _selectedCategory).ToList();
        }

        private void DrawGrid()
        {
            _gridScroll = EditorGUILayout.BeginScrollView(_gridScroll);
            var list = Filtered();
            if (list.Count == 0)
                GUILayout.Label("资源库为空。在 Project 窗口选中预制体后点「保存选中到资源库」。", EditorStyles.wordWrappedLabel);
            int perRow = Mathf.Max(1, (int)((position.width - _leftWidth - _rightWidth - 20f) / CardWidth));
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
            var thumb = GetThumb(entry);
            if (thumb != null)
                GUI.DrawTexture(rect, thumb);
            else
            {
                EditorGUI.DrawRect(rect, new Color(0.23f, 0.23f, 0.23f));
                GUI.Label(rect, "无预览", new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter });
            }
            if (selected) GUI.Box(rect, "", new GUIStyle("SelectionRect") { fixedWidth = ThumbSize, fixedHeight = ThumbSize });
            EditorGUILayout.LabelField(entry.name, EditorStyles.boldLabel, GUILayout.Width(CardWidth - 20f));
            EditorGUILayout.LabelField(Summary(entry), EditorStyles.miniLabel, GUILayout.Width(CardWidth - 20f));
            var compat = VfxCompatibility.Evaluate(entry);
            var prevColor = GUI.contentColor;
            GUI.contentColor = LevelColor(compat.level);
            EditorGUILayout.LabelField($"{string.Join("/", entry.pipeline.Select(PipelineLabel))} · {LevelLabel(compat.level)}", EditorStyles.miniLabel, GUILayout.Width(CardWidth - 20f));
            GUI.contentColor = prevColor;
            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                _selectedEntryId = entry.id;
                _importSelection = new HashSet<string>(entry.files.Select(f => f.relPath));
                Repaint();
            }
            EditorGUILayout.EndVertical();
        }

        private static string PipelineLabel(string pipeline)
        {
            if (pipeline == "Built-in") return "内置管线";
            return pipeline;
        }

        private static string LevelLabel(string level)
        {
            switch (level)
            {
                case "compatible": return "兼容";
                case "warning": return "警告";
                case "incompatible": return "不兼容";
                default: return "未验证";
            }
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
            if (string.IsNullOrEmpty(entry.thumbnail)) return null;
            var path = Path.Combine(VfxLibrary.EntryFolder(entry.id), entry.thumbnail);
            if (!File.Exists(path)) return null;
            var key = path + File.GetLastWriteTimeUtc(path);
            if (_thumbs.TryGetValue(key, out var cached)) return cached;
            var tex = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path)))
            {
                _thumbs[key] = tex;
                return tex;
            }
            return null;
        }

        private class TextureItem
        {
            public EntryManifest entry;
            public EntryFileRecord file;
            public string Key => entry.id + "|" + file.relPath;
        }

        private static string FileCategory(EntryFileRecord file)
        {
            return string.IsNullOrEmpty(file.category) ? "uncategorized" : file.category;
        }

        private List<TextureItem> TextureItems(string category)
        {
            var result = new List<TextureItem>();
            var q = _search.ToLowerInvariant();
            foreach (var entry in _entries)
            {
                foreach (var file in entry.files)
                {
                    if (TypeGroup(file.assetType) != "贴图") continue;
                    if (category != "All" && FileCategory(file) != category) continue;
                    if (!string.IsNullOrEmpty(q)
                        && !Path.GetFileName(file.relPath).ToLowerInvariant().Contains(q)
                        && !entry.name.ToLowerInvariant().Contains(q)) continue;
                    result.Add(new TextureItem { entry = entry, file = file });
                }
            }
            return result;
        }

        private void DrawTextureGrid()
        {
            _gridScroll = EditorGUILayout.BeginScrollView(_gridScroll);
            var list = TextureItems(_selectedTextureCategory);
            if (list.Count == 0)
                GUILayout.Label("资源库里还没有贴图。保存带贴图的特效条目后，这里会平铺显示所有贴图。", EditorStyles.wordWrappedLabel);
            int perRow = Mathf.Max(1, (int)((position.width - _leftWidth - _rightWidth - 20f) / TexCardWidth));
            for (int i = 0; i < list.Count; i += perRow)
            {
                EditorGUILayout.BeginHorizontal();
                foreach (var item in list.Skip(i).Take(perRow))
                    DrawTextureCard(item);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawTextureCard(TextureItem item)
        {
            var selected = item.Key == _selectedTextureKey;
            var style = new GUIStyle("box") { fixedWidth = TexCardWidth - 8f, padding = new RectOffset(5, 5, 5, 5) };
            if (selected) style.normal.background = EditorGUIUtility.whiteTexture;
            EditorGUILayout.BeginVertical(style);
            var rect = GUILayoutUtility.GetRect(TexThumb, TexThumb, GUILayout.Width(TexThumb));
            var tex = LoadPreviewImage(DiskPath(item.entry, item.file));
            if (tex != null)
                GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit);
            else
            {
                EditorGUI.DrawRect(rect, new Color(0.23f, 0.23f, 0.23f));
                GUI.Label(rect, Path.GetExtension(item.file.relPath), new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter });
            }
            if (selected) GUI.Box(rect, "", new GUIStyle("SelectionRect") { fixedWidth = TexThumb, fixedHeight = TexThumb });
            EditorGUILayout.LabelField(Path.GetFileName(item.file.relPath), EditorStyles.boldLabel, GUILayout.Width(TexCardWidth - 18f));
            EditorGUILayout.LabelField("来自「" + item.entry.name + "」", EditorStyles.miniLabel, GUILayout.Width(TexCardWidth - 18f));
            EditorGUILayout.LabelField(tex != null ? $"{tex.width}×{tex.height}" : Path.GetExtension(item.file.relPath).TrimStart('.'), EditorStyles.miniLabel, GUILayout.Width(TexCardWidth - 18f));
            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                _selectedTextureKey = item.Key;
                Repaint();
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawTextureDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_rightWidth));
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            var item = TextureItems("All").FirstOrDefault(t => t.Key == _selectedTextureKey);
            if (item == null)
            {
                GUILayout.Label("点击左侧贴图卡片查看详情。", EditorStyles.wordWrappedLabel);
            }
            else
            {
                EditorGUILayout.LabelField(Path.GetFileName(item.file.relPath), EditorStyles.boldLabel);
                EditorGUILayout.LabelField("所属条目", item.entry.name);
                var texCats = VfxLibrary.ListTextureCategories();
                var texCurrent = FileCategory(item.file);
                if (!texCats.Contains(texCurrent)) texCats.Add(texCurrent);
                var texLabels = texCats.Select(CategoryLabel).ToArray();
                var texIdx = EditorGUILayout.Popup("贴图分类", texCats.IndexOf(texCurrent), texLabels);
                if (texCats[texIdx] != texCurrent)
                {
                    VfxLibrary.SetFileCategory(item.entry.id, item.file.relPath, texCats[texIdx]);
                    VfxLibrary.EnsureTextureCategory(texCats[texIdx]);
                    Reload();
                }
                var tex = LoadPreviewImage(DiskPath(item.entry, item.file));
                if (tex != null)
                {
                    var width = _rightWidth - 24f;
                    var height = Mathf.Clamp(width * tex.height / Mathf.Max(tex.width, 1), 40f, 240f);
                    var rect = GUILayoutUtility.GetRect(width, height, GUILayout.Width(width), GUILayout.Height(height));
                    EditorGUI.DrawRect(rect, new Color(0.15f, 0.15f, 0.15f));
                    GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit);
                    EditorGUILayout.LabelField("尺寸", $"{tex.width}×{tex.height}");
                }
                else
                    EditorGUILayout.LabelField("预览", "该格式无法直接预览（" + Path.GetExtension(item.file.relPath) + "）");
                var disk = DiskPath(item.entry, item.file);
                if (File.Exists(disk))
                    EditorGUILayout.LabelField("大小", $"{new FileInfo(disk).Length / 1024} KB");
                EditorGUILayout.LabelField("库内路径", "entries/" + item.entry.id + "/files/" + item.file.relPath, EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("导入这张到项目"))
                    DoImport(item.entry, new HashSet<string> { item.file.relPath });
                if (GUILayout.Button("打开所属条目", GUILayout.Width(90f)))
                {
                    _textureMode = false;
                    _selectedEntryId = item.entry.id;
                    _importSelection = new HashSet<string>(item.entry.files.Select(f => f.relPath));
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(_lastReport))
                EditorGUILayout.HelpBox(_lastReport, MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        private void DrawShaderList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(240f));
            EditorGUILayout.LabelField("Shader 套件", EditorStyles.boldLabel);
            _catScroll = EditorGUILayout.BeginScrollView(_catScroll);
            foreach (var suite in _shaderSuites)
            {
                var status = ShaderSuiteInstaller.GetStatus(suite);
                var selected = suite.id == _selectedSuiteId;
                var style = new GUIStyle(EditorStyles.label)
                {
                    fontStyle = selected ? FontStyle.Bold : FontStyle.Normal,
                    normal = { textColor = selected ? Color.white : new Color(0.75f, 0.75f, 0.75f) }
                };
                var prevColor = GUI.contentColor;
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(suite.displayName, style, GUILayout.Width(120f)))
                {
                    _selectedSuiteId = suite.id;
                    _shaderUsersFor = null;
                }
                GUI.contentColor = status == ShaderSuiteInstaller.Status.Installed ? new Color(0.4f, 0.85f, 0.4f)
                    : status == ShaderSuiteInstaller.Status.PresentUnmanaged ? new Color(0.95f, 0.75f, 0.2f)
                    : new Color(0.6f, 0.6f, 0.6f);
                EditorGUILayout.LabelField(StatusShort(status), EditorStyles.miniLabel);
                GUI.contentColor = prevColor;
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField("源目录：" + Path.GetFileNameWithoutExtension(VfxSettings.ShaderSourcePath), EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        private static string StatusShort(ShaderSuiteInstaller.Status status)
        {
            switch (status)
            {
                case ShaderSuiteInstaller.Status.Installed: return "已安装";
                case ShaderSuiteInstaller.Status.PresentUnmanaged: return "已存在·未收编";
                default: return "未安装";
            }
        }

        private void DrawShaderDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_rightWidth));
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            var suite = _shaderSuites.FirstOrDefault(s => s.id == _selectedSuiteId);
            if (suite == null)
            {
                GUILayout.Label("点击左侧套件查看详情。\n安装=写进当前项目，卸载前会扫描项目里还在引用它的材质/场景/预制体。", EditorStyles.wordWrappedLabel);
            }
            else
            {
                var status = ShaderSuiteInstaller.GetStatus(suite);
                EditorGUILayout.LabelField(suite.displayName, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("类型", ShaderSuiteCatalog.KindLabel(suite.kind));
                EditorGUILayout.LabelField("源文件", suite.found ? suite.sourcePath : "缺失（检查上方源路径）", EditorStyles.wordWrappedMiniLabel);

                var compatLevel = ShaderCompat.Level(suite, out var compatNote);
                var prevColor = GUI.contentColor;
                GUI.contentColor = LevelColor(compatLevel);
                EditorGUILayout.LabelField($"当前项目（{ShaderCompat.CurrentPipeline()} / Unity {Application.unityVersion}）：{LevelLabel(compatLevel)}" + (string.IsNullOrEmpty(compatNote) ? "" : " " + compatNote), EditorStyles.boldLabel);
                GUI.contentColor = prevColor;
                EditorGUILayout.LabelField("管线要求", suite.pipelineNote, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("实测记录", suite.testedNote, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("使用提示", suite.installHint, EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(!suite.found || status == ShaderSuiteInstaller.Status.Installed))
                {
                    if (GUILayout.Button("安装到当前项目"))
                    {
                        var error = ShaderSuiteInstaller.Install(suite);
                        if (error != null)
                            EditorUtility.DisplayDialog("VFX 资源库", error, "好");
                        _lastReport = error == null ? $"已安装「{suite.displayName}」。若包含脚本，编译完成后状态会自动更新。" : error;
                        Reload();
                    }
                }
                using (new EditorGUI.DisabledScope(status == ShaderSuiteInstaller.Status.NotInstalled))
                {
                    if (GUILayout.Button("卸载"))
                        UninstallSuite(suite, status);
                }
                EditorGUILayout.EndHorizontal();
                using (new EditorGUI.DisabledScope(status != ShaderSuiteInstaller.Status.PresentUnmanaged))
                {
                    if (GUILayout.Button("收编手动安装（纳入卸载管理）", EditorStyles.miniButton))
                    {
                        var error = ShaderSuiteInstaller.Adopt(suite);
                        _lastReport = error ?? $"已收编「{suite.displayName}」，之后可直接卸载。";
                        Reload();
                    }
                }

                EditorGUILayout.Space();
                if (GUILayout.Button("扫描项目内引用", EditorStyles.miniButton))
                {
                    _shaderUsers = ShaderSuiteInstaller.FindUsers(suite);
                    _shaderUsersFor = suite.id;
                }
                if (_shaderUsersFor == suite.id)
                {
                    if (_shaderUsers.Count == 0)
                        EditorGUILayout.LabelField("引用：项目里没有资源在用这套件。", EditorStyles.wordWrappedMiniLabel);
                    else
                    {
                        EditorGUILayout.LabelField($"检测到 {_shaderUsers.Count} 个资源仍在引用：", EditorStyles.boldLabel);
                        foreach (var user in _shaderUsers.Take(30))
                            if (GUILayout.Button(user, EditorStyles.miniLabel))
                            {
                                var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(user);
                                if (obj != null) EditorGUIUtility.PingObject(obj);
                            }
                        if (_shaderUsers.Count > 30)
                            EditorGUILayout.LabelField($"… 共 {_shaderUsers.Count} 个", EditorStyles.miniLabel);
                    }
                }
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(_lastReport))
                EditorGUILayout.HelpBox(_lastReport, MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        private void UninstallSuite(ShaderSuite suite, ShaderSuiteInstaller.Status status)
        {
            var users = ShaderSuiteInstaller.FindUsers(suite);
            if (users.Count > 0)
            {
                var list = string.Join("\n", users.Take(10)) + (users.Count > 10 ? $"\n… 共 {users.Count} 个" : "");
                if (!EditorUtility.DisplayDialog("卸载拦截",
                    $"项目里还有 {users.Count} 个资源在引用「{suite.displayName}」：\n{list}\n\n卸载后这些材质/预制体会丢 shader。仍要卸载？",
                    "仍要卸载", "取消"))
                    return;
            }
            else if (!EditorUtility.DisplayDialog("卸载", $"从当前项目卸载「{suite.displayName}」？资源库不受影响。", "卸载", "取消"))
                return;

            var error = ShaderSuiteInstaller.Uninstall(suite);
            _lastReport = error ?? $"已卸载「{suite.displayName}」。";
            _shaderUsersFor = null;
            Reload();
        }

        internal static string TypeGroup(string assetType)
        {
            switch ((assetType ?? "").ToLowerInvariant())
            {
                case "prefab": return "预制体";
                case "mat": return "材质";
                case "png": case "jpg": case "jpeg": case "tga": case "psd": case "tif": case "tiff": case "exr": case "hdr": case "bmp": case "gif": return "贴图";
                case "shader": case "shadergraph": case "shadersubgraph": case "cginc": case "hlsl": case "glslinc": case "compute": return "着色器";
                case "anim": case "controller": case "overridecontroller": case "mask": return "动画";
                case "fbx": case "obj": case "dae": return "模型";
                case "wav": case "mp3": case "ogg": return "音频";
                default: return "其他";
            }
        }

        private Dictionary<string, EntryFileRecord> GuidMap(EntryManifest entry)
        {
            if (_guidMapEntryId != entry.id)
            {
                _guidMapEntryId = entry.id;
                _guidMap = new Dictionary<string, EntryFileRecord>();
                foreach (var file in entry.files)
                    if (!string.IsNullOrEmpty(file.guid)) _guidMap[file.guid] = file;
            }
            return _guidMap;
        }

        private static string DiskPath(EntryManifest entry, EntryFileRecord file)
        {
            return Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", file.relPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private Texture2D LoadPreviewImage(string diskPath)
        {
            var extension = Path.GetExtension(diskPath).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg") return null;
            if (!File.Exists(diskPath)) return null;
            var key = diskPath + File.GetLastWriteTimeUtc(diskPath);
            if (_previewCache.TryGetValue(key, out var cached)) return cached;
            var tex = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(tex, File.ReadAllBytes(diskPath)))
            {
                _previewCache[key] = tex;
                return tex;
            }
            _previewCache[key] = null;
            return null;
        }

        private Texture2D FilePreview(EntryManifest entry, EntryFileRecord file)
        {
            var group = TypeGroup(file.assetType);
            if (group == "贴图")
                return LoadPreviewImage(DiskPath(entry, file)) ?? AssetPreview.GetMiniTypeThumbnail(typeof(Texture));
            if (group == "材质")
            {
                var disk = DiskPath(entry, file);
                if (File.Exists(disk))
                {
                    var match = MainTexGuid.Match(File.ReadAllText(disk));
                    if (match.Success && GuidMap(entry).TryGetValue(match.Groups[1].Value, out var texFile))
                    {
                        var image = LoadPreviewImage(DiskPath(entry, texFile));
                        if (image != null) return image;
                    }
                }
                return AssetPreview.GetMiniTypeThumbnail(typeof(Material));
            }
            if (group == "着色器") return AssetPreview.GetMiniTypeThumbnail(typeof(Shader));
            if (group == "预制体") return AssetPreview.GetMiniTypeThumbnail(typeof(GameObject));
            return null;
        }

        private string ShaderPipelineLabel(EntryManifest entry, EntryFileRecord file)
        {
            var disk = DiskPath(entry, file);
            if (!_shaderPipeCache.TryGetValue(disk, out var label))
            {
                label = string.Join("/", PipelineDetector.ClassifyShader(disk));
                _shaderPipeCache[disk] = label;
            }
            return label;
        }

        private static string Summary(EntryManifest entry)        {
            var summary = string.Join(" · ", GroupOrder
                .Select(g => (g, n: entry.files.Count(f => TypeGroup(f.assetType) == g)))
                .Where(x => x.n > 0)
                .Select(x => $"{x.g} {x.n}"));
            return string.IsNullOrEmpty(summary) ? "无文件" : summary;
        }

        private void DrawDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_rightWidth));
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            var entry = _entries.FirstOrDefault(e => e.id == _selectedEntryId);
            if (entry == null)
            {
                GUILayout.Label("点击左侧卡片查看详情。", EditorStyles.wordWrappedLabel);
            }
            else
            {
                EditorGUILayout.LabelField(entry.name, EditorStyles.boldLabel);
                var cats = VfxLibrary.ListCategories();
                if (!cats.Contains(entry.category)) cats.Add(entry.category);
                var catIdx = EditorGUILayout.Popup("分类", cats.IndexOf(entry.category), cats.ToArray());
                if (cats[catIdx] != entry.category)
                {
                    entry.category = cats[catIdx];
                    VfxLibrary.WriteManifest(entry);
                    VfxLibrary.RebuildIndex();
                    Reload();
                }
                EditorGUILayout.LabelField("保存版本", entry.savedWithUnity);
                EditorGUILayout.LabelField("保存时间", entry.savedAt);
                EditorGUILayout.LabelField("渲染管线", string.Join(", ", entry.pipeline.Select(PipelineLabel)));
                EditorGUILayout.LabelField("文件数", entry.files.Count.ToString());
                EditorGUILayout.LabelField("外部引用", entry.externalRefs.Count.ToString());

                var summary = Summary(entry);
                EditorGUILayout.LabelField("内容构成", summary);

                var compat = VfxCompatibility.Evaluate(entry);
                var prev = GUI.contentColor;
                GUI.contentColor = LevelColor(compat.level);
                EditorGUILayout.LabelField("兼容性：" + LevelLabel(compat.level), EditorStyles.boldLabel);
                GUI.contentColor = prev;
                foreach (var message in compat.messages)
                    EditorGUILayout.HelpBox(message, MessageType.Warning);

                EditorGUILayout.Space();
                var prefabRel = entry.files.FirstOrDefault(f => f.assetType == "prefab")?.relPath;
                var inProject = prefabRel != null && File.Exists(Path.GetFullPath(prefabRel));
                using (new EditorGUI.DisabledScope(!inProject))
                {
                    if (GUILayout.Button("重新生成预览"))
                        VfxThumbnailCapture.Request(prefabRel, entry.id);
                }
                if (prefabRel != null && !inProject)
                    EditorGUILayout.HelpBox("源预制体不在当前项目里，无法重新生成预览。", MessageType.Info);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("导入文件勾选（按类型分组，可单独提取）", EditorStyles.boldLabel);
                foreach (var group in GroupOrder)
                {
                    var files = entry.files.Where(f => TypeGroup(f.assetType) == group).ToList();
                    if (files.Count == 0) continue;
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField($"{group} ({files.Count})", EditorStyles.miniBoldLabel);
                    if (GUILayout.Button("全选", EditorStyles.miniButton, GUILayout.Width(36f)))
                        foreach (var f in files) _importSelection.Add(f.relPath);
                    if (GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(36f)))
                        foreach (var f in files) _importSelection.Remove(f.relPath);
                    EditorGUILayout.EndHorizontal();
                    foreach (var file in files)
                    {
                        EditorGUILayout.BeginHorizontal();
                        var preview = FilePreview(entry, file);
                        if (preview != null)
                            GUILayout.Label(preview, GUILayout.Width(20f), GUILayout.Height(20f));
                        var on = _importSelection.Contains(file.relPath);
                        var next = EditorGUILayout.ToggleLeft("  " + file.relPath, on, EditorStyles.miniLabel);
                        if (group == "着色器")
                            EditorGUILayout.LabelField(ShaderPipelineLabel(entry, file), EditorStyles.miniLabel, GUILayout.Width(80f));
                        EditorGUILayout.EndHorizontal();
                        if (next != on)
                        {
                            if (next) _importSelection.Add(file.relPath);
                            else _importSelection.Remove(file.relPath);
                        }
                    }
                }

                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("导入全部")) DoImport(entry, null);
                if (GUILayout.Button("导入所选")) DoImport(entry, _importSelection);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space();
                var prevDeleteColor = GUI.contentColor;
                GUI.contentColor = new Color(0.95f, 0.45f, 0.4f);
                if (GUILayout.Button("删除该条目", EditorStyles.miniButton))
                {
                    if (EditorUtility.DisplayDialog("删除条目",
                        $"将从资源库删除「{entry.name}」的全部文件（entries/{entry.id} 文件夹）。\n项目里已导入的内容不受影响。继续？",
                        "删除", "取消"))
                    {
                        VfxLibrary.DeleteEntry(entry.id);
                        _selectedEntryId = null;
                        _lastReport = "";
                        Reload();
                    }
                }
                GUI.contentColor = prevDeleteColor;
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(_lastReport))
                EditorGUILayout.HelpBox(_lastReport, MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        private void DoImport(EntryManifest entry, HashSet<string> selection)
        {
            var dest = _targetFolder + "/" + Sanitize(entry.name);
            var report = VfxImporter.ImportEntry(entry.id, dest, selection);
            var detail = "";
            if (report.reused.Count > 0)
                detail += "\n项目已有：" + string.Join("、", report.reused.Take(5)) + (report.reused.Count > 5 ? $" 等 {report.reused.Count} 个" : "");
            if (report.skipped.Count > 0)
                detail += "\n跳过：" + string.Join("、", report.skipped.Take(5)) + (report.skipped.Count > 5 ? $" 等 {report.skipped.Count} 个" : "");
            _lastReport = $"导入位置：{dest}\n新增={report.imported.Count} 项目已有={report.reused.Count} 跳过={report.skipped.Count}{detail}\n" +
                          (report.imported.Count == 0 && report.reused.Count > 0
                              ? "说明：这些资源已按原 GUID 存在于项目中（位置见上），导入器不会重复拷贝，所以导入位置里看不到新文件。想放到指定位置就先删掉项目里原有的再导入。"
                              : report.warnings.Count == 0 ? "无警告" : string.Join("\n", report.warnings));
            AssetDatabase.Refresh();
        }

        private void BatchSave()
        {
            var paths = Selection.objects
                .Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith("Assets/"))
                .ToArray();
            if (paths.Length == 0)
            {
                EditorUtility.DisplayDialog("VFX 资源库", "请先在 Project 窗口选中特效文件夹（或多个预制体），再点「批量入库」。", "好");
                return;
            }
            var category = _selectedCategory == "All" ? "uncategorized" : _selectedCategory;
            _lastReport = BatchIngestor.Ingest(paths, category);
            Reload();
        }

        private void SaveSelection()
        {
            var paths = Selection.objects
                .Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith("Assets/"))
                .ToArray();
            if (paths.Length == 0)
            {
                EditorUtility.DisplayDialog("VFX 资源库", "请先在 Project 窗口选中资源（预制体）。", "好");
                return;
            }
            var category = _selectedCategory == "All" ? "uncategorized" : _selectedCategory;

            var updateEntryId = (string)null;
            var firstRoot = paths.FirstOrDefault(p => p.EndsWith(".prefab")) ?? paths[0];
            var rootGuid = AssetDatabase.AssetPathToGUID(firstRoot);
            if (!string.IsNullOrEmpty(rootGuid))
            {
                var existing = _entries.FirstOrDefault(e => e.files.Any(f => f.guid == rootGuid));
                if (existing != null)
                {
                    var choice = EditorUtility.DisplayDialogComplex("重复入库检测",
                        $"条目「{existing.name}」已包含该资源（按根资源 GUID 匹配）。\n\n更新=用当前项目内容覆盖原条目；另存=作为新条目入库。",
                        "更新原条目", "取消", "另存为新条目");
                    if (choice == 1)
                        return;
                    if (choice == 0)
                        updateEntryId = existing.id;
                }
            }

            var report = VfxPackager.SaveToLibrary(paths, category, updateEntryId);
            foreach (var root in paths.Where(p => p.EndsWith(".prefab")))
                VfxThumbnailCapture.Request(root, report.entryId);
            _lastReport = (updateEntryId != null ? "已更新条目 " : "已保存 ") + $"文件={report.copiedFiles} 外部引用={report.externalRefs}\n" +
                          (report.warnings.Count == 0 ? "无警告" : string.Join("\n", report.warnings));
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

        private void IngestPackages()
        {
            var report = PackageIngestor.IngestAll();
            Reload();
            AdoptUnindexed();
            _lastReport = string.IsNullOrEmpty(report) ? "incoming 里没有可解包的 .unitypackage。" : $"unitypackage 投递处理：\n{report}";
        }

        private static string Sanitize(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
    }
}

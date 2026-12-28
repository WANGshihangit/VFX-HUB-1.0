using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public partial class VFXHubWindow : EditorWindow
    {
        private const float CardWidth = 150f;
        private const float ThumbSize = 128f;
        private const float TexCardWidth = 120f;
        private const float TexThumb = 96f;
        private const float TexRowHeight = 153f;

        private static readonly string[] GroupOrder = { "预制体", "材质", "贴图", "着色器", "动画", "模型", "音频", "其他" };

        private List<EntryManifest> _entries = new List<EntryManifest>();
        private List<string> _unindexed = new List<string>();
        private Vector2 _gridScroll;
        private Vector2 _detailScroll;
        private Vector2 _catScroll;
        private string _search = "";
        private string _selectedCategory = "All";
        private string _selectedEntryId;
        private HashSet<string> _importSelection = new HashSet<string>();
        private string _targetFolder;
        private string _reportText = "";
        private bool _reportExpanded;
        private bool _reportLayoutExpanded;
        private string _reportLayoutText = "";
        private Vector2 _reportScroll;
        private string _lastReport
        {
            get => _reportText;
            set
            {
                _reportText = value;
                _reportExpanded = false;
                _reportScroll = Vector2.zero;
                Repaint();
            }
        }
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
        private readonly Dictionary<string, string> _shaderPipeCache = new Dictionary<string, string>();
        private EntryManifest _detailFilesEntry;
        private long _detailFilesGeneration = -1;
        private ILookup<string, EntryFileRecord> _detailFileGroups;
        private Task<Dictionary<string, string>> _detailMaterialTask;
        private Dictionary<string, string> _detailMaterialThumbnails;
        private readonly HashSet<string> _selectedEntryIds = new HashSet<string>();
        private string _entryAnchorId;
        private readonly HashSet<string> _selectedTextureKeys = new HashSet<string>();
        private string _textureAnchorId;
        private string _dragCandidate;

        // Scroll-time cost control: Reload() bumps _generation, so cards reuse cached
        // textures/compat/status without touching disk on every repaint.
        private long _generation;
        private class CachedImage
        {
            public DateTime mtime;
            public long generation;
            public Texture2D tex;
        }
        private readonly Dictionary<string, CachedImage> _images = new Dictionary<string, CachedImage>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CompatibilityResult> _compatCache = new Dictionary<string, CompatibilityResult>();
        private readonly Dictionary<string, string> _summaryCache = new Dictionary<string, string>();
        private readonly Dictionary<string, ShaderSuiteInstaller.Status> _suiteStatusCache = new Dictionary<string, ShaderSuiteInstaller.Status>();
        private readonly Dictionary<string, SuiteCompatInfo> _suiteCompatCache = new Dictionary<string, SuiteCompatInfo>();
        private string _pipelineCache;
        private long _pipelineCacheGeneration = -1;
        private readonly Dictionary<string, GUIStyle> _boxStyles = new Dictionary<string, GUIStyle>();
        private GUIStyle _centeredMiniStyle;
        private readonly Dictionary<string, GUIStyle> _selectionStyles = new Dictionary<string, GUIStyle>();
        private readonly Dictionary<string, GUIStyle> _tabStyles = new Dictionary<string, GUIStyle>();
        private readonly Dictionary<string, GUIStyle> _catLabelStyles = new Dictionary<string, GUIStyle>();
        private readonly List<TextureItem> _textureItems = new List<TextureItem>();
        private long _textureItemsGeneration = -1;
        private readonly TextureWallThumbnails _wallThumbnails = new TextureWallThumbnails();
        private List<TextureItem> _filteredTextureItems;
        private long _filteredTextureGeneration = -1;
        private string _filteredTextureSearch;
        private string _filteredTextureCategory;
        private string _textureLibraryRoot;
        private Rect _textureViewport;
        private List<string> _categoryCache = new List<string>();
        private List<string> _textureCategoryCache = new List<string>();
        private long _categoryCacheGeneration = -1;
        private long _countsGeneration = -1;
        private string _countsSearch;
        private Dictionary<string, int> _cachedTextureCounts;
        private Dictionary<string, int> _cachedEffectCounts;
        private long _textureDetailGeneration = -1;
        private string _textureDetailKey;
        private TextureItem _textureDetailItem;
        private DetailCategories _textureDetailCategories;
        private string _textureDetailPath;
        private string _textureDetailLibraryPath;
        private string _textureDetailSize;
        private TextureWallThumbnails.Preview _textureDetailPreview;
        private DetailCategories _effectDetailCategories;
        private string _effectDetailPipeline;
        private string _effectDetailPrefab;
        private bool _effectDetailPrefabAvailable;
        private static readonly Func<byte[], Texture2D> DecodeBitmap = bytes =>
        {
            var tex = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(tex, bytes)) return tex;
            UnityEngine.Object.DestroyImmediate(tex);
            return null;
        };
        private static readonly Regex MainTexGuid = new Regex("m_MainTex:\\s*\\{[^}]*guid:\\s*([0-9a-f]+)", RegexOptions.Compiled);

        [MenuItem("Window/VFX Hub/打开窗口", false, 0)]
        public static void Open()
        {
            var window = GetWindow<VFXHubWindow>("VFX 资源库");
            window.minSize = new Vector2(720f, 480f);
        }

        private void OnEnable()
        {
            wantsMouseMove=true;
            wantsMouseEnterLeaveWindow=true;
            _targetFolder = VfxSettings.TargetFolder;
            VfxThumbnailCapture.OnCaptured += OnThumbCaptured;
            EditorApplication.projectChanged += RefreshDetailPrefabAvailability;
            Reload();
        }

        private void OnDisable()
        {
            StopClip();
            foreach(var image in _images.Values)DestroyCached(image);
            _images.Clear();
            VfxThumbnailCapture.OnCaptured -= OnThumbCaptured;
            EditorApplication.projectChanged -= RefreshDetailPrefabAvailability;
            _textureDetailGeneration = -1;
            _textureDetailPreview = null;
            _wallThumbnails.Clear();
            _detailMaterialTask = null;
            _detailFilesEntry = null;
        }

        private void Update()
        {
            bool repaint = TickClip();
            if (_detailMaterialTask != null && _detailMaterialTask.IsCompleted)
            {
                _detailMaterialThumbnails = _detailMaterialTask.Status == TaskStatus.RanToCompletion
                    ? _detailMaterialTask.Result : null;
                _detailMaterialTask = null;
                repaint = true;
            }
            if (!_shaderMode && _wallThumbnails.Tick(_textureLibraryRoot)) repaint = true;
            if (repaint) Repaint();
        }

        private void OnThumbCaptured(string entryId)
        {
            if (!string.IsNullOrEmpty(VfxThumbnailCapture.LastError))
                _lastReport = "预览生成失败：" + VfxThumbnailCapture.LastError;
            if (!string.IsNullOrEmpty(entryId))
            {
                var fresh = VfxLibrary.ReadManifest(entryId);
                if (fresh != null)
                    for (int i = 0; i < _entries.Count; i++)
                        if (_entries[i].id == entryId) { _entries[i] = fresh; break; }
                _generation++;
            }
            else Reload();
            Repaint();
        }

        private void Reload()
        {
            StopClip();
            _wallThumbnails.Clear();
            _textureLibraryRoot = VfxLibrary.RootPath;
            _generation++;
            clipCovers.Clear();
            previewStatuses.Clear();
            _compatCache.Clear();
            _summaryCache.Clear();
            _suiteStatusCache.Clear();
            _suiteCompatCache.Clear();
            VfxLibrary.EnsureStructure();
            _entries = VfxLibrary.ListEntries();
            _unindexed = VfxLibrary.ListUnindexedFolders();
            _incomingPackages = PackageIngestor.ListIncoming();
            if (_shaderMode) _shaderSuites = ShaderSuiteCatalog.Discover();
            var liveIds = new HashSet<string>(_entries.Select(e => e.id));
            _selectedEntryIds.RemoveWhere(id => !liveIds.Contains(id));
            if (_selectedEntryIds.Count == 0) _entryAnchorId = null;
            if (_selectedEntryId != null && !liveIds.Contains(_selectedEntryId)) _selectedEntryId = null;
        }

        private void OnGUI()
        {
            var input=Event.current;
            if(input.type==EventType.Ignore || input.type==EventType.DragExited ||
                (input.type==EventType.KeyDown && input.keyCode==KeyCode.Escape)){
                _dragCandidate=null;
                return;
            }
            if(input.type==EventType.MouseDrag && input.button==0 && _dragCandidate!=null && _dragCandidate.StartsWith("t:")){
                var texture=AllTextureItems().FirstOrDefault(t=>t.Key==_dragCandidate.Substring(2));
                _dragCandidate=null;
                if(texture!=null){BeginTextureDrag(texture);GUIUtility.ExitGUI();}
            }
            // StartDrag can dispatch nested IMGUI events. No open layout groups here.
            if(input.type==EventType.MouseDrag && input.button==0 &&
               _dragCandidate!=null && _dragCandidate.StartsWith("e:")){
                var item=_entries.FirstOrDefault(x=>x.id==_dragCandidate.Substring(2));
                _dragCandidate=null;
                if(item!=null){
                    StopClip();
                    BeginEntryDrag(item);
                    GUIUtility.ExitGUI();
                }
            }
            if(!pinned && (Event.current.type==EventType.MouseLeaveWindow || Event.current.type==EventType.ScrollWheel || Event.current.type==EventType.MouseDrag)) StopClip();
            if(playing!=null && (_textureMode||_shaderMode||(pinned&&(_selectedEntryIds.Count!=1||!_selectedEntryIds.Contains(playing.id)))))StopClip();
            if (Event.current.type == EventType.MouseUp) _dragCandidate = null;
            if (Event.current.type == EventType.Repaint) _wallThumbnails.BeginFrame();
            DrawToolbar();
            if (_unindexed.Count > 0)
                EditorGUILayout.HelpBox($"检测到 {_unindexed.Count} 个库内未索引文件夹（在 Unity 之外拷入）。确认内容后可点「收编外部文件夹」。", MessageType.Warning);
            if (_incomingPackages.Count > 0)
                EditorGUILayout.HelpBox($"检测到 {_incomingPackages.Count} 个投递进来的 .unitypackage（在库的 incoming 文件夹里）。请通过「索引原包」选择原始文件，保留其位置。", MessageType.Info);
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
            if (GUILayout.Button("索引原包",EditorStyles.toolbarButton,GUILayout.Width(75f)))
            {
                var dir=Path.GetFullPath(Path.Combine(VfxLibrary.PkgRoot,"..","特效"));
                var path=EditorUtility.OpenFilePanel("选择特效原包",dir,"unitypackage");
                if(path!=""){
                    try{
                        var sourceLibrary=VfxLibrary.RootPath;
                        var registered=DirectPackage.Register(sourceLibrary,path);
                        var count=registered.Count;
                        _=FillNewPreviews(sourceLibrary,registered);
                        Reload();
                        _lastReport=$"已直接索引 {count} 个 Prefab";
                    }catch(Exception ex){_lastReport=ex.Message;}
                    GUIUtility.ExitGUI();
                }
            }
            if (DrawModeTab("特效库", !_textureMode && !_shaderMode)) { _textureMode = false; _shaderMode = false; }
            if (DrawModeTab("纹理墙", _textureMode && !_shaderMode)) { _textureMode = true; _shaderMode = false; }
            if (DrawModeTab("Shader库", _shaderMode))
            {
                _shaderMode = true; _textureMode = false;
                if (_shaderSuites.Count == 0) _shaderSuites = ShaderSuiteCatalog.Discover();
            }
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
                EditorGUILayout.SelectableLabel(VfxSettings.LibraryPath,GUILayout.Height(18));
                var newPath=GUILayout.Button("选择",GUILayout.Width(44))?EditorUtility.OpenFolderPanel("资源库",VfxSettings.LibraryPath,""):"";
                if(newPath!=""&&(!File.Exists(Path.Combine(newPath,"index.json"))||!Directory.Exists(Path.Combine(newPath,"entries"))||
                    (newPath+"/").StartsWith(Application.dataPath+"/",StringComparison.OrdinalIgnoreCase)))
                { _lastReport="请选择 Assets 外的有效库"; newPath=""; }
                if(!string.IsNullOrEmpty(newPath))try{
                    if(JsonUtility.FromJson<LibraryIndex>(LibraryFiles.ReadText(Path.Combine(newPath,"index.json")))?.entries==null)
                        throw new IOException("缺少条目索引");
                }catch(Exception error){_lastReport=error.Message;newPath="";}
                if (!string.IsNullOrEmpty(newPath) && newPath != VfxSettings.LibraryPath)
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
                _targetFolder=VfxSettings.TargetFolder;
                EditorGUILayout.SelectableLabel(_targetFolder,GUILayout.Height(18));
                var target=_targetFolder;
                if(GUILayout.Button("选择",GUILayout.Width(44))){
                    var folder=EditorUtility.OpenFolderPanel("项目 Assets 内目录",Directory.Exists(target)?Path.GetFullPath(target):Application.dataPath,"");
                    if(!string.IsNullOrEmpty(folder))try{
                        var rel=FileUtil.GetProjectRelativePath(folder);
                        VfxImporter.ValidateTarget(rel);
                        if(AssetDatabase.IsValidFolder(rel))target=rel;
                    }catch(Exception e){_lastReport=e.Message;}
                }
                if (GUILayout.Button("默认", EditorStyles.miniButton, GUILayout.Width(40f)))
                    target = VfxSettings.DefaultTargetFolder;
                if (target != _targetFolder)
                {
                    _targetFolder = target;
                    VfxSettings.TargetFolder = target;
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private bool DrawModeTab(string label, bool active)
        {
            var key = active ? "a" : "i";
            GUIStyle style;
            if (!_tabStyles.TryGetValue(key, out style))
            {
                style = new GUIStyle(EditorStyles.toolbarButton)
                {
                    fontStyle = active ? FontStyle.Bold : FontStyle.Normal,
                    normal = { textColor = active ? new Color(0.4f, 0.85f, 1f) : new Color(0.8f, 0.8f, 0.8f) }
                };
                _tabStyles[key] = style;
            }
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
            if (_textureMode) categories.AddRange(CurrentCategories());
            else categories.AddRange(CurrentCategories().Where(c => c != "uncategorized"));
            var counts = _textureMode ? TextureCounts() : EffectCounts();
            var current = _textureMode ? _selectedTextureCategory : _selectedCategory;
            foreach (var category in categories)
            {
                var selected = current == category;
                if (GUILayout.Button($"{CategoryLabel(category)} ({CountOf(counts, category)})", CatLabelStyle(selected)))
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

        private static int CountOf(Dictionary<string, int> counts, string category)
        {
            int value;
            return counts.TryGetValue(category, out value) ? value : 0;
        }

        private GUIStyle CatLabelStyle(bool selected)
        {
            var key = selected ? "s" : "n";
            GUIStyle style;
            if (_catLabelStyles.TryGetValue(key, out style)) return style;
            style = new GUIStyle(EditorStyles.label)
            {
                fontStyle = selected ? FontStyle.Bold : FontStyle.Normal,
                normal = { textColor = selected ? Color.white : new Color(0.75f, 0.75f, 0.75f) }
            };
            _catLabelStyles[key] = style;
            return style;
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
            EditorGUILayout.BeginVertical();
            if (_selectedEntryIds.Count > 1)
                DrawBatchBar(_selectedEntryIds.Count, "个条目", DeleteSelectedEntries, ClearEntrySelection);
            var list = Filtered();
            var viewport=GUILayoutUtility.GetRect(1f,1f,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(Event.current.type==EventType.Layout)viewport=_effectViewport;else _effectViewport=viewport;
            var width=Mathf.Max(1f,viewport.width-18f);
            int perRow=Mathf.Max(1,Mathf.FloorToInt(width/CardWidth));
            int rows=(list.Count+perRow-1)/perRow;
            var content=new Rect(0,0,width,Mathf.Max(viewport.height,rows*EffectRowHeight));
            _gridScroll.y=Mathf.Clamp(_gridScroll.y,0f,Mathf.Max(0f,content.height-viewport.height));
            var oldScroll=_gridScroll.y;
            if(Event.current.type==EventType.ScrollWheel && !pinned)StopClip();
            _gridScroll=GUI.BeginScrollView(viewport,_gridScroll,content,false,true);
            if(oldScroll!=_gridScroll.y && !pinned)StopClip();
            if(list.Count==0 && Event.current.type==EventType.Repaint)
                GUI.Label(new Rect(4,4,width-8,45),"资源库为空。",EditorStyles.wordWrappedLabel);
            int first=Mathf.Clamp(Mathf.FloorToInt(_gridScroll.y/EffectRowHeight),0,rows);
            int end=Mathf.Clamp(Mathf.CeilToInt((_gridScroll.y+viewport.height)/EffectRowHeight),first,rows);
            for(int row=first;row<end;row++)
                for(int j=row*perRow;j<Mathf.Min((row+1)*perRow,list.Count);j++)
                    DrawCard(list[j],list,j,new Rect((j-row*perRow)*CardWidth+2,row*EffectRowHeight+2,CardWidth-5,EffectRowHeight-5));
            GUI.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawBatchBar(int count, string unit, Action onDelete, Action onClear)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField($"已选 {count} {unit}（Ctrl 点选 / Shift 连选）", EditorStyles.miniLabel, GUILayout.Width(250f));
            var prev = GUI.contentColor;
            GUI.contentColor = new Color(0.95f, 0.45f, 0.4f);
            if (GUILayout.Button("批量删除", EditorStyles.toolbarButton, GUILayout.Width(70f))) onDelete();
            GUI.contentColor = prev;
            if (GUILayout.Button("取消选择", EditorStyles.toolbarButton, GUILayout.Width(70f))) onClear();
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void ClearEntrySelection()
        {
            _selectedEntryIds.Clear();
            _entryAnchorId = null;
            Repaint();
        }

        private void ClearTextureSelection()
        {
            _selectedTextureKeys.Clear();
            _textureAnchorId = null;
            Repaint();
        }

        private void HandleEntryClick(EntryManifest entry, List<EntryManifest> list, int index)
        {
            var e = Event.current;
            if (e.shift && _entryAnchorId != null)
            {
                int anchorIndex = list.FindIndex(x => x.id == _entryAnchorId);
                if (anchorIndex >= 0)
                {
                    int from = Mathf.Min(anchorIndex, index);
                    int to = Mathf.Max(anchorIndex, index);
                    for (int i = from; i <= to; i++) _selectedEntryIds.Add(list[i].id);
                }
                else _selectedEntryIds.Add(entry.id);
            }
            else if (e.control || e.command)
            {
                if (_selectedEntryIds.Contains(entry.id)) _selectedEntryIds.Remove(entry.id);
                else _selectedEntryIds.Add(entry.id);
                _entryAnchorId = entry.id;
            }
            else
            {
                _selectedEntryIds.Clear();
                _selectedEntryIds.Add(entry.id);
                _entryAnchorId = entry.id;
            }
            _selectedEntryId = entry.id;
            _importSelection = new HashSet<string>(entry.files.Select(f => f.relPath));
            Repaint();
        }

        internal Vector2 firstCardScreenPoint;
        private Rect _effectViewport;
        private const float EffectRowHeight=190f;
        private void DrawCard(EntryManifest entry, List<EntryManifest> list, int index,Rect card)
        {
            var selected=_selectedEntryIds.Contains(entry.id);
            var rect=new Rect(card.x+6,card.y+5,ThumbSize,ThumbSize);
            if(Event.current.type==EventType.Repaint){
                CardBox(false,selected).Draw(card,GUIContent.none,false,false,false,false);
                var thumb=GetThumb(entry);
                if(thumb)GUI.DrawTexture(rect,thumb,ScaleMode.ScaleToFit);
                else{
                    EditorGUI.DrawRect(rect,new Color(.23f,.23f,.23f));
                    GUI.Label(rect,entry.rootAssets.Count==0?"资源组":PreviewStatus(entry),CenteredMiniLabel);
                }
                if(index==0)firstCardScreenPoint=GUIUtility.GUIToScreenPoint(rect.center)*EditorGUIUtility.pixelsPerPoint;
                var label=new Rect(rect.x,rect.yMax+1,card.width-10,16);
                GUI.Label(label,entry.name,EditorStyles.boldLabel);
                label.y+=16;
                GUI.Label(label,SummaryOf(entry),EditorStyles.miniLabel);
                label.y+=16;
                var compat=Compat(entry);
                var previous=GUI.contentColor;
                GUI.contentColor=LevelColor(compat.level);
                GUI.Label(label,$"{string.Join("/",entry.pipeline.Select(PipelineLabel))} · {LevelLabel(compat.level)}",EditorStyles.miniLabel);
                GUI.contentColor=previous;
            }
            HoverClip(entry,rect);
            if(selected&&Event.current.type==EventType.Repaint)SelectionOverlay(ThumbSize).Draw(rect,GUIContent.none,false,false,false,false);
            var evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.button==0 && rect.Contains(evt.mousePosition))
            {
                HandleEntryClick(entry, list, index);
                _dragCandidate = "e:" + entry.id;
                if (evt.clickCount >= 2) PingEntryPrefab(entry);
                evt.Use();
                GUIUtility.ExitGUI();
            }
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

        private readonly Dictionary<string,string> clipCovers=new Dictionary<string,string>();
        private readonly Dictionary<string,string> previewStatuses=new Dictionary<string,string>();
        private string PreviewStatus(EntryManifest entry){
            if(!previewStatuses.TryGetValue(entry.id,out var status))
                previewStatuses[entry.id]=status=ClipInfo.Status(VfxLibrary.RootPath,entry);
            return status;
        }
        private Texture2D GetThumb(EntryManifest entry)
        {
            if(!clipCovers.TryGetValue(entry.id,out var cover))
                clipCovers[entry.id]=cover=ClipInfo.Read(VfxLibrary.RootPath,entry)?.Cover;
            var recorded=cover==null?null:LoadImageCached(cover,DecodeBitmap);
            if(recorded)return recorded;
            return string.IsNullOrEmpty(entry.thumbnail)?null:LoadImageCached(Path.Combine(VfxLibrary.EntryFolder(entry.id),entry.thumbnail),DecodeBitmap);
        }

        private Texture2D LoadImageCached(string path, Func<byte[], Texture2D> decode)
        {
            if (string.IsNullOrEmpty(path)) return null;
            CachedImage existing;
            var known = _images.TryGetValue(path, out existing);
            if (known && existing.generation == _generation) return existing.tex;
            if (!File.Exists(path))
            {
                if (known)
                {
                    DestroyCached(existing);
                    _images.Remove(path);
                }
                return null;
            }
            var mtime = File.GetLastWriteTimeUtc(path);
            if (known && existing.mtime == mtime)
            {
                existing.generation = _generation;
                return existing.tex;
            }
            Texture2D result = null;
            try { result = decode(File.ReadAllBytes(path)); }
            catch (Exception e) { Debug.LogWarning($"[VFXHub] 预览图读取失败 {path}: {e.Message}"); }
            if (known && existing.tex != null && !ReferenceEquals(existing.tex, result))
                UnityEngine.Object.DestroyImmediate(existing.tex);
            if(!known&&_images.Count>=96){
                var key=_images.Keys.First();
                DestroyCached(_images[key]);_images.Remove(key);
            }
            _images[path] = new CachedImage { mtime = mtime, generation = _generation, tex = result };
            return result;
        }

        private static void DestroyCached(CachedImage cached)
        {
            if (cached != null && cached.tex != null) UnityEngine.Object.DestroyImmediate(cached.tex);
        }

        private CompatibilityResult Compat(EntryManifest entry)
        {
            CompatibilityResult result;
            if (_compatCache.TryGetValue(entry.id, out result)) return result;
            result = VfxCompatibility.Evaluate(entry);
            _compatCache[entry.id] = result;
            return result;
        }

        private string CurrentPipeline()
        {
            if (_pipelineCacheGeneration != _generation)
            {
                _pipelineCache = VfxCompatibility.CurrentPipeline();
                _pipelineCacheGeneration = _generation;
            }
            return _pipelineCache;
        }

        private ShaderSuiteInstaller.Status SuiteStatus(ShaderSuite suite)
        {
            ShaderSuiteInstaller.Status status;
            if (_suiteStatusCache.TryGetValue(suite.id, out status)) return status;
            status = ShaderSuiteInstaller.GetStatus(suite);
            _suiteStatusCache[suite.id] = status;
            return status;
        }

        private class SuiteCompatInfo
        {
            public string level;
            public string note;
        }

        private SuiteCompatInfo SuiteCompat(ShaderSuite suite)
        {
            SuiteCompatInfo info;
            if (_suiteCompatCache.TryGetValue(suite.id, out info)) return info;
            string note;
            var level = ShaderCompat.Level(suite, out note);
            info = new SuiteCompatInfo { level = level, note = note };
            _suiteCompatCache[suite.id] = info;
            return info;
        }

        private GUIStyle CenteredMiniLabel
        {
            get
            {
                if (_centeredMiniStyle == null)
                    _centeredMiniStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
                return _centeredMiniStyle;
            }
        }

        private GUIStyle CardBox(bool textureCard, bool selected)
        {
            var key = (textureCard ? "t" : "e") + (selected ? "s" : "n");
            GUIStyle style;
            if (_boxStyles.TryGetValue(key, out style)) return style;
            style = new GUIStyle("box")
            {
                fixedWidth = textureCard ? TexCardWidth - 8f : CardWidth - 8f,
                padding = new RectOffset(textureCard ? 5 : 6, textureCard ? 5 : 6, textureCard ? 5 : 6, textureCard ? 5 : 6)
            };
            if (selected) style.normal.background = EditorGUIUtility.whiteTexture;
            _boxStyles[key] = style;
            return style;
        }

        private GUIStyle SelectionOverlay(float size)
        {
            var key = size.ToString("0");
            GUIStyle style;
            if (_selectionStyles.TryGetValue(key, out style)) return style;
            style = new GUIStyle("SelectionRect") { fixedWidth = size, fixedHeight = size };
            _selectionStyles[key] = style;
            return style;
        }

        private class TextureItem
        {
            public EntryManifest entry;
            public EntryFileRecord file;
            public string Key => entry.id + "|" + file.relPath;
        }

        private static string TextureDisplayName(EntryFileRecord file) =>
            string.IsNullOrEmpty(file.displayName) ? Path.GetFileName(file.relPath) : file.displayName;

        private static string FileCategory(EntryFileRecord file)
        {
            return string.IsNullOrEmpty(file.category) ? "uncategorized" : file.category;
        }

        private List<TextureItem> AllTextureItems()
        {
            if (_textureItemsGeneration != _generation)
            {
                _textureItems.Clear();
                foreach (var entry in _entries)
                    foreach (var file in entry.files)
                        if (TypeGroup(file.assetType) == "贴图")
                            _textureItems.Add(new TextureItem { entry = entry, file = file });
                _textureItemsGeneration = _generation;
            }
            return _textureItems;
        }

        private bool TextureMatchesSearch(TextureItem item, string q)
        {
            if (string.IsNullOrEmpty(q)) return true;
            return TextureDisplayName(item.file).ToLowerInvariant().Contains(q)
                   || Path.GetFileName(item.file.relPath).ToLowerInvariant().Contains(q)
                   || item.entry.name.ToLowerInvariant().Contains(q);
        }

        private List<TextureItem> TextureItems(string category)
        {
            var q = _search.ToLowerInvariant();
            var result = new List<TextureItem>();
            foreach (var item in AllTextureItems())
            {
                if (category != "All" && FileCategory(item.file) != category) continue;
                if (!TextureMatchesSearch(item, q)) continue;
                result.Add(item);
            }
            return result;
        }

        private void InvalidateCountsIfNeeded()
        {
            if (_countsGeneration == _generation && _countsSearch == _search) return;
            _countsGeneration = _generation;
            _countsSearch = _search;
            _cachedTextureCounts = null;
            _cachedEffectCounts = null;
        }

        private Dictionary<string, int> TextureCounts()
        {
            InvalidateCountsIfNeeded();
            if (_cachedTextureCounts != null) return _cachedTextureCounts;
            var q = _search.ToLowerInvariant();
            var counts = new Dictionary<string, int>();
            foreach (var item in AllTextureItems())
            {
                if (!TextureMatchesSearch(item, q)) continue;
                var fileCategory = FileCategory(item.file);
                counts[fileCategory] = counts.ContainsKey(fileCategory) ? counts[fileCategory] + 1 : 1;
                counts["All"] = counts.ContainsKey("All") ? counts["All"] + 1 : 1;
            }
            return _cachedTextureCounts = counts;
        }

        private Dictionary<string, int> EffectCounts()
        {
            InvalidateCountsIfNeeded();
            if (_cachedEffectCounts != null) return _cachedEffectCounts;
            var counts = new Dictionary<string, int>();
            foreach (var entry in SearchFiltered())
            {
                counts[entry.category] = counts.ContainsKey(entry.category) ? counts[entry.category] + 1 : 1;
                counts["All"] = counts.ContainsKey("All") ? counts["All"] + 1 : 1;
            }
            return _cachedEffectCounts = counts;
        }

        private List<string> CurrentCategories()
        {
            if (_categoryCacheGeneration != _generation)
            {
                var index = VfxLibrary.LoadIndex();
                _categoryCache = index.categories.Concat(_entries.Select(entry => entry.category))
                    .Where(category => !string.IsNullOrEmpty(category)).Distinct().ToList();
                _textureCategoryCache = index.textureCategories.Concat(
                    _entries.SelectMany(entry => entry.files).Select(file => file.category))
                    .Where(category => !string.IsNullOrEmpty(category) && category != "uncategorized")
                    .Distinct().ToList();
                _categoryCacheGeneration = _generation;
            }
            return _textureMode ? _textureCategoryCache : _categoryCache;
        }

        private void DrawTextureGrid()
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (_selectedTextureKeys.Count > 1)
                DrawBatchBar(_selectedTextureKeys.Count, "张贴图", DeleteSelectedTextures, ClearTextureSelection);

            if (_filteredTextureGeneration != _generation || _filteredTextureSearch != _search ||
                _filteredTextureCategory != _selectedTextureCategory)
            {
                _filteredTextureItems = TextureItems(_selectedTextureCategory);
                _filteredTextureGeneration = _generation;
                _filteredTextureSearch = _search;
                _filteredTextureCategory = _selectedTextureCategory;
            }

            var list = _filteredTextureItems;
            var viewport = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            var repaint = Event.current.type == EventType.Repaint;
            if (Event.current.type == EventType.Layout) viewport = _textureViewport;
            else _textureViewport = viewport;

            var width = Mathf.Max(1f, viewport.width - 18f);
            int columns = Mathf.Max(1, Mathf.FloorToInt(width / TexCardWidth));
            int rows = (list.Count + columns - 1) / columns;
            var content = new Rect(0, 0, width, Mathf.Max(viewport.height, rows * TexRowHeight));
            _gridScroll.y = Mathf.Clamp(_gridScroll.y, 0f, Mathf.Max(0f, content.height - viewport.height));
            _gridScroll = GUI.BeginScrollView(viewport, _gridScroll, content, false, true);
            if (list.Count == 0 && repaint)
                GUI.Label(new Rect(4, 4, Mathf.Max(1f, width - 8f), 45f), "资源库里还没有贴图。", EditorStyles.wordWrappedLabel);

            int first = Mathf.Clamp(Mathf.FloorToInt(_gridScroll.y / TexRowHeight), 0, rows);
            int end = Mathf.Clamp(Mathf.CeilToInt((_gridScroll.y + viewport.height) / TexRowHeight), first, rows);
            DrawTextureRows(list, columns, first, end);
            // Queue the visible rows before adjacent rows so overscan never delays the first screen.
            if (repaint && first > 0) DrawTextureRows(list, columns, first - 1, first);
            if (repaint && end < rows) DrawTextureRows(list, columns, end, end + 1);
            GUI.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawTextureRows(List<TextureItem> list, int columns, int start, int end)
        {
            for (int row = start; row < end; row++)
            {
                int first = row * columns;
                for (int i = first; i < Mathf.Min(first + columns, list.Count); i++)
                    DrawTextureCard(list[i], list, i, new Rect((i - first) * TexCardWidth + 2f,
                        row * TexRowHeight + 2f, TexCardWidth - 5f, TexRowHeight - 5f));
            }
        }

        private void HandleTextureClick(TextureItem item, List<TextureItem> list, int index)
        {
            var e = Event.current;
            if (e.shift && _textureAnchorId != null)
            {
                int anchorIndex = list.FindIndex(x => x.Key == _textureAnchorId);
                if (anchorIndex >= 0)
                {
                    int from = Mathf.Min(anchorIndex, index);
                    int to = Mathf.Max(anchorIndex, index);
                    for (int i = from; i <= to; i++) _selectedTextureKeys.Add(list[i].Key);
                }
                else _selectedTextureKeys.Add(item.Key);
            }
            else if (e.control || e.command)
            {
                if (_selectedTextureKeys.Contains(item.Key)) _selectedTextureKeys.Remove(item.Key);
                else _selectedTextureKeys.Add(item.Key);
                _textureAnchorId = item.Key;
            }
            else
            {
                _selectedTextureKeys.Clear();
                _selectedTextureKeys.Add(item.Key);
                _textureAnchorId = item.Key;
            }
            _selectedTextureKey = item.Key;
            Repaint();
        }

        private void DrawTextureCard(TextureItem item, List<TextureItem> list, int index, Rect card)
        {
            var rect = new Rect(card.x + 5f, card.y + 5f, TexThumb, TexThumb);
            var evt = Event.current;
            if (evt.type == EventType.Repaint)
            {
                bool selected = _selectedTextureKeys.Contains(item.Key);
                CardBox(true, selected).Draw(card, GUIContent.none, false, false, false, false);
                if(index==0)firstCardScreenPoint=GUIUtility.GUIToScreenPoint(rect.center)*EditorGUIUtility.pixelsPerPoint;
                var preview = _wallThumbnails.Get(DiskPath(item.entry, item.file));
                if (preview?.Texture != null)
                    GUI.DrawTexture(rect, preview.Texture, ScaleMode.ScaleToFit);
                else
                {
                    EditorGUI.DrawRect(rect, new Color(0.23f, 0.23f, 0.23f));
                    GUI.Label(rect, Path.GetExtension(item.file.relPath), CenteredMiniLabel);
                }
                if (selected) SelectionOverlay(TexThumb).Draw(rect, GUIContent.none, false, false, false, false);
                var label = new Rect(rect.x, rect.yMax, card.width - 10f, 15f);
                GUI.Label(label, TextureDisplayName(item.file), EditorStyles.boldLabel);
                label.y += label.height;
                GUI.Label(label, "来自「" + item.entry.name + "」", EditorStyles.miniLabel);
                label.y += label.height;
                GUI.Label(label, preview?.Texture != null ? $"{preview.Width}×{preview.Height}"
                    : Path.GetExtension(item.file.relPath).TrimStart('.'), EditorStyles.miniLabel);
            }
            else if (evt.type == EventType.MouseDown && evt.button==0 && rect.Contains(evt.mousePosition))
            {
                HandleTextureClick(item, list, index);
                _dragCandidate = "t:" + item.Key;
                if (evt.clickCount >= 2) JumpToOwningEntry(item);
                evt.Use();
                GUIUtility.ExitGUI();
            }
        }

        private sealed class DetailCategories
        {
            internal readonly string[] Values;
            internal readonly string[] Labels;
            internal readonly int Selected;

            internal DetailCategories(List<string> categories, string current, bool localize)
            {
                var values = new List<string>(categories);
                Selected = values.IndexOf(current);
                if (Selected < 0)
                {
                    Selected = values.Count;
                    values.Add(current);
                }
                Values = values.ToArray();
                Labels = localize ? values.Select(CategoryLabel).ToArray() : Values;
            }
        }

        private void PrepareTextureDetails()
        {
            if (_textureDetailGeneration == _generation && _textureDetailKey == _selectedTextureKey) return;
            _textureDetailGeneration = _generation;
            _textureDetailKey = _selectedTextureKey;
            _textureDetailPreview = null;
            _textureDetailItem = _selectedTextureKey == null ? null : AllTextureItems().FirstOrDefault(t => t.Key == _selectedTextureKey);
            if (_textureDetailItem == null) return;
            var item = _textureDetailItem;
            _textureDetailCategories = new DetailCategories(CurrentCategories(), FileCategory(item.file), true);
            _textureDetailPath = DiskPath(item.entry, item.file);
            _textureDetailLibraryPath = !string.IsNullOrEmpty(item.entry.archivePath)?item.entry.archivePath+" / "+item.file.relPath:"entries/" + item.entry.id + "/files/" + item.file.relPath;
            _textureDetailSize = null;
            try
            {
                if(_textureDetailPath.Contains("|"))return;
                var info = new FileInfo(_textureDetailPath);
                if (info.Exists) _textureDetailSize = $"{info.Length / 1024} KB";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void DrawTextureDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_rightWidth));
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            PrepareTextureDetails();
            var item = _textureDetailItem;
            if (item == null)
            {
                GUILayout.Label("点击左侧贴图卡片查看详情。", EditorStyles.wordWrappedLabel);
            }
            else
            {
                EditorGUILayout.LabelField(TextureDisplayName(item.file), EditorStyles.boldLabel);
                EditorGUILayout.LabelField("所属条目", item.entry.name);
                var categories = _textureDetailCategories;
                var texIdx = EditorGUILayout.Popup("贴图分类", categories.Selected, categories.Labels);
                if (texIdx != categories.Selected)
                {
                    var category = categories.Values[texIdx];
                    VfxLibrary.SetFileCategory(item.entry.id, item.file.relPath, category);
                    VfxLibrary.EnsureTextureCategory(category);
                    Reload();
                }

                // Use the same capped preview as the grid. Reserve a stable rect while it loads.
                float previewWidth = _rightWidth - 24f;
                var rect = GUILayoutUtility.GetRect(previewWidth, 144f, GUILayout.Width(previewWidth), GUILayout.Height(144f));
                if (Event.current.type == EventType.Repaint)
                {
                    _textureDetailPreview = _wallThumbnails.Get(_textureDetailPath);
                    EditorGUI.DrawRect(rect, new Color(0.15f, 0.15f, 0.15f));
                    if (_textureDetailPreview?.Texture != null)
                        GUI.DrawTexture(rect, _textureDetailPreview.Texture, ScaleMode.ScaleToFit);
                    else
                        GUI.Label(rect, Path.GetExtension(item.file.relPath), CenteredMiniLabel);
                }
                if (_textureDetailPreview?.Width > 0)
                    EditorGUILayout.LabelField("尺寸", $"{_textureDetailPreview.Width}×{_textureDetailPreview.Height}");
                else
                    EditorGUILayout.LabelField("尺寸", "—");
                if (_textureDetailSize != null)
                    EditorGUILayout.LabelField("大小", _textureDetailSize);
                EditorGUILayout.LabelField("库内路径", _textureDetailLibraryPath, EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("导入这张到项目"))
                    DoImport(item.entry, new HashSet<string> { item.file.relPath });
                if (GUILayout.Button("打开所属条目", GUILayout.Width(90f)))
                {
                    _textureMode = false;
                    _selectedEntryId = item.entry.id;
                    _selectedEntryIds.Clear();
                    _selectedEntryIds.Add(item.entry.id);
                    _entryAnchorId = item.entry.id;
                    _importSelection = new HashSet<string>(item.entry.files.Select(f => f.relPath));
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            DrawReportFooter();
            EditorGUILayout.EndVertical();
        }

        private void DrawShaderList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(240f));
            EditorGUILayout.LabelField("Shader 套件", EditorStyles.boldLabel);
            _catScroll = EditorGUILayout.BeginScrollView(_catScroll);
            foreach (var suite in _shaderSuites)
            {
                var status = SuiteStatus(suite);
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
                var status = SuiteStatus(suite);
                EditorGUILayout.LabelField(suite.displayName, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("类型", ShaderSuiteCatalog.KindLabel(suite.kind));
                EditorGUILayout.LabelField("源文件", suite.found ? suite.sourcePath : "缺失（检查上方源路径）", EditorStyles.wordWrappedMiniLabel);

                var compatInfo = SuiteCompat(suite);
                var compatLevel = compatInfo.level;
                var compatNote = compatInfo.note;
                var prevColor = GUI.contentColor;
                GUI.contentColor = LevelColor(compatLevel);
                EditorGUILayout.LabelField($"当前项目（{CurrentPipeline()} / Unity {Application.unityVersion}）：{LevelLabel(compatLevel)}" + (string.IsNullOrEmpty(compatNote) ? "" : " " + compatNote), EditorStyles.boldLabel);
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
            DrawReportFooter();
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

        private static string DiskPath(EntryManifest entry, EntryFileRecord file)
        {
            if(!string.IsNullOrEmpty(entry.archivePath)&&DirectTexture.IsImage(file.relPath)&&
                new[]{".png",".jpg",".jpeg",".tga"}.Contains(Path.GetExtension(file.relPath).ToLowerInvariant()))
                return DirectTexture.Key(entry,file);
            var thumb=DirectPackage.Thumbnail(VfxLibrary.RootPath,entry,file);
            if(thumb!=null)return thumb;
            return Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", file.relPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private void RefreshDetailPrefabAvailability()
        {
            var f=_detailFilesEntry?.files.FirstOrDefault(x=>x.relPath==_effectDetailPrefab);
            _effectDetailPrefabAvailable=ProjectPathOf(f)!=null;
        }

        private void PrepareEffectDetails(EntryManifest entry)
        {
            if (ReferenceEquals(_detailFilesEntry, entry) && _detailFilesGeneration == _generation) return;
            _clipStatus=ClipInfo.Read(VfxLibrary.RootPath,entry)!=null?"动画已缓存":ClipInfo.Status(VfxLibrary.RootPath,entry);
            _detailFilesEntry = entry;
            _detailFilesGeneration = _generation;
            _effectDetailCategories = new DetailCategories(CurrentCategories(), entry.category, false);
            _effectDetailPipeline = string.Join(", ", entry.pipeline.Select(PipelineLabel));
            _effectDetailPrefab = entry.rootAssets.FirstOrDefault(r => r.EndsWith(".prefab"))
                ?? entry.files.FirstOrDefault(f => f.assetType == "prefab")?.relPath;
            RefreshDetailPrefabAvailability();
            _detailFileGroups = entry.files.ToLookup(file => TypeGroup(file.assetType));
            _detailMaterialThumbnails = null;

            var materials = _detailFileGroups["材质"]
                .Select(file => (file.relPath, path: DiskPath(entry, file))).ToArray();
            if (materials.Length == 0)
            {
                _detailMaterialTask = null;
                return;
            }

            var textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in _detailFileGroups["贴图"])
                if (!string.IsNullOrEmpty(file.guid)) textures[file.guid] = DiskPath(entry, file);

            _detailMaterialTask = Task.Run(() =>
            {
                var paths = new Dictionary<string, string>();
                foreach (var material in materials)
                {
                    try
                    {
                        var match = MainTexGuid.Match(File.ReadAllText(material.path));
                        if (match.Success && textures.TryGetValue(match.Groups[1].Value, out var path))
                            paths[material.relPath] = path;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return paths;
            });
        }

        private void DrawDetailFileIcon(EntryManifest entry, EntryFileRecord file, string group)
        {
            if (group != "贴图" && group != "材质" && group != "着色器" && group != "预制体") return;
            var rect = GUILayoutUtility.GetRect(20f, 20f, GUILayout.Width(20f), GUILayout.Height(20f));
            if (Event.current.type != EventType.Repaint || rect.yMax < _detailScroll.y
                || rect.yMin > _detailScroll.y + position.height)
                return;

            string path = null;
            if (group == "贴图") path = DiskPath(entry, file);
            else if (group == "材质") _detailMaterialThumbnails?.TryGetValue(file.relPath, out path);
            var preview = path == null ? null : _wallThumbnails.Get(path)?.Texture;
            if (preview == null)
            {
                var type = group == "贴图" ? typeof(Texture) : group == "材质" ? typeof(Material)
                    : group == "着色器" ? typeof(Shader) : typeof(GameObject);
                preview = AssetPreview.GetMiniTypeThumbnail(type);
            }
            if (preview != null) GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit);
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

        private string SummaryOf(EntryManifest entry)
        {
            string cached;
            if (_summaryCache.TryGetValue(entry.id, out cached)) return cached;
            cached = Summary(entry);
            _summaryCache[entry.id] = cached;
            return cached;
        }

        private static string Summary(EntryManifest entry)
        {
            var counts = new Dictionary<string, int>();
            foreach (var file in entry.files)
            {
                var group = TypeGroup(file.assetType);
                int value;
                counts[group] = counts.TryGetValue(group, out value) ? value + 1 : 1;
            }
            var summary = string.Join(" · ", GroupOrder.Where(counts.ContainsKey).Select(g => $"{g} {counts[g]}"));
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
                PrepareEffectDetails(entry);
                var cats = _effectDetailCategories;
                var catIdx = EditorGUILayout.Popup("分类", cats.Selected, cats.Labels);
                if (catIdx != cats.Selected)
                {
                    entry.category = cats.Values[catIdx];
                    VfxLibrary.WriteManifest(entry);
                    VfxLibrary.RebuildIndex();
                    Reload();
                }
                EditorGUILayout.LabelField("保存版本", entry.savedWithUnity);
                EditorGUILayout.LabelField("保存时间", entry.savedAt);
                EditorGUILayout.LabelField("渲染管线", _effectDetailPipeline);
                EditorGUILayout.LabelField("文件数", entry.files.Count.ToString());
                EditorGUILayout.LabelField("外部引用", entry.externalRefs.Count.ToString());

                var summary = SummaryOf(entry);
                EditorGUILayout.LabelField("内容构成", summary);

                var compat = Compat(entry);
                var prev = GUI.contentColor;
                GUI.contentColor = LevelColor(compat.level);
                EditorGUILayout.LabelField("兼容性：" + LevelLabel(compat.level), EditorStyles.boldLabel);
                GUI.contentColor = prev;
                foreach (var message in compat.messages)
                    EditorGUILayout.HelpBox(message, MessageType.Warning);

                EditorGUILayout.Space();
                var prefabRel = _effectDetailPrefab;
                var inProject = _effectDetailPrefabAvailable;
                ClipControls(entry);
                bool direct=!string.IsNullOrEmpty(entry.archivePath);
                if(direct)
                {
                    EditorGUILayout.HelpBox("悬停卡片或点击放大播放即可生成共享动画，无需先导入当前工程。",MessageType.Info);
                }
                else using (new EditorGUI.DisabledScope(!inProject))
                {
                    if (GUILayout.Button("录制动画 / 补录旧条目"))
                        VfxThumbnailCapture.Record(ProjectPathOf(entry.files.First(f=>f.relPath==prefabRel)),entry.id,
                            error=>{_lastReport=error??"预览录制完成";Reload();});
                }
                if (!direct && prefabRel != null && !inProject)
                    EditorGUILayout.HelpBox($"源预制体（{prefabRel}）不在当前项目里，无法重新生成预览。先把该条目「导入到项目」，或用「批量入库」从项目里入库。", MessageType.Info);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("导入文件勾选（按类型分组，可单独提取）", EditorStyles.boldLabel);
                foreach (var group in GroupOrder)
                {
                    var files = _detailFileGroups[group];
                    int count = files.Count();
                    if (count == 0) continue;
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField($"{group} ({count})", EditorStyles.miniBoldLabel);
                    if (GUILayout.Button("全选", EditorStyles.miniButton, GUILayout.Width(36f)))
                        foreach (var f in files) _importSelection.Add(f.relPath);
                    if (GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(36f)))
                        foreach (var f in files) _importSelection.Remove(f.relPath);
                    EditorGUILayout.EndHorizontal();
                    foreach (var file in files)
                    {
                        EditorGUILayout.BeginHorizontal();
                        DrawDetailFileIcon(entry, file, group);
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
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("打开库文件夹（可从资源管理器拖进项目）", EditorStyles.miniButton))
                    EditorUtility.RevealInFinder(string.IsNullOrEmpty(entry.archivePath)?VfxLibrary.EntryFolder(entry.id) + Path.DirectorySeparatorChar:entry.archivePath);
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
                        _selectedEntryIds.Remove(entry.id);
                        _entryAnchorId = null;
                        _lastReport = "";
                        Reload();
                    }
                }
                GUI.contentColor = prevDeleteColor;
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            DrawReportFooter();
            EditorGUILayout.EndVertical();
        }

        private void DrawReportFooter()
        {
            // Keep GUILayout's controls stable when an import or button changes the report mid-event.
            if (Event.current.type == EventType.Layout)
            {
                _reportLayoutText = _lastReport;
                _reportLayoutExpanded = _reportExpanded;
            }

            var report = _reportLayoutText;
            if (string.IsNullOrEmpty(report)) return;

            bool wasExpanded = _reportLayoutExpanded;
            int end = report.IndexOf('\n');
            var summary = end < 0 ? report : report.Substring(0, end);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(summary, summary), EditorStyles.miniLabel,
                GUILayout.Width(Mathf.Max(1f, _rightWidth - 128f)));
            if (GUILayout.Button(wasExpanded ? "收起报告" : "查看报告", GUILayout.Width(70f)))
            {
                _reportExpanded = !wasExpanded;
                Repaint();
            }
            if (GUILayout.Button("清除", GUILayout.Width(42f))) _lastReport = "";
            EditorGUILayout.EndHorizontal();

            if (!wasExpanded) return;
            float height = Mathf.Clamp(position.height * 0.23f, 64f, 150f);
            _reportScroll = EditorGUILayout.BeginScrollView(_reportScroll, false, false,
                GUILayout.Height(height), GUILayout.ExpandHeight(false));
            EditorGUILayout.HelpBox(report, MessageType.Info);
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("复制报告", EditorStyles.miniButton))
                EditorGUIUtility.systemCopyBuffer = report;
        }

        async System.Threading.Tasks.Task FillNewPreviews(string root,List<EntryManifest> entries)
        {
            await DirectPreview.FillNew(root,entries,msg=>Debug.LogWarning("FX Hub "+msg));
            if(this && root==VfxLibrary.RootPath)RefreshClips();
        }

        private void DoImport(EntryManifest entry, HashSet<string> selection)
        {
            var dest = VfxSettings.TargetFolder;
            var report = VfxImporter.ImportEntry(entry.id, dest, selection,true,VfxImporter.ConfirmKeep);
            if(report.cancelled){_lastReport="已取消，未写入资源";return;}
            var detail = "";
            if (report.reused.Count > 0)
                detail += "\n项目已有：" + string.Join("、", report.reused.Take(5)) + (report.reused.Count > 5 ? $" 等 {report.reused.Count} 个" : "");
            if (report.skipped.Count > 0)
                detail += "\n跳过：" + string.Join("、", report.skipped.Take(5)) + (report.skipped.Count > 5 ? $" 等 {report.skipped.Count} 个" : "");
            _lastReport = $"新增={report.imported.Count}  已有={report.reused.Count}  跳过={report.skipped.Count}\n导入位置：{dest}{detail}\n" +
                          (report.warnings.Count == 0 && report.imported.Count == 0 && report.reused.Count > 0
                              ? "已复用项目中内容一致的资源，保留原路径。"
                              : report.warnings.Count == 0 ? "无警告" : string.Join("\n", report.warnings));
            AssetDatabase.Refresh();
        }

        private static string ProjectPathOf(EntryFileRecord file)
        {
            if (file == null || string.IsNullOrEmpty(file.guid)) return null;
            var path = AssetDatabase.GUIDToAssetPath(file.guid);
            return string.IsNullOrEmpty(path) || !File.Exists(Path.GetFullPath(path)) ? null : path;
        }

        private void PingEntryPrefab(EntryManifest entry)
        {
            var rootRel = entry.rootAssets.FirstOrDefault(r => r.EndsWith(".prefab"))
                          ?? entry.files.FirstOrDefault(f => f.assetType == "prefab")?.relPath;
            var record = entry.files.FirstOrDefault(f => f.relPath == rootRel);
            var path = ProjectPathOf(record);
            if (path == null)
            {
                _lastReport = $"「{entry.name}」的预制体还不在当前项目里（{rootRel ?? "无预制体"}）。点「导入全部」后即可在 Project 中定位。";
                Repaint();
                return;
            }
            var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (obj == null) return;
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        private void BeginEntryDrag(EntryManifest entry)
        {
            _dragCandidate = null;
            var rootRel = entry.rootAssets.FirstOrDefault(r => r.EndsWith(".prefab"))
                          ?? entry.files.FirstOrDefault(f => f.assetType == "prefab")?.relPath;
            if(!entry.rootAssets.Contains(rootRel))return;
            var root=entry.files.FirstOrDefault(f=>f.relPath==rootRel);
            if(root==null)return;
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(ScenePlacement.Key,new ScenePlacement{entry=entry.id,guid=root.guid,library=VfxLibrary.RootPath,target=VfxSettings.TargetFolder});
            DragAndDrop.objectReferences=Array.Empty<UnityEngine.Object>();
            DragAndDrop.StartDrag("VFX Hub：" + entry.name);
            Event.current.Use();
        }

        private void BeginTextureDrag(TextureItem item)
        {
            _dragCandidate = null;
            TextureDrop.Start(item.entry,item.file);
            Event.current.Use();
        }

        private void JumpToOwningEntry(TextureItem item)
        {
            _textureMode = false;
            _selectedEntryId = item.entry.id;
            _selectedEntryIds.Clear();
            _selectedEntryIds.Add(item.entry.id);
            _entryAnchorId = item.entry.id;
            _importSelection = new HashSet<string>(item.entry.files.Select(f => f.relPath));
            _search = "";
            PingEntryPrefab(item.entry);
            Repaint();
        }

        private void DeleteSelectedEntries()
        {
            var ids = _selectedEntryIds.ToList();
            var names = ids.Select(id => _entries.FirstOrDefault(e => e.id == id)?.name ?? id).ToList();
            var preview = string.Join("、", names.Take(8)) + (names.Count > 8 ? $" 等 {names.Count} 个" : "");
            if (!EditorUtility.DisplayDialog("批量删除条目",
                    $"将从资源库删除 {names.Count} 个条目：\n{preview}\n\n项目里已导入的内容不受影响。继续？",
                    "删除", "取消"))
                return;
            foreach (var id in ids) VfxLibrary.DeleteEntry(id);
            _selectedEntryIds.Clear();
            _entryAnchorId = null;
            _selectedEntryId = null;
            _lastReport = $"已删除 {names.Count} 个条目。";
            Reload();
        }

        private void DeleteSelectedTextures()
        {
            var items = TextureItems("All").Where(t => _selectedTextureKeys.Contains(t.Key)).ToList();
            if (items.Count == 0) { ClearTextureSelection(); return; }
            var preview = string.Join("、", items.Select(t => Path.GetFileName(t.file.relPath)).Take(8))
                          + (items.Count > 8 ? $" 等 {items.Count} 个" : "");
            if (!EditorUtility.DisplayDialog("批量删除贴图",
                    $"将从资源库删除 {items.Count} 张贴图文件：\n{preview}\n\n它们会从所属特效条目里移除，之后导入那些特效会缺这些贴图（项目里已导入的内容不受影响）。继续？",
                    "删除", "取消"))
                return;
            foreach (var group in items.GroupBy(t => t.entry.id))
                VfxLibrary.DeleteFiles(group.Key, group.Select(t => t.file.relPath));
            _selectedTextureKeys.Clear();
            _textureAnchorId = null;
            _selectedTextureKey = null;
            _lastReport = $"已删除 {items.Count} 张贴图。";
            Reload();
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
            ExportSelection(paths.SelectMany(p=>AssetDatabase.IsValidFolder(p)
                ?AssetDatabase.FindAssets("t:Prefab",new[]{p}).Select(AssetDatabase.GUIDToAssetPath)
                :new[]{p}).Where(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)).Distinct().ToArray(),category);
        }

        private void SaveSelection()
        {
            var paths=Selection.objects.Select(AssetDatabase.GetAssetPath).Where(ProjectExport.Supported).Distinct().ToArray();
            ExportSelection(paths,_selectedCategory=="All"?"uncategorized":_selectedCategory);
        }

        private void ExportSelection(string[] paths,string category)
        {
            if(paths.Length==0){_lastReport="请在 Project 选择 Prefab、Shader 或贴图";return;}
            var source=Path.GetFullPath(Path.Combine(VfxLibrary.PkgRoot,"..","特效"));
            var output=EditorUtility.SaveFilePanel("保存到原始资源目录",source,Path.GetFileNameWithoutExtension(paths[0]),"unitypackage");
            if(string.IsNullOrEmpty(output))return;
            try{
                var count=ProjectExport.Save(paths,output,category);
                Reload();
                _lastReport=$"已导出并索引 {count} 个条目，原包位置 {output}";
            }catch(Exception ex){_lastReport=ex.Message;}
            GUIUtility.ExitGUI();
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
                manifest.rootAssets.AddRange(VfxLibrary.DetectRootPrefabs(folder, manifest.files));
                VfxLibrary.WriteManifest(manifest);
            }
            VfxLibrary.RebuildIndex();
            Reload();
        }

        private void IngestPackages()
        {
            var report = PackageIngestor.IngestAll();
            Reload();
            _lastReport = string.IsNullOrEmpty(report) ? "incoming 里没有可解包的 .unitypackage。" : $"unitypackage 投递处理：\n{report}";
        }

    }
}

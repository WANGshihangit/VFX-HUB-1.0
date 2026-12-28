using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VFXHub.Desktop;

public partial class MainWindow : Window
{
    // This entire current effect catalog fits on one continuously scrollable page.
    // Keep bounded pages for the much larger texture wall and future libraries.
    private int PageSize => Scope.SelectedIndex == 1 ? 48 : 192;
    private long lastScroll;
    private const string All = "全部";
    private DesktopLibrary library;
    private List<EntryManifest> entries = new();
    private LibraryIndex index = new();
    private Dictionary<string, List<string>> ranks = new();
    private List<LibraryItem> visible = new();
    private readonly List<LibraryCard> pageCards = new();
    private CancellationTokenSource thumbnailLoad;
    private bool binding;
    private bool busy;
    private int page;
    private int selectionVersion;

    public MainWindow() : this(null) { }

    internal MainWindow(string libraryPath)
    {
        InitializeComponent();
        PickLibrary.Click += (_, _) => ChangeLibrary();
        RefreshLibrary.Click += (_, _) => Refresh();
        AddFiles.Click += async (_, _) => await PickFiles();
        AddFolder.Click += async (_, _) => await PickTextureFolders();
        Scope.SelectionChanged += (_, _) => { if (!binding) RebuildFilters(true); };
        Category.SelectionChanged += (_, _) => FilterChanged();
        SourceFilter.SelectionChanged += (_, _) => FilterChanged();
        Sort.SelectionChanged += (_, _) => FilterChanged();
        Search.TextChanged += (_, _) => FilterChanged();
        Cards.SelectionChanged += (_, _) => ShowSelection();
        Cards.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{
            if(e.VerticalChange==0&&e.HorizontalChange==0)return;
            lastScroll=Environment.TickCount64;
            if(hovering!=null)StopMovie();
        }));
        PreviousPage.Click += (_, _) => { page--; DrawPage(); };
        NextPage.Click += (_, _) => { page++; DrawPage(); };
        Rename.Click += (_, _) => Organize(null, DisplayName.Text);
        Categorize.Click += (_, _) => Organize(CategoryName.Text?.Trim(), null);
        ChooseCover.Click += (_, _) => PickCover();
        MoveEarlier.Click += (_, _) => MoveSelected(-1);
        MoveLater.Click += (_, _) => MoveSelected(1);
        AllowDrop = true;
        DragOver += OnWindowDragOver;
        DragLeave += (_, _) => ShowDropNotice(false);
        Drop += OnWindowDrop;

        PlayClip.Click+=(_,_)=>OpenMovie();
        Closed+=(_,_)=>StopMovie();
        var path = libraryPath ?? LastRoot() ?? DesktopLibrary.DefaultRoot();
        if (!string.IsNullOrWhiteSpace(path)) library = new DesktopLibrary(path);
        Refresh();
    }

    private IEnumerable<LibraryItem> Items() => Scope.SelectedIndex == 1
        ? entries.SelectMany(entry => entry.files.Where(file => IncomingAssets.IsTexture(file.relPath))
            .Select(file => new LibraryItem(entry, file)))
        : entries.Where(entry => entry.rootAssets.Count > 0 || entry.files.Any(file => !IncomingAssets.IsTexture(file.relPath)))
            .Select(entry => new LibraryItem(entry, null));

    private void ChangeLibrary()
    {
        if (busy) return;
        var picker = new OpenFolderDialog { Title = "选择 VFXLibrary 资源库文件夹" };
        if (picker.ShowDialog(this) != true) return;
        var path = picker.FolderName;
        if(!ValidRoot(path)){MessageBox.Show("需要有效的 index.json 和 entries 目录");return;}
        var candidate = new DesktopLibrary(path);
        try
        {
            candidate.Load();
            library = candidate;
            File.WriteAllText(Preference,path);
            page = 0;
            Refresh();
        }
        catch (Exception error) { SetStatus(error.Message); }
    }

    private void Refresh(params string[] select)
    {
        if (busy) return;
        try
        {
            (entries, index, ranks) = library?.Load() ?? (new(), new(), new());
            LibraryLocation.Text = library?.Root ?? "请选择 VFXLibrary 资源库";
            RebuildFilters(false, select);
            SetStatus(library == null ? "选择现有资源库后即可导入。" : "拖入特效包直接索引，悬停卡片生成动画。请保留原包位置。");
        }
        catch (Exception error) { SetStatus(error.Message); }
    }

    private void RebuildFilters(bool reset, params string[] select)
    {
        var selectedCategory = reset ? null : Category.SelectedItem as string;
        var selectedSource = reset ? null : SourceFilter.SelectedItem as string;
        var items = Items().ToList();
        var categories = (Scope.SelectedIndex == 1 ? index.textureCategories : index.categories)
            .Concat(items.Select(item => item.Category)).Append("uncategorized")
            .Where(value => !string.IsNullOrEmpty(value)).Distinct().Order().ToList();
        binding = true;
        Category.ItemsSource = categories.Prepend(All).ToList();
        Category.SelectedItem = categories.Contains(selectedCategory) ? selectedCategory : All;
        SourceFilter.ItemsSource = items.Select(item => item.Source).Distinct().Order().Prepend(All).ToList();
        SourceFilter.SelectedItem = selectedSource != null && ((IList<string>)SourceFilter.ItemsSource).Contains(selectedSource)
            ? selectedSource : All;
        CategoryName.ItemsSource = categories;
        binding = false;
        if (reset) page = 0;
        DrawPage(select);
    }

    private void FilterChanged()
    {
        if (binding) return;
        page = 0;
        DrawPage();
    }

    private string OrderScope => (Scope.SelectedIndex == 1 ? "textures:" : "vfx:") + Category.SelectedItem;
    private bool CanReorder => library != null && !busy && Sort.SelectedIndex == 0 &&
        string.IsNullOrWhiteSpace(Search.Text) && (SourceFilter.SelectedItem as string) == All;

    private void DrawPage(params string[] select)
    {
        var category = Category.SelectedItem as string;
        var source = SourceFilter.SelectedItem as string;
        var query = Search.Text?.Trim();
        var items = Items().Where(item =>
            (category == null || category == All || item.Category == category) &&
            (source == null || source == All || item.Source == source) &&
            (string.IsNullOrEmpty(query) || SearchableText(item).Contains(query, StringComparison.OrdinalIgnoreCase)));
        var position = new Dictionary<string, int>();
        if (ranks.TryGetValue(OrderScope, out var order))
            for (var i = 0; i < order.Count; i++) position.TryAdd(order[i], i);
        visible = Sort.SelectedIndex switch
        {
            1 => items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Key).ToList(),
            2 => items.OrderByDescending(item => item.Entry.savedAt, StringComparer.Ordinal).ThenBy(item => item.Key).ToList(),
            _ => items.OrderBy(item => position.GetValueOrDefault(item.Key, int.MaxValue))
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Key).ToList()
        };

        var pageCount = Math.Max(1, (visible.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pageCount - 1);
        var target = select.Length == 0 ? -1 : visible.FindIndex(item => item.Key == select[0]);
        if (target >= 0) page = target / PageSize;
        thumbnailLoad?.Cancel();
        StopMovie();
        Cards.ItemsSource = null;
        pageCards.Clear();

        if (library != null)
            pageCards.AddRange(visible.Skip(page * PageSize).Take(PageSize).Select(item => new LibraryCard(this, item)));
        Cards.ItemsSource = pageCards.ToArray();
        foreach (var card in pageCards.Where(card => select.Contains(card.Item.Key))) Cards.SelectedItems!.Add(card);
        PreviousPage.IsEnabled = page > 0;
        NextPage.IsEnabled = page + 1 < pageCount;
        EmptyState.Visibility = pageCards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Text = library == null ? "请选择现有的 VFXLibrary 文件夹" :
            entries.Count == 0 ? "拖入资源包或贴图，开始整理资源库" : "当前筛选下没有资源";
        Count.Text = pageCount==1 ? $"显示全部 {visible.Count} 项" :
            $"显示 {page*PageSize+1}–{Math.Min((page+1)*PageSize,visible.Count)} / {visible.Count} 项 · 第 {page+1}/{pageCount} 页";
        ShowSelection();
        var nextLoad = new CancellationTokenSource();
        thumbnailLoad = nextLoad;
        _ = LoadThumbnails(pageCards.ToArray(), library, nextLoad);
    }

    private async Task LoadThumbnails(LibraryCard[] cards, DesktopLibrary currentLibrary, CancellationTokenSource load)
    {
        try
        {
            foreach (var card in cards)
            {
                if (load.IsCancellationRequested) break;
                var bitmap = await Task.Run(() => ReadArtwork(currentLibrary, card.Item, 180));
                if (!load.IsCancellationRequested) card.SetPreview(bitmap);
            }
        }
        finally
        {
            if (ReferenceEquals(thumbnailLoad, load)) thumbnailLoad = null;
            load.Dispose();
        }
    }

    private static BitmapSource ReadArtwork(DesktopLibrary library, LibraryItem item, int width)
    {
        if(item.File!=null&&!string.IsNullOrEmpty(item.Entry.archivePath)){
            var cached=Artwork.Load(library.TexturePreviewPath(item),width);
            if(cached!=null)return cached;
            try{
                var bytes=DirectTexture.Read(DirectTexture.Key(item.Entry,item.File));
                var bitmap=item.File.relPath.EndsWith(".tga",StringComparison.OrdinalIgnoreCase)
                    ?Artwork.LoadTga(bytes,width):Artwork.Load(bytes,width);
                if(bitmap!=null)return bitmap;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException){}
            return Artwork.Load(library.TexturePreviewPath(item),width);
        }
        return Artwork.Load(library.AssetPath(item),width)??Artwork.Load(library.TexturePreviewPath(item),width);
    }

    private static string SearchableText(LibraryItem item) =>
        string.Join(" ", item.Name, item.Source, item.File?.relPath ?? string.Join(" ", item.Entry.rootAssets));

    private LibraryItem[] Selected() => Cards.SelectedItems?.OfType<LibraryCard>().Select(card => card.Item).ToArray()
        ?? Array.Empty<LibraryItem>();

    private async void ShowSelection()
    {
        StopMovie();
        ClipStatus.Text="";
        var version = ++selectionVersion;
        var selection = Selected();
        var item = selection.Length == 1 ? selection[0] : null;
        SelectionInfo.Text = selection.Length switch { 0 => "选择资源查看详情", 1 => item.Name, _ => $"已选择 {selection.Length} 项" };
        DisplayName.Text = item?.Name ?? "";
        CategoryName.Text = item?.Category ?? "";
        DisplayName.IsEnabled = Rename.IsEnabled = item != null;
        CategoryName.IsEnabled = Categorize.IsEnabled = selection.Length > 0;
        ChooseCover.IsEnabled = item != null && item.File == null;
        MoveEarlier.IsEnabled = MoveLater.IsEnabled = item != null && CanReorder;
        Details.Text = item == null ? "" : item.File != null
            ? $"{item.Source}\n{item.File.relPath}"
            : $"{item.Source}\n{item.Entry.files.Count} 个资源文件" +
                "\n"+(ClipInfo.Read(library.Root,item.Entry)!=null?"动画已缓存":ClipInfo.Status(library.Root,item.Entry))+
                (item.Entry.rootAssets.Count == 0 ? "" : "\n\n根预制体\n" + string.Join("\n", item.Entry.rootAssets)) +
                "\n\n包内文件\n" + string.Join("\n", item.Entry.files.Take(24).Select(file => file.relPath)) +
                (item.Entry.files.Count > 24 ? "\n…" : "");
        DetailImage.Source = null;
        DetailPlaceholder.Visibility = Visibility.Visible;
        if (item == null || library == null) return;

        var currentLibrary = library;
        var bitmap = await Task.Run(() => ReadArtwork(currentLibrary, item, 460));
        if (version != selectionVersion)
        {
            return;
        }
        DetailImage.Source = bitmap;
        DetailPlaceholder.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Organize(string category, string name)
    {
        if (busy || library == null) return;
        var selection = Selected();
        if (selection.Length == 0) return;
        if (category != null && (category.Length == 0 || category == All))
        {
            SetStatus("请输入分类名称，或选择 uncategorized 移回未分类。");
            return;
        }
        if (category == null && string.IsNullOrWhiteSpace(name)) return;
        try
        {
            library.Organize(selection, category, name);
            Refresh(selection.Select(item => item.Key).ToArray());
            SetStatus(category == null ? "显示名称已保存。" : $"已更新 {selection.Length} 项的分类。");
        }
        catch (Exception error) { SetStatus(error.Message); }
    }

    private void MoveSelected(int step)
    {
        var selection = Selected();
        if (selection.Length != 1) return;
        var from = visible.FindIndex(item => item.Key == selection[0].Key);
        var to = from + step;
        if (from >= 0 && to >= 0 && to < visible.Count) Reorder(selection[0], visible[to], step > 0);
    }

    private void Reorder(LibraryItem source, LibraryItem target, bool insertAfter)
    {
        if (!CanReorder || source.Key == target.Key) return;
        var sorted = visible.ToList();
        var removed = sorted.RemoveAll(item => item.Key == source.Key);
        var destination = sorted.FindIndex(item => item.Key == target.Key);
        if (removed != 1 || destination < 0) return;
        sorted.Insert(destination + (insertAfter ? 1 : 0), source);
        try
        {
            library.SaveOrder(OrderScope, sorted);
            ranks[OrderScope] = sorted.Select(item => item.Key).ToList();
            DrawPage(source.Key);
            SetStatus("手动顺序已保存。");
        }
        catch (Exception error) { SetStatus(error.Message); }
    }

    private void SetStatus(string message)
    {
        Status.Text = message;
        Status.ToolTip = message;
    }

    protected override void OnClosed(EventArgs e)
    {
        selectionVersion++;
        thumbnailLoad?.Cancel();
        DetailImage.Source = null;
        base.OnClosed(e);
    }
}

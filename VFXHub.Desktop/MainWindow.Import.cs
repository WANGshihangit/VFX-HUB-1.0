using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VFXHub.Desktop;

public sealed partial class MainWindow
{
    private const string TextureTypes = "*.png;*.jpg;*.jpeg;*.tga;*.bmp;*.gif;*.psd;*.tif;*.tiff;*.exr;*.hdr";
    private bool showingDrop;

    private async Task PickFiles()
    {
        if (!ReadyToImport()) return;
        var picker = new OpenFileDialog
        {
            Title = "导入资源包或贴图", Multiselect = true,
            Filter = $"Unity 资源包和贴图|*.unitypackage;{TextureTypes}|所有文件|*.*"
        };
        if (picker.ShowDialog(this) == true) await PreviewImport(picker.FileNames);
    }

    private async Task PickTextureFolders()
    {
        if (!ReadyToImport()) return;
        var picker = new OpenFolderDialog { Title = "导入贴图文件夹", Multiselect = true };
        if (picker.ShowDialog(this) == true) await PreviewImport(picker.FolderNames);
    }

    private bool ReadyToImport()
    {
        if (busy) return false;
        if (library == null) ChangeLibrary();
        return library != null && !busy;
    }

    private void ShowDropNotice(bool show)
    {
        if (show == showingDrop) return;
        showingDrop = show;
        DropNotice.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0,
            new Duration(TimeSpan.FromMilliseconds(155))) { EasingFunction = new CubicEase() });
    }

    private void OnWindowDragOver(object sender, DragEventArgs args)
    {
        var files = args.Data.GetDataPresent(DataFormats.FileDrop);
        ShowDropNotice(files && !busy);
        args.Effects = files && !busy ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    private async void OnWindowDrop(object sender, DragEventArgs args)
    {
        ShowDropNotice(false);
        if (args.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || busy) return;
        args.Handled = true;
        args.Effects = DragDropEffects.Copy;
        if (ReadyToImport()) await PreviewImport(files);
    }

    private async Task PreviewImport(IEnumerable<string> paths)
    {
        var sources = paths.Where(path => !string.IsNullOrEmpty(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (sources.Count == 0 || busy) return;
        busy = true;
        SetStatus($"正在读取 {sources.Count} 个来源…");
        string result;
        try
        {
            var packages=sources.Where(s=>s.EndsWith(".unitypackage",StringComparison.OrdinalIgnoreCase)).ToList();
            if(packages.Count>0)
            {
                if(packages.Count!=sources.Count)throw new IOException("请分开选择特效包和贴图");
                var destLibrary=library;
                var registered=new List<EntryManifest>();
                foreach(var file in packages)
                    registered.AddRange(await Task.Run(()=>DirectPackage.Register(destLibrary.Root,file)));
                int count=registered.Count;
                busy=false;
                Scope.SelectedIndex=0;
                Search.Text="";
                page=0;
                Category.SelectedItem=All;
                SourceFilter.SelectedItem=All;
                Refresh();
                SetStatus($"已直接索引 {count} 个条目。缺失的动态预览在后台补录，不影响拖入项目。");
                _=FillDesktopPreviews(destLibrary,registered);
                return;
            }
            var (groups, errors) = await Task.Run(() =>
            {
                var found = new List<IncomingGroup>();
                var failures = new List<string>();
                long budget = 768L * 1024 * 1024;
                foreach (var path in sources)
                {
                    try
                    {
                        var parsed = IncomingAssets.Read(path, budget);
                        budget -= parsed.SelectMany(group => group.Assets).Select(asset => asset.Entry).Where(entry => entry != null)
                            .Distinct().Sum(entry => entry.asset.LongLength + (entry.meta?.LongLength ?? 0) + (entry.preview?.LongLength ?? 0));
                        found.AddRange(parsed);
                    }
                    catch (Exception error) { failures.Add($"{Path.GetFileName(path)}：{error.Message}"); }
                }
                return (found, failures);
            });
            if (groups.Count == 0)
            {
                result = string.Join("\n", errors);
            }
            else
            {
                var selected = ConfirmImport(groups, errors);
                if (selected is not { Count: > 0 })
                {
                    result = "已取消入库。";
                }
                else
                {
                    SetStatus($"正在写入 {selected.Count} 个资源组…");
                    await Task.Run(() => library.Import(selected));
                    result = $"已入库 {selected.Count} 个资源组。" + (errors.Count == 0 ? "" : " 跳过：" + string.Join("；", errors));
                    busy = false;
                    if (selected.All(group => group.IsTextures)) Scope.SelectedIndex = 1;
                    else Scope.SelectedIndex = 0;
                    Search.Text = "";
                    page = 0;
                    Category.SelectedItem = All;
                    SourceFilter.SelectedItem = All;
                    Refresh();
                }
            }
        }
        catch (Exception error) { result = "入库失败：" + error.Message; }
        finally { busy = false; }
        SetStatus(result);
    }

    private List<IncomingGroup> ConfirmImport(List<IncomingGroup> groups, List<string> errors)
    {
        var dialog = new Window
        {
            Owner = this, Title = "确认入库", Width = 670, Height = 550, MinWidth = 480, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#22272C"),
            Foreground = Brush("#EEF3F4"), FontFamily = FontFamily
        };
        var rows = new StackPanel();
        var choices = new List<(IncomingGroup Group, CheckBox Check)>();
        foreach (var group in groups)
        {
            var number = group.IsTextures ? $"{group.Assets.Count} 张贴图" : $"{group.Assets.Count} 个资源文件";
            var check = new CheckBox
            {
                IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Foreground = dialog.Foreground,
                Content = new TextBlock { Text = $"{group.Name}\n{group.Source}  ·  {number}", TextWrapping = TextWrapping.Wrap }
            };
            choices.Add((group, check));
            var row = new DockPanel();
            var texture = group.IsTextures ? group.Assets.FirstOrDefault() : null;
            var cover = Artwork.Load(group.Cover, 72) ?? Artwork.Load(texture?.Entry?.preview, 72)
                ?? Artwork.Load(texture?.LocalPath, 72) ?? Artwork.Load(texture?.Entry?.asset, 72);
            if (cover != null)
                row.Children.Add(new Image { Source = cover, Width = 56, Height = 44, Margin = new Thickness(0, 0, 9, 0) });
            row.Children.Add(check);
            rows.Children.Add(new Border
            {
                Child = row, Background = Brush("#2C353A"), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6)
            });
        }
        if (errors.Count > 0)
            rows.Children.Add(new TextBlock { Text = "无法读取的来源\n" + string.Join("\n", errors), TextWrapping = TextWrapping.Wrap });

        var all = new CheckBox { Content = "全选", IsChecked = true, Foreground = dialog.Foreground, Margin = new Thickness(0, 7, 0, 7) };
        var accept = new Button { Content = "入库", IsDefault = true, MinWidth = 74, Padding = new Thickness(9, 4, 9, 4) };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 68, Margin = new Thickness(0, 0, 7, 0) };
        all.Click += (_, _) => { foreach (var (_, check) in choices) check.IsChecked = all.IsChecked == true; };
        foreach (var (_, check) in choices)
        {
            RoutedEventHandler update = (_, _) => accept.IsEnabled = choices.Any(pair => pair.Check.IsChecked == true);
            check.Checked += update;
            check.Unchecked += update;
        }
        accept.Click += (_, _) => dialog.DialogResult = true;
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = $"找到 {groups.Count} 个资源组", FontSize = 19, FontWeight = FontWeights.SemiBold });
        header.Children.Add(all);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(cancel);
        footer.Children.Add(accept);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(17),
            Children = { header, footer, new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } }
        };
        return dialog.ShowDialog() == true
            ? choices.Where(pair => pair.Check.IsChecked == true).Select(pair => pair.Group).ToList() : null;
    }

    private void PickCover()
    {
        if (busy || library == null) return;
        var items = Selected();
        if (items.Length != 1 || items[0].File != null) return;
        try
        {
            var picker = new OpenFileDialog { Title = "选择特效静态封面", Filter = $"贴图|{TextureTypes}" };
            if (picker.ShowDialog(this) != true) return;
            var image = Artwork.Load(picker.FileName, 520) ?? throw new IOException("无法读取这张图片。");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var png = new MemoryStream();
            encoder.Save(png);
            library.SetCover(items[0], png.ToArray());
            Refresh(items[0].Key);
            SetStatus("已保存静态封面。");
        }
        catch (Exception error) { SetStatus(error.Message); }
    }
}

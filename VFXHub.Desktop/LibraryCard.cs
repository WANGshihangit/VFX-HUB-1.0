using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VFXHub.Desktop;

public partial class MainWindow
{
    private const string CardFormat = "VFXHub.ResourceKey";

    private sealed class LibraryCard : ListBoxItem
    {
        private readonly MainWindow owner;
        private readonly Border panel;
        private readonly Image image;
        private readonly TextBlock placeholder;
        private Point? start;

        internal LibraryCard(MainWindow owner, LibraryItem item)
        {
            this.owner = owner;
            Item = item;
            Width = 153;
            Margin = new Thickness(1);
            Padding = new Thickness(2);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            panel = new Border
            {
                Background = Brush("#282E33"), BorderBrush = Brush("#3A474B"), BorderThickness = new Thickness(1),
                Padding = new Thickness(7), CornerRadius = new CornerRadius(9)
            };
            var thumb = new Grid { Height = 83, Background = Brush("#192025") };
            image = new Image { Stretch = Stretch.Uniform };
            placeholder = new TextBlock
            {
                Text = item.Kind, Foreground = Brush("#A4B6BB"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            thumb.Children.Add(placeholder);
            thumb.Children.Add(image);
            panel.Child = new StackPanel
            {
                Children =
                {
                    thumb,
                    new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,6,0,0) },
                    new TextBlock { Text = item.Source, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Foreground = Brush("#AAB7BE"), Margin = new Thickness(0,4,0,0) }
                }
            };
            Content = panel;
            if(item.File==null){
                MouseEnter+=(_,_)=>owner.HoverMovie(this,image);
                MouseLeave+=(_,_)=>owner.EndHover(this);
                Unloaded+=(_,_)=>owner.EndHover(this);
            }
            ToolTip = item.Name;
            AllowDrop = true;
            PreviewMouseLeftButtonDown += (_, args) => start = owner.CanReorder ? args.GetPosition(this) : null;
            PreviewMouseLeftButtonUp += (_, _) => start = null;
            PreviewMouseMove += BeginDrag;
            DragOver += DragOverCard;
            DragLeave += (_, _) => panel.BorderBrush = Brush("#3A474B");
            Drop += DropOnCard;
        }

        internal LibraryItem Item { get; }

        private void BeginDrag(object sender, MouseEventArgs args)
        {
            if (start is not { } origin || args.LeftButton != MouseButtonState.Pressed ||
                (args.GetPosition(this) - origin).Length < 7) return;
            start = null;
            DragDrop.DoDragDrop(this, new DataObject(CardFormat, Item.Key), DragDropEffects.Move);
        }

        private void DragOverCard(object sender, DragEventArgs args)
        {
            if (args.Data.GetData(CardFormat) is not string key) return;
            var allowed = owner.CanReorder && key != Item.Key;
            panel.BorderBrush = Brush(allowed ? "#ADE9D5" : "#3A474B");
            args.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        }

        private void DropOnCard(object sender, DragEventArgs args)
        {
            panel.BorderBrush = Brush("#3A474B");
            if (args.Data.GetData(CardFormat) is not string key) return;
            args.Handled = true;
            var item = owner.visible.FirstOrDefault(candidate => candidate.Key == key);
            if (item != null) owner.Reorder(item, Item, args.GetPosition(this).X > ActualWidth / 2);
        }

        internal void SetPreview(BitmapSource bitmap)
        {
            image.Source = bitmap;
            placeholder.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color);
}

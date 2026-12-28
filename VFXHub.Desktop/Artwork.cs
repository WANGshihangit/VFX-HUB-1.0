using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VFXHub.Desktop;

internal static class Artwork
{
    public static BitmapSource Load(string path, int width)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (Path.GetExtension(path).Equals(".tga", StringComparison.OrdinalIgnoreCase))
                return new FileInfo(path).Length > 70L * 1024 * 1024 ? null : LoadTga(File.ReadAllBytes(path), width);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return Decode(stream, width);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
            or NotSupportedException or UnauthorizedAccessException or FormatException) { return null; }
    }

    public static BitmapSource Load(byte[] bytes, int width)
    {
        if (bytes is not { Length: > 0 }) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            return Decode(stream, width);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
            or NotSupportedException or FormatException) { return null; }
    }

    private static BitmapSource Decode(Stream stream, int width)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    internal static BitmapSource LoadTga(byte[] bytes, int width)
    {
        var pixels = TgaDecoder.Read(bytes, out var nativeWidth, out var nativeHeight);
        if (pixels == null) return null;
        var w = Math.Min(width, nativeWidth);
        var h = Math.Max(1, nativeHeight * w / nativeWidth);
        var buffer = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var sourceRow = (nativeHeight - 1 - y * nativeHeight / h) * nativeWidth;
            for (var x = 0; x < w; x++)
            {
                var pixel = pixels[sourceRow + x * nativeWidth / w];
                var p = (y * w + x) * 4;
                buffer[p] = pixel.B;
                buffer[p + 1] = pixel.G;
                buffer[p + 2] = pixel.R;
                buffer[p + 3] = pixel.A;
            }
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buffer, w * 4);
        image.Freeze();
        return image;
    }
}

using System.IO;
namespace VFXHub.Desktop;

internal sealed record IncomingAsset(string Path, string LocalPath, UnityPackageEntry Entry = null);
internal sealed record IncomingGroup(string Name, string Source, string Root, IReadOnlyList<IncomingAsset> Assets, byte[] Cover)
{
    public bool IsTextures => Assets.All(file => IncomingAssets.IsTexture(file.Path));
}

internal static class IncomingAssets
{
    private static readonly HashSet<string> TextureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".tga", ".psd", ".tif", ".tiff", ".exr", ".hdr", ".bmp", ".gif"
    };

    public static bool IsTexture(string path) => TextureExtensions.Contains(Path.GetExtension(path));

    public static List<IncomingGroup> Read(string path, long maxExpandedBytes = 768L * 1024 * 1024)
    {
        if (Directory.Exists(path)) return ReadTextureFolder(path);
        if (File.Exists(path) && IsTexture(path))
            return new() { TextureGroup(Path.GetFileNameWithoutExtension(path), new[] { LooseTexture(path, Path.GetFileName(path)) }) };
        if (!File.Exists(path) || !path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择 .unitypackage、贴图或贴图文件夹。");

        var assets = UnityPackageReader.Read(path, maxExpandedBytes)
            .Where(asset => !asset.isDirectory && asset.path.StartsWith("Assets/", StringComparison.Ordinal))
            .ToList();
        if (assets.Count == 0) throw new IOException("包中没有可入库的 Assets 资源。");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            CheckAssetPath(asset.path);
            if (!paths.Add(asset.path)) throw new IOException($"包内含有重复路径：{asset.path}");
        }
        return PackageGrouping.SplitGroups(Path.GetFileNameWithoutExtension(path), assets).Select(group =>
            new IncomingGroup(group.name, Path.GetFileName(path), group.root?.path ?? "",
                group.files.Select(file => new IncomingAsset(file.path, null, file)).ToList(),
                group.root?.preview)).ToList();
    }

    private static List<IncomingGroup> ReadTextureFolder(string folder)
    {
        var name = new DirectoryInfo(folder).Name;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MaxRecursionDepth = 32
        };
        var files = Directory.EnumerateFiles(folder, "*", options)
            .Where(IsTexture).OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(path => LooseTexture(path, name + "/" + Path.GetRelativePath(folder, path).Replace('\\', '/')))
            .ToList();
        if (files.Count == 0) throw new IOException("文件夹内没有受支持的贴图。");
        return new() { TextureGroup(name, files) };
    }

    private static IncomingGroup TextureGroup(string name, IReadOnlyList<IncomingAsset> files) =>
        new(name, name, "", files, null);

    private static IncomingAsset LooseTexture(string path, string relative)
    {
        relative = "Assets/VFXHubTextures/" + relative;
        CheckAssetPath(relative);
        return new(relative, path);
    }

    public static void CheckAssetPath(string path)
    {
        if (!path.StartsWith("Assets/", StringComparison.Ordinal) ||
            path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            throw new IOException($"无效的 Unity 资源路径：{path}");

        foreach (var part in path.Split('/'))
        {
            var device = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                device is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) &&
                 "123456789¹²³".Contains(device[3])))
                throw new IOException($"无效的 Unity 资源路径：{path}");
        }
    }
}

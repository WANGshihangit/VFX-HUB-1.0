using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace VFXHub.Desktop;

internal sealed record LibraryItem(EntryManifest Entry, EntryFileRecord File)
{
    public string Key => File == null ? Entry.id : Entry.id + "/" + File.relPath;
    public string Name => File == null ? Entry.name : string.IsNullOrEmpty(File.displayName) ? Path.GetFileName(File.relPath) : File.displayName;
    public string Category => (File == null ? Entry.category : File.category) is { Length: > 0 } category
        ? category : "uncategorized";
    public string Source => string.IsNullOrEmpty(Entry.sourcePackage) ? "既有资源库" : Entry.sourcePackage;
    public string Kind => File != null ? "贴图" : Entry.rootAssets.Count > 0 ? "特效" : "资源组";
}

internal sealed class DesktopLibrary
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };
    private readonly string entries;
    private readonly string index;
    private readonly string order;

    public string Root { get; }

    public DesktopLibrary(string root)
    {
        Root = Path.GetFullPath(root);
        entries = Path.Combine(Root, "entries");
        index = Path.Combine(Root, "index.json");
        order = Path.Combine(Root, "desktop-order.json");
    }

    internal static string DefaultRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "VFXLibrary");
            if (Directory.Exists(candidate)) return candidate;
        }
        return "";
    }

    private static T Read<T>(string path) where T : new() =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(LibraryFiles.ReadText(path), Json) ?? new T() : new T();

    private static void Write<T>(string path, T value) => LibraryFiles.WriteText(path, JsonSerializer.Serialize(value, Json));

    private string ManifestPath(string id) => Path.Combine(entries, id, "manifest.json");

    public string AssetPath(LibraryItem item)
    {
        try
        {
            if (item.File != null) return SafeFilePath(Path.Combine(entries, item.Entry.id), item.File.relPath);
            var recorded=ClipInfo.Read(Root,item.Entry)?.Cover;
            if(recorded!=null)return recorded;
            var cover = item.Entry.thumbnail;
            return string.IsNullOrEmpty(cover) || Path.GetFileName(cover) != cover
                ? null : Path.Combine(entries, item.Entry.id, cover);
        }
        catch (IOException) { return null; }
    }

    public string TexturePreviewPath(LibraryItem item)
    {
        if(item.File!=null&&!string.IsNullOrEmpty(item.Entry.archivePath))
            return DirectPackage.Thumbnail(Root,item.Entry,item.File);
        var name = item.File?.previewFile;
        return string.IsNullOrEmpty(name) || Path.GetFileName(name) != name
            ? null : Path.Combine(entries, item.Entry.id, "previews", name);
    }

    private static string SafeFilePath(string entryFolder, string relative)
    {
        IncomingAssets.CheckAssetPath(relative);
        return Path.Combine(entryFolder, "files", relative.Replace('/', Path.DirectorySeparatorChar));
    }

    public (List<EntryManifest> Entries, LibraryIndex Index, Dictionary<string, List<string>> Order) Load()
    {
        using var libraryLock = LibraryFiles.Lock(Root);
        var manifests = Directory.Exists(entries) ? Directory.EnumerateDirectories(entries)
            .Select(folder => Path.Combine(folder, "manifest.json"))
            .Where(File.Exists).Select(Read<EntryManifest>).Where(manifest => !string.IsNullOrEmpty(manifest.id)).ToList()
            : new List<EntryManifest>();
        return (manifests, Read<LibraryIndex>(index), Read<Dictionary<string, List<string>>>(order));
    }

    public void Import(IReadOnlyList<IncomingGroup> groups)
    {
        if (groups.Count == 0) return;
        Directory.CreateDirectory(Root);
        var staging = Path.Combine(Root, ".desktop-staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var manifests = new List<EntryManifest>();
        try
        {
            foreach (var group in groups) manifests.Add(Stage(group, staging));
            using var libraryLock = LibraryFiles.Lock(Root);
            Directory.CreateDirectory(entries);
            var catalog = Read<LibraryIndex>(index);
            var published = new List<string>();
            try
            {
                foreach (var manifest in manifests)
                {
                    var destination = Path.Combine(entries, manifest.id);
                    Directory.Move(Path.Combine(staging, manifest.id), destination);
                    published.Add(destination);
                    catalog.entries.Add(new IndexEntry
                    {
                        id = manifest.id, folder = manifest.id, name = manifest.name, category = manifest.category,
                        addedAt = manifest.savedAt, updatedAt = manifest.savedAt
                    });
                }
                Write(index, catalog);
            }
            catch
            {
                foreach (var destination in published)
                    Directory.Move(destination, Path.Combine(staging, Path.GetFileName(destination)));
                throw;
            }
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }

    private static EntryManifest Stage(IncomingGroup group, string staging)
    {
        var manifest = new EntryManifest
        {
            id = Guid.NewGuid().ToString("N"),
            name = group.Name,
            sourcePackage = group.Source,
            savedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrEmpty(group.Root)) manifest.rootAssets.Add(group.Root);
        var folder = Path.Combine(staging, manifest.id);
        Directory.CreateDirectory(folder);
        foreach (var file in group.Assets)
        {
            var destination = SafeFilePath(folder, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var loose = file.LocalPath != null;
            if (loose) File.Copy(file.LocalPath, destination);
            else File.WriteAllBytes(destination, file.Entry.asset);

            var meta = loose ? File.Exists(file.LocalPath + ".meta") ? File.ReadAllBytes(file.LocalPath + ".meta") : null
                : file.Entry.meta;
            var guid = PackageGrouping.GuidOf(new UnityPackageEntry { meta = meta });
            if (string.IsNullOrEmpty(guid))
            {
                if (meta != null) throw new IOException($"资源的 .meta 没有有效的 GUID：{file.Path}");
                guid = Guid.NewGuid().ToString("N");
                meta = Encoding.UTF8.GetBytes($"fileFormatVersion: 2\nguid: {guid}\n");
            }
            File.WriteAllBytes(destination + ".meta", meta);
            var record = new EntryFileRecord
            {
                relPath = file.Path, guid = guid, assetType = Path.GetExtension(file.Path).TrimStart('.').ToLowerInvariant()
            };
            if (IncomingAssets.IsTexture(file.Path) && file.Entry?.preview is { Length: > 0 } preview)
            {
                var previews = Path.Combine(folder, "previews");
                Directory.CreateDirectory(previews);
                record.previewFile = manifest.files.Count.ToString(CultureInfo.InvariantCulture) + ".png";
                File.WriteAllBytes(Path.Combine(previews, record.previewFile), preview);
            }
            manifest.files.Add(record);
        }
        if (group.Cover is { Length: > 0 }) SaveThumbnail(manifest, folder, group.Cover);
        manifest.pipeline = PipelineDetector.DetectOffline(manifest, folder);
        Write(Path.Combine(folder, "manifest.json"), manifest);
        return manifest;
    }

    public void SetCover(LibraryItem item, byte[] png)
    {
        using var libraryLock = LibraryFiles.Lock(Root);
        var path = ManifestPath(item.Entry.id);
        if (!File.Exists(path)) throw new IOException("找不到条目，请先刷新资源库。");
        var manifest = Read<EntryManifest>(path);
        var folder = Path.GetDirectoryName(path)!;
        SaveThumbnail(manifest, folder, png, "desktop-cover.png");
        Write(path, manifest);
    }

    private static void SaveThumbnail(EntryManifest manifest, string folder, byte[] png, string name = "thumb.png")
    {
        File.WriteAllBytes(Path.Combine(folder, name), png);
        manifest.thumbnail = name;
    }

    public void Organize(IReadOnlyList<LibraryItem> items, string category, string name)
    {
        using var libraryLock = LibraryFiles.Lock(Root);
        var catalog = Read<LibraryIndex>(index);
        foreach (var selection in items.GroupBy(item => item.Entry.id))
        {
            var path = ManifestPath(selection.Key);
            if (!File.Exists(path)) throw new IOException("找不到条目，请先刷新资源库。");
            var manifest = Read<EntryManifest>(path);
            foreach (var item in selection)
            {
                if (item.File == null)
                {
                    if (!string.IsNullOrWhiteSpace(name)) manifest.name = name.Trim();
                    if (category != null) manifest.category = category;
                }
                else
                {
                    var record = manifest.files.Find(file => file.relPath == item.File.relPath);
                    if (record == null) throw new IOException("找不到贴图，请先刷新资源库。");
                    if (category != null) record.category = category;
                    if (!string.IsNullOrWhiteSpace(name)) record.displayName = name.Trim();
                }
            }
            Write(path, manifest);
            var row = catalog.entries.Find(entry => entry.id == selection.Key);
            if (row == null) continue;
            row.name = manifest.name;
            row.category = manifest.category;
            row.updatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrEmpty(category) && category != "uncategorized")
        {
            var categories = items[0].File == null ? catalog.categories : catalog.textureCategories;
            if (!categories.Contains(category)) categories.Add(category);
        }
        Write(index, catalog);
    }

    public void SaveOrder(string scope, IReadOnlyList<LibraryItem> items)
    {
        using var libraryLock = LibraryFiles.Lock(Root);
        Directory.CreateDirectory(Root);
        var ranks = Read<Dictionary<string, List<string>>>(order);
        ranks[scope] = items.Select(item => item.Key).ToList();
        Write(order, ranks);
    }
}

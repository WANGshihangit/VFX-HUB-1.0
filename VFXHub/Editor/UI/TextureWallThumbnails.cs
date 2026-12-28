using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace VFXHub
{
    // The editor thread owns Unity textures. Workers read files and decode TGA bytes.
    internal sealed class TextureWallThumbnails
    {
        private const int Edge = 128;
        private const int Capacity = 192;
        private const int CacheVersion = 1;

        internal sealed class Preview
        {
            internal Texture2D Texture;
            internal int Width;
            internal int Height;
            internal long LastUse;
        }

        private sealed class Input
        {
            internal string CachePath;
            internal long Length;
            internal long Modified;
            internal bool Cached;
            internal bool Raw;
            internal int Width;
            internal int Height;
            internal byte[] Bytes;
        }

        private readonly Dictionary<string, Preview> previews = new Dictionary<string, Preview>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> requested = new List<string>();
        private readonly HashSet<string> onScreen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Task<Input> read;
        private string reading;
        private long activity;

        internal void BeginFrame()
        {
            requested.Clear();
            onScreen.Clear();
        }

        internal Preview Get(string path)
        {
            bool newlyVisible = onScreen.Add(path);
            if (previews.TryGetValue(path, out var preview))
            {
                preview.LastUse = ++activity;
                return preview;
            }
            var extension = Path.GetExtension(path.Substring(path.LastIndexOf('|')+1)).ToLowerInvariant();
            if ((extension == ".png" || extension == ".jpg" || extension == ".jpeg" || extension == ".tga") && newlyVisible)
                requested.Add(path);
            return null;
        }

        internal bool Tick(string libraryRoot)
        {
            var changed = false;
            if (read != null)
            {
                if (!read.IsCompleted) return false;
                var path = reading;
                var input = read.Status == TaskStatus.RanToCompletion ? read.Result : null;
                read = null;
                if (onScreen.Contains(path))
                {
                    var preview = Decode(input);
                    if (preview.Texture == null && input != null && input.Cached)
                    {
                        read = Task.Run(() => Read(path, libraryRoot, false));
                        return false;
                    }
                    preview.LastUse = ++activity;
                    previews[path] = preview;
                    Trim();
                    changed = true;
                }
            }

            foreach (var path in requested)
            {
                if (previews.ContainsKey(path)) continue;
                var next = path;
                reading = next;
                read = Task.Run(() => Read(next, libraryRoot, true));
                break;
            }
            return changed;
        }

        internal void Clear()
        {
            BeginFrame();
            read = null;
            reading = null;
            foreach (var preview in previews.Values)
                if (preview.Texture != null) UnityEngine.Object.DestroyImmediate(preview.Texture);
            previews.Clear();
        }

        private void Trim()
        {
            if (previews.Count <= Capacity) return;
            string oldest = null;
            long lastUse = long.MaxValue;
            foreach (var entry in previews)
                if (!onScreen.Contains(entry.Key) && entry.Value.LastUse < lastUse)
                {
                    oldest = entry.Key;
                    lastUse = entry.Value.LastUse;
                }
            if (oldest == null) return;
            var texture = previews[oldest].Texture;
            if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            previews.Remove(oldest);
        }

        private static Input Read(string path, string libraryRoot, bool useCache)
        {
            try
            {
                var archive=path.IndexOf('|')>=0;
                var file = new FileInfo(archive?path.Split('|')[0]:path);
                if (!file.Exists) return null;

                string hash;
                using (var sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path))).Replace("-", "");
                var result = new Input
                {
                    CachePath = Path.Combine(libraryRoot, ".texture-thumbnails", hash + ".preview"),
                    Length = file.Length,
                    Modified = file.LastWriteTimeUtc.Ticks
                };
                if (useCache && ReadCached(result)) return result;

                result.Bytes = archive?DirectTexture.Read(path):File.ReadAllBytes(path);
                if (!string.Equals(Path.GetExtension(path.Substring(path.LastIndexOf('|')+1)), ".tga", StringComparison.OrdinalIgnoreCase)) return result;
                var pixels = TgaDecoder.Read(result.Bytes, out result.Width, out result.Height);
                if (pixels == null) return null;

                var size = ThumbnailSize(result.Width, result.Height);
                result.Bytes = new byte[size.x * size.y * 4];
                for (var y = 0; y < size.y; y++)
                {
                    var row = y * result.Height / size.y * result.Width;
                    for (var x = 0; x < size.x; x++)
                    {
                        var pixel = pixels[row + x * result.Width / size.x];
                        int offset = (y * size.x + x) * 4;
                        result.Bytes[offset] = pixel.R;
                        result.Bytes[offset + 1] = pixel.G;
                        result.Bytes[offset + 2] = pixel.B;
                        result.Bytes[offset + 3] = pixel.A;
                    }
                }
                result.Raw = true;
                return result;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static bool ReadCached(Input input)
        {
            try
            {
                using var stream = File.OpenRead(input.CachePath);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != CacheVersion || reader.ReadInt64() != input.Length || reader.ReadInt64() != input.Modified)
                    return false;
                var width = reader.ReadInt32();
                var height = reader.ReadInt32();
                var remaining = stream.Length - stream.Position;
                if (width <= 0 || height <= 0 || remaining <= 0 || remaining > Edge * Edge * 5) return false;
                input.Bytes = reader.ReadBytes((int)remaining);
                input.Width = width;
                input.Height = height;
                input.Cached = true;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void SaveCached(Input input, byte[] png)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(input.CachePath));
                using var buffer = new MemoryStream();
                using (var writer = new BinaryWriter(buffer, Encoding.UTF8, true))
                {
                    writer.Write(CacheVersion);
                    writer.Write(input.Length);
                    writer.Write(input.Modified);
                    writer.Write(input.Width);
                    writer.Write(input.Height);
                    writer.Write(png);
                }

                var temp = input.CachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, buffer.ToArray());
                    if (File.Exists(input.CachePath)) File.Replace(temp, input.CachePath, null);
                    else File.Move(temp, input.CachePath);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static Preview Decode(Input input)
        {
            var preview = new Preview();
            if (input == null) return preview;
            Texture2D original = null;
            Texture2D small = null;
            try
            {
                if (input.Raw)
                {
                    var size = ThumbnailSize(input.Width, input.Height);
                    small = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
                    small.LoadRawTextureData(input.Bytes);
                }
                else
                {
                    original = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(original, input.Bytes, true)) return preview;
                    if (input.Cached)
                    {
                        if (original.width > Edge || original.height > Edge) return preview;
                        preview.Texture = original;
                        original = null;
                    }
                    else
                    {
                        input.Width = original.width;
                        input.Height = original.height;
                        small = Scale(original, ThumbnailSize(input.Width, input.Height));
                    }
                }
                if (small != null)
                {
                    var png = ImageConversion.EncodeToPNG(small);
                    small.Apply(false, true);
                    preview.Texture = small;
                    small = null;
                    if (png != null) _ = Task.Run(() => SaveCached(input, png));
                }
                preview.Width = input.Width;
                preview.Height = input.Height;
                return preview;
            }
            catch (Exception) { return preview; }
            finally
            {
                if (original != null) UnityEngine.Object.DestroyImmediate(original);
                if (small != null) UnityEngine.Object.DestroyImmediate(small);
            }
        }

        private static Vector2Int ThumbnailSize(int width, int height)
        {
            double scale = Math.Min(1.0, (double)Edge / Math.Max(width, height));
            return new Vector2Int(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        }

        private static Texture2D Scale(Texture2D original, Vector2Int size)
        {
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.ARGB32);
            Texture2D small = null;
            try
            {
                Graphics.Blit(original, target);
                RenderTexture.active = target;
                small = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
                small.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0, false);
                return small;
            }
            catch
            {
                if (small != null) UnityEngine.Object.DestroyImmediate(small);
                throw;
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}

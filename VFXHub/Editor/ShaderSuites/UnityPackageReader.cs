using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VFXHub
{
    public class UnityPackageEntry
    {
        public string path;
        public bool isDirectory;
        public byte[] asset;
        public byte[] meta;
        public byte[] preview;
    }

    // Supports both standard "PACKAGE HEADER" unitypackages and bare gzip+tar variants
    // (GUID folders containing asset / asset.meta / pathname files).
    public static class UnityPackageReader
    {
        public static List<UnityPackageEntry> Read(string packagePath, long maxExpandedBytes = long.MaxValue)
        {
            byte[] head = new byte[14];
            using (var fs = File.OpenRead(packagePath))
                fs.Read(head, 0, 14);
            if (Encoding.ASCII.GetString(head) == "PACKAGE HEADER")
                return ReadStandard(packagePath, maxExpandedBytes);
            return ReadGzipTar(packagePath, maxExpandedBytes);
        }

        private static List<UnityPackageEntry> GroupAndBuild(Dictionary<string, Dictionary<string, byte[]>> byGuid)
        {
            var result = new List<UnityPackageEntry>();
            foreach (var pair in byGuid)
            {
                if (!pair.Value.TryGetValue("pathname", out var pathnameBytes)) continue;
                var path = Encoding.UTF8.GetString(pathnameBytes).Split('\n')[0].Trim();
                if (string.IsNullOrEmpty(path)) continue;
                var entry = new UnityPackageEntry
                {
                    path = path,
                    asset = pair.Value.TryGetValue("asset", out var asset) ? asset : null,
                    meta = pair.Value.TryGetValue("asset.meta", out var meta) ? meta : null,
                    preview = pair.Value.TryGetValue("preview.png", out var preview) ? preview : null
                };
                entry.isDirectory = entry.asset == null;
                result.Add(entry);
            }
            return result;
        }

        private static List<UnityPackageEntry> ReadGzipTar(string packagePath, long remaining)
        {
            var byGuid = new Dictionary<string, Dictionary<string, byte[]>>();
            using (var file = File.OpenRead(packagePath))
            using (var tar = new GZipStream(file, CompressionMode.Decompress))
            {
                var header = new byte[512];
                var skipBuffer = new byte[8192];
                string pendingLongName = null;
                while (true)
                {
                    int first = tar.ReadByte();
                    if (first <= 0) break;
                    header[0] = (byte)first;
                    ReadFully(tar, header, 1, header.Length - 1);
                    var name = ReadString(header, 0, 100);
                    long size = 0;
                    foreach (var c in ReadString(header, 124, 12).Trim())
                    {
                        if (c < '0' || c > '7') throw new InvalidDataException("无效的 TAR 文件大小。");
                        size = checked(size * 8 + (c - '0'));
                    }

                    var paddedSize = checked((size + 511) / 512 * 512);
                    Charge(ref remaining, checked(paddedSize + header.Length));
                    var rawType = header[156];
                    var type = rawType == 0 ? '0' : (char)rawType;
                    if (type == 'L')
                    {
                        if (size > 65536) throw new InvalidDataException("包内文件路径过长。");
                        var data = ReadBytes(tar, (int)size);
                        pendingLongName = Encoding.UTF8.GetString(data).TrimEnd('\0');
                        Skip(tar, skipBuffer, paddedSize - size);
                        continue;
                    }

                    if (pendingLongName != null)
                    {
                        name = pendingLongName;
                        pendingLongName = null;
                    }
                    var slash = name.IndexOf('/');
                    if (type != '0' || slash <= 0)
                    {
                        Skip(tar, skipBuffer, paddedSize);
                        continue;
                    }

                    var guid = name.Substring(0, slash);
                    var filename = name.Substring(slash + 1).TrimEnd('/');
                    if (!IsPackageMember(filename))
                    {
                        Skip(tar, skipBuffer, paddedSize);
                        continue;
                    }
                    if (size > int.MaxValue) throw new InvalidDataException("包内单个资源过大。");
                    if (!byGuid.TryGetValue(guid, out var files))
                    {
                        files = new Dictionary<string, byte[]>();
                        byGuid[guid] = files;
                    }
                    files[filename] = ReadBytes(tar, (int)size);
                    Skip(tar, skipBuffer, paddedSize - size);
                }
            }
            return GroupAndBuild(byGuid);
        }

        private static bool IsPackageMember(string name)
        {
            return name == "pathname" || name == "asset" || name == "asset.meta" || name == "preview.png";
        }

        private static void Skip(Stream stream, byte[] buffer, long length)
        {
            while (length > 0)
            {
                int count = (int)Math.Min(buffer.Length, length);
                ReadFully(stream, buffer, 0, count);
                length -= count;
            }
        }

        private static void Charge(ref long remaining, long count)
        {
            if (count < 0 || count > remaining) throw new InvalidDataException("资源包超过解压大小限制。");
            remaining -= count;
        }

        private static List<UnityPackageEntry> ReadStandard(string packagePath, long remaining)
        {
            var byGuid = new Dictionary<string, Dictionary<string, byte[]>>();
            using (var fs = File.OpenRead(packagePath))
            {
                fs.Position = 14;
                fs.Position += 20; // version string
                var count = ReadInt32(fs);
                if (count < 0 || count > fs.Length / 24) throw new InvalidDataException("无效的资源包条目数。");
                for (int i = 0; i < count; i++)
                {
                    ReadInt32(fs); // total block size
                    ReadStringField(fs); // type
                    var guid = ReadStringField(fs); // path field = guid folder name
                    ReadStringField(fs); // hash
                    ReadInt32(fs); // flags
                    ReadStringField(fs); // revision
                    var fileCount = ReadInt32(fs);
                    if (fileCount < 0 || fileCount > (fs.Length - fs.Position) / 12)
                        throw new InvalidDataException("无效的资源包文件数。");
                    for (int j = 0; j < fileCount; j++)
                    {
                        var fileName = ReadStringField(fs);
                        ReadInt32(fs); // uncompressed length
                        var compressedLength = ReadInt32(fs);
                        if (compressedLength < 0 || compressedLength > fs.Length - fs.Position)
                            throw new InvalidDataException("无效的压缩资源长度。");
                        if (!IsPackageMember(fileName))
                        {
                            fs.Position += compressedLength;
                            continue;
                        }
                        var compressed = ReadBytes(fs, compressedLength);
                        if (!byGuid.TryGetValue(guid, out var files))
                        {
                            files = new Dictionary<string, byte[]>();
                            byGuid[guid] = files;
                        }
                        files[fileName] = Gunzip(compressed, ref remaining);
                    }
                }
            }
            return GroupAndBuild(byGuid);
        }

        private static byte[] Gunzip(byte[] compressed, ref long remaining)
        {
            using (var input = new MemoryStream(compressed))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[81920];
                int count;
                while ((count = gzip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Charge(ref remaining, count);
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }

        private static int ReadInt32(Stream stream)
        {
            var buffer = ReadBytes(stream, 4);
            return BitConverter.ToInt32(buffer, 0);
        }

        private static string ReadStringField(Stream stream)
        {
            var length = ReadInt32(stream);
            if (length < 0 || length > 65536 || length > stream.Length - stream.Position)
                throw new InvalidDataException("无效的资源包字段长度。");
            var buffer = ReadBytes(stream, length);
            return Encoding.UTF8.GetString(buffer);
        }

        private static byte[] ReadBytes(Stream stream, int length)
        {
            var result = new byte[length];
            ReadFully(stream, result, 0, length);
            return result;
        }

        private static void ReadFully(Stream stream, byte[] buffer, int offset, int length)
        {
            while (length > 0)
            {
                var count = stream.Read(buffer, offset, length);
                if (count == 0) throw new EndOfStreamException("资源包文件意外结束。");
                offset += count;
                length -= count;
            }
        }

        private static string ReadString(byte[] data, int offset, int length)
        {
            int end = offset;
            while (end < offset + length && data[end] != 0) end++;
            return Encoding.UTF8.GetString(data, offset, end - offset);
        }
    }
}

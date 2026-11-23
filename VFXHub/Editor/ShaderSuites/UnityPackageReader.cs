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
    }

    // Supports both standard "PACKAGE HEADER" unitypackages and bare gzip+tar variants
    // (GUID folders containing asset / asset.meta / pathname files).
    public static class UnityPackageReader
    {
        public static List<UnityPackageEntry> Read(string packagePath)
        {
            byte[] head = new byte[14];
            using (var fs = File.OpenRead(packagePath))
                fs.Read(head, 0, 14);
            if (Encoding.ASCII.GetString(head) == "PACKAGE HEADER")
                return ReadStandard(packagePath);
            return ReadGzipTar(packagePath);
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
                    meta = pair.Value.TryGetValue("asset.meta", out var meta) ? meta : null
                };
                entry.isDirectory = entry.asset == null;
                result.Add(entry);
            }
            return result;
        }

        private static List<UnityPackageEntry> ReadGzipTar(string packagePath)
        {
            byte[] tar;
            using (var fs = File.OpenRead(packagePath))
            using (var gzip = new GZipStream(fs, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                gzip.CopyTo(outMs);
                tar = outMs.ToArray();
            }

            var byGuid = new Dictionary<string, Dictionary<string, byte[]>>();
            int pos = 0;
            string pendingLongName = null;
            while (pos + 512 <= tar.Length)
            {
                var header = new byte[512];
                Array.Copy(tar, pos, header, 0, 512);
                pos += 512;
                if (header[0] == 0) break;

                var name = ReadString(header, 0, 100);
                var sizeOct = ReadString(header, 124, 12);
                long size = 0;
                foreach (var c in sizeOct.Trim())
                    if (c >= '0' && c <= '7') size = size * 8 + (c - '0');
                byte rawType = header[156];
                char typeFlag = rawType == 0 ? '0' : (char)rawType;

                byte[] data = null;
                if (size > 0)
                {
                    data = new byte[size];
                    Array.Copy(tar, pos, data, 0, size);
                    pos += (int)((size + 511) / 512 * 512);
                }

                if (typeFlag == 'L')
                {
                    pendingLongName = Encoding.UTF8.GetString(data).TrimEnd('\0');
                    continue;
                }
                if (pendingLongName != null)
                {
                    name = pendingLongName;
                    pendingLongName = null;
                }
                if (typeFlag == '5' || typeFlag == 'd') continue;
                if (typeFlag != '0' && typeFlag != '\0') continue;

                var slash = name.IndexOf('/');
                if (slash <= 0) continue;
                var guid = name.Substring(0, slash);
                var fileName = name.Substring(slash + 1).TrimEnd('/');
                if (fileName.Length == 0) continue;
                if (!byGuid.TryGetValue(guid, out var files))
                {
                    files = new Dictionary<string, byte[]>();
                    byGuid[guid] = files;
                }
                files[fileName] = data ?? new byte[0];
            }
            return GroupAndBuild(byGuid);
        }

        private static List<UnityPackageEntry> ReadStandard(string packagePath)
        {
            var byGuid = new Dictionary<string, Dictionary<string, byte[]>>();
            using (var fs = File.OpenRead(packagePath))
            {
                fs.Position = 14;
                fs.Position += 20; // version string
                var count = ReadInt32(fs);
                for (int i = 0; i < count; i++)
                {
                    ReadInt32(fs); // total block size
                    ReadStringField(fs); // type
                    var guid = ReadStringField(fs); // path field = guid folder name
                    ReadStringField(fs); // hash
                    ReadInt32(fs); // flags
                    ReadStringField(fs); // revision
                    var fileCount = ReadInt32(fs);
                    for (int j = 0; j < fileCount; j++)
                    {
                        var fileName = ReadStringField(fs);
                        ReadInt32(fs); // uncompressed length
                        var compressedLength = ReadInt32(fs);
                        var compressed = new byte[compressedLength];
                        fs.Read(compressed, 0, compressedLength);
                        if (!byGuid.TryGetValue(guid, out var files))
                        {
                            files = new Dictionary<string, byte[]>();
                            byGuid[guid] = files;
                        }
                        files[fileName] = Gunzip(compressed);
                    }
                }
            }
            return GroupAndBuild(byGuid);
        }

        private static byte[] Gunzip(byte[] compressed)
        {
            using (var input = new MemoryStream(compressed))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gzip.CopyTo(output);
                return output.ToArray();
            }
        }

        private static int ReadInt32(Stream stream)
        {
            var buffer = new byte[4];
            stream.Read(buffer, 0, 4);
            return BitConverter.ToInt32(buffer, 0);
        }

        private static string ReadStringField(Stream stream)
        {
            var length = ReadInt32(stream);
            var buffer = new byte[length];
            stream.Read(buffer, 0, length);
            return Encoding.UTF8.GetString(buffer);
        }

        private static string ReadString(byte[] data, int offset, int length)
        {
            int end = offset;
            while (end < offset + length && data[end] != 0) end++;
            return Encoding.UTF8.GetString(data, offset, end - offset);
        }
    }
}

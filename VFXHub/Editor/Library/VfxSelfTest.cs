using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxSelfTest
    {
        [MenuItem("Window/VFX Hub/自检：库核心")]
        public static void Run()
        {
            var testRoot = Path.Combine(Path.GetTempPath(), "vfxhub_selftest");
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            VfxSettings.LibraryPath = testRoot;
            try
            {
                VfxLibrary.EnsureStructure();
                Assert(File.Exists(VfxLibrary.IndexPath), "index.json created");

                var entry = VfxLibrary.CreateEntry("TestFire", "fire");
                Assert(Directory.Exists(VfxLibrary.EntryFolder(entry.id)), "entry folder created");
                Assert(VfxLibrary.ReadManifest(entry.id) != null, "manifest roundtrip");

                var list = VfxLibrary.ListEntries();
                Assert(list.Count == 1 && list[0].name == "TestFire", "ListEntries finds entry");
                Assert(VfxLibrary.ListUnindexedFolders().Count == 0, "no unindexed folders");

                Directory.CreateDirectory(Path.Combine(VfxLibrary.EntriesPath, "stray_folder"));
                Assert(VfxLibrary.ListUnindexedFolders().Count == 1, "external folder detected");

                VfxLibrary.RebuildIndex();
                Assert(VfxLibrary.LoadIndex().entries.Count == 1, "RebuildIndex skips unindexed");

                TestPackageIngest();
                TestPackageSplit();
                TestDeleteFiles();
                TestRootDetection();
                TestTgaDecode();

                Debug.Log("VFXHUB_SELFTEST PASS");
            }
            finally
            {
                EditorPrefs.DeleteKey(VfxSettings.LibraryPathKey);
                if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            }
        }

        private static void TestPackageIngest()
        {
            const string asset = "Assets/Fixture/Texture.png";
            const string guid = "0123456789abcdef0123456789abcdef";
            var incoming = PackageIngestor.IncomingPath;
            var sourceDir = Path.Combine(VfxLibrary.RootPath, "source-fixtures");
            var archive = Path.Combine(incoming, "processed");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archive);

            var original = Path.Combine(sourceDir, "Fixture.unitypackage");
            WriteTestPackage(original, (guid, asset));
            var originalBytes = File.ReadAllBytes(original);
            var legacyArchive = Path.Combine(archive, "Fixture.unitypackage");
            File.Copy(original, legacyArchive);

            var success = StageTestCopy("good", original);
            var manual = Path.Combine(incoming, Path.GetFileName(original));
            File.Copy(original, manual);
            var bad = Path.Combine(sourceDir, "Bad.unitypackage");
            WriteTestPackage(bad, (guid, asset), ("fedcba9876543210fedcba9876543210", "Assets/../Outside.png"));
            var failed = StageTestCopy("bad", bad);

            var unmarked = Path.Combine(incoming, PackageIngestor.StagedFolderName, "unmarked");
            Directory.CreateDirectory(unmarked);
            var unmarkedCopy = Path.Combine(unmarked, Path.GetFileName(original));
            File.Copy(original, unmarkedCopy);

            var startCount = VfxLibrary.LoadIndex().entries.Count;
            var report = PackageIngestor.IngestAll();
            Debug.Log("VFXHUB_SELFTEST ingest report: " + report);
            Assert(report.Contains("已入库") && report.Contains("入库失败"), "successful and failed packages reported");
            var imported = VfxLibrary.ListEntries().Where(e => e.sourcePackage == Path.GetFileName(original)).ToList();
            Assert(imported.Count == 2 && VfxLibrary.LoadIndex().entries.Count == startCount + 2,
                "both successful copies indexed once, failed package not indexed");
            foreach (var entry in imported)
            {
                Assert(entry.files.Count == 1 && entry.files[0].relPath == asset && entry.files[0].guid == guid,
                    "manifest keeps original path and GUID");
                var file = Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", asset);
                Assert(File.Exists(file) && File.Exists(file + ".meta"), "asset and meta published before source cleanup");
            }
            Assert(!File.Exists(success), "marked temporary copy removed");
            Assert(File.Exists(failed) && PackageIngestor.ListIncoming().SequenceEqual(new[] { failed }),
                "failed copy remains queued and completed manual source is no longer pending");
            Assert(new[] { original, manual, legacyArchive, unmarkedCopy }.All(p => File.ReadAllBytes(p).SequenceEqual(originalBytes)),
                "original, manual source, old archive and unmarked source remain unchanged");
            PackageIngestor.IngestAll();
            Assert(VfxLibrary.LoadIndex().entries.Count == startCount + 2 && File.Exists(failed),
                "retry does not duplicate successful entries");

            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                var locked = StageTestCopy("locked", original);
                using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var cleanupReport = PackageIngestor.IngestAll();
                    Assert(cleanupReport.Contains("清理临时文件失败") && File.Exists(locked)
                        && VfxLibrary.LoadIndex().entries.Count == startCount + 3, "cleanup failure retains the marked copy after indexing");
                }
                PackageIngestor.IngestAll();
                Assert(!File.Exists(locked) && VfxLibrary.LoadIndex().entries.Count == startCount + 3,
                    "cleanup retries without importing the same package again");
            }
        }

        private static string StageTestCopy(string job, string original)
        {
            var directory = Path.Combine(PackageIngestor.IncomingPath, PackageIngestor.StagedFolderName, job);
            Directory.CreateDirectory(directory);
            var copy = Path.Combine(directory, Path.GetFileName(original));
            File.Copy(original, copy);
            File.WriteAllText(Path.Combine(directory, PackageIngestor.CopyMarkerName), PackageIngestor.CopyMarkerContent);
            return copy;
        }

        private static void WriteTestPackage(string path, params (string guid, string assetPath)[] files)
        {
            using var stream = File.Create(path);
            using var gzip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Compress);
            foreach (var (guid, assetPath) in files)
            {
                WriteTarMember(gzip, guid + "/asset", "test data");
                WriteTarMember(gzip, guid + "/asset.meta", "fileFormatVersion: 2\nguid: " + guid + "\n");
                WriteTarMember(gzip, guid + "/pathname", assetPath + "\n");
            }
            gzip.Write(new byte[1024], 0, 1024);
        }

        private static void WriteTarMember(Stream tar, string name, string content)
        {
            var body = System.Text.Encoding.UTF8.GetBytes(content);
            var header = new byte[512];
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
            System.Text.Encoding.ASCII.GetBytes("0000644").CopyTo(header, 100);
            System.Text.Encoding.ASCII.GetBytes(Convert.ToString(body.Length, 8).PadLeft(11, '0')).CopyTo(header, 124);
            header[156] = (byte)'0';
            for (var i = 148; i < 156; i++) header[i] = (byte)' ';
            System.Text.Encoding.ASCII.GetBytes(Convert.ToString(header.Sum(b => (int)b), 8).PadLeft(6, '0') + "\0 ").CopyTo(header, 148);
            tar.Write(header, 0, header.Length);
            tar.Write(body, 0, body.Length);
            var padding = new byte[(512 - body.Length % 512) % 512];
            tar.Write(padding, 0, padding.Length);
        }

        private static void TestPackageSplit()
        {
            var root = Path.GetFullPath(Path.Combine(VfxLibrary.PkgRoot, ".."));
            var candidates = new[]
            {
                Path.Combine(root, "water特效.unitypackage"),
                Path.Combine(root, "Triple-A MOBA spells 2 v3.0.unitypackage")
            };
            string pkg = null;
            foreach (var c in candidates)
                if (File.Exists(c)) { pkg = c; break; }
            if (pkg == null)
            {
                Debug.Log("VFXHUB_SELFTEST SKIP: package split (no multi-effect package found)");
                return;
            }

            foreach (var dir in Directory.GetDirectories(VfxLibrary.EntriesPath))
                Directory.Delete(dir, true);

            var incoming = PackageIngestor.IncomingPath;
            Directory.CreateDirectory(incoming);
            File.Copy(pkg, Path.Combine(incoming, Path.GetFileName(pkg)), true);

            var report = PackageIngestor.IngestAll();
            Debug.Log("VFXHUB_SELFTEST split report: " + report);
            Assert(report.Contains("已入库"), "multi-prefab package reports successful import");

            var folders = VfxLibrary.ListEntries().Where(e => e.sourcePackage == Path.GetFileName(pkg))
                .Select(e => e.id).ToList();
            Assert(folders.Count >= 2, $"split produced >=2 entries, got {folders.Count}");
            var withPrefab = 0;
            foreach (var folder in folders)
                if (Directory.GetFiles(Path.Combine(VfxLibrary.EntriesPath, folder), "*.prefab", SearchOption.AllDirectories).Length > 0)
                    withPrefab++;
            Assert(withPrefab >= 2, $"at least 2 entries contain a prefab, got {withPrefab}");
            foreach (var folder in folders)
            {
                var files = Directory.GetFiles(Path.Combine(VfxLibrary.EntriesPath, folder), "*", SearchOption.AllDirectories);
                Assert(files.Length > 0, $"entry {folder} not empty");
                Debug.Log($"VFXHUB_SELFTEST split entry: {folder} ({files.Length} files incl. metas)");
            }
        }

        private static void TestDeleteFiles()
        {
            var entry = VfxLibrary.CreateEntry("DeleteFilesTest", "test");
            var rel = "Assets/TexDir/a.png";
            var disk = Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(disk));
            File.WriteAllText(disk, "fakepng");
            File.WriteAllText(disk + ".meta", "guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
            entry.files.Add(new EntryFileRecord { relPath = rel, guid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", assetType = "png" });
            entry.rootAssets.Add(rel);
            VfxLibrary.WriteManifest(entry);

            VfxLibrary.DeleteFiles(entry.id, new[] { rel });

            var after = VfxLibrary.ReadManifest(entry.id);
            Assert(after.files.Count == 0, "DeleteFiles removes manifest record");
            Assert(after.rootAssets.Count == 0, "DeleteFiles clears rootAssets");
            Assert(!File.Exists(disk), "DeleteFiles deletes file");
            Assert(!File.Exists(disk + ".meta"), "DeleteFiles deletes meta");
            Assert(!Directory.Exists(Path.GetDirectoryName(disk)), "DeleteFiles prunes empty dir");
            Assert(Directory.Exists(Path.Combine(VfxLibrary.EntryFolder(entry.id), "files")), "DeleteFiles keeps files root");

            var keep = Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", "Assets", "Keep", "b.png");
            Directory.CreateDirectory(Path.GetDirectoryName(keep));
            File.WriteAllText(keep, "x");
            var keepRel = "Assets/Keep/b.png";
            after.files.Add(new EntryFileRecord { relPath = keepRel, guid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", assetType = "png" });
            VfxLibrary.WriteManifest(after);
            VfxLibrary.DeleteFiles(entry.id, new[] { "Assets/NoSuchFile.png" });
            Assert(File.Exists(keep), "DeleteFiles with unknown path leaves other files");
            Assert(VfxLibrary.ReadManifest(entry.id).files.Count == 1, "DeleteFiles with unknown path leaves manifest intact");
        }

        private static void TestRootDetection()
        {
            var entry = VfxLibrary.CreateEntry("RootDetectTest", "test");
            var filesDir = Path.Combine(VfxLibrary.EntryFolder(entry.id), "files", "Assets", "Fx");
            Directory.CreateDirectory(filesDir);
            const string childGuid = "cccccccccccccccccccccccccccccccc";
            const string outerGuid = "dddddddddddddddddddddddddddddddd";
            File.WriteAllText(Path.Combine(filesDir, "Child.prefab"), "%YAML: 1.1\n--- !u!1 &1\nm_Name: Child\n");
            File.WriteAllText(Path.Combine(filesDir, "Child.prefab.meta"), "guid: " + childGuid + "\n");
            File.WriteAllText(Path.Combine(filesDir, "Outer.prefab"),
                "%YAML: 1.1\n--- !u!1001 &2\nm_SourcePrefab: {fileID: 100100000, guid: " + childGuid + ", type: 3}\n");
            File.WriteAllText(Path.Combine(filesDir, "Outer.prefab.meta"), "guid: " + outerGuid + "\n");
            entry.files.Add(new EntryFileRecord { relPath = "Assets/Fx/Child.prefab", guid = childGuid, assetType = "prefab" });
            entry.files.Add(new EntryFileRecord { relPath = "Assets/Fx/Outer.prefab", guid = outerGuid, assetType = "prefab" });
            VfxLibrary.WriteManifest(entry);

            var roots = VfxLibrary.DetectRootPrefabs(entry.id, entry.files);
            Assert(roots.Count == 1 && roots[0] == "Assets/Fx/Outer.prefab",
                "nested prefab excluded from roots, got: " + string.Join(",", roots));
        }

        private static void TestTgaDecode()
        {
            var data = new byte[18 + 4 * 3];
            data[2] = 2;
            data[12] = 2;
            data[14] = 2;
            data[16] = 24;
            int p = 18;
            WriteBgr(data, ref p, 255, 0, 0);
            WriteBgr(data, ref p, 0, 255, 0);
            WriteBgr(data, ref p, 0, 0, 255);
            WriteBgr(data, ref p, 1, 2, 3);

            var tex = TgaDecoder.Decode(data);
            Assert(tex != null, "tga decoded");
            Assert(tex.width == 2 && tex.height == 2, "tga size 2x2");
            var px = tex.GetPixels32();
            Assert(px[0].b == 255 && px[0].r == 0, "tga bottom-left pixel is blue");
            Assert(px[2].r == 255, "tga top-left pixel is red");
            UnityEngine.Object.DestroyImmediate(tex);

            var rle = new byte[18 + 1 + 4];
            rle[2] = 10;
            rle[12] = 2;
            rle[14] = 2;
            rle[16] = 32;
            rle[17] = 0x08;
            int q = 18;
            rle[q++] = 0x80 | 3;
            rle[q++] = 12;
            rle[q++] = 34;
            rle[q++] = 56;
            rle[q++] = 200;
            var rleTex = TgaDecoder.Decode(rle);
            Assert(rleTex != null, "rle tga decoded");
            var rpx = rleTex.GetPixels32();
            Assert(rpx[0].r == 56 && rpx[0].g == 34 && rpx[0].b == 12 && rpx[0].a == 200, "rle tga run color");
            UnityEngine.Object.DestroyImmediate(rleTex);

            Assert(TgaDecoder.Decode(new byte[10]) == null, "truncated tga rejected");
            Assert(TgaDecoder.Decode(null) == null, "null tga rejected");
        }

        private static void WriteBgr(byte[] data, ref int p, byte b, byte g, byte r)
        {
            data[p++] = b;
            data[p++] = g;
            data[p++] = r;
        }

        private static void Assert(bool condition, string label)
        {
            if (!condition) throw new Exception("VFXHUB_SELFTEST FAIL: " + label);
            Debug.Log("VFXHUB_SELFTEST OK: " + label);
        }
    }
}

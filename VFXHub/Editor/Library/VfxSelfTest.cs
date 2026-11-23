using System;
using System.IO;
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
            var srcDir = VfxLibrary.DefaultShaderSourcePath;
            if (!Directory.Exists(srcDir))
            {
                Debug.Log("VFXHUB_SELFTEST SKIP: package ingest (shader dir missing)");
                return;
            }
            var pkgs = Directory.GetFiles(srcDir, "*.unitypackage");
            if (pkgs.Length == 0)
            {
                Debug.Log("VFXHUB_SELFTEST SKIP: package ingest (no unitypackage found)");
                return;
            }
            var pkg = pkgs[0];
            foreach (var p in pkgs)
                if (new FileInfo(p).Length < new FileInfo(pkg).Length) pkg = p;
            var name = Path.GetFileNameWithoutExtension(pkg);

            var incoming = PackageIngestor.IncomingPath;
            Directory.CreateDirectory(incoming);
            File.Copy(pkg, Path.Combine(incoming, Path.GetFileName(pkg)), true);

            var report = PackageIngestor.IngestAll();
            Debug.Log("VFXHUB_SELFTEST ingest report: " + report);
            Assert(PackageIngestor.ListIncoming().Count == 0, "incoming drained after ingest");
            Assert(File.Exists(Path.Combine(incoming, "processed", Path.GetFileName(pkg))), "processed package kept");
            var entryDir = Path.Combine(VfxLibrary.EntriesPath, name);
            Assert(Directory.Exists(entryDir), "entry folder extracted");
            var metas = Directory.GetFiles(entryDir, "*.meta", SearchOption.AllDirectories);
            Assert(Directory.GetFiles(entryDir, "*", SearchOption.AllDirectories).Length > metas.Length, "extracted files present");
            var unindexed = VfxLibrary.ListUnindexedFolders();
            Assert(unindexed.Contains(name), "extracted entry shows as unindexed");
            Assert(report.Contains("条目"), "report mentions created entry");

            File.Copy(pkg, Path.Combine(incoming, Path.GetFileName(pkg)), true);
            PackageIngestor.IngestAll();
            Assert(Directory.Exists(Path.Combine(VfxLibrary.EntriesPath, name + "-1")), "collision gets -1 suffix");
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
            Assert(report.Contains("拆出"), "multi-prefab package reports split");

            var folders = VfxLibrary.ListUnindexedFolders();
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

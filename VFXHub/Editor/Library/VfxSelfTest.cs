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

        private static void Assert(bool condition, string label)
        {
            if (!condition) throw new Exception("VFXHUB_SELFTEST FAIL: " + label);
            Debug.Log("VFXHUB_SELFTEST OK: " + label);
        }
    }
}

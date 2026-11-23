using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxSelfTest
    {
        [MenuItem("Window/VFX Hub/Run Self Test")]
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

                Debug.Log("VFXHUB_SELFTEST PASS");
            }
            finally
            {
                EditorPrefs.DeleteKey(VfxSettings.LibraryPathKey);
                if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            }
        }

        private static void Assert(bool condition, string label)
        {
            if (!condition) throw new Exception("VFXHUB_SELFTEST FAIL: " + label);
            Debug.Log("VFXHUB_SELFTEST OK: " + label);
        }
    }
}

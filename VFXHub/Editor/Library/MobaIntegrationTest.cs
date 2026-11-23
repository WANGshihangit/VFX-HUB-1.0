using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class MobaIntegrationTest
    {
        private const string PackagePath = "D:/effect plugin/Triple-A MOBA spells 2 v3.0.unitypackage";
        private const string ImportFolder = "Assets/VFXHubMobaImport";

        [MenuItem("Window/VFX Hub/Moba Test Stage 1 (import package)")]
        public static void Stage1()
        {
            if (!File.Exists(PackagePath))
                throw new System.Exception("MOBA_STAGE1 FAIL: package not found at " + PackagePath);
            var immediate = typeof(AssetDatabase).GetMethod("ImportPackageImmediately",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (immediate != null)
                immediate.Invoke(null, new object[] { PackagePath });
            else
                AssetDatabase.ImportPackage(PackagePath, false);
            AssetDatabase.Refresh();
            var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
            Debug.Log($"MOBA_STAGE1 prefab count after import: {prefabs.Length}");
            foreach (var guid in prefabs.Take(10))
                Debug.Log("MOBA_STAGE1 sample prefab: " + AssetDatabase.GUIDToAssetPath(guid));
            Debug.Log("MOBA_STAGE1 DONE");
        }

        [MenuItem("Window/VFX Hub/Moba Test Stage 2 (pack + wipe + restore)")]
        public static void Stage2()
        {
            var testRoot = Path.Combine(Path.GetTempPath(), "vfxhub_selftest_moba");
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            VfxSettings.LibraryPath = testRoot;
            try
            {
                var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(p => !p.StartsWith(ImportFolder) && !p.StartsWith(VfxPackagerSelfTest.TestFolder))
                    .ToList();
                VfxPackagerSelfTest.Assert(prefabs.Count > 0, "MOBA prefabs present in project");

                var chosen = prefabs
                    .Select(p => new { Path = p, Deps = AssetDatabase.GetDependencies(p, true).Length })
                    .OrderByDescending(x => x.Deps)
                    .First();
                Debug.Log($"MOBA_STAGE2 chosen prefab: {chosen.Path} with {chosen.Deps} dependencies");

                var pack = VfxPackager.SaveToLibrary(new[] { chosen.Path }, "moba-test");
                var manifest = VfxLibrary.ReadManifest(pack.entryId);
                VfxPackagerSelfTest.Assert(manifest.files.Count >= 3, $"entry has rich file set, got {manifest.files.Count}");
                VfxPackagerSelfTest.Assert(manifest.pipeline.Count > 0, "pipeline recorded: " + string.Join(",", manifest.pipeline));
                Debug.Log($"MOBA_STAGE2 packed files={manifest.files.Count} externalRefs={manifest.externalRefs.Count} pipeline={string.Join(",", manifest.pipeline)} warnings={string.Join(";", pack.warnings)}");

                var topFolder = "Assets/" + chosen.Path.Split('/')[1];
                AssetDatabase.DeleteAsset(topFolder);
                AssetDatabase.Refresh();
                VfxPackagerSelfTest.Assert(AssetDatabase.FindAssets("t:Prefab", new[] { topFolder }).Length == 0, "source wiped");

                var import = VfxImporter.ImportEntry(pack.entryId, ImportFolder);
                Debug.Log($"MOBA_STAGE2 import: imported={import.imported.Count} reused={import.reused.Count} skipped={import.skipped.Count} warnings={string.Join(";", import.warnings)}");
                VfxPackagerSelfTest.Assert(import.skipped.Count == 0, "no GUID conflicts on restore");
                VfxPackagerSelfTest.Assert(import.warnings.Count == 0, "restore clean: " + string.Join(";", import.warnings));

                var rootRecord = manifest.files.First(f => f.relPath == chosen.Path);
                var restored = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(rootRecord.guid));
                VfxPackagerSelfTest.Assert(restored != null, "restored prefab loads");
                VfxPackagerSelfTest.Assert(restored.GetComponentsInChildren<ParticleSystem>(true).Length > 0, "restored prefab has particle systems");

                Debug.Log("MOBA_STAGE2 PASS");
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(ImportFolder)) AssetDatabase.DeleteAsset(ImportFolder);
                EditorPrefs.DeleteKey(VfxSettings.LibraryPathKey);
                if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
                AssetDatabase.Refresh();
            }
        }
    }
}

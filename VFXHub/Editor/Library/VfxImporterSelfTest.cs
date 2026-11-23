using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxImporterSelfTest
    {
        private const string ImportFolder = "Assets/VFXHubImportTest";
        private const string ConflictFolder = "Assets/VFXHubConflictTmp";

        [MenuItem("Window/VFX Hub/Run Importer Self Test")]
        public static void Run()
        {
            var testRoot = Path.Combine(Path.GetTempPath(), "vfxhub_selftest_import");
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            VfxSettings.LibraryPath = testRoot;
            try
            {
                var prefabPath = VfxPackagerSelfTest.CreateSampleAssets();
                var pack = VfxPackager.SaveToLibrary(new[] { prefabPath }, "test");
                var manifest = VfxLibrary.ReadManifest(pack.entryId);
                var png = manifest.files.First(f => f.assetType == "png");
                var mat = manifest.files.First(f => f.assetType == "mat");

                AssetDatabase.DeleteAsset(VfxPackagerSelfTest.TestFolder);
                AssetDatabase.Refresh();

                var compat = VfxCompatibility.Evaluate(manifest);
                VfxPackagerSelfTest.Assert(compat.level == "compatible",
                    "compatibility compatible, got " + compat.level + ": " + string.Join(";", compat.messages));

                var first = VfxImporter.ImportEntry(pack.entryId, ImportFolder);
                VfxPackagerSelfTest.Assert(first.warnings.Count == 0, "first import clean: " + string.Join(";", first.warnings));
                VfxPackagerSelfTest.Assert(first.imported.Count == manifest.files.Count, "all files imported");

                var importedMat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(mat.guid));
                VfxPackagerSelfTest.Assert(importedMat != null && importedMat.shader != null, "material shader resolved after import");
                var importedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(manifest.files.First(f => f.relPath == prefabPath).guid));
                VfxPackagerSelfTest.Assert(importedPrefab != null && importedPrefab.GetComponent<ParticleSystemRenderer>().sharedMaterial != null, "prefab renderer material resolved");

                var second = VfxImporter.ImportEntry(pack.entryId, ImportFolder);
                VfxPackagerSelfTest.Assert(second.imported.Count == 0 && second.reused.Count == manifest.files.Count, "second import reuses identical assets");

                AssetDatabase.DeleteAsset(ImportFolder);
                AssetDatabase.Refresh();
                CreateConflictAsset(pack.entryId, png.relPath);
                var third = VfxImporter.ImportEntry(pack.entryId, ImportFolder);
                VfxPackagerSelfTest.Assert(third.skipped.Contains(png.relPath), "conflicting GUID skipped");
                VfxPackagerSelfTest.Assert(third.imported.Count == manifest.files.Count - 1, "remaining files still imported");
                VfxPackagerSelfTest.Assert(third.warnings.Any(w => w.Contains("GUID conflict")), "conflict warning present");

                Debug.Log("VFXHUB_IMPORTTEST PASS");
            }
            finally
            {
                foreach (var folder in new[] { ImportFolder, ConflictFolder, VfxPackagerSelfTest.TestFolder })
                    if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                EditorPrefs.DeleteKey(VfxSettings.LibraryPathKey);
                if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
                AssetDatabase.Refresh();
            }
        }

        private static void CreateConflictAsset(string entryId, string relPath)
        {
            Directory.CreateDirectory(ConflictFolder);
            var tex = new Texture2D(4, 4);
            tex.SetPixels(Enumerable.Repeat(Color.blue, 16).ToArray());
            tex.Apply();
            var pngPath = Path.Combine(ConflictFolder, "conflict.png");
            File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            var srcMeta = Path.Combine(VfxLibrary.EntryFolder(entryId), "files", relPath.Replace('/', Path.DirectorySeparatorChar) + ".meta");
            File.Copy(srcMeta, pngPath + ".meta", true);
            AssetDatabase.ImportAsset(ConflictFolder + "/conflict.png");
        }
    }
}

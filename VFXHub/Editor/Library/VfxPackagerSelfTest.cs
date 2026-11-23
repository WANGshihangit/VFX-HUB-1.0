using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxPackagerSelfTest
    {
        internal const string TestFolder = "Assets/VFXHubSelfTestTmp";

        [MenuItem("Window/VFX Hub/Run Packager Self Test")]
        public static void Run()
        {
            var testRoot = Path.Combine(Path.GetTempPath(), "vfxhub_selftest_pack");
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
            VfxSettings.LibraryPath = testRoot;
            try
            {
                var prefabPath = CreateSampleAssets();
                var report = VfxPackager.SaveToLibrary(new[] { prefabPath }, "test");

                Assert(report.warnings.Count == 0, "no warnings: " + string.Join("; ", report.warnings));
                var manifest = VfxLibrary.ReadManifest(report.entryId);
                Assert(manifest != null, "manifest written");
                Assert(manifest.files.Any(f => f.assetType == "mat"), "material copied");
                Assert(manifest.files.Any(f => f.assetType == "png"), "texture copied");
                Assert(manifest.externalRefs.Any(e => e.package.StartsWith("com.unity.render-pipelines")), "URP shader recorded as external ref");
                Assert(manifest.pipeline.Contains("URP"), "pipeline detected URP, got: " + string.Join(",", manifest.pipeline));

                var matRecord = manifest.files.First(f => f.assetType == "mat");
                var copiedMat = Path.Combine(VfxLibrary.EntryFolder(manifest.id), "files", matRecord.relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(copiedMat), "material file on disk");
                Assert(File.Exists(copiedMat + ".meta"), "material meta on disk");
                var metaText = File.ReadAllText(copiedMat + ".meta");
                Assert(metaText.Contains(matRecord.guid), "guid preserved in meta");

                Debug.Log("VFXHUB_PACKTEST PASS");
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(TestFolder))
                    AssetDatabase.DeleteAsset(TestFolder);
                EditorPrefs.DeleteKey(VfxSettings.LibraryPathKey);
                if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
                AssetDatabase.Refresh();
            }
        }

        internal static string CreateSampleAssets()
        {
            Directory.CreateDirectory(TestFolder);
            AssetDatabase.Refresh();

            var tex = new Texture2D(4, 4);
            tex.SetPixels(Enumerable.Repeat(Color.red, 16).ToArray());
            tex.Apply();
            var texPath = TestFolder + "/selftest_tex.png";
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath);

            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture>(texPath);
            var matPath = TestFolder + "/selftest_mat.mat";
            AssetDatabase.CreateAsset(mat, matPath);

            var go = new GameObject("SelfTestFx");
            go.AddComponent<ParticleSystem>();
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var prefabPath = TestFolder + "/SelfTestFx.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out var ok);
            Object.DestroyImmediate(go);
            Assert(ok, "sample prefab saved");
            return prefabPath;
        }

        internal static void Assert(bool condition, string label)
        {
            if (!condition) throw new System.Exception("VFXHUB_PACKTEST FAIL: " + label);
            Debug.Log("VFXHUB_PACKTEST OK: " + label);
        }
    }
}

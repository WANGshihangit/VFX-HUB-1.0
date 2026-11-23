using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class VfxPackagerSelfTest
    {
        internal const string TestFolder = "Assets/VFXHubSelfTestTmp";

        [MenuItem("Window/VFX Hub/自检：入库打包")]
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

                TestBatchIngest();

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

        private static void TestBatchIngest()
        {
            var go1 = new GameObject("BatchFx1");
            go1.AddComponent<ParticleSystem>();
            var batch1Path = TestFolder + "/BatchFx1.prefab";
            PrefabUtility.SaveAsPrefabAsset(go1, batch1Path, out var ok1);
            Object.DestroyImmediate(go1);

            var parent = new GameObject("BatchFx2");
            var nested = PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(batch1Path)) as GameObject;
            nested.transform.SetParent(parent.transform, false);
            var batch2Path = TestFolder + "/BatchFx2.prefab";
            PrefabUtility.SaveAsPrefabAsset(parent, batch2Path, out var ok2);
            Object.DestroyImmediate(parent);
            Assert(ok1 && ok2, "batch sample prefabs saved");

            // SelfTestFx was already saved above as its own entry → counts as a skipped existing root.
            var report = BatchIngestor.Ingest(new[] { TestFolder }, "batch");
            Debug.Log("VFXHUB_PACKTEST batch report: " + report);
            Assert(report.Contains("新建 1"), "batch created 1 new root entry: " + report);
            Assert(report.Contains("已在库跳过 1"), "batch skipped already-saved root");
            Assert(report.Contains("嵌套子预制体 1"), "batch detected nested prefab");
            Assert(VfxLibrary.ListEntries().Count(e => e.category == "batch") == 1, "batch entry in library");
            var batchManifest = VfxLibrary.ListEntries().First(e => e.category == "batch");
            Assert(batchManifest.files.Any(f => f.relPath == batch2Path), "batch entry holds BatchFx2");
            Assert(batchManifest.files.Any(f => f.relPath == batch1Path), "batch entry pulls in nested BatchFx1");

            var report2 = BatchIngestor.Ingest(new[] { TestFolder }, "batch");
            Assert(report2.Contains("新建 0") && report2.Contains("已在库跳过 2"), "batch rerun skips all existing");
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

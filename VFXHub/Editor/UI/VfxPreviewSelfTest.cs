using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VFXHub
{
    public static class VfxPreviewSelfTest
    {
        private const string TestPrefab = "Assets/Hovl Studio/MOBA spells 2/Prefabs/Bat buff.prefab";
        private const string OutputPng = "D:/effect plugin/logs/preview_test.png";

        [MenuItem("Window/VFX Hub/自检：预览渲染")]
        public static void Run()
        {
            Safe(TestPlainSceneCube);
            Safe(TestPreviewSceneCubeWithUrpData);
            Safe(TestPreviewRenderUtilityCube);
            Safe(TestPruWithPrefab);
            Safe(TestPlainSceneWithPrefab);
            Safe(TestPreviewScenePreviewCamType);
            var png = VfxThumbnailCapture.RenderPreviewPng(TestPrefab);
            if (png == null)
            {
                Debug.LogError("VFXHUB_PREVIEWTEST FAIL: render returned null");
                return;
            }
            File.WriteAllBytes(OutputPng, png);
            Debug.Log($"VFXHUB_PREVIEWTEST PASS: bytes={png.Length} written to {OutputPng}");
        }

        private static void Safe(System.Action action)
        {
            try
            {
                action();
            }
            catch (System.Exception exception)
            {
                Debug.Log($"VFXHUB_PREVIEWTEST EXCEPTION in {action.Method.Name}: {exception.Message}");
            }
        }

        private static bool CheckUniform(RenderTexture rt, int size)
        {
            RenderTexture.active = rt;
            var readable = new Texture2D(size, size, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            readable.Apply();
            RenderTexture.active = null;
            var pixels = readable.GetPixels();
            var uniform = true;
            for (int i = 1; i < pixels.Length; i++)
            {
                var d = pixels[i] - pixels[0];
                if (d.r * d.r + d.g * d.g + d.b * d.b > 1e-6f)
                {
                    uniform = false;
                    break;
                }
            }
            Object.DestroyImmediate(readable);
            return uniform;
        }

        private static void SetupCubeScene(Scene scene, GameObject cube, GameObject cameraGo, GameObject lightGo)
        {
            SceneManager.MoveGameObjectToScene(cube, scene);
            SceneManager.MoveGameObjectToScene(cameraGo, scene);
            SceneManager.MoveGameObjectToScene(lightGo, scene);
            var camera = cameraGo.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.22f, 0.22f, 0.22f, 1f);
            camera.transform.position = new Vector3(0, 0, -5);
            camera.transform.LookAt(Vector3.zero);
            var light = lightGo.GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        private static Scene NewTempScene()
        {
            try { return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive); }
            catch { return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); }
        }

        private static GameObject LoadAndSimulate()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab);
            var instance = (GameObject)Object.Instantiate(source);
            instance.hideFlags = HideFlags.HideAndDontSave;
            foreach (var system in instance.GetComponentsInChildren<ParticleSystem>(true))
                system.Simulate(1.5f, true, true);
            return instance;
        }

        private static void TestPruWithPrefab()
        {
            var preview = new PreviewRenderUtility();
            GameObject instance = null;
            try
            {
                instance = LoadAndSimulate();
                preview.AddSingleGO(instance);
                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var center = bounds.center;
                var radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
                preview.camera.transform.position = center + new Vector3(radius, radius * 0.6f, -radius * 2.2f);
                preview.camera.transform.LookAt(center);
                foreach (var light in preview.lights)
                    light.intensity = 1.2f;
                preview.BeginPreview(new Rect(0, 0, 64, 64), GUIStyle.none);
                preview.Render();
                var texture = preview.EndPreview();
                var rt = RenderTexture.GetTemporary(64, 64, 24);
                Graphics.Blit(texture, rt);
                Debug.Log($"VFXHUB_PREVIEWTEST PRU+PREFAB uniform={CheckUniform(rt, 64)}");
                RenderTexture.ReleaseTemporary(rt);
            }
            finally
            {
                preview.Cleanup();
                if (instance != null) Object.DestroyImmediate(instance);
            }
        }

        private static void TestPlainSceneWithPrefab()
        {
            var scene = NewTempScene();
            GameObject instance = null;
            GameObject cameraGo = null;
            GameObject lightGo = null;
            var rt = RenderTexture.GetTemporary(64, 64, 24);
            try
            {
                instance = LoadAndSimulate();
                cameraGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestCam", HideFlags.HideAndDontSave, typeof(Camera));
                lightGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestLight", HideFlags.HideAndDontSave, typeof(Light));
                SceneManager.MoveGameObjectToScene(instance, scene);
                SceneManager.MoveGameObjectToScene(cameraGo, scene);
                SceneManager.MoveGameObjectToScene(lightGo, scene);
                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var center = bounds.center;
                var radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
                var camera = cameraGo.GetComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.22f, 0.22f, 0.22f, 1f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = radius * 10f + 10f;
                camera.transform.position = center + new Vector3(radius, radius * 0.6f, -radius * 2.2f);
                camera.transform.LookAt(center);
                var light = lightGo.GetComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                camera.targetTexture = rt;
                camera.Render();
                Debug.Log($"VFXHUB_PREVIEWTEST PLAIN+PREFAB uniform={CheckUniform(rt, 64)} renderers={renderers.Length}");
            }
            finally
            {
                if (cameraGo != null) cameraGo.GetComponent<Camera>().targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                if (instance != null) Object.DestroyImmediate(instance);
                if (cameraGo != null) Object.DestroyImmediate(cameraGo);
                if (lightGo != null) Object.DestroyImmediate(lightGo);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void TestPreviewScenePreviewCamType()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cameraGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestCam", HideFlags.HideAndDontSave, typeof(Camera));
            var lightGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestLight", HideFlags.HideAndDontSave, typeof(Light));
            var rt = RenderTexture.GetTemporary(64, 64, 24);
            try
            {
                SetupCubeScene(scene, cube, cameraGo, lightGo);
                var camera = cameraGo.GetComponent<Camera>();
                camera.cameraType = CameraType.Preview;
                camera.targetTexture = rt;
                camera.Render();
                Debug.Log($"VFXHUB_PREVIEWTEST PREVIEWSCENE+PREVCAMTYPE uniform={CheckUniform(rt, 64)}");
            }
            finally
            {
                cameraGo.GetComponent<Camera>().targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(cameraGo);
                Object.DestroyImmediate(lightGo);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void TestPlainSceneCube()
        {
            var scene = NewTempScene();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cameraGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestCam", HideFlags.HideAndDontSave, typeof(Camera));
            var lightGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestLight", HideFlags.HideAndDontSave, typeof(Light));
            var rt = RenderTexture.GetTemporary(64, 64, 24);
            try
            {
                SetupCubeScene(scene, cube, cameraGo, lightGo);
                var camera = cameraGo.GetComponent<Camera>();
                camera.targetTexture = rt;
                camera.Render();
                Debug.Log($"VFXHUB_PREVIEWTEST PLAINSCENE uniform={CheckUniform(rt, 64)}");
            }
            finally
            {
                cameraGo.GetComponent<Camera>().targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(cameraGo);
                Object.DestroyImmediate(lightGo);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void TestPreviewSceneCubeWithUrpData()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cameraGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestCam", HideFlags.HideAndDontSave, typeof(Camera));
            var lightGo = EditorUtility.CreateGameObjectWithHideFlags("VfxTestLight", HideFlags.HideAndDontSave, typeof(Light));
            var rt = RenderTexture.GetTemporary(64, 64, 24);
            try
            {
                var urpDataType = System.Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
                if (urpDataType != null) cameraGo.AddComponent(urpDataType);
                SetupCubeScene(scene, cube, cameraGo, lightGo);
                var camera = cameraGo.GetComponent<Camera>();
                camera.targetTexture = rt;
                camera.Render();
                Debug.Log($"VFXHUB_PREVIEWTEST PREVIEWSCENE+URPDATA uniform={CheckUniform(rt, 64)} urpDataTypeFound={urpDataType != null}");
            }
            finally
            {
                cameraGo.GetComponent<Camera>().targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(cameraGo);
                Object.DestroyImmediate(lightGo);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void TestPreviewRenderUtilityCube()
        {
            var preview = new PreviewRenderUtility();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                preview.AddSingleGO(cube);
                preview.camera.transform.position = new Vector3(0, 0, -5);
                preview.camera.transform.LookAt(Vector3.zero);
                foreach (var light in preview.lights)
                    light.intensity = 1.2f;
                preview.BeginPreview(new Rect(0, 0, 64, 64), GUIStyle.none);
                preview.Render();
                var texture = preview.EndPreview();
                var rt = RenderTexture.GetTemporary(64, 64, 24);
                Graphics.Blit(texture, rt);
                Debug.Log($"VFXHUB_PREVIEWTEST PRU uniform={CheckUniform(rt, 64)}");
                RenderTexture.ReleaseTemporary(rt);
            }
            finally
            {
                preview.Cleanup();
                if (cube != null) Object.DestroyImmediate(cube);
            }
        }
    }
}

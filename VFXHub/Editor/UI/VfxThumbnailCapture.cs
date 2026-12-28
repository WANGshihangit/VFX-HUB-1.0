using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    [InitializeOnLoad]
    public static partial class VfxThumbnailCapture
    {
        private const int PreviewLayer = 26;

        private class Pending
        {
            public string assetPath;
            public string entryId;
        }

        private static readonly List<Pending> Queue = new List<Pending>();

        public static System.Action<string> OnCaptured;

        public static string LastError;

        static VfxThumbnailCapture()
        {
            EditorApplication.update += Process;
        }

        public static void Request(string assetPath, string entryId)
        {
            Queue.Add(new Pending { assetPath = assetPath, entryId = entryId });
        }

        private static void Process()
        {
            if (running || Queue.Count == 0) return;
            var pending = Queue[0];
            Queue.RemoveAt(0);
            string error;
            var png = RenderPreviewPng(pending.assetPath, out error);
            if (png == null)
            {
                LastError = error ?? "预览渲染失败。";
                OnCaptured?.Invoke(pending.entryId);
                return;
            }
            var manifest = VfxLibrary.ReadManifest(pending.entryId);
            if (manifest == null)
            {
                LastError = "条目清单缺失，无法写入预览图。";
                OnCaptured?.Invoke(pending.entryId);
                return;
            }
            if(!string.IsNullOrEmpty(manifest.thumbnail)&&manifest.thumbnail!="thumb.png")return;
            File.WriteAllBytes(Path.Combine(VfxLibrary.EntryFolder(pending.entryId), "thumb.png"), png);
            manifest.thumbnail = "thumb.png";
            VfxLibrary.WriteManifest(manifest);
            LastError = null;
            OnCaptured?.Invoke(pending.entryId);
        }

        internal static byte[] RenderPreviewPng(string assetPath)
        {
            string error;
            return RenderPreviewPng(assetPath, out error);
        }

        internal static byte[] RenderPreviewPng(string assetPath, out string error)
        {
            error = null;
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (source == null)
            {
                error = $"找不到预制体：{assetPath}";
                Debug.LogWarning($"[VFXHub] 预览失败：{error}");
                return null;
            }

            error = PreviewIssue(source);
            if (error != null) return null;
            GameObject instance = null;
            GameObject cameraGo = null;
            GameObject lightGo = null;
            var rt = RenderTexture.GetTemporary(256, 256, 24);
            try
            {
                instance = (GameObject)Object.Instantiate(source);
                instance.hideFlags = HideFlags.HideAndDontSave;
                SetLayerRecursively(instance, PreviewLayer);

                foreach (var system in instance.GetComponentsInChildren<ParticleSystem>(true))
                    system.Simulate(1.2f, true, true);

                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    error = $"预制体没有任何 Renderer（可能只是空壳或纯逻辑节点）。";
                    Debug.LogWarning($"[VFXHub] 预览失败：{assetPath} 没有任何 Renderer");
                    return null;
                }
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var center = bounds.center;
                var radius = Mathf.Max(bounds.extents.magnitude, 0.5f);

                cameraGo = EditorUtility.CreateGameObjectWithHideFlags("VfxPreviewCam", HideFlags.HideAndDontSave, typeof(Camera));
                cameraGo.layer = PreviewLayer;
                var camera = cameraGo.GetComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.22f, 0.22f, 0.22f, 1f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = radius * 10f + 10f;
                camera.cullingMask = 1 << PreviewLayer;
                camera.transform.position = center + new Vector3(radius * 0.5f, radius * 0.35f, -radius * 1.2f);
                camera.transform.LookAt(center);
                camera.targetTexture = rt;

                lightGo = EditorUtility.CreateGameObjectWithHideFlags("VfxPreviewLight", HideFlags.HideAndDontSave, typeof(Light));
                lightGo.layer = PreviewLayer;
                var light = lightGo.GetComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                light.cullingMask = 1 << PreviewLayer;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

                camera.Render();

                RenderTexture.active = rt;
                var readable = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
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
                if (uniform)
                {
                    error = "渲染结果为纯色（粒子未产生可见图元，或材质在当前管线下降级）。";
                    Debug.LogWarning($"[VFXHub] 预览失败：渲染结果为纯色。renderers={renderers.Length} bounds.center={center} bounds.size={bounds.size}");
                    Object.DestroyImmediate(readable);
                    return null;
                }
                var png = readable.EncodeToPNG();
                Object.DestroyImmediate(readable);
                return png;
            }
            finally
            {
                if (cameraGo != null)
                {
                    var cam = cameraGo.GetComponent<Camera>();
                    if (cam != null) cam.targetTexture = null;
                }
                RenderTexture.ReleaseTemporary(rt);
                if (instance != null) Object.DestroyImmediate(instance);
                if (cameraGo != null) Object.DestroyImmediate(cameraGo);
                if (lightGo != null) Object.DestroyImmediate(lightGo);
            }
        }

        private static void SetLayerRecursively(GameObject target, int layer)
        {
            foreach (var transform in target.GetComponentsInChildren<Transform>(true))
                transform.gameObject.layer = layer;
        }
    }
}

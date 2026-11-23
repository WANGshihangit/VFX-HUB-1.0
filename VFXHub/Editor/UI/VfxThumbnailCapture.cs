using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    [InitializeOnLoad]
    public static class VfxThumbnailCapture
    {
        private class Pending
        {
            public string assetPath;
            public string entryId;
        }

        private static readonly List<Pending> Queue = new List<Pending>();

        public static System.Action OnCaptured;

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
            if (Queue.Count == 0) return;
            var pending = Queue[0];
            Queue.RemoveAt(0);
            var png = RenderPreviewPng(pending.assetPath);
            if (png == null) return;
            var manifest = VfxLibrary.ReadManifest(pending.entryId);
            if (manifest == null) return;
            File.WriteAllBytes(Path.Combine(VfxLibrary.EntryFolder(pending.entryId), "thumb.png"), png);
            manifest.thumbnail = "thumb.png";
            VfxLibrary.WriteManifest(manifest);
            OnCaptured?.Invoke();
        }

        private static byte[] RenderPreviewPng(string assetPath)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (source == null) return null;
            var preview = new PreviewRenderUtility();
            GameObject instance = null;
            try
            {
                instance = (GameObject)Object.Instantiate(source);
                instance.hideFlags = HideFlags.HideAndDontSave;
                preview.AddSingleGO(instance);
                foreach (var system in instance.GetComponentsInChildren<ParticleSystem>(true))
                    system.Simulate(1.5f, true, false);
                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0) return null;
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var center = bounds.center;
                var radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
                var camera = preview.camera;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.22f, 0.22f, 0.22f, 1f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = radius * 10f + 10f;
                camera.transform.position = center + new Vector3(radius, radius * 0.6f, -radius * 2.2f);
                camera.transform.LookAt(center);
                foreach (var light in preview.lights)
                    light.intensity = 1.2f;
                preview.BeginPreview(new Rect(0, 0, 256, 256), GUIStyle.none);
                preview.Render();
                var texture = preview.EndPreview();
                if (texture == null) return null;
                var readable = ToReadable(texture);
                if (readable == null) return null;
                var png = readable.EncodeToPNG();
                Object.DestroyImmediate(readable);
                return png;
            }
            finally
            {
                preview.Cleanup();
                if (instance != null) Object.DestroyImmediate(instance);
            }
        }

        private static Texture2D ToReadable(Texture source)
        {
            var render = RenderTexture.GetTemporary(source.width, source.height);
            Graphics.Blit(source, render);
            var previous = RenderTexture.active;
            RenderTexture.active = render;
            var readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            readable.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(render);
            return readable;
        }
    }
}

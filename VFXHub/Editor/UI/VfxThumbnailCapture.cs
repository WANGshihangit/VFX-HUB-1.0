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
            public int framesLeft = 300;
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
            for (int i = Queue.Count - 1; i >= 0; i--)
            {
                var pending = Queue[i];
                var asset = AssetDatabase.LoadMainAssetAtPath(pending.assetPath);
                var preview = asset != null ? AssetPreview.GetAssetPreview(asset) : null;
                if (preview == null && AssetPreview.IsLoadingAssetPreviews())
                {
                    if (--pending.framesLeft <= 0) Queue.RemoveAt(i);
                    continue;
                }
                Queue.RemoveAt(i);
                if (preview == null) continue;
                var readable = ToReadable(preview);
                if (readable == null) continue;
                var png = readable.EncodeToPNG();
                Object.DestroyImmediate(readable);
                if (png == null) continue;
                var manifest = VfxLibrary.ReadManifest(pending.entryId);
                if (manifest == null) continue;
                var dest = Path.Combine(VfxLibrary.EntryFolder(pending.entryId), "thumb.png");
                File.WriteAllBytes(dest, png);
                manifest.thumbnail = "thumb.png";
                VfxLibrary.WriteManifest(manifest);
                OnCaptured?.Invoke();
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

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace VFXHub
{
    public class CompatibilityResult
    {
        public string level = "unverified";
        public List<string> messages = new List<string>();
    }

    public static class VfxCompatibility
    {
        public static string CurrentPipeline()
        {
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return "Built-in";
            var typeName = asset.GetType().Name;
            if (typeName.Contains("Universal")) return "URP";
            if (typeName.Contains("HDRender")) return "HDRP";
            return typeName;
        }

        public static CompatibilityResult Evaluate(EntryManifest manifest)
        {
            var result = new CompatibilityResult();
            var current = CurrentPipeline();
            if (manifest.pipeline.Count == 0)
            {
                result.level = "unverified";
                result.messages.Add("该条目未记录渲染管线信息。");
            }
            else if (manifest.pipeline.Contains(current))
            {
                result.level = "compatible";
            }
            else
            {
                result.level = "incompatible";
                result.messages.Add($"条目管线 [{string.Join(",", manifest.pipeline)}] 与当前项目 {current} 不一致。仍允许导入，但材质可能显示粉色。");
            }

            var savedMajor = ParseMajor(manifest.savedWithUnity);
            var currentMajor = ParseMajor(Application.unityVersion);
            if (savedMajor > 0 && currentMajor > 0 && savedMajor > currentMajor)
                Upgrade(result, $"保存时使用的 Unity 版本为 {manifest.savedWithUnity}，当前为 {Application.unityVersion}。较低版本 Unity 可能无法读取。");

            foreach (var package in manifest.externalRefs.Select(r => r.package).Distinct())
                if (PackageInfo.FindForPackageName(package) == null)
                    Upgrade(result, $"缺少依赖包：{package}");

            return result;
        }

        private static void Upgrade(CompatibilityResult result, string message)
        {
            result.messages.Add(message);
            if (result.level == "compatible") result.level = "warning";
        }

        private static int ParseMajor(string version)
        {
            var dot = version.IndexOf('.');
            var head = dot > 0 ? version.Substring(0, dot) : version;
            return int.TryParse(head, out var major) ? major : 0;
        }
    }
}

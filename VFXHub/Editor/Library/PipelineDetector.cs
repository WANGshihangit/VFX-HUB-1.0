using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class PipelineDetector
    {
        private static readonly Regex RenderPipelineTag = new Regex("\"RenderPipeline\"\\s*=\\s*\"(\\w+)\"", RegexOptions.Compiled);

        public static List<string> Detect(IEnumerable<string> materialPaths, IEnumerable<string> shaderPaths)
        {
            var result = new HashSet<string>();
            foreach (var matPath in materialPaths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null || mat.shader == null) continue;
                result.Add(ClassifyShader(AssetDatabase.GetAssetPath(mat.shader)));
            }
            foreach (var shaderPath in shaderPaths)
                result.Add(ClassifyShader(shaderPath));
            return new List<string>(result);
        }

        private static string ClassifyShader(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return "Built-in";
            if (shaderPath.Contains("render-pipelines.universal")) return "URP";
            if (shaderPath.Contains("render-pipelines.high-definition")) return "HDRP";
            if (File.Exists(shaderPath))
            {
                var match = RenderPipelineTag.Match(File.ReadAllText(shaderPath));
                if (match.Success)
                {
                    if (match.Groups[1].Value == "UniversalPipeline") return "URP";
                    if (match.Groups[1].Value == "HDRenderPipeline") return "HDRP";
                }
                return "Built-in";
            }
            return "Unknown";
        }
    }
}

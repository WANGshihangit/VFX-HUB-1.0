using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
#endif

namespace VFXHub
{
    public static class PipelineDetector
    {
        private static readonly Regex RenderPipelineTag = new Regex("\"RenderPipeline\"\\s*=\\s*\"(\\w+)\"", RegexOptions.Compiled);
        private static readonly Regex MatShaderGuid = new Regex("m_Shader:\\s*\\{\\s*guid:\\s*([0-9a-f]+)", RegexOptions.Compiled);

#if UNITY_EDITOR
        public static List<string> Detect(IEnumerable<string> materialPaths, IEnumerable<string> shaderPaths)
        {
            var result = new HashSet<string>();
            foreach (var matPath in materialPaths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null || mat.shader == null) continue;
                result.UnionWith(ClassifyShader(AssetDatabase.GetAssetPath(mat.shader)));
            }
            foreach (var shaderPath in shaderPaths)
                result.UnionWith(ClassifyShader(shaderPath));
            return new List<string>(result);
        }

#endif

        public static List<string> DetectOffline(EntryManifest manifest, string entryFolder)
        {
            var guidToFile = new Dictionary<string, EntryFileRecord>();
            foreach (var file in manifest.files)
                if (!string.IsNullOrEmpty(file.guid)) guidToFile[file.guid] = file;
            var guidToPackage = new Dictionary<string, string>();
            foreach (var reference in manifest.externalRefs)
                if (!string.IsNullOrEmpty(reference.guid)) guidToPackage[reference.guid] = reference.package;

            var filesRoot = Path.Combine(entryFolder, "files");
            var result = new HashSet<string>();
            foreach (var file in manifest.files)
            {
                var disk = Path.Combine(filesRoot, file.relPath.Replace('/', Path.DirectorySeparatorChar));
                if (file.assetType == "mat")
                {
                    if (!File.Exists(disk)) continue;
                    var match = MatShaderGuid.Match(File.ReadAllText(disk));
                    if (!match.Success) continue;
                    var guid = match.Groups[1].Value;
                    if (guidToFile.TryGetValue(guid, out var shaderFile))
                        result.UnionWith(ClassifyShader(Path.Combine(filesRoot, shaderFile.relPath.Replace('/', Path.DirectorySeparatorChar))));
                    else if (guidToPackage.TryGetValue(guid, out var package))
                        result.Add(PipelineFromPackage(package));
                    else
                        result.Add("Built-in");
                }
                else if (file.assetType == "shader" || file.assetType == "shadergraph" || file.assetType == "shadersubgraph")
                {
                    result.UnionWith(ClassifyShader(disk));
                }
            }
            return new List<string>(result);
        }

        private static string PipelineFromPackage(string package)
        {
            if (package.Contains("render-pipelines.universal")) return "URP";
            if (package.Contains("render-pipelines.high-definition")) return "HDRP";
            return "Built-in";
        }

        public static HashSet<string> ClassifyShader(string shaderPath)
        {
            var result = new HashSet<string>();
            if (string.IsNullOrEmpty(shaderPath))
            {
                result.Add("Built-in");
                return result;
            }
            if (!File.Exists(shaderPath))
            {
                result.Add("Unknown");
                return result;
            }

            var extension = Path.GetExtension(shaderPath).ToLowerInvariant();
            if (extension == ".shadergraph" || extension == ".shadersubgraph")
            {
                var graph = File.ReadAllText(shaderPath);
                if (graph.Contains("HDTarget") || graph.Contains("HighDefinition")) result.Add("HDRP");
                if (graph.Contains("UniversalTarget")) result.Add("URP");
                if (result.Count == 0)
                {
                    result.Add("URP");
                    result.Add("HDRP");
                }
                return result;
            }

            var text = File.ReadAllText(shaderPath);
            if (shaderPath.Contains("render-pipelines.universal") || text.Contains("Packages/com.unity.render-pipelines.universal")) result.Add("URP");
            if (shaderPath.Contains("render-pipelines.high-definition") || text.Contains("Packages/com.unity.render-pipelines.high-definition")) result.Add("HDRP");

            foreach (Match match in RenderPipelineTag.Matches(text))
            {
                if (match.Groups[1].Value == "UniversalPipeline") result.Add("URP");
                if (match.Groups[1].Value == "HDRenderPipeline") result.Add("HDRP");
            }

            if (text.Contains("UniversalForward") || text.Contains("SRPDefaultUnlit")) result.Add("URP");
            if (text.Contains("ForwardBase") || text.Contains("ForwardAdd") || text.Contains("pragma surface")) result.Add("Built-in");
            if (result.Count == 0) result.Add("Built-in");
            return result;
        }
    }
}

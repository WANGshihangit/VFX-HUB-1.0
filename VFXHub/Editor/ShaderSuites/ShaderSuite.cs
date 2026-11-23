using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public enum ShaderSuiteKind { EmbeddedPackage, LooseFiles, UnityPackage }

    [Serializable]
    public class ShaderSuite
    {
        public string id;
        public string displayName;
        public ShaderSuiteKind kind;
        public string sourcePath = "";
        public bool found;
        public string pipelineNote = "";
        public string minUnity = "";
        public string installHint = "";
        public string testedNote = "";
        // Assets-relative folder where this suite is known to unpack itself (manual-install detection)
        public string manualInstallGuess = "";
    }

    public static class ShaderSuiteCatalog
    {
        public static List<ShaderSuite> Discover()
        {
            var suites = new List<ShaderSuite>
            {
                new ShaderSuite
                {
                    id = "nb", displayName = "NB特效材质安装包", kind = ShaderSuiteKind.EmbeddedPackage,
                    pipelineNote = "仅 URP（代码内含 URP 版本分支）", minUnity = "2021.1",
                    installHint = "以 Packages/ 内嵌包方式安装，装完 Shader 搜索 NB 即可使用。",
                    testedNote = "2022.3 URP 实测干净；内置管线不兼容；2020 未验证。"
                },
                new ShaderSuite
                {
                    id = "panda", displayName = "熊猫超级材质 URP", kind = ShaderSuiteKind.LooseFiles,
                    pipelineNote = "仅 URP", minUnity = "2022.1",
                    installHint = "折射需要手动把 PandaGrab 加入当前 URP Renderer 的 Renderer Features。",
                    testedNote = "2022.3 URP 实测可用（2 条无害过时 API 警告）；2020.3/URP10 主 Pass 用 UniversalForwardOnly 不渲染；内置管线不兼容。"
                },
                new ShaderSuite
                {
                    id = "arui", displayName = "阿瑞 Shader 1.0", kind = ShaderSuiteKind.UnityPackage,
                    pipelineNote = "仅 URP", minUnity = "",
                    installHint = "以 .unitypackage 静默导入，卸载按导入文件清单删除。",
                    testedNote = "URP：2020.3 与 2022.3 实测可用；内置管线不兼容。"
                },
                new ShaderSuite
                {
                    id = "ase", displayName = "Amplify Shader Editor", kind = ShaderSuiteKind.UnityPackage,
                    pipelineNote = "跟随项目管线", minUnity = "",
                    installHint = "以 .unitypackage 静默导入，卸载按导入文件清单删除。",
                    testedNote = "2020.3 / 2022.3 实测可用。",
                    manualInstallGuess = "Assets/AmplifyShaderEditor"
                }
            };

            var root = VfxSettings.ShaderSourcePath;
            if (!Directory.Exists(root)) return suites;

            foreach (var suite in suites)
            {
                switch (suite.id)
                {
                    case "nb":
                        foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                        {
                            if (Path.GetFileName(dir).StartsWith(".")) continue;
                            if (File.Exists(Path.Combine(dir, "package.json")))
                            {
                                suite.found = true;
                                suite.sourcePath = dir;
                                break;
                            }
                        }
                        break;
                    case "panda":
                        foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                        {
                            var name = Path.GetFileName(dir);
                            if (name.StartsWith(".")) continue;
                            if (!dir.Contains("熊猫") && !name.ToLowerInvariant().Contains("panda")) continue;
                            if (Directory.GetFiles(dir).Length > 0)
                            {
                                suite.found = true;
                                suite.sourcePath = dir;
                                break;
                            }
                        }
                        break;
                    case "arui":
                        suite.found = TryFindPackage(root, suite, "arui", "阿瑞");
                        break;
                    case "ase":
                        suite.found = TryFindPackage(root, suite, "amplify");
                        break;
                }
            }
            return suites;
        }

        private static bool TryFindPackage(string root, ShaderSuite suite, params string[] needles)
        {
            foreach (var file in Directory.GetFiles(root, "*.unitypackage", SearchOption.AllDirectories))
            {
                var lower = file.ToLowerInvariant();
                foreach (var needle in needles)
                    if (lower.Contains(needle))
                    {
                        suite.sourcePath = file;
                        return true;
                    }
            }
            return false;
        }

        public static string KindLabel(ShaderSuiteKind kind)
        {
            switch (kind)
            {
                case ShaderSuiteKind.EmbeddedPackage: return "Packages 内嵌包";
                case ShaderSuiteKind.LooseFiles: return "散文件";
                default: return "unitypackage";
            }
        }
    }

    public static class ShaderCompat
    {
        public static string CurrentPipeline()
        {
            var manifest = Path.Combine(Application.dataPath, "..", "Packages", "manifest.json");
            var lockPath = Path.Combine(Application.dataPath, "..", "Packages", "packages-lock.json");
            var text = "";
            if (File.Exists(manifest)) text += File.ReadAllText(manifest);
            if (File.Exists(lockPath)) text += File.ReadAllText(lockPath);
            if (text.Contains("render-pipelines.high-definition")) return "HDRP";
            if (text.Contains("render-pipelines.universal")) return "URP";
            return "Built-in";
        }

        public static string Level(ShaderSuite suite, out string note)
        {
            note = "";
            var pipeline = CurrentPipeline();
            if (pipeline == "Built-in" && (suite.id == "nb" || suite.id == "panda" || suite.id == "arui"))
            {
                note = "内置管线不兼容。";
                return "incompatible";
            }
            if (!string.IsNullOrEmpty(suite.minUnity) && VersionBelow(Application.unityVersion, suite.minUnity))
            {
                note = $"当前 Unity {Application.unityVersion} 低于建议 {suite.minUnity}。";
                return "warning";
            }
            return "compatible";
        }

        private static bool VersionBelow(string current, string minimum)
        {
            var c = Parse(current);
            var m = Parse(minimum);
            for (int i = 0; i < 2; i++)
            {
                if (c[i] < m[i]) return true;
                if (c[i] > m[i]) return false;
            }
            return false;
        }

        private static int[] Parse(string version)
        {
            var parts = (version ?? "").Split('.');
            var result = new[] { 0, 0 };
            if (parts.Length > 0) int.TryParse(parts[0], out result[0]);
            if (parts.Length > 1) int.TryParse(parts[1], out result[1]);
            return result;
        }
    }
}

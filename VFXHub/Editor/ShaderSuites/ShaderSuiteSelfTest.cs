using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public static class ShaderSuiteSelfTest
    {
        [MenuItem("Window/VFX Hub/自检：Shader管理器")]
        public static void Run()
        {
            var failures = new List<string>();
            void Check(string name, bool ok, string detail = "")
            {
                Debug.Log($"VFXHUB_SHADERSUITE {(ok ? "PASS" : "FAIL")}: {name} {detail}");
                if (!ok) failures.Add(name + " " + detail);
            }

            try
            {
                var suites = ShaderSuiteCatalog.Discover();
                Check("discover-count", suites.Count == 4, $"count={suites.Count}");
                foreach (var suite in suites)
                    Check($"found-{suite.id}", suite.found, suite.sourcePath);

                var pipeline = ShaderCompat.CurrentPipeline();
                Check("pipeline", pipeline == "URP", pipeline);

                foreach (var suite in suites)
                {
                    var level = ShaderCompat.Level(suite, out var note);
                    Debug.Log($"VFXHUB_SHADERSUITE INFO: compat-{suite.id} = {level} {note}");
                }

                var nb = suites.Find(s => s.id == "nb");
                var panda = suites.Find(s => s.id == "panda");
                Check("status-nb", ShaderSuiteInstaller.GetStatus(nb) != ShaderSuiteInstaller.Status.NotInstalled,
                    ShaderSuiteInstaller.GetStatus(nb).ToString());
                Check("status-panda", ShaderSuiteInstaller.GetStatus(panda) != ShaderSuiteInstaller.Status.NotInstalled,
                    ShaderSuiteInstaller.GetStatus(panda).ToString());

                Check("users-nb-no-throw", ShaderSuiteInstaller.FindUsers(nb) != null, $"count={ShaderSuiteInstaller.FindUsers(nb).Count}");
                Check("users-panda-no-throw", ShaderSuiteInstaller.FindUsers(panda) != null, $"count={ShaderSuiteInstaller.FindUsers(panda).Count}");

                // unitypackage 解析（只读，不写入项目）
                var arui = suites.Find(s => s.id == "arui");
                var ase = suites.Find(s => s.id == "ase");
                var aruiEntries = UnityPackageReader.Read(arui.sourcePath);
                Check("arui-parse", aruiEntries.Count >= 2, $"entries={aruiEntries.Count}");
                Check("arui-shader-path", aruiEntries.Any(e => e.path.EndsWith("AruiShader1_0_BuiltIn.shader") && e.asset != null && e.asset.Length > 0));
                var aseEntries = UnityPackageReader.Read(ase.sourcePath);
                Check("ase-parse", aseEntries.Count > 500, $"entries={aseEntries.Count}");
                Check("ase-paths", aseEntries.Count(e => e.path.StartsWith("Assets/AmplifyShaderEditor/")) > 500,
                    $"under-folder={aseEntries.Count(e => e.path.StartsWith("Assets/AmplifyShaderEditor/"))}");

                // 阿瑞若已存在于项目（用户此前导入过）→ 应可收编；不存在则跳过
                ShaderSuiteInstaller.ForgetRecord("arui");
                var aruiStatus = ShaderSuiteInstaller.GetStatus(arui);
                Debug.Log($"VFXHUB_SHADERSUITE INFO: arui-status={aruiStatus}");
                if (aruiStatus == ShaderSuiteInstaller.Status.PresentUnmanaged)
                {
                    var adoptAruiError = ShaderSuiteInstaller.Adopt(arui);
                    Check("arui-adopt", adoptAruiError == null, adoptAruiError);
                    var aruiRecord = ShaderSuiteInstaller.FindRecord("arui");
                    Check("arui-record-files", aruiRecord != null && aruiRecord.files.Count > 0, $"files={(aruiRecord == null ? -1 : aruiRecord.files.Count)}");
                    Debug.Log($"VFXHUB_SHADERSUITE INFO: arui users={ShaderSuiteInstaller.FindUsers(arui).Count}");
                    ShaderSuiteInstaller.ForgetRecord("arui");
                }

                // 收编→记录→遗忘 往返，不触碰任何项目文件
                ShaderSuiteInstaller.ForgetRecord("nb");
                Check("adopt-before", ShaderSuiteInstaller.FindRecord("nb") == null);
                var adoptError = ShaderSuiteInstaller.Adopt(nb);
                Check("adopt", adoptError == null, adoptError);
                Check("record-exists", ShaderSuiteInstaller.FindRecord("nb") != null);
                Check("status-installed", ShaderSuiteInstaller.GetStatus(nb) == ShaderSuiteInstaller.Status.Installed);
                ShaderSuiteInstaller.ForgetRecord("nb");
                Check("record-forgotten", ShaderSuiteInstaller.FindRecord("nb") == null);
            }
            catch (Exception e)
            {
                Debug.Log($"VFXHUB_SHADERSUITE FAIL: exception {e}");
                failures.Add("exception " + e.Message);
            }

            if (failures.Count > 0)
                throw new Exception($"ShaderSuiteSelfTest failed: {string.Join("; ", failures)}");
            Debug.Log("VFXHUB_SHADERSUITE ALL PASS");
        }
    }
}

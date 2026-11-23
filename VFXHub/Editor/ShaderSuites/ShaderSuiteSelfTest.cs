using System;
using System.Collections.Generic;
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

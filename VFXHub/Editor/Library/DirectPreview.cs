using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace VFXHub
{
    internal static class DirectPreview
    {
        // Index on the UI thread, then render only missing cards, one at a time.
        // Request serializes both clients and rechecks the cache after waiting.
        internal static async Task FillNew(string root, IEnumerable<EntryManifest> entries, Action<string> issue = null){
            foreach(var m in entries){
                if(string.IsNullOrEmpty(m.archivePath)||!m.rootAssets.Any(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))||ClipInfo.Read(root,m)!=null)continue;
                try{await Request(root,m);}
                catch(Exception e){issue?.Invoke(m.name+" · "+e.Message);}
            }
        }
        internal static Task<ClipInfo> Request(string root,EntryManifest m,CancellationToken cancel=default)
        {
#if UNITY_EDITOR
            var editor=UnityEditor.EditorApplication.applicationPath;
            var plugin=VfxLibrary.PkgRoot;
#else
            var editor=Environment.GetEnvironmentVariable("FXHUB_UNITY")??@"D:\UNITY\2022.3.62f3c1\Editor\Unity.exe";
            var plugin=Path.GetFullPath(Path.Combine(root,"..","VFXHub"));
            for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir!=null && !File.Exists(Path.Combine(plugin,"package.json"));dir=dir.Parent)
                plugin=Path.Combine(dir.FullName,"VFXHub");
#endif
            return Task.Run(()=>{
                using var gate=new Mutex(false,"VFXHub-Preview-2");
                try{
                    var wait=Stopwatch.StartNew();
                    while(!gate.WaitOne(150)){
                        cancel.ThrowIfCancellationRequested();
                        if(wait.Elapsed>TimeSpan.FromMinutes(4))throw new IOException("预览队列繁忙");
                    }
                }
                catch(AbandonedMutexException){}
                try{
                    // Cancel queued hover requests only. A running capture can still populate the shared cache.
                    cancel.ThrowIfCancellationRequested();
                    var clip=ClipInfo.Read(root,m);
                    if(clip!=null)return clip;
                    if(!File.Exists(editor)||!File.Exists(Path.Combine(plugin,"Editor","DirectWorker.cs")))
                        throw new IOException("未找到 Unity 或 VFXHub，请检查 FXHUB_UNITY 和插件目录");
                    var previews=Path.Combine(root,"preview-cache");
                    if(Directory.Exists(previews)&&new DirectoryInfo(previews).EnumerateFiles("*.png",SearchOption.AllDirectories).Sum(f=>f.Length)>=512L*1024*1024)
                        throw new IOException("预览缓存达到 512 MiB，已停止新增，已有文件保留");
                    var parent=Path.Combine(Path.GetTempPath(),"VFXHub-Preview");
                    var work=Path.Combine(parent,Guid.NewGuid().ToString("N"));
                    var cache=Path.Combine(root,"preview-cache",m.id);
                    Directory.CreateDirectory(cache);
                    var log=Path.Combine(cache,"worker.log");
                    Directory.CreateDirectory(work);
                    try{
                        Directory.CreateDirectory(Path.Combine(work,"Assets"));
                        Directory.CreateDirectory(Path.Combine(work,"Packages"));
                        Directory.CreateDirectory(Path.Combine(work,"ProjectSettings"));
                        File.WriteAllText(Path.Combine(work,"ProjectSettings","ProjectVersion.txt"),"m_EditorVersion: 2022.3.62f3c1\n");
                        var data=DirectPackage.Resolve(m);
                        bool grab=data.Values.Any(x=>x.path.EndsWith(".shader",StringComparison.OrdinalIgnoreCase)&&
                            System.Text.RegularExpressions.Regex.IsMatch(System.Text.Encoding.UTF8.GetString(x.asset),@"\bGrabPass\s*\{"));
                        bool urp=!grab&&m.pipeline.Contains("URP");
                        var modules=new[]{"particlesystem","animation","physics","audio","imgui","imageconversion","jsonserialize"};
                        File.WriteAllText(Path.Combine(work,"Packages","manifest.json"),
                            "{\"dependencies\":{\"com.wangshihan.vfxhub\":\"file:"+plugin.Replace('\\','/')+"\","+
                            (urp?"\"com.unity.render-pipelines.universal\":\"14.0.12\",":"")+string.Join(",",modules.Select(n=>"\"com.unity.modules."+n+"\":\"1.0.0\""))+"}}");
                        foreach(var x in data.Values){
                            var ext=Path.GetExtension(x.path).ToLowerInvariant();
                            if(!new[]{".prefab",".mat",".png",".jpg",".jpeg",".tga",".fbx",".obj",".asset",".shader",".shadergraph",".shadersubgraph",".hlsl",".cginc",".anim",".controller",".psd",".exr"}.Contains(ext))
                                throw new IOException("自动预览不加载 "+ext+" 文件 · "+Path.GetFileName(x.path));
                            var dest=Path.GetFullPath(Path.Combine(work,x.path));
                            if(!dest.StartsWith(Path.Combine(work,"Assets")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                                throw new IOException("原包路径无效");
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            File.WriteAllBytes(dest,x.asset);
                            File.WriteAllBytes(dest+".meta",x.meta);
                        }
                        File.WriteAllLines(Path.Combine(work,"fxhub-job.txt"),new[]{Path.GetFullPath(root),urp?"URP":"Built-in",m.id});
                        using var p=Process.Start(new ProcessStartInfo(editor,
                            "-batchmode -projectPath \""+work+"\" -executeMethod VFXHub.PreviewQueue.Run -logFile \""+log+"\""){
                                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
                        if(!p.WaitForExit(urp?420000:180000)){p.Kill();p.WaitForExit();throw new IOException("预览超时");}
                        if(p.ExitCode!=0)throw new IOException("录制失败，见 "+log);
                        return ClipInfo.Read(root,m)??throw new IOException(ClipInfo.Status(root,m));
                    }finally{
                        if(Path.GetDirectoryName(Path.GetFullPath(work))==Path.GetFullPath(parent) &&
                           (File.GetAttributes(work)&FileAttributes.ReparsePoint)==0)
                            Directory.Delete(work,true);
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception e){ClipInfo.SetStatus(root,m,"预览失败 · "+e.Message);throw;}
                finally{gate.ReleaseMutex();}
            });
        }
    }
}

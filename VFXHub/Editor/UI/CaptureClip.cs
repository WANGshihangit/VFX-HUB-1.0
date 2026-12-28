using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VFXHub
{
    public static partial class VfxThumbnailCapture
    {
        static bool running;
        internal static string Cache(string id)=>Path.Combine(VfxLibrary.RootPath,"preview-cache",id);
        internal static void Record(string path,string id,Action<string> done){
            if(running){done("已有录制任务");return;}
            var lib=VfxLibrary.RootPath;
            var cacheRoot=Path.Combine(lib,"preview-cache");
            if(Directory.Exists(cacheRoot)&&new DirectoryInfo(cacheRoot).EnumerateFiles("*.png",SearchOption.AllDirectories).Sum(f=>f.Length)>=512L*1024*1024){
                done("预览缓存达到 512 MiB，已停止新增，已有文件保留");return;
            }
            var m=VfxLibrary.ReadManifest(id);
            if(m==null){done("库条目不存在");return;}
            if(string.IsNullOrEmpty(path)){done("当前工程未导入 Prefab");return;}
            foreach(var f in m.files){
                var existing=AssetDatabase.GUIDToAssetPath(f.guid);
                var src=Path.Combine(VfxLibrary.EntryFolder(id),"files",f.relPath);
                if(!File.Exists(existing)){done("当前工程未导入："+f.relPath);return;}
                if(!File.Exists(src)||!VfxPackager.FilesEqual(existing,src)||
                    !File.Exists(src+".meta")||!File.Exists(existing+".meta")||VfxImporter.Meta(existing)!=VfxImporter.Meta(src)){
                    done("缺失或版本不同，无法补录："+f.relPath);return;
                }
            }
            var version=m.savedAt+"."+m.revision;
            var folder=Path.Combine(Cache(id),Guid.NewGuid().ToString("N"));
            Run(Capture(path,folder),error=>{
                if(error==null && lib!=VfxLibrary.RootPath)error="资源库已切换";
                if(error==null && lib==VfxLibrary.RootPath){
                    using var guard=LibraryFiles.Lock(lib);
                    var current=VfxLibrary.ReadManifest(id);
                    if(current!=null && current.savedAt+"."+current.revision==version){
                        Link(id,folder,current);
                    }else error="录制期间条目已变化";
                }
                done(error);
            });
        }
        internal static void Link(string id,string folder,EntryManifest m){
            if(!int.TryParse(File.ReadAllText(Path.Combine(folder,"frames.txt")),out int n)||n<1||n>1440)
                throw new IOException("无效帧数");
            for(int i=0;i*16<n;i++)if(!File.Exists(Path.Combine(folder,i+".png")))throw new IOException("图集缺失");
            Directory.CreateDirectory(Cache(id));
            var parent=Path.GetFullPath(Cache(id));
            var location=Path.GetFullPath(folder);
            if(Path.GetDirectoryName(location)==parent) location=Path.GetFileName(location);
            LibraryFiles.WriteText(Path.Combine(parent,"link.txt"),m.savedAt+"."+m.revision+"\n"+location);
        }
        internal static void Run(IEnumerator task,Action<string> done){
            running=true;
            void Stop(){
                EditorApplication.update-=Tick;
                AssemblyReloadEvents.beforeAssemblyReload-=Stop;
                (task as IDisposable)?.Dispose();
                running=false;
            }
            void Tick(){
                string error=null;
                try{if(task.MoveNext())return;}catch(Exception e){error=e.Message;Debug.LogException(e);}
                Stop();
                done(error);
            }
            AssemblyReloadEvents.beforeAssemblyReload+=Stop;
            EditorApplication.update+=Tick;
        }
        static string PreviewIssue(GameObject source){
            if(!UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline&&!UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline&&!QualitySettings.renderPipeline)return null;
            foreach(var r in source.GetComponentsInChildren<Renderer>(true)){

                foreach(var mat in r.sharedMaterials){
                    if(!mat||!mat.shader)continue;
                    var path=AssetDatabase.GetAssetPath(mat.shader);
                    if(path.EndsWith(".shader",StringComparison.OrdinalIgnoreCase)&&File.Exists(path)
                        &&System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path),@"\bGrabPass\s*\{"))
                        return mat.name+" 使用 Built-in GrabPass，当前管线不支持该预览";
                }
            }
            return null;
        }
        internal static IEnumerator Capture(string path,string folder){
            var source=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(!source)throw new IOException("当前工程无法加载 Prefab："+path);
            var issue=PreviewIssue(source);
            if(issue!=null)throw new IOException(issue);
            var scene=EditorSceneManager.NewPreviewScene();
            var rt=RenderTexture.GetTemporary(256,256,24);
            var page=new Texture2D(1024,1024,TextureFormat.RGB24,false);
            var frame=new Texture2D(256,256,TextureFormat.RGB24,false);
            try{
                var go=(GameObject)PrefabUtility.InstantiatePrefab(source,scene);
                SetLayerRecursively(go,PreviewLayer);
                var ps=go.GetComponentsInChildren<ParticleSystem>();
                var lamp=EditorUtility.CreateGameObjectWithHideFlags("Preview Light",HideFlags.HideAndDontSave,typeof(Light));
                SceneManager.MoveGameObjectToScene(lamp,scene);
                lamp.transform.rotation=Quaternion.Euler(50,-30,0);
                lamp.GetComponent<Light>().type=LightType.Directional;
                lamp.GetComponent<Light>().cullingMask=1<<PreviewLayer;
                var rs=go.GetComponentsInChildren<Renderer>();
                if(rs.Length==0)throw new IOException("缺少 Renderer");
                var camGo=EditorUtility.CreateGameObjectWithHideFlags("Clip",HideFlags.HideAndDontSave,typeof(Camera));
                SceneManager.MoveGameObjectToScene(camGo,scene);
                var cam=camGo.GetComponent<Camera>();
                cam.enabled=false;
                cam.scene=scene;
                cam.cullingMask=1<<PreviewLayer;
                cam.targetTexture=rt;
                cam.clearFlags=CameraClearFlags.SolidColor;
                cam.backgroundColor=new Color(.16f,.16f,.16f,1);
                cam.orthographic=true;
                float duration=3;
                foreach(var p in ps){
                    var main=p.main;
                    p.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                    p.randomSeed=123u+(uint)Array.IndexOf(ps,p);
                    float end=main.startDelay.constantMax+(main.loop?3:main.duration+main.startLifetime.constantMax);
                    duration=Mathf.Max(duration,end/Mathf.Max(.01f,main.simulationSpeed));
                }
                int n=Mathf.CeilToInt(duration*12);
                if(n>1440)throw new IOException("时长超过 120 秒，请检查生命周期");
                Bounds bounds=new Bounds(go.transform.position,Vector3.one*.01f);
                void Step(int i){
                    foreach(var p in ps)p.Simulate(i==0?.025f:1f/12,false,i==0,false);
                }
                for(int i=0;i<n;i++){
                    Step(i);
                    foreach(var r in rs)if(r.enabled&&r.bounds.size.sqrMagnitude>0)bounds.Encapsulate(r.bounds);
                    if(i%24==23)yield return null;
                }
                float radius=Mathf.Max(.1f,bounds.extents.magnitude);
                cam.transform.position=bounds.center+new Vector3(.6f,.85f,-2)*radius;
                cam.transform.LookAt(bounds.center);
                cam.orthographicSize=radius*1.04f;
                cam.nearClipPlane=.001f;
                cam.farClipPlane=radius*6;
                void Read(){
                    var old=RenderTexture.active;
                    try{
                        cam.Render();
                        RenderTexture.active=rt;
                        frame.ReadPixels(new Rect(0,0,256,256),0,0);
                    }finally{RenderTexture.active=old;}
                }
                int left=256,right=0,top=0,bottom=256;
                for(int sample=0;sample<n;sample++){
                    Step(sample);
                    if(sample>12&&sample%4!=0)continue;
                    Read();
                    var colors=frame.GetPixels32();
                    var bg=colors[0];
                    for(int k=0;k<colors.Length;k++){
                        var c=colors[k];
                        if(Math.Abs(c.r-bg.r)+Math.Abs(c.g-bg.g)+Math.Abs(c.b-bg.b)<24)continue;
                        left=Math.Min(left,k%256);right=Math.Max(right,k%256);
                        top=Math.Max(top,k/256);bottom=Math.Min(bottom,k/256);
                    }
                    if(sample%8==0)yield return null;
                }
                if(right>left){
                    cam.transform.position+=(cam.transform.right*(left+right-255)+cam.transform.up*(top+bottom-255))*cam.orthographicSize/256;
                    cam.orthographicSize*=Mathf.Clamp((Math.Max(right-left,top-bottom)+6)/205f,.055f,1f);
                }
                if(Application.isBatchMode && path.Contains("Ice_Shield")){
                    for(int j=0;j<9;j++)Step(j);
                    Read();
                    var frozen=frame.GetPixels32();
                    double until=EditorApplication.timeSinceStartup+.38;
                    while(EditorApplication.timeSinceStartup<until)yield return null;
                    Read();
                    var newer=frame.GetPixels32();
                    Debug.Log("FROZEN particles changedPixels="+Enumerable.Range(0,newer.Length).Count(k=>!newer[k].Equals(frozen[k])));
                }
                Directory.CreateDirectory(folder);
                double next=0;
                long best=0;
                byte[] cover=null;
                int changes=0;
                Color32[] last=null;
                for(int i=0;i<n;i++){
                    while(EditorApplication.timeSinceStartup<next)yield return null;
                    next=EditorApplication.timeSinceStartup+1d/12;
                    Step(i);
                    Read();
                    var pixels=frame.GetPixels32();
                    long score=0,delta=0;
                    for(int k=0;k<pixels.Length;k+=3){
                        var c=pixels[k];var b=pixels[0];
                        score+=Math.Abs(c.r-b.r)+Math.Abs(c.g-b.g)+Math.Abs(c.b-b.b);
                        if(last!=null)delta+=Math.Abs(c.r-last[k].r)+Math.Abs(c.g-last[k].g)+Math.Abs(c.b-last[k].b);
                    }
                    if(delta>100)changes++;
                    last=pixels;
                    if(score>best){best=score;cover=frame.EncodeToPNG();}
                    page.SetPixels(i%4*256,(3-i%16/4)*256,256,256,frame.GetPixels());
                    if(i%16==15||i==n-1){
                        File.WriteAllBytes(Path.Combine(folder,i/16+".png"),page.EncodeToPNG());
                        if(i<n-1)page.SetPixels32(new Color32[1024*1024]);
                    }
                }
                cam.targetTexture=null;
                if(best==0||changes==0)throw new IOException("空白或静止，检查材质、时间及管线");
                File.WriteAllBytes(Path.Combine(folder,"cover.png"),cover);
                File.WriteAllText(Path.Combine(folder,"frames.txt"),n.ToString());
                Debug.Log($"CLIP {path} frames={n} changed={changes} size={Directory.GetFiles(folder).Sum(f=>new FileInfo(f).Length)} radius={radius}");
            }finally{
                EditorSceneManager.ClosePreviewScene(scene);
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(page);
                Object.DestroyImmediate(frame);
            }
        }
        [MenuItem("Window/VFX Hub/补齐缺失预览")]
        public static async void BackfillExisting(){
            var root=VfxLibrary.RootPath;
            foreach(var m in VfxLibrary.ListEntries()){
                if(root!=VfxLibrary.RootPath)return;
                if(string.IsNullOrEmpty(m.archivePath)||!m.rootAssets.Any(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))||ClipInfo.Read(root,m)!=null)continue;
                try{await DirectPreview.Request(root,m);}
                catch(Exception ex){Debug.LogWarning("FX Hub "+m.name+" · "+ex.Message);}
                foreach(var w in Resources.FindObjectsOfTypeAll<VFXHubWindow>())w.RefreshClips();
            }
        }
        public static void CheckFive(){
            var dir=Path.GetFullPath(Path.Combine(VfxLibrary.PkgRoot,"../VFXLibrary/entries"));
            foreach(var file in Directory.GetFiles(dir,"manifest.json",SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetDirectories(dir).Select(d=>Path.Combine(d,"manifest.json")).Where(File.Exists))){
                var m=JsonUtility.FromJson<EntryManifest>(File.ReadAllText(file));
                if(!m.rootAssets.Any(r=>r.EndsWith("/Water_Explosion.prefab")||r.EndsWith("/Ice_Shield.prefab")||r.EndsWith("/Hit_01.prefab")||r.EndsWith("/Bubbles_Vertical_Loop.prefab"))) continue;
                var watch=System.Diagnostics.Stopwatch.StartNew();
                int matched=0,missing=0,diff=0;
                foreach(var f in m.files){
                    var asset=AssetDatabase.GUIDToAssetPath(f.guid);
                    var src=Path.Combine(Path.GetDirectoryName(file),"files",f.relPath);
                    if(!File.Exists(asset)){missing++;continue;}
                    if(VfxPackager.FilesEqual(asset,src)&&File.ReadAllText(asset+".meta")==File.ReadAllText(src+".meta"))matched++;
                    else diff++;
                }
                Debug.Log($"CHECK {m.name} {watch.ElapsedMilliseconds}ms matched={matched} missing={missing} different={diff}");
            }
        }
        public static void ProbeThree(){
            int index=0,failed=0;
            var root=Path.Combine(VfxLibrary.PkgRoot,"../logs/Clips-"+DateTime.Now.ToString("MMddHHmmss"));
            void Next(string error){
                if(error!=null){Debug.LogError(error);failed++;}
                if(index==3){
                    try{
                        CheckFive();
                    }catch(Exception e){Debug.LogException(e);failed++;}
                    EditorApplication.Exit(failed);return;
                }
                var name=new[]{"Water_Explosion","Totem fire","Ice_Shield"}[index++];
                var path=Directory.GetFiles("Assets",name+".prefab",SearchOption.AllDirectories).Single().Replace('\\','/');
                Run(Capture(path,Path.Combine(root,name)),Next);
            }
            Next(null);
        }
    }
}

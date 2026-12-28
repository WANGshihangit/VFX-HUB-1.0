using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VFXHub
{
    public static class PreviewQueue
    {
        public static void Configure(bool urp){
            if(!Application.isBatchMode||!File.Exists("fxhub-job.txt"))throw new IOException("仅限独立预览工程");
            if(!urp){
                if(GraphicsSettings.defaultRenderPipeline||QualitySettings.renderPipeline)throw new IOException("需要 Built-in 空工程");
                return;
            }
            var type=Type.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset, Unity.RenderPipelines.Universal.Runtime",true);
            var create=type.GetMethods().First(x=>x.IsStatic&&x.Name=="Create"&&x.GetParameters().Length==1);
            var asset=(RenderPipelineAsset)create.Invoke(null,new object[]{null});
            GraphicsSettings.defaultRenderPipeline=asset;
            QualitySettings.renderPipeline=asset;
        }

        public static void Run(){
            try{
                var job=File.ReadAllLines("fxhub-job.txt");
                Configure(job[1]=="URP");
                VfxSettings.WorkerRoot=job[0];
                int next=2;
                void Next(){
                    EditorApplication.update-=Next;
                    if(next>=job.Length){Debug.Log("FXHUB QUEUE DONE");EditorApplication.Exit(0);return;}
                    var id=job[next++];
                    var m=VfxLibrary.ReadManifest(id);
                    string folder=null;
                    void Finish(string error){
                        try{
                            if(error==null){
                                using var guard=LibraryFiles.Lock(job[0]);
                                var current=VfxLibrary.ReadManifest(id);
                                if(current?.archiveHash!=m.archiveHash||current.revision!=m.revision)throw new IOException("录制期间原包或条目已变化");
                                VfxThumbnailCapture.Link(id,folder,current);
                                ClipInfo.SetStatus(job[0],m,job[1]+" 录制完成");
                                Debug.Log("FXHUB RECORDED "+m.name);
                            }
                        }catch(Exception ex){error=ex.Message;}
                        if(error!=null){
                            Debug.LogWarning("FXHUB SKIP "+id+" "+error);
                            if(m!=null)ClipInfo.SetStatus(job[0],m,"预览失败 · "+error);
                        }
                        EditorApplication.update+=Next;
                    }
                    try{
                        if(m==null)throw new IOException("找不到条目");
                        var f=m.files.First(x=>m.rootAssets.Contains(x.relPath)&&x.assetType=="prefab");
                        var path=AssetDatabase.GUIDToAssetPath(f.guid);
                        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if(!prefab)throw new IOException("无法加载 "+f.relPath);
                        foreach(var r in prefab.GetComponentsInChildren<Renderer>(true))
                            foreach(var mat in r.sharedMaterials)
                                if(mat&&(!mat.shader||mat.shader.name.Contains("InternalErrorShader")||ShaderUtil.ShaderHasError(mat.shader)))
                                    throw new IOException("材质 Shader 不可用 · "+mat.name);
                        folder=Path.Combine(VfxThumbnailCapture.Cache(id),Guid.NewGuid().ToString("N"));
                        VfxThumbnailCapture.Run(VfxThumbnailCapture.Capture(path,folder),Finish);
                    }catch(Exception e){Finish(e.Message);}
                }
                EditorApplication.delayCall+=Next;
            }catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
        }
    }
}

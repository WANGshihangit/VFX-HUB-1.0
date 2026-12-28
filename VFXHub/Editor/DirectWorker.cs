using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VFXHub
{
    public static class DirectWorker
    {
        static void Fail(Exception e){ Debug.LogException(e); EditorApplication.Exit(1); }
        public static void Run()
        {
            try
            {
                if(!Application.isBatchMode || !File.Exists("fxhub-job.txt")) throw new IOException("需要独立录制工程");
                var job=File.ReadAllLines("fxhub-job.txt");
                VfxSettings.WorkerRoot=job[0];
                if(job[1]=="verify"){Verify(job[2]);return;}
                if(job[1]=="test"){Test(job[2]);return;}
                var m=VfxLibrary.ReadManifest(job[1]);
                if(m==null || string.IsNullOrEmpty(m.archivePath) || !CanPreview(m))
                    throw new IOException("此包不支持自动预览");
                var report=VfxImporter.ImportEntry(m.id,"Assets/Preview",null,true);
                if(report.warnings.Count>0)throw new IOException(string.Join("\n",report.warnings));
                var path=AssetDatabase.GUIDToAssetPath(m.files.First(f=>m.rootAssets.Contains(f.relPath)).guid);
                var folder=Path.Combine(VfxThumbnailCapture.Cache(m.id),Guid.NewGuid().ToString("N"));
                VfxThumbnailCapture.Run(VfxThumbnailCapture.Capture(path,folder),error=>{
                    try{
                        if(error!=null)throw new IOException(error);
                        using var guard=LibraryFiles.Lock(job[0]);
                        if(VfxLibrary.ReadManifest(m.id)?.archiveHash!=m.archiveHash)throw new IOException("来源已变化");
                        VfxThumbnailCapture.Link(m.id,folder,m);
                        Debug.Log("FXHUB_CAPTURE "+folder);
                        EditorApplication.Exit(0);
                    }catch(Exception e){Fail(e);}
                });
            }catch(Exception e){Fail(e);}
        }
        static bool CanPreview(EntryManifest m)
        {
            var types=new[]{"prefab","mat","png","jpg","tga","fbx","obj","shader","shadergraph","shadersubgraph","hlsl","cginc","anim","controller","psd","exr","asset"};
            return m.files.All(f=>types.Contains(Path.GetExtension(f.relPath).TrimStart('.').ToLowerInvariant()));
        }

        static void Verify(string source)
        {
            var cards=DirectPackage.Register(VfxLibrary.RootPath,source);
            var m=cards.OrderByDescending(x=>x.files.Count).First();
            var clip=ClipInfo.Read(VfxLibrary.RootPath,m)??throw new IOException("没有桌面缓存");
            var atlas=new Texture2D(2,2);
            for(int i=0;i<clip.count;i+=16)
                if(!atlas.LoadImage(File.ReadAllBytes(clip.Page(i)))||atlas.width!=1024||atlas.height!=1024)
                    throw new IOException("图集无法解码");
            UnityEngine.Object.DestroyImmediate(atlas);
            Debug.Log("FXHUB_SHARED frames="+clip.count+" "+clip.folder);
            var window=ScriptableObject.CreateInstance<VFXHubWindow>();
            try{window.CheckPlayback(m);}finally{UnityEngine.Object.DestroyImmediate(window);}
            var job=new ScenePlacement{entry=m.id,library=VfxLibrary.RootPath,target="Assets/Cancelled"};
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(ScenePlacement.Key,job);
            ScenePlacement.HandleDrag(null,new Event{type=EventType.DragUpdated});
            ScenePlacement.HandleDrag(null,new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
            if(Directory.Exists(job.target)||DragAndDrop.GetGenericData(ScenePlacement.Key)!=null)
                throw new IOException("取消失败");
            Debug.Log("FXHUB_CANCEL ok");
            var reused=0;
            foreach(var card in cards){
                var r=VfxImporter.ImportEntry(card.id,"Assets/Test",null,true);
                if(r.warnings.Count>0)throw new IOException(card.name+" "+string.Join(",",r.warnings));
                reused+=r.reused.Count;
                var guid=card.files.Single(f=>card.rootAssets.Contains(f.relPath)).guid;
                var paths=AssetDatabase.GetDependencies(AssetDatabase.GUIDToAssetPath(guid));
                if(card.files.Any(f=>!paths.Contains(AssetDatabase.GUIDToAssetPath(f.guid))))
                    throw new IOException("依赖不符 "+card.name);
                foreach(var f in card.files.Where(f=>f.assetType=="mat")){
                    var mat=AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(f.guid));
                    if(!mat||!mat.shader||mat.shader.name.Contains("Error"))throw new IOException(f.relPath);
                }
            }
            Debug.Log("FXHUB_ALL cards="+cards.Count+" unique="+cards.SelectMany(c=>c.files).Select(f=>f.guid).Distinct().Count()+" reused="+reused);
            EditorApplication.Exit(0);
        }

        static void Test(string source)
        {
            var cards=DirectPackage.Register(VfxLibrary.RootPath,source);
            if(cards.Count!=29 || cards.Any(m=>Directory.Exists(Path.Combine(VfxLibrary.EntryFolder(m.id),"files")) ||
                m.files.Any(f=>File.Exists(AssetDatabase.GUIDToAssetPath(f.guid)))))
                throw new IOException("索引或隔离检查失败");
            var m=cards.OrderByDescending(x=>x.files.Count).First();
            Debug.Log("FXHUB_INDEX "+cards.Count+" "+m.id+" "+m.name+" "+m.files.Count);
            var scene=SceneManager.GetActiveScene();
            var job=new ScenePlacement{entry=m.id,guid=m.files.First(f=>m.rootAssets.Contains(f.relPath)).guid,
                library=VfxLibrary.RootPath,target="Assets/Test",handle=scene.handle,path=scene.path,point=Vector3.one};
            var before=scene.rootCount;
            // This fixture may run only in a clean batch test project.
            if(Directory.EnumerateFileSystemEntries("Assets").Any())throw new IOException("需要空白测试工程");
            const string fixture="Assets/FxHubConflict.txt";
            const string sentinel="FX Hub test only";
            File.WriteAllText(fixture,sentinel);
            File.WriteAllText(fixture+".meta","fileFormatVersion: 2\nguid: "+job.guid+"\n");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var conflict=VfxImporter.ImportEntry(m.id,"Assets/Conflict",null,true);
            if(!conflict.warnings.Any(w=>w.Contains("GUID")) || Directory.Exists("Assets/Conflict") ||
                File.ReadAllText(fixture)!=sentinel || conflict.imported.Count!=0)
                throw new IOException("冲突保护失败");
            Debug.Log("FXHUB_CONFLICT no writes");
            if(!AssetDatabase.DeleteAsset(fixture))throw new IOException("测试冲突文件清理失败");
            void Check(int pass){
                try{
                    if(scene.rootCount!=before+pass || !Selection.activeGameObject || Selection.activeGameObject.transform.position!=Vector3.one)
                        throw new IOException("放置失败 "+pass);
                    var deps=AssetDatabase.GetDependencies(AssetDatabase.GUIDToAssetPath(job.guid));
                    foreach(var f in m.files){
                        var path=AssetDatabase.GUIDToAssetPath(f.guid);
                        if(!deps.Contains(path))throw new IOException("依赖未解析 "+f.relPath);
                        if(f.assetType=="mat"){
                            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
                            if(!mat || !mat.shader || mat.shader.name.Contains("Error"))throw new IOException(path);
                        }
                    }
                    if(Directory.GetFiles(job.target,"*",SearchOption.AllDirectories).Count(p=>!p.EndsWith(".meta"))!=m.files.Count)
                        throw new IOException("额外文件");
                    Debug.Log("FXHUB_PLACED "+pass+" deps="+deps.Length);
                    if(pass==1){job.Import();EditorApplication.delayCall+=()=>Check(2);}
                    else EditorApplication.Exit(0);
                }catch(Exception e){Fail(e);}
            }
            job.Import();
            EditorApplication.delayCall+=()=>Check(1);
        }
    }
}

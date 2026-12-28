using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class ImportReport
    {
        public List<string> imported = new List<string>();
        public List<string> reused = new List<string>();
        public bool cancelled;
        public List<string> differences = new List<string>();
        public List<string> skipped = new List<string>();
        public List<string> warnings = new List<string>();
    }

    public static class VfxImporter
    {
        // Retain the public entry point for callers using the previous API.
        public static string DefaultTargetFolder(EntryManifest manifest) => VfxSettings.TargetFolder;

        internal static void ValidateTarget(string path)
        {
            if(path!="Assets"&&!path.StartsWith("Assets/"))throw new IOException("请选择项目 Assets 内目录");
            string current="";
            foreach(var part in path.Split('/')){
                if(part.Length==0||part.TrimEnd(' ','.')!=part||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                    throw new IOException("非法路径 "+path);
                current=Path.Combine(current,part);
                if(Directory.Exists(current)&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("禁止链接目录 "+current);
            }
        }
        static string Source(string id,EntryFileRecord f){
            ValidateTarget(f.relPath);
            if(!f.relPath.StartsWith("Assets/")||id.Contains("/")||id.Contains("\\")||id.Contains(".."))throw new IOException("非法路径");
            return Path.Combine(VfxLibrary.EntryFolder(id),"files",f.relPath);
        }
        internal static string Meta(string path)=>string.Join("\n",File.ReadLines(path+".meta").Where(l=>!l.StartsWith("timeCreated:")));
        static string MetaBytes(byte[] bytes){
            using var reader=new StreamReader(new MemoryStream(bytes));
            var lines=new List<string>();
            while(reader.ReadLine() is string line)
                if(!line.StartsWith("timeCreated:"))lines.Add(line);
            return string.Join("\n",lines);
        }
        static string Group(string ext)=>ext.ToLowerInvariant() switch{
            "prefab"=>"Prefabs",
            "mat" or "physicmaterial" or "physicsmaterial2d"=>"Materials",
            "png" or "jpg" or "jpeg" or "tga" or "psd" or "exr" or "hdr" or "tif" or "tiff" or "bmp" or "gif" or "dds" or "cubemap" or "rendertexture" or "spriteatlas"=>"Textures",
            "fbx" or "obj" or "dae" or "blend" or "3ds" or "mesh" or "abc"=>"Models",
            "shader" or "shadergraph" or "shadersubgraph" or "cginc" or "hlsl" or "hlslinc" or "glslinc" or "compute" or "raytrace" or "shaderinclude"=>"Shaders",
            "anim" or "controller" or "overridecontroller" or "mask" or "playable" or "avatar"=>"Animations",
            "cs" or "asmdef" or "asmref" or "dll" or "rsp"=>"Scripts",
            _=>"Other"};

        static string Kind(EntryFileRecord f)=>Group(Path.GetExtension(f.relPath).TrimStart('.'));

        internal static bool ConfirmKeep(string details){
            if(Application.isBatchMode)return false;
            return EditorUtility.DisplayDialog("FX Hub · 同一 GUID 的资源内容不同",
                details+"\n\n继续将使用项目现有版本，效果可能与原包不同。不会覆盖或复制冲突资源。",
                "保留项目资源并继续","取消");
        }
        public static ImportReport ImportEntry(string entryId, string targetFolder, HashSet<string> selectedRelPaths = null,bool strict=false,System.Func<string,bool> keepProject=null)
        {
            var report = new ImportReport();
            var finalPaths = new Dictionary<string, string>();
            using var guard=LibraryFiles.Lock(VfxLibrary.RootPath);
            var manifest = VfxLibrary.ReadManifest(entryId);
            if (manifest == null)
            {
                report.warnings.Add($"找不到条目：{entryId}");
                return report;
            }

            var files = manifest.files
                .Where(f => selectedRelPaths == null || selectedRelPaths.Contains(f.relPath))
                .ToList();

            var textureOnly=selectedRelPaths!=null && files.Count>0 && files.All(f=>Kind(f)=="Textures");
            try {
                ValidateTarget(targetFolder);
                var archive=string.IsNullOrEmpty(manifest.archivePath)?null:DirectPackage.Resolve(manifest);
                if(archive!=null&&selectedRelPaths==null)files=manifest.files.ToList();
                strict |= archive!=null;
                var jobs=new List<(string src,string dest,string rel)>();
                var used=new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
                var ids=new HashSet<string>();
                var conflicts=new List<string>();
                var scriptTree=manifest.files.Any(f=>f.relPath.EndsWith(".asmdef",System.StringComparison.OrdinalIgnoreCase)
                    || f.relPath.EndsWith(".asmref",System.StringComparison.OrdinalIgnoreCase));
                var shaderTree=!textureOnly&&manifest.files.Any(f=>Kind(f)=="Shaders" &&
                    (f.relPath.EndsWith("inc",System.StringComparison.OrdinalIgnoreCase) ||
                     f.relPath.EndsWith(".hlsl",System.StringComparison.OrdinalIgnoreCase) ||
                     (archive!=null ? System.Text.Encoding.UTF8.GetString(archive[f.relPath].asset)
                        : File.ReadAllText(Source(entryId,f))).Contains("#include")));
                foreach(var f in files){
                    var src=Source(entryId,f);
                    if(!ids.Add(f.guid)||archive==null&&(!File.Exists(src)||!File.Exists(src+".meta")||
                       !System.Text.RegularExpressions.Regex.IsMatch(f.guid??"","^[0-9a-f]{32}$")||
                       !File.ReadLines(src+".meta").Contains("guid: "+f.guid)))
                        throw new IOException("文件缺失或 Meta 无效: "+f.relPath);
                    var old=AssetDatabase.GUIDToAssetPath(f.guid);
                    // Unity retains GUID mappings for assets deleted during this editor session.
                    if(!string.IsNullOrEmpty(old) && old.StartsWith("Assets/") &&
                        !File.Exists(old) && !Directory.Exists(old) && !File.Exists(old+".meta") &&
                        string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(old,AssetPathToGUIDOptions.OnlyExistingAssets)))
                        old="";
                    if(!string.IsNullOrEmpty(old)){
                        if(!File.Exists(old)||!File.Exists(old+".meta"))throw new IOException("无法核对已有 GUID "+old);
                        var packed=archive==null?null:archive[f.relPath];
                        if(ImportComparison.Same(old,src,packed,out var reason)){
                            if(Meta(old)!=(packed==null?Meta(src):MetaBytes(packed.meta)))
                                report.differences.Add("保留项目导入设置 "+old);
                            if(reason!="")report.differences.Add(reason+" "+old);
                        }else if(keepProject!=null){
                            conflicts.Add(reason+" "+old);
                        }else{
                            report.skipped.Add(f.relPath+" GUID 冲突");
                            report.warnings.Add("GUID 冲突 · "+reason+" "+old);
                            continue;
                        }
                        report.reused.Add(f.relPath+" → "+old);
                        finalPaths[f.relPath]=old;
                        continue;
                    }
                    var rel=f.relPath.Substring(7);
                    if(rel.StartsWith("StreamingAssets/")) throw new IOException("需手动保留 StreamingAssets 根路径");
                    var kind=Kind(f);
                    bool keep=(kind=="Shaders"&&shaderTree)||(kind=="Scripts"&&scriptTree)||
                        rel.Split('/').Any(x=>x=="Editor"||x=="Resources"||x=="Plugins"||x=="Gizmos");
                    rel=kind+"/"+(keep?rel:Path.GetFileName(rel));
                    var dest=targetFolder+"/"+rel;
                    if(!used.Add(dest)){
                        dest=Path.ChangeExtension(dest,null)+"_"+f.guid.Substring(0,8)+Path.GetExtension(dest);
                        if(keep||!used.Add(dest)) throw new IOException("重名 "+dest);
                    }
                    ValidateTarget(Path.GetDirectoryName(dest).Replace('\\','/'));
                    if(File.Exists(dest)||Directory.Exists(dest)||File.Exists(dest+".meta")) throw new IOException("目标已占用 "+dest);
                    jobs.Add((src,dest,f.relPath));
                    finalPaths[f.relPath]=dest;
                }
                if(strict&&(report.warnings.Count>0||!textureOnly&&manifest.externalRefs.Any(r=>string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(r.guid)))))
                    throw new IOException("依赖冲突或外部包缺失");
                if(conflicts.Count>0){
                    if(!keepProject(string.Join("\n",conflicts))){
                        report.cancelled=true;report.reused.Clear();return report;
                    }
                    report.differences.AddRange(conflicts);
                }
                if(jobs.Count==0)return report;
                var created=new Stack<string>();
                AssetDatabase.StartAssetEditing();
                try{
                    foreach(var j in jobs){
                        Directory.CreateDirectory(Path.GetDirectoryName(j.dest));
                        foreach(var suffix in new[]{"",".meta"}){
                            if(archive==null){
                                File.Copy(j.src+suffix,j.dest+suffix,false);
                                created.Push(j.dest+suffix);
                            }else{
                                var entry=archive[j.rel];
                                var bytes=suffix==""?entry.asset:entry.meta;
                                using var output=new FileStream(j.dest+suffix,FileMode.CreateNew,FileAccess.Write);
                                created.Push(j.dest+suffix);
                                output.Write(bytes,0,bytes.Length);
                            }
                        }
                        report.imported.Add(j.rel);
                    }
                }catch{
                    while(created.Count>0)File.Delete(created.Pop());
                    report.imported.Clear();
                    throw;
                }finally{AssetDatabase.StopAssetEditing();}
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                foreach(var f in files)
                    if(!finalPaths.ContainsKey(f.relPath) && strict || finalPaths.TryGetValue(f.relPath,out var actual)&&AssetDatabase.AssetPathToGUID(actual)!=f.guid)
                        report.warnings.Add("GUID 登记失败: "+f.relPath);
            }catch(System.Exception e){report.warnings.Add(e.Message);return report;}
            if(EditorApplication.isCompiling)return report;

            foreach (var file in files.Where(f => f.assetType == "mat"))
            {
                if (!finalPaths.TryGetValue(file.relPath, out var path)) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null)
                    report.warnings.Add($"材质导入后损坏（shader 丢失）：{file.relPath}");
            }

            foreach (var root in manifest.rootAssets.Where(r => r.EndsWith(".prefab")))
            {
                if (!finalPaths.TryGetValue(root, out var path)) continue;
                if (!File.Exists(Path.GetFullPath(path)))
                {
                    report.warnings.Add($"根预制体导入后缺失：{root}");
                    continue;
                }
                var go = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var missing = 0;
                    foreach (var transform in go.GetComponentsInChildren<Transform>(true))
                        missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                    if (missing > 0)
                        report.warnings.Add($"{root}：导入后有 {missing} 处脚本引用丢失。");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(go);
                }
            }
            return report;
        }
    }
}

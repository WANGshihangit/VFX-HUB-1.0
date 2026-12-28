using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace VFXHub
{
    public static class ProjectExport
    {
        internal static bool Supported(string path)=>!string.IsNullOrEmpty(path)&&path.StartsWith("Assets/")&&
            (DirectTexture.IsImage(path)||new[]{".prefab",".shader",".shadergraph"}.Contains(Path.GetExtension(path).ToLowerInvariant()));
        public static int Save(string[] paths,string output,string category)
        {
            if(paths.Length==0||!paths.All(Supported))throw new IOException("请选择工程中的 Prefab、贴图或 Shader");
            output=Path.GetFullPath(output);
            if(!output.EndsWith(".unitypackage",StringComparison.OrdinalIgnoreCase)||File.Exists(output))
                throw new IOException("请选择新的 unitypackage 文件名，已有文件不覆盖");
            foreach(var folder in new[]{Path.GetDirectoryName(Application.dataPath),VfxLibrary.RootPath,VfxLibrary.PkgRoot}){
                var prefix=Path.GetFullPath(folder).TrimEnd('\\','/')+Path.DirectorySeparatorChar;
                if(output.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new IOException("请保存到工程和 Hub 之外的原始资源目录");
            }
            var assets=AssetDatabase.GetDependencies(paths,true).Concat(paths)
                .Where(p=>p.StartsWith("Assets/")&&!AssetDatabase.IsValidFolder(p)).Distinct().ToArray();
            var tmp=Path.Combine(Path.GetDirectoryName(output),".fxhub-"+Guid.NewGuid().ToString("N")+".unitypackage");
            try{
                AssetDatabase.ExportPackage(assets,tmp,ExportPackageOptions.Default);
                var exported=DirectPackage.Read(tmp).ToDictionary(x=>x.path);
                foreach(var path in assets)
                    if(!exported.TryGetValue(path,out var asset)||PackageGrouping.GuidOf(asset)!=AssetDatabase.AssetPathToGUID(path)
                        ||!asset.asset.SequenceEqual(File.ReadAllBytes(path)))throw new IOException("导出核对失败 "+path);
                File.Move(tmp,output);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
            return DirectPackage.Register(VfxLibrary.RootPath,output,category,paths).Count;
        }
    }
}

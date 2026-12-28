using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace VFXHub
{
    // One bounded, process-local image set. Never write original image bytes to the Hub.
    internal static class DirectTexture
    {
        static readonly object Gate=new object();
        static string active;
        static Dictionary<string,byte[]> images=new Dictionary<string,byte[]>();
        internal static bool IsImage(string path){
            switch(Path.GetExtension(path).ToLowerInvariant()){
                case ".png":case ".jpg":case ".jpeg":case ".tga":case ".psd":case ".exr":
                case ".hdr":case ".bmp":case ".gif":case ".tif":case ".tiff":return true;
                default:return false;
            }
        }
        internal static string Key(EntryManifest m,EntryFileRecord f)=>
            m.archivePath+"|"+m.archiveHash+"|"+f.guid+"|"+f.relPath;
        internal static byte[] Read(string key){
            var parts=key.Split('|');
            if(parts.Length!=4||!IsImage(parts[3]))throw new IOException("无效贴图路径");
            var file=new FileInfo(parts[0]);
            var stamp=parts[0]+"|"+parts[1]+"|"+file.Length+"|"+file.LastWriteTimeUtc.Ticks;
            lock(Gate){
                if(active!=stamp){
                    using var input=File.OpenRead(file.FullName);
                    if(DirectPackage.Hash(input)!=parts[1])throw new IOException("原包已变化，请重新索引");
                    var files=UnityPackageReader.Read(file.FullName,512L*1024*1024)
                        .Where(x=>!x.isDirectory&&IsImage(x.path)).ToList();
                    var next=new Dictionary<string,byte[]>();
                    long remaining=96L*1024*1024;
                    foreach(var x in files.OrderByDescending(x=>x.path==parts[3])){
                        if(x.asset.Length>remaining)continue;
                        next[PackageGrouping.GuidOf(x)+"|"+x.path]=x.asset;
                        remaining-=x.asset.Length;
                    }
                    images=next;
                    active=files.Count==images.Count?stamp:null;
                }
                if(!images.TryGetValue(parts[2]+"|"+parts[3],out var data))throw new IOException("贴图不存在或超过预览限制");
                return data;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VFXHub
{
    internal static class DirectPackage
    {
#if UNITY_EDITOR
        static string Json<T>(T data) => UnityEngine.JsonUtility.ToJson(data,true);
        static T Parse<T>(string data) => UnityEngine.JsonUtility.FromJson<T>(data);
#else
        static readonly System.Text.Json.JsonSerializerOptions Options = new() { IncludeFields=true, WriteIndented=true };
        static string Json<T>(T data) => System.Text.Json.JsonSerializer.Serialize(data,Options);
        static T Parse<T>(string data) => System.Text.Json.JsonSerializer.Deserialize<T>(data,Options);
#endif
        internal static string Hash(Stream stream)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }

        internal static List<UnityPackageEntry> Read(string path)
        {
            var files = UnityPackageReader.Read(path,512L*1024*1024).Where(x=>!x.isDirectory).ToList();
            var ids = new HashSet<string>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var f in files)
            {
                var guid = PackageGrouping.GuidOf(f);
                if(f.path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) || guid.Length!=32 || !ids.Add(guid) || !paths.Add(f.path) ||
                   !f.path.StartsWith("Assets/",StringComparison.Ordinal) ||
                   f.path.Split('/').Any(s=>s.Length==0 || s.TrimEnd(' ','.')!=s || s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))
                    throw new IOException("无效或重复的资源路径/GUID "+f.path);
            }
            return files;
        }

        internal static List<EntryManifest> Register(string root,string path,string category=null,string[] explicitRoots=null)
        {
            path=Path.GetFullPath(path);
            using var input=File.OpenRead(path);
            var hash=Hash(input);
            var files=Read(path);
            var groups=PackageGrouping.SplitGroups(Path.GetFileNameWithoutExtension(path),files,true);
            if(explicitRoots!=null){
                foreach(var item in files.Where(f=>explicitRoots.Contains(f.path)&&!f.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))){
                    groups.Add(new PackageGrouping.Group{root=item,name=Path.GetFileNameWithoutExtension(item.path),
                        files=DirectTexture.IsImage(item.path)?new List<UnityPackageEntry>{item}:files.Where(f=>!f.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)).ToList()});
                }
            }
            var cards=new List<EntryManifest>();
            using var guard=LibraryFiles.Lock(root);
            var indexPath=Path.Combine(root,"index.json");
            var catalog=File.Exists(indexPath)?Parse<LibraryIndex>(LibraryFiles.ReadText(indexPath)):new LibraryIndex();
            var thumbs=Path.Combine(root,"preview-cache","textures",hash);
            var previews=new Dictionary<string,string>();
            foreach(var file in files)
            {
                var data=file.preview;
                if(data==null || data.Length<24 || data.Length>256*1024 || data[0]!=137 ||
                    !new[]{".png",".jpg",".tga",".jpeg",".psd",".exr"}.Contains(Path.GetExtension(file.path).ToLowerInvariant())) continue;
                var name=PackageGrouping.GuidOf(file)+".png";
                Directory.CreateDirectory(thumbs);
                var dest=Path.Combine(thumbs,name);
                if(!File.Exists(dest))File.WriteAllBytes(dest,data);
                previews[file.path]=name;
            }
            var known=new Dictionary<string,string>();
            foreach(var row in catalog.entries){
                var oldPath=Path.Combine(root,"entries",row.id,"manifest.json");
                if(!File.Exists(oldPath))continue;
                var old=Parse<EntryManifest>(LibraryFiles.ReadText(oldPath));
                if(!string.Equals(old.archivePath,path,StringComparison.OrdinalIgnoreCase))continue;
                foreach(var f in old.files.Where(x=>old.rootAssets.Contains(x.relPath)))known[f.guid]=row.id;
                if(old.rootAssets.Count==0){
                    if(old.files.Count==1)known[old.files[0].guid]=row.id;
                    if(old.files.Count>1)known["textures"]=row.id;
                }
            }
            var usedPaths=new HashSet<string>(groups.Where(g=>g.root!=null).SelectMany(g=>g.files).Select(f=>f.path));
            var extra=files.Where(f=>DirectTexture.IsImage(f.path)&&!usedPaths.Contains(f.path)).ToList();
            if(extra.Count>0&&!known.ContainsKey("textures")&&!extra.All(f=>known.ContainsKey(PackageGrouping.GuidOf(f))))
                groups.Add(new PackageGrouping.Group{name=Path.GetFileNameWithoutExtension(path)+" 贴图",files=extra});
            foreach(var group in groups.Where(g=>g.root!=null||g.files==extra))
            {
                var sourceKey=group.root==null?"textures":PackageGrouping.GuidOf(group.root);
                var key=Encoding.UTF8.GetBytes(path.ToUpperInvariant()+"\n"+sourceKey);
                var id=known.TryGetValue(sourceKey,out var existing)?existing:Hash(new MemoryStream(key)).Substring(0,32);
                var folder=Path.Combine(root,"entries",id);
                var manifest=Path.Combine(folder,"manifest.json");
                var m=File.Exists(manifest)?Parse<EntryManifest>(LibraryFiles.ReadText(manifest)):null;
                if(m!=null && !string.Equals(m.archivePath,path,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("条目标识冲突 "+id);
                if(m!=null&&m.archiveHash==hash){cards.Add(m);continue;}
                if(m==null) m=new EntryManifest{id=id,name=group.name,category=category??"uncategorized",savedAt=DateTime.UtcNow.ToString("s")};
                else if(m.archiveHash!=hash) m.revision++;
                m.archivePath=path;
                m.archiveHash=hash;
                m.sourcePackage=Path.GetFileName(path);
                m.rootAssets=group.root==null||DirectTexture.IsImage(group.root.path)?new List<string>():new List<string>{group.root.path};
                m.files=group.files.Select(f=>new EntryFileRecord{
                    relPath=f.path,guid=PackageGrouping.GuidOf(f),assetType=Path.GetExtension(f.path).TrimStart('.').ToLowerInvariant(),
                    previewFile=previews.TryGetValue(f.path,out var preview)?preview:"",
                    category=m.files.FirstOrDefault(old=>old.relPath==f.path)?.category??""
                }).ToList();
                Directory.CreateDirectory(folder);
                LibraryFiles.WriteText(manifest,Json(m));
                if(!catalog.entries.Any(e=>e.id==id))
                    catalog.entries.Add(new IndexEntry{id=id,name=m.name,folder=id,category=m.category,addedAt=m.savedAt,updatedAt=m.savedAt});
                cards.Add(m);
            }
            if(cards.Count==0&&known.Count>0)
                foreach(var id in known.Values.Distinct())cards.Add(Parse<EntryManifest>(LibraryFiles.ReadText(Path.Combine(root,"entries",id,"manifest.json"))));
            if(cards.Count==0) throw new IOException("原包中没有可索引的特效或贴图");
            LibraryFiles.WriteText(indexPath,Json(catalog));
            return cards;
        }

        internal static string Thumbnail(string root,EntryManifest m,EntryFileRecord f)
        {
            if(string.IsNullOrEmpty(m.archiveHash)||string.IsNullOrEmpty(f.previewFile)||
               !System.Text.RegularExpressions.Regex.IsMatch(m.archiveHash,"^[a-f0-9]{64}$")||
               !System.Text.RegularExpressions.Regex.IsMatch(f.previewFile,@"^[a-f0-9]{32}\.png$"))return null;
            return Path.Combine(root,"preview-cache","textures",m.archiveHash,f.previewFile);
        }

        internal static Dictionary<string,UnityPackageEntry> Resolve(EntryManifest m)
        {
            using var input=File.OpenRead(m.archivePath);
            if(Hash(input)!=m.archiveHash) throw new IOException("原包已变化，请重新索引");
            var wanted=m.files.ToDictionary(f=>f.relPath);
            var all=Read(m.archivePath);
            // Older manifests omitted GUIDs embedded in escaped Shader Graph JSON.
            var graphs=all.Where(x=>x.path.EndsWith(".shadersubgraph",StringComparison.OrdinalIgnoreCase)).ToList();
            var data=all.Where(x=>wanted.ContainsKey(x.path)).ToDictionary(x=>x.path);
            var queue=new Queue<UnityPackageEntry>(data.Values.Where(x=>x.path.EndsWith("shadergraph",StringComparison.OrdinalIgnoreCase)||x.path.EndsWith("shadersubgraph",StringComparison.OrdinalIgnoreCase)));
            while(queue.Count>0){
                var graph=Encoding.UTF8.GetString(queue.Dequeue().asset);
                foreach(var sub in graphs){
                    if(data.ContainsKey(sub.path))continue;
                    var guid=PackageGrouping.GuidOf(sub);
                    if(graph.IndexOf(guid,StringComparison.OrdinalIgnoreCase)<0)continue;
                    data.Add(sub.path,sub);
                    m.files.Add(new EntryFileRecord{guid=guid,relPath=sub.path,assetType="shadersubgraph"});
                    queue.Enqueue(sub);
                }
            }
            foreach(var f in m.files)
                if(!data.TryGetValue(f.relPath,out var item)||PackageGrouping.GuidOf(item)!=f.guid)
                    throw new IOException("缺少依赖 "+f.relPath);
            return data;
        }
    }
}

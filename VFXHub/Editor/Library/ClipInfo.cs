using System;
using System.IO;

namespace VFXHub
{
    internal sealed class ClipInfo
    {
        internal int count;
        internal string folder;
        internal string Cover=>Path.Combine(folder,"cover.png");
        internal string Page(int i)=>Path.Combine(folder,i/16+".png");
        internal static void SetStatus(string root,EntryManifest entry,string message){
            var dir=Path.Combine(root,"preview-cache",entry.id);
            Directory.CreateDirectory(dir);
            LibraryFiles.WriteText(Path.Combine(dir,"source.txt"),entry.savedAt+"."+entry.revision+"\n"+message.Replace('\n',' ').Replace('\r',' '));
        }
        internal static string Status(string root,EntryManifest entry){
            try{
                var lines=File.ReadAllLines(Path.Combine(root,"preview-cache",entry.id,"source.txt"));
                if(lines.Length==2&&lines[0]==entry.savedAt+"."+entry.revision)return lines[1];
            }catch(IOException){}
            return "尚无动画";
        }
        internal static ClipInfo Read(string root, EntryManifest entry){
            try{
                var data=File.ReadAllLines(Path.Combine(root,"preview-cache",entry.id,"link.txt"));
                if(data.Length!=2 || data[0]!=entry.savedAt+"."+entry.revision)return null;
                data[1]=Path.Combine(root,"preview-cache",entry.id,data[1]);
                var n=int.Parse(File.ReadAllText(Path.Combine(data[1],"frames.txt")));
                if(n<1||n>1440||!File.Exists(Path.Combine(data[1],"cover.png")))return null;
                var clip=new ClipInfo{count=n,folder=data[1]};
                for(int i=0;i<n;i+=16)if(!File.Exists(clip.Page(i)))return null;
                return clip;
            }catch(Exception){return null;}
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    internal static class ImportComparison
    {
        static string Text(byte[] bytes)=>Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Replace("\r\n","\n").TrimEnd();
        static string MaterialBody(string yaml){
            var match=Regex.Match(yaml,@"(?ms)^--- !u!21 &(-?\d+)\nMaterial:\n(.*?)(?=^--- |\z)");
            if(!match.Success)return null;
            // Ignore only editor bookkeeping added by Unity's material version upgrade.
            foreach(var part in Regex.Split(yaml,@"(?m)^--- ").Skip(1))
                if(!part.StartsWith("!u!21 ")&&!(part.StartsWith("!u!114 ")&&part.Contains("m_ObjectHideFlags: 11")&&
                    Regex.IsMatch(part,@"(?m)^  version: \d+\s*$")))return null;
            var body=match.Groups[1].Value+"\n"+match.Groups[2].Value.TrimEnd();
            return Regex.Replace(body,@"(?m)^  m_(Valid|Invalid)Keywords:\n((?:  - [^\n]*\n)+)",m=>
                "  m_"+m.Groups[1].Value+"Keywords:\n"+string.Join("\n",m.Groups[2].Value.TrimEnd('\n').Split('\n').OrderBy(x=>x,StringComparer.Ordinal))+"\n");
        }
        static bool DerivedOnly(string path,string src,string dst){
            const string floats=@"(?m)^    - (_QueueControl|_SrcBlend): ([^\n]+)$";
            const string passes=@"(?m)^  - (DepthOnly|SHADOWCASTER)\n";
            string Stable(string body)=>Regex.Replace(Regex.Replace(body,floats,"$1"),passes,"");
            if(Stable(src)!=Stable(dst))return false;
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!material||!material.shader||EditorUtility.IsDirty(material))return false;
            var name=ShaderUtil.GetCurrentCustomEditor(material.shader);
            var type=TypeCache.GetTypesDerivedFrom<ShaderGUI>().FirstOrDefault(t=>t.FullName==name&&
                t.Assembly.GetName().Name=="Unity.RenderPipelines.Universal.Editor");
            if(type==null)return false;
            var copy=new Material(material){hideFlags=HideFlags.HideAndDontSave};
            try{
                foreach(Match m in Regex.Matches(src,floats)){
                    var key=m.Groups[1].Value;
                    if(!copy.HasProperty(key))return false;
                    copy.SetFloat(key,float.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture));
                }
                foreach(var pass in new[]{"DepthOnly","SHADOWCASTER"})
                    copy.SetShaderPassEnabled(pass,!src.Contains("\n  - "+pass+"\n"));
                ((ShaderGUI)Activator.CreateInstance(type,true)).ValidateMaterial(copy);
                foreach(Match m in Regex.Matches(dst,floats))
                    if(copy.GetFloat(m.Groups[1].Value)!=float.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture))return false;
                return new[]{"DepthOnly","SHADOWCASTER"}.All(p=>copy.GetShaderPassEnabled(p)==!dst.Contains("\n  - "+p+"\n"));
            }catch(Exception){return false;}
            finally{UnityEngine.Object.DestroyImmediate(copy);}
        }
        internal static bool Same(string path,string source,UnityPackageEntry packed,out string reason){
            reason="内容不同";
            var ext=Path.GetExtension(path).ToLowerInvariant();
            if(!string.Equals(ext,Path.GetExtension(source),StringComparison.OrdinalIgnoreCase)){reason="类型不同";return false;}
            bool identical=packed==null?VfxPackager.FilesEqual(source,path):File.ReadAllBytes(path).SequenceEqual(packed.asset);
            if(identical){reason="";return true;}
            if(ext!=".mat"&&ext!=".prefab"&&ext!=".shadergraph"&&ext!=".shadersubgraph")return false;
            var a=Text(packed?.asset??File.ReadAllBytes(source));
            var b=Text(File.ReadAllBytes(path));
            if(a==b){reason="换行或文本编码差异";return true;}
            if(ext!=".mat")return false;
            a=MaterialBody(a);b=MaterialBody(b);
            if(a==null||b==null)return false;
            if(a==b||DerivedOnly(path,a,b)){reason="Unity 材质序列化或管线自动设置";return true;}
            if(Regex.Match(a,@"m_Shader: [^\n]+").Value!=Regex.Match(b,@"m_Shader: [^\n]+").Value)reason="材质引用的 Shader 不同";
            return false;
        }
    }
}

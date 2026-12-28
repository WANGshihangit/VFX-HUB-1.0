using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VFXHub
{
    [InitializeOnLoad]
    internal static class TextureDrop
    {
        const string Key="VFXHub.Texture";
        sealed class Job
        {
            public string root,entry,rel,guid,folder;
            public Texture2D Import(){
                if(root!=VfxLibrary.RootPath||EditorApplication.isCompiling||EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new IOException("资源库已切换或编辑器忙");
                var m=VfxLibrary.ReadManifest(entry);
                if(m==null||!m.files.Exists(x=>x.guid==guid&&x.relPath==rel))throw new IOException("索引已变化");
                var report=VfxImporter.ImportEntry(entry,folder,new HashSet<string>{rel},true,VfxImporter.ConfirmKeep);
                if(report.cancelled)throw new OperationCanceledException("已取消，原贴图槽未改变");
                if(report.warnings.Count!=0)throw new IOException(string.Join("\n",report.warnings));
                var result=AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
                if(!result)throw new IOException("无法加载贴图 "+rel);
                Debug.Log($"VFXHub texture {guid} added={report.imported.Count} reused={report.reused.Count}");
                return result;
            }
        }
        static Texture Marker=>EditorGUIUtility.IconContent("Texture Icon").image;
        static TextureDrop(){
            DragAndDrop.AddDropHandler((DragAndDrop.ProjectBrowserDropHandler)Project);
            SceneView.duringSceneGui+=view=>{
                if(!(DragAndDrop.GetGenericData(Key) is Job))return;
                var e=Event.current;
                if(e.type!=EventType.DragUpdated&&e.type!=EventType.DragPerform)return;
                DragAndDrop.visualMode=DragAndDropVisualMode.Rejected;
                e.Use();
            };
        }
        internal static void Start(EntryManifest entry,EntryFileRecord f){
            var job=new Job{root=VfxLibrary.RootPath,entry=entry.id,rel=f.relPath,guid=f.guid,folder=VfxSettings.TargetFolder};
            foreach(var window in Resources.FindObjectsOfTypeAll<EditorWindow>()){
                var type=window.GetType().Name;
                if(type!="InspectorWindow"&&type!="PropertyEditor")continue;
                window.rootVisualElement.UnregisterCallback<DragPerformEvent>(Inspector,TrickleDown.TrickleDown);
                window.rootVisualElement.RegisterCallback<DragPerformEvent>(Inspector,TrickleDown.TrickleDown);
            }
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(Key,job);
            DragAndDrop.objectReferences=new UnityEngine.Object[]{Marker};
            DragAndDrop.StartDrag(Path.GetFileName(f.relPath));
        }
        static DragAndDropVisualMode Project(int id,string path,bool perform){
            if(!(DragAndDrop.GetGenericData(Key) is Job job))return DragAndDropVisualMode.None;
            if(perform){
                DragAndDrop.SetGenericData(Key,null);
                EditorApplication.delayCall+=()=>{
                    try{EditorGUIUtility.PingObject(job.Import());}
                    catch(Exception e){Debug.LogWarning(e.Message);}
                };
            }
            return DragAndDropVisualMode.Copy;
        }
        static void Inspector(DragPerformEvent e){
            if(!(DragAndDrop.GetGenericData(Key) is Job job))return;
            // Persistent marker is accepted by Unity's native asset-only fields. Resolve the
            // exact field Unity picked, including locked inspectors and nested properties.
            var watched=new HashSet<UnityEngine.Object>();
            var window=EditorWindow.mouseOverWindow;
            var tracker=window?window.GetType().GetProperty("tracker",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(window) as ActiveEditorTracker:null;
            if(tracker==null){
                e.StopImmediatePropagation();
                e.PreventDefault();
                Debug.LogWarning("FX Hub 无法识别此 Inspector，请从 Project 拖入已导入贴图");
                return;
            }
            foreach(var editor in tracker.activeEditors){
                if(!editor||!editor.target)continue;
                foreach(var obj in editor.targets)if(obj)watched.Add(obj);
            }
            var slots=new List<Slot>();
            foreach(var obj in watched){
                var mat=obj as Material;
                if(mat){
                    foreach(var prop in mat.GetTexturePropertyNames()){
                        var previous=mat.GetTexture(prop);
                        if(previous!=Marker)slots.Add(new Slot{obj=mat,key=prop,old=previous});
                    }
                }else{
                    using var serialized=new SerializedObject(obj);
                    var prop=serialized.GetIterator();
                    bool children=true;
                    while(prop.NextVisible(children)){
                        children=prop.propertyType==SerializedPropertyType.Generic;
                        if(prop.propertyType!=SerializedPropertyType.ObjectReference||prop.objectReferenceValue==Marker)continue;
                        slots.Add(new Slot{obj=obj,key=prop.propertyPath,old=prop.objectReferenceValue});
                    }
                }
            }
            DragAndDrop.SetGenericData(Key,null);
            int group=Undo.GetCurrentGroup();
            EditorApplication.delayCall+=()=>{
                var changed=slots.FindAll(x=>x.HasMarker());
                if(changed.Count==0)return;
                // Restore the old value before refreshing the AssetDatabase. A conflict
                // or missing package must leave the original slot intact.
                foreach(var x in changed)x.Assign(x.old);
                try{
                    var texture=job.Import();
                    foreach(var x in changed)if(x.obj)x.Assign(texture);
                }catch(Exception ex){Debug.LogWarning(ex.Message);}
                finally{Undo.CollapseUndoOperations(group);}
            };
        }
        sealed class Slot{
            internal UnityEngine.Object obj,old;
            internal string key;
            internal bool HasMarker(){
                if(!obj)return false;
                if(obj is Material mat)return mat.GetTexture(key)==Marker;
                using var so=new SerializedObject(obj);
                return so.FindProperty(key)?.objectReferenceValue==Marker;
            }
            internal void Assign(UnityEngine.Object value){
                if(obj is Material mat){
                    Undo.RecordObject(mat,"FX Hub 绑定贴图");
                    mat.SetTexture(key,value as Texture);
                    EditorUtility.SetDirty(mat);
                }else{
                    using var so=new SerializedObject(obj);
                    var prop=so.FindProperty(key);
                    if(prop==null)return;
                    prop.objectReferenceValue=value;
                    so.ApplyModifiedProperties();
                }
            }
        }
    }
}

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VFXHub
{
    [InitializeOnLoad,System.Serializable]
    internal class ScenePlacement
    {
        internal const string Key="VFXHub.Place2";
        public string entry,guid,library,target,path;
        public int handle;
        public Vector3 point;
        static ScenePlacement(){
            SceneView.duringSceneGui+=OnScene;
            DragAndDrop.AddDropHandler((DragAndDrop.ProjectBrowserDropHandler)OnProject);
            EditorApplication.delayCall+=Resume;
        }
        static DragAndDropVisualMode OnProject(int id,string path,bool perform){
            if(!(DragAndDrop.GetGenericData(Key) is ScenePlacement job))return DragAndDropVisualMode.None;
            if(!job.Ready())return DragAndDropVisualMode.Rejected;
            if(perform){
                DragAndDrop.SetGenericData(Key,null);
                EditorApplication.delayCall+=()=>job.ImportToTarget(false);
            }
            return DragAndDropVisualMode.Copy;
        }
        bool Ready()=>!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&
            SessionState.GetString(Key,"")==""&&library==VfxLibrary.RootPath;
        static void OnScene(SceneView view){
            HandleDrag(view,Event.current);
        }
        internal static void HandleDrag(SceneView view,Event e){
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape&&DragAndDrop.GetGenericData(Key)!=null)
                DragAndDrop.SetGenericData(Key,null);
            if((e.type!=EventType.DragUpdated&&e.type!=EventType.DragPerform)||!(DragAndDrop.GetGenericData(Key) is ScenePlacement job))return;
            bool valid=job.Ready()&&PrefabStageUtility.GetCurrentPrefabStage()==null;
            DragAndDrop.visualMode=valid?DragAndDropVisualMode.Copy:DragAndDropVisualMode.Rejected;
            if(valid&&e.type==EventType.DragPerform){
                var scene=SceneManager.GetActiveScene();
                job.handle=scene.handle;
                job.path=scene.path;
                var ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);
                job.point=scene.GetPhysicsScene().Raycast(ray.origin,ray.direction,out var hit)?hit.point:
                    ray.GetPoint(Mathf.Max(0,Vector3.Dot(view.pivot-ray.origin,ray.direction)));
                DragAndDrop.AcceptDrag();
                DragAndDrop.SetGenericData(Key,null);
                EditorApplication.delayCall+=job.Import;
            }
            e.Use();
        }
        bool Valid(){
            var s=SceneManager.GetActiveScene();
            return s.isLoaded&&s.handle==handle&&s.path==path&&library==VfxLibrary.RootPath&&
                !EditorApplication.isPlayingOrWillChangePlaymode&&PrefabStageUtility.GetCurrentPrefabStage()==null;
        }
        internal void Import()=>ImportToTarget(true);
        void ImportToTarget(bool place)=>ImportWithDecision(place,VfxImporter.ConfirmKeep);
        // Shared by the live drag handler and isolated acceptance run (no UI in batch mode).
        internal void ImportWithDecision(bool place,System.Func<string,bool> confirm){
            if(!Ready()||(place&&!Valid()))return;
            var m=VfxLibrary.ReadManifest(entry);
            if(m==null||!m.files.Exists(f=>f.guid==guid&&m.rootAssets.Contains(f.relPath)))return;
            var report=VfxImporter.ImportEntry(entry,target,null,true,confirm);
            if(report.cancelled)return;
            Debug.Log($"VFXHub drop {(place?"Scene":"Project")} {entry}: added={report.imported.Count} reused={report.reused.Count} warnings={report.warnings.Count}");
            if(report.warnings.Count>0){
                var message=string.Join("\n",report.warnings);
                Debug.LogWarning(message);
                if(!Application.isBatchMode)EditorUtility.DisplayDialog(place?"FX Hub 放置已停止":"FX Hub 导入已停止",message,"确定");
                return;
            }
            if(!place){
                var asset=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if(asset)EditorGUIUtility.PingObject(asset);
                return;
            }
            SessionState.SetString(Key,JsonUtility.ToJson(this));
            EditorApplication.delayCall+=Resume;
        }
        static void Resume(){
            var json=SessionState.GetString(Key,"");
            if(json=="")return;
            if(EditorApplication.isCompiling||EditorApplication.isUpdating){EditorApplication.delayCall+=Resume;return;}
            SessionState.EraseString(Key);
            var job=JsonUtility.FromJson<ScenePlacement>(json);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(job.guid));
            if(!job.Valid()||!prefab||EditorUtility.scriptCompilationFailed){
                Debug.LogWarning("VFX Hub 放置已取消，场景已变更或资源未就绪");return;
            }
            var currentEntry=VfxLibrary.ReadManifest(job.entry);
            if(currentEntry==null||currentEntry.files.Exists(f=>string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(f.guid)))){
                Debug.LogWarning("放置前发现缺失依赖");return;
            }
            foreach(var t in prefab.GetComponentsInChildren<Transform>(true))
                if(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)>0){Debug.LogWarning("缺少脚本，取消放置");return;}
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,SceneManager.GetActiveScene());
            instance.transform.position=job.point;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            Undo.RegisterCreatedObjectUndo(instance,"放置特效");
            Selection.activeGameObject=instance;
            if(string.IsNullOrEmpty(currentEntry.archivePath)&&ClipInfo.Read(job.library,currentEntry)==null)
                VfxThumbnailCapture.Record(AssetDatabase.GetAssetPath(prefab),job.entry,error=>{
                    if(error!=null)Debug.LogWarning(error);
                    else VfxThumbnailCapture.OnCaptured?.Invoke(job.entry);
                });
        }
    }
}

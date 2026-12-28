using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public partial class VFXHubWindow
    {
        EntryManifest playing;
        ClipInfo clip;
        Texture2D atlas;
        bool pinned,paused,loaded;
        int frame,page;
        double due;
        System.Threading.CancellationTokenSource pendingHover;
        void StopClip(){
            pendingHover?.Cancel();
            pendingHover=null;
            if(atlas)DestroyImmediate(atlas);
            playing=null;clip=null;pinned=paused=loaded=false;frame=0;page=-1;
        }
        void StartClip(EntryManifest e,bool detail){
            StopClip();playing=e;pinned=detail;
            due=EditorApplication.timeSinceStartup+(detail?0:.3);
        }
        async void RequestClip(EntryManifest entry){
            var root=VfxLibrary.RootPath;
            _lastReport="后台录制 "+entry.name+"…";
            try{
                using var request=new System.Threading.CancellationTokenSource();
                pendingHover=request;
                ClipInfo result;
                try{result=await DirectPreview.Request(root,entry,request.Token);}
                finally{if(pendingHover==request)pendingHover=null;}
                if(!this||root!=VfxLibrary.RootPath)return;
                if(!request.IsCancellationRequested&&playing==entry){clip=result;frame=0;page=-1;}
                _lastReport="已缓存 "+entry.name;
                RefreshClips();
            }catch(OperationCanceledException){
                if(this&&playing==null)_lastReport="已取消等待录制";
            }catch(Exception ex){
                if(!this)return;
                if(playing==entry)StopClip();
                _lastReport=ex.Message;
                Repaint();
            }
        }
        bool TickClip(){
            if(!pinned&&playing!=null&&mouseOverWindow!=this){StopClip();return true;}
            if(playing==null||paused||EditorApplication.timeSinceStartup<due)return false;
            if(!loaded){
                loaded=true;
                clip=ClipInfo.Read(VfxLibrary.RootPath,playing);
                if(clip==null){
                    if(!string.IsNullOrEmpty(playing.archivePath)&&playing.rootAssets.Exists(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))){
                        RequestClip(playing);
                        return true;
                    }
                    if(pinned)_lastReport="没有有效动画，请录制或关联图集";
                    StopClip();return true;
                }
            }else if(clip==null)return false;
            else frame=(frame+1)%clip.count;
            due=EditorApplication.timeSinceStartup+1d/12;
            return true;
        }
        internal void CheckPlayback(EntryManifest entry){
            StartClip(entry,true);
            if(!TickClip()||clip==null)throw new IOException("无法启动播放器");
            due=0;
            if(!TickClip()||frame!=1)throw new IOException("播放帧未前进");
            StopClip();
            if(clip!=null||playing!=null)throw new IOException("播放未停止");
            Debug.Log("FXHUB_PLAYBACK ok");
        }
        void HoverClip(EntryManifest e,Rect r){
            if(pinned)return;
            if(Event.current.type==EventType.MouseMove){
                if(r.Contains(Event.current.mousePosition)){if(playing!=e)StartClip(e,false);}
                else if(playing==e){StopClip();Repaint();}
            }
            if(playing==e)DrawClip(r);
        }
        void DrawClip(Rect r){
            if(clip==null||Event.current.type!=EventType.Repaint)return;
            try{
                if(page!=frame/16){
                    if(!atlas)atlas=new Texture2D(2,2,TextureFormat.RGB24,false);
                    if(!atlas.LoadImage(File.ReadAllBytes(clip.Page(frame)))||atlas.width!=1024||atlas.height!=1024)
                        throw new IOException("图集无效");
                    page=frame/16;
                }
                GUI.DrawTextureWithTexCoords(r,atlas,new Rect(frame%4*.25f,(3-frame%16/4)*.25f,.25f,.25f));
            }catch(Exception ex){_lastReport=ex.Message;StopClip();}
        }
        internal void RefreshClips(){
            clipCovers.Clear();
            previewStatuses.Clear();
            _detailFilesGeneration=-1;
            Repaint();
        }
        string _clipStatus;
        bool expandedLayout;
        void ClipControls(EntryManifest e){
            if(Event.current.type==EventType.Layout)
                expandedLayout=pinned&&playing==e&&clip!=null;
            EditorGUILayout.LabelField(_clipStatus,EditorStyles.miniLabel);
            // Same single layout node even if playback ends during Repaint.
            var area=GUILayoutUtility.GetRect(100,expandedLayout?278:20,GUILayout.ExpandWidth(true));
            if(expandedLayout){
                if(playing==e&&clip!=null){
                    float size=Math.Min(256,area.width);
                    DrawClip(new Rect(area.center.x-size/2,area.y,size,size));
                    if(clip!=null){
                        float y=area.y+258;
                        if(GUI.Button(new Rect(area.x,y,46,18),paused?"播放":"暂停"))paused=!paused;
                        int pos=Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(area.x+51,y+3,Mathf.Max(1,area.width-102),16),frame,0,clip.count-1));
                        if(pos!=frame){paused=true;frame=pos;}
                        if(GUI.Button(new Rect(area.xMax-46,y,46,18),"关闭"))StopClip();
                    }
                }
            }else if(GUI.Button(area,"放大播放"))StartClip(e,true);
            if(GUILayout.Button("关联已有图集…")){
                var file=EditorUtility.OpenFilePanel("选择已有图集 frames.txt",VfxLibrary.RootPath,"txt");
                if(file!="")try{
                    VfxThumbnailCapture.Link(e.id,Path.GetDirectoryName(file),e);
                    clipCovers.Remove(e.id);
                    StartClip(e,true);
                }catch(Exception ex){_lastReport=ex.Message;}
            }
        }
    }
}

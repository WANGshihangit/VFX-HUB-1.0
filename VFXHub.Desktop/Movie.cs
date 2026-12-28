using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VFXHub.Desktop;

public partial class MainWindow
{
    async Task FillDesktopPreviews(DesktopLibrary source,List<EntryManifest> entries){
        await DirectPreview.FillNew(source.Root,entries,msg=>{if(library==source)SetStatus(msg);});
        if(IsLoaded&&library==source)Refresh();
    }
    static string Preference=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VfxHub-library.txt");
    static bool ValidRoot(string root)=>File.Exists(Path.Combine(root,"index.json"))&&Directory.Exists(Path.Combine(root,"entries"));
    static string LastRoot(){
        try{var value=File.ReadAllText(Preference);return ValidRoot(value)?value:null;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return null;}
    }
    LibraryCard hovering;
    Action restore;
    DispatcherTimer clock;
    int ticket;
    CancellationTokenSource pendingHover;
    void StopMovie(){
        ticket++;
        if(pendingHover!=null){pendingHover.Cancel();SetStatus("移开已停止播放，已启动的录制将在后台完成。");}
        pendingHover=null;
        clock?.Stop();
        clock=null;
        restore?.Invoke();
        restore=null;
        hovering=null;
    }
    void EndHover(LibraryCard card){if(hovering==card)StopMovie();}
    async void HoverMovie(LibraryCard card,Image image){
        StopMovie();
        hovering=card;
        int id=ticket;
        await Task.Delay(300);
        if(id!=ticket||!card.IsMouseOver||Environment.TickCount64-lastScroll<200)return;
        var clip=ClipInfo.Read(library.Root,card.Item.Entry);
        if(clip==null&&!string.IsNullOrEmpty(card.Item.Entry.archivePath)&&card.Item.Entry.rootAssets.Exists(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))){
            try{
                using var request=new CancellationTokenSource();
                pendingHover=request;
                var source=library;
                SetStatus("后台录制 "+card.Item.Name+"…");
                try{clip=await DirectPreview.Request(source.Root,card.Item.Entry,request.Token);}
                finally{if(pendingHover==request)pendingHover=null;}
                if(library!=source)return;
                if(pageCards.Contains(card))
                    card.SetPreview(Artwork.Load(clip.Cover,256));
                if(id!=ticket||!card.IsMouseOver)return;
                SetStatus("已缓存 "+card.Item.Name);
            }catch(Exception ex){if(id==ticket)SetStatus(ex.Message);return;}
        }
        if(clip==null)return;
        if(image.Source==null)card.SetPreview(Artwork.Load(clip.Cover,256));
        var old=image.Source;
        restore=()=>image.Source=old;
        Animate(clip,image,null,null);
    }
    async void OpenMovie(){
        StopMovie();
        var items=Selected();
        if(items.Length!=1||items[0].File!=null)return;
        var clip=ClipInfo.Read(library.Root,items[0].Entry);
        if(clip==null&&!string.IsNullOrEmpty(items[0].Entry.archivePath)&&items[0].Entry.rootAssets.Exists(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))){
            ClipStatus.Text="后台录制中…";
            var current=ticket;
            try{clip=await DirectPreview.Request(library.Root,items[0].Entry);}
            catch(Exception ex){ClipStatus.Text=ex.Message;return;}
            if(current!=ticket)return;
            ClipStatus.Text="动画已缓存";
        }
        if(clip==null){ClipStatus.Text="请在 Unity 补录或关联";return;}
        var image=new Image();
        var play=new Button{Content="暂停"};
        var slider=new Slider{Maximum=clip.count-1,TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true};
        var panel=new DockPanel();
        DockPanel.SetDock(play,Dock.Bottom);
        DockPanel.SetDock(slider,Dock.Bottom);
        panel.Children.Add(play);
        panel.Children.Add(slider);
        panel.Children.Add(image);
        var win=new Window{Owner=this,Width=530,Height=610,Title=items[0].Name,Content=panel,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        Animate(clip,image,slider,play);
        try{win.ShowDialog();}finally{StopMovie();}
    }
    internal async Task CheckPlayback(ClipInfo clip){
        var output=new Image();
        Animate(clip,output,null,null);
        await Task.Delay(500);
        var first=output.Source;
        await Task.Delay(300);
        if(first==null||first==output.Source)throw new IOException("播放帧未前进");
        StopMovie();
        var last=output.Source;
        await Task.Delay(200);
        if(last!=output.Source)throw new IOException("播放未停止");
    }
    void Animate(ClipInfo clip,Image output,Slider slider,Button play){
        int frame=0,page=-1,id=ticket;
        bool paused=false,updating=false;
        BitmapSource bitmap=null;
        async void Render(){
            int f=frame;
            if(f/16!=page){
                clock.Stop();
                try{
                    var result=await Task.Run(()=>Artwork.Load(clip.Page(f),1024));
                    if(id!=ticket||f!=frame)return;
                    if(result==null||result.PixelWidth!=1024||result.PixelHeight!=1024)throw new IOException();
                    bitmap=result;
                    page=f/16;
                }catch(Exception){if(id==ticket){StopMovie();ClipStatus.Text="缓存损坏";}return;}
            }
            if(id!=ticket)return;
            output.Source=new CroppedBitmap(bitmap,new Int32Rect(f%4*256,f%16/4*256,256,256));
            if(slider!=null){updating=true;slider.Value=f;updating=false;}
            if(!paused)clock.Start();
        }
        clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1d/12)};
        clock.Tick+=(_,_)=>{frame=(frame+1)%clip.count;Render();};
        if(play!=null){
            play.Click+=(_,_)=>{
                if(id!=ticket)return;
                paused=!paused;
                if(paused)clock.Stop();else Render();
                play.Content=paused?"播放":"暂停";
            };
            slider.ValueChanged+=(_,_)=>{
                if(updating||id!=ticket)return;
                paused=true;clock.Stop();play.Content="播放";frame=(int)slider.Value;Render();
            };
        }
        Render();
    }
}

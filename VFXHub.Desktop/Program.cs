using System.Windows;

namespace VFXHub.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==3 && args[0]=="--check-preview"){
            var lib=new DesktopLibrary(args[1]);
            var m=lib.Load().Item1.Single(x=>x.id==args[2]);
            var clip=DirectPreview.Request(args[1],m).GetAwaiter().GetResult();
            for(int i=0;i<clip.count;i+=16){
                var page=new System.Windows.Media.Imaging.BitmapImage(new Uri(clip.Page(i)));
                if(page.PixelWidth!=1024||page.PixelHeight!=1024)return 1;
            }
            var app=new Application();
            var window=new MainWindow(args[1]);
            window.Loaded+=async (_,_)=>{
                try{await window.CheckPlayback(clip);app.Shutdown(0);}
                catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(2);}
            };
            window.ShowInTaskbar=false;
            window.Opacity=0;
            window.ShowActivated=false;
            return app.Run(window);
        }
        var application = new Application();
        var path = args.Length == 2 && args[0] == "--library" ? args[1] : null;
        return application.Run(new MainWindow(path));
    }
}

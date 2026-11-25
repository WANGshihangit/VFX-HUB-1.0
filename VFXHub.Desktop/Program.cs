using System.Windows;

namespace VFXHub.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var application = new Application();
        var path = args.Length == 2 && args[0] == "--library" ? args[1] : null;
        return application.Run(new MainWindow(path));
    }
}

using System.IO;
using Microsoft.UI.Xaml;

namespace CsmSkyve.App;

public partial class App : Application
{
    private Window? _window;
    internal static void Log(string text)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CsmSkyve");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "startup.log"), $"{DateTimeOffset.Now:O} {text}{Environment.NewLine}");
    }

    public App()
    {
        Log("Application constructor");
        UnhandledException += (_, args) => Log("UNHANDLED " + args.Exception);
        InitializeComponent();
        Log("Application resources initialized");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log("OnLaunched");
        _window = new MainWindow();
        Log("MainWindow constructed");
        _window.Activate();
        Log("MainWindow activated");
    }
}

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Flowframes.WinUI;

internal static class Program
{
    internal static void Trace(string message) => File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "startup.log"), message + "\n");
    [STAThread]
    static void Main()
    {

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));

            try { _ = new App(); } catch (Exception e) { Trace(e.ToString()); throw; }
        });
    }
}

public partial class App : Application
{

    private Window? window;
    public App()
    {

        InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
        UnhandledException += (_, e) =>
        {
            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Data"));
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "Data", "crash.log"), e.Exception.ToString());
        };
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {

        L.Initialize();
        window = new MainWindow();
        window.Activate();
    }
}








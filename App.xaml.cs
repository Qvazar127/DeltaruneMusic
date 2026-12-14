using System.IO;
using System.Windows;

namespace DeltaruneMusic;

public partial class App : Application
{
    internal static Version CurrentVersion { get; } = typeof(App).Assembly.GetName().Version!;
    internal static string VersionText { get; } = CurrentVersion.ToString(
        CurrentVersion.Revision > 0 ? 4 : CurrentVersion.Build > 0 ? 3 : 2);
    internal static string ProductTitle => $"DeltaruneMusic v{VersionText}";

    private EventWaitHandle? show;
    private RegisteredWaitHandle? registration;
    private static readonly object LogLock = new();
    internal static string Folder => Path.GetDirectoryName(Settings.Path)!;

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log(args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) => Log(args.Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => Log(args.Exception);
        show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DeltaruneMusic.Show", out bool first);
        if (!first)
        {
            show.Set();
            Shutdown();
            return;
        }
        registration = ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
            Dispatcher.InvokeAsync(() => (MainWindow as DeltaruneMusic.MainWindow)?.RestoreWindow()),
            null, Timeout.Infinite, false);
        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        registration?.Unregister(null);
        show?.Dispose();
        base.OnExit(e);
    }

    internal static void Log(Exception? error)
    {
        if (error == null) return;
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "errors.log");
                if (File.Exists(path) && new FileInfo(path).Length >= 1024 * 1024)
                    File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {error.GetType().Name} 0x{error.HResult:X8}\n{new System.Diagnostics.StackTrace(error, false)}\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

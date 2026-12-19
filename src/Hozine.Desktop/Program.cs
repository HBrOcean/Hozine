using Avalonia;

namespace Hozine.Desktop;

internal static class Program
{
    /// <summary>同一时间只允许一个启动器实例，否则两个窗口会互相覆盖 settings/instances。</summary>
    private const string SingleInstanceName = "Hozine-Launcher-SingleInstance";
    private const string ActivateFileName = ".activate";

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => a == "--selftest"))
        {
            Environment.Exit(Core.SelfTest.Run());
            return;
        }

        var home = Hozine.Core.Services.AppPaths.Default.Root;
        Hozine.Core.Services.Diagnostics.Init(Path.Combine(home, "logs"));
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Hozine.Core.Services.Diagnostics.Error("未处理异常", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Hozine.Core.Services.Diagnostics.Error("未观察的任务异常", e.Exception);
            e.SetObserved();
        };

        using var mutex = new Mutex(true, SingleInstanceName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            // 已经有窗口在跑：留个标记文件让它把自己拉到前台，当前进程直接退出
            try { File.WriteAllText(Path.Combine(home, ActivateFileName), DateTime.Now.ToString("O")); }
            catch (Exception ex) { Hozine.Core.Services.Diagnostics.Warn("唤醒已有窗口失败", ex); }
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        if (OperatingSystem.IsLinux())
        {
            builder = builder.With(new X11PlatformOptions
            {
                RenderingMode = new[] { X11RenderingMode.Software, X11RenderingMode.Egl, X11RenderingMode.Glx }
            });
        }

        return builder;
    }
}

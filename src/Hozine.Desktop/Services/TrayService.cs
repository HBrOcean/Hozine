using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Hozine.Desktop.Services;

/// <summary>系统托盘图标。</summary>
public sealed class TrayService : IDisposable
{
    private TrayIcon? _icon;
    private readonly TrayIcons _icons = new();
    private Window? _window;
    private bool _initialized;

    public bool IsInitialized => _initialized;

    public void Init(Application app, Window window, Action onExit)
    {
        _window = window;
        if (_initialized) return;

        try
        {
            _icon = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Hozine/Assets/icon.ico"))),
                ToolTipText = "Hozine",
                IsVisible = true
            };

            var menu = new NativeMenu();

            var showItem = new NativeMenuItem("显示窗口");
            showItem.Click += (_, _) => ShowWindow();
            menu.Add(showItem);

            var logItem = new NativeMenuItem("打开日志目录");
            logItem.Click += (_, _) => OpenLogs();
            menu.Add(logItem);

            menu.Add(new NativeMenuItemSeparator());

            var exitItem = new NativeMenuItem("退出");
            exitItem.Click += (_, _) => onExit();
            menu.Add(exitItem);

            _icon.Menu = menu;
            _icon.Clicked += (_, _) => ShowWindow();

            _icons.Add(_icon);
            TrayIcon.SetIcons(app, _icons);
            _initialized = true;
        }
        catch
        {
            _initialized = false;
        }
    }

    public void ShowWindow()
    {
        if (_window == null) return;
        try
        {
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        }
        catch { }
    }

    private void OpenLogs()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hozine", "logs");
            if (!Directory.Exists(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local", "share", "Hozine", "logs");
            if (Directory.Exists(dir))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch { }
    }

    public void Dispose()
    {
        try
        {
            if (_icon != null)
            {
                _icon.IsVisible = false;
                _icons.Remove(_icon);
                _icon.Dispose();
                _icon = null;
            }
        }
        catch { }
        _initialized = false;
    }
}

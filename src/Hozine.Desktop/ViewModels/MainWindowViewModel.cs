using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;
using Hozine.Core.Services;
using Hozine.Desktop.Services;

namespace Hozine.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IAppShell
{
    public LauncherService Service { get; }
    private Window? _window;
    public Window? Window => _window;

    public HomeViewModel Home { get; }
    public NewInstanceViewModel NewInstance { get; }
    public AccountsViewModel Accounts { get; }
    public SettingsViewModel Settings { get; }
    public ModsViewModel Mods { get; }
    public ServersViewModel Servers { get; }
    public SavesViewModel Saves { get; }
    public TrayService Tray { get; } = new();
    public bool ExitRequested { get; private set; }
    /// <summary>侧栏底部的版本角标，与 csproj 里的版本保持一致。</summary>
    public string VersionText => "Hozine " + AppVersion.Current;

    public ObservableCollection<string> LogLines { get; } = new();

    /// <summary>最近 60 次下载速度采样，用于状态栏曲线。</summary>
    public ObservableCollection<double> SpeedSamples { get; } = new();

    [ObservableProperty] private object? _currentPage;
    [ObservableProperty] private string _pageTitle = "我的实例";
    [ObservableProperty] private string _pageSubtitle = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "就绪";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _showLog;
    [ObservableProperty] private string _navKey = "home";
    [ObservableProperty] private string _accountName = "未选择账户";
    [ObservableProperty] private string _accountType = "离线";
    [ObservableProperty] private string _accountInitial = "?";
    [ObservableProperty] private string _toastMessage = "";
    [ObservableProperty] private bool _toastVisible;
    [ObservableProperty] private bool _toastError;
    [ObservableProperty] private bool _hasLogLines;
    [ObservableProperty] private string _javaSummary = "正在检测 Java…";
    [ObservableProperty] private Avalonia.Media.IImage? _accountAvatar;
    [ObservableProperty] private bool _hasAvatar;
    [ObservableProperty] private bool _isCancelable;

    private CancellationTokenSource? _toastCts;
    /// <summary>当前正在执行的长任务（下载 / 安装），状态栏的「取消」按钮用它。</summary>
    private CancellationTokenSource? _taskCts;

    public MainWindowViewModel()
    {
        Service = new LauncherService();
        Service.Initialize();

        Home = new HomeViewModel(this);
        NewInstance = new NewInstanceViewModel(this);
        Accounts = new AccountsViewModel(this);
        Settings = new SettingsViewModel(this);
        Mods = new ModsViewModel(this);
        Servers = new ServersViewModel(this);
        Saves = new SavesViewModel(this);

        if (Avalonia.Application.Current is { } app)
        {
            ThemeService.Apply(app, Service.Config.Settings.Theme);
            Hozine.Desktop.Services.Loc.I.SetLanguage(Service.Config.Settings.Language);
        }

        Navigate("home");
        RefreshAccountChip();
        _ = BootstrapAsync();
    }

    public void AttachWindow(Window window)
    {
        _window = window;
        if (Avalonia.Application.Current is { } app)
            Tray.Init(app, window, ExitApplication);

        StartActivationWatcher();

        window.Closing += async (_, e) =>
        {
            if (!ExitRequested && Service.Config.Settings.MinimizeToTray && Tray.IsInitialized)
            {
                e.Cancel = true;
                window.Hide();
                Notify("已最小化到托盘，双击托盘图标可恢复");
                return;
            }
            _activationWatcher?.Dispose();
            Service.Config.SaveSettings();
            Service.Config.SaveInstances();
            Tray.Dispose();
            await Task.CompletedTask;
        };
    }

    private FileSystemWatcher? _activationWatcher;

    /// <summary>
    /// 单实例：用户再次双击启动器时，新进程写一个标记文件后退出，
    /// 这里监听到就把已有窗口还原到前台，而不是再开一个会互相覆盖配置的窗口。
    /// </summary>
    private void StartActivationWatcher()
    {
        try
        {
            var dir = Service.Paths.Root;
            var flag = Path.Combine(dir, ".activate");
            try { if (File.Exists(flag)) File.Delete(flag); } catch { }

            _activationWatcher = new FileSystemWatcher(dir, ".activate")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            _activationWatcher.Created += (_, _) => ActivateFromSecondInstance();
            _activationWatcher.Changed += (_, _) => ActivateFromSecondInstance();
        }
        catch (Exception ex)
        {
            Hozine.Core.Services.Diagnostics.Warn("单实例唤醒监听启动失败", ex);
        }
    }

    private void ActivateFromSecondInstance()
    {
        Dispatcher.UIThread.Post(() =>
        {
            try { File.Delete(Path.Combine(Service.Paths.Root, ".activate")); } catch { }
            if (_window == null) return;
            if (!_window.IsVisible) _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        });
    }

    private void ExitApplication()
    {
        ExitRequested = true;
        _activationWatcher?.Dispose();
        Tray.Dispose();
        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime lifetime)
            lifetime.Shutdown();
    }

    private async Task BootstrapAsync()
    {
        try
        {
            if (Service.Config.Accounts.Count == 0)
            {
                var account = Service.AddOfflineAccount("Steve");
                Service.Config.Settings.SelectedAccountId = account.Id;
                Service.Config.SaveSettings();
            }

            Home.Refresh();
            RefreshAccountChip();

            var java = await Service.ScanJavaAsync();
            JavaSummary = java.Count == 0
                ? "未检测到 Java，请在设置中安装或指定"
                : $"已检测到 {java.Count} 个 Java（推荐 Java {java.Max(j => j.MajorVersion)}）";
            Settings.ReloadJava();
            Home.Refresh();
            _ = CheckUpdatesAsync();
            _ = AutoBenchmarkAsync();
        }
        catch (Exception ex)
        {
            AppendLog("初始化失败：" + ex.Message);
        }
    }

    public void RefreshAccountChip()
    {
        var account = Service.Config.GetAccount(Service.Config.Settings.SelectedAccountId)
                      ?? Service.Config.Accounts.FirstOrDefault();
        if (account == null)
        {
            AccountName = "未选择账户";
            AccountType = "点击添加";
            AccountInitial = "?";
            AccountAvatar = null;
            HasAvatar = false;
            return;
        }
        AccountName = account.Name;
        AccountType = account.TypeText;
        AccountInitial = account.Initial;
        _ = LoadAvatarAsync(account);
    }

    private CancellationTokenSource? _avatarCts;

    private async Task LoadAvatarAsync(Account account)
    {
        _avatarCts?.Cancel();
        _avatarCts = new CancellationTokenSource();
        var ct = _avatarCts.Token;
        AccountAvatar = null;
        HasAvatar = false;
        var head = await SkinService.GetHeadAsync(Service.Paths, account, ct);
        if (ct.IsCancellationRequested) return;
        Dispatcher.UIThread.Post(() =>
        {
            AccountAvatar = head;
            HasAvatar = head != null;
        });
    }

    public bool NavHome => NavKey == "home";
    public bool NavNew => NavKey == "new";
    public bool NavMods => NavKey == "mods";
    public bool NavSaves => NavKey == "saves";
    public bool NavServers => NavKey == "servers";
    public bool NavAccounts => NavKey == "accounts";
    public bool NavSettings => NavKey == "settings";

    partial void OnNavKeyChanged(string value)
    {
        OnPropertyChanged(nameof(NavHome));
        OnPropertyChanged(nameof(NavNew));
        OnPropertyChanged(nameof(NavMods));
        OnPropertyChanged(nameof(NavSaves));
        OnPropertyChanged(nameof(NavServers));
        OnPropertyChanged(nameof(NavAccounts));
        OnPropertyChanged(nameof(NavSettings));
    }

    [RelayCommand]
    public void Navigate(string? key)
    {
        key ??= "home";
        NavKey = key;
        switch (key)
        {
            case "home":
                CurrentPage = Home;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.home"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.home.sub"];
                Home.Refresh();
                break;
            case "new":
                CurrentPage = NewInstance;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.new"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.new.sub"];
                _ = NewInstance.EnsureLoadedAsync();
                break;
            case "mods":
                CurrentPage = Mods;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.mods"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.mods.sub"];
                Mods.Refresh();
                break;
            case "saves":
                CurrentPage = Saves;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.saves"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.saves.sub"];
                Saves.Refresh();
                break;
            case "servers":
                CurrentPage = Servers;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.servers"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.servers.sub"];
                Servers.Refresh();
                break;
            case "accounts":
                CurrentPage = Accounts;
                PageTitle = Hozine.Desktop.Services.Loc.I["nav.accounts"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.accounts.sub"];
                Accounts.Refresh();
                break;
            case "settings":
                CurrentPage = Settings;
                PageTitle = Hozine.Desktop.Services.Loc.I["page.settings"];
                PageSubtitle = Hozine.Desktop.Services.Loc.I["page.settings.sub"];
                Settings.Refresh();
                break;
        }
    }

    /// <summary>切换界面语言，并刷新当前页的标题。</summary>
    public void SwitchLanguage(string language)
    {
        Hozine.Desktop.Services.Loc.I.SetLanguage(language);
        Navigate(NavKey);
    }

    /// <summary>游戏异常退出时由核心层回调：提示 + 弹出诊断窗口。</summary>
    public void ShowCrash(CrashReport report)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                Notify($"游戏异常退出：{report.Summary}", true);
                if (Window != null)
                    await CrashDialog.ShowAsync(Window, report, () =>
                    {
                        var result = CrashPackager.Package(Service.Paths, report.InstanceId ?? "",
                            report.InstanceName ?? "instance", report.Summary);
                        return result.Path;
                    });
            }
            catch { }
        });
    }

    /// <summary>只更新状态栏文字（下载阶段提示用）。</summary>
    public void SetStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status)) return;
        Dispatcher.UIThread.Post(() => StatusText = status);
    }

    /// <summary>首次启动或超过 24 小时未测速时，后台跑一次源测速。</summary>
    private async Task AutoBenchmarkAsync()
    {
        var settings = Service.Config.Settings;
        if (!settings.AutoBenchmark) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (settings.LastBenchmarkUtc > 0 && now - settings.LastBenchmarkUtc < 24 * 3600) return;

        try
        {
            var report = await Service.BenchmarkAsync();
            if (!report.AnySucceeded) return;
            Notify("下载源：" + report.Summary);
            Settings.Refresh();
        }
        catch { }
    }

    public void Notify(string message, bool isError = false)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ToastMessage = message;
            ToastError = isError;
            ToastVisible = true;
            _toastCts?.Cancel();
            _toastCts = new CancellationTokenSource();
            var token = _toastCts.Token;
            _ = Task.Delay(isError ? 6000 : 3000, token).ContinueWith(t =>
            {
                if (!t.IsCanceled) Dispatcher.UIThread.Post(() => ToastVisible = false);
            }, TaskScheduler.Default);
        });
    }

    public void SetProgress(double percent, string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ProgressPercent = Math.Clamp(percent, 0, 100);
            StatusText = status;
        });
    }

    public void AppendLog(string line)
    {
        if (string.IsNullOrEmpty(line)) return;

        // 游戏日志一行接一行地来，逐行 Post 到 UI 线程开销很大；先攒起来批量上屏
        lock (_logBufferGate)
        {
            foreach (var part in line.Split('\n'))
            {
                var trimmed = part.TrimEnd('\r');
                if (trimmed.Length == 0) continue;
                _logBuffer.Add(trimmed);
            }
            if (_logFlushScheduled) return;
            _logFlushScheduled = true;
        }
        Dispatcher.UIThread.Post(FlushLogBuffer);
    }

    private readonly object _logBufferGate = new();
    private readonly List<string> _logBuffer = new();
    private bool _logFlushScheduled;

    private void FlushLogBuffer()
    {
        List<string> batch;
        lock (_logBufferGate)
        {
            batch = new List<string>(_logBuffer);
            _logBuffer.Clear();
            _logFlushScheduled = false;
        }
        foreach (var l in batch) LogLines.Add(l);
        while (LogLines.Count > 3000) LogLines.RemoveAt(0);
        HasLogLines = LogLines.Count > 0;
    }

    public void ClearLog() => Dispatcher.UIThread.Post(() =>
    {
        LogLines.Clear();
        HasLogLines = false;
    });

    public void ShowLogPanel(bool show) => ShowLog = show;

    public async Task RunTaskAsync(string title, Func<IProgress<DownloadProgressInfo>, CancellationToken, Task> work)
    {
        if (IsBusy)
        {
            Notify("已有任务正在进行，请稍候", true);
            return;
        }

        using var cts = new CancellationTokenSource();
        _taskCts = cts;
        IsBusy = true;
        IsCancelable = true;
        ProgressPercent = 0;
        StatusText = title;
        var progress = new Progress<DownloadProgressInfo>(p =>
        {
            ProgressPercent = p.Percent * 100;
            var suffix = string.IsNullOrWhiteSpace(p.SpeedText) ? "" : $" · {p.SpeedText}";
            StatusText = $"{title} · {p.Finished}/{p.Total}{suffix}";
            if (p.SpeedBps > 0)
            {
                SpeedSamples.Add(p.SpeedBps);
                while (SpeedSamples.Count > 60) SpeedSamples.RemoveAt(0);
            }
        });

        try
        {
            await work(progress, cts.Token);
            StatusText = title + " 完成";
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消";
            AppendLog($"[{title}] 已取消");
        }
        catch (Exception ex)
        {
            StatusText = "任务失败";
            Notify($"{title}失败：{ex.Message}", true);
            AppendLog($"[{title}] {ex}");
            Hozine.Core.Services.Diagnostics.Error($"{title} 失败", ex);
        }
        finally
        {
            _taskCts = null;
            IsCancelable = false;
            IsBusy = false;
            ProgressPercent = 0;
            SpeedSamples.Clear();
            await Task.Delay(1200);
            if (!IsBusy) StatusText = "就绪";
        }
    }

    /// <summary>取消正在进行的下载 / 安装（取消后已下载的部分会保留，下次接着来）。</summary>
    [RelayCommand]
    private void CancelTask()
    {
        var cts = _taskCts;
        if (cts == null) return;
        try
        {
            cts.Cancel();
            StatusText = "正在取消…";
        }
        catch (Exception ex)
        {
            Hozine.Core.Services.Diagnostics.Warn("取消任务失败", ex);
        }
    }

    public async Task<T> RunBusyAsync<T>(string status, Func<Task<T>> work)
    {
        IsBusy = true;
        StatusText = status;
        try
        {
            return await work();
        }
        finally
        {
            IsBusy = false;
            StatusText = "就绪";
        }
    }

    [RelayCommand]
    private void ToggleLog() => ShowLog = !ShowLog;

    [RelayCommand]
    private async Task OpenLogViewer()
    {
        if (Window == null) return;
        var initial = Home.Featured?.Model ?? Service.Config.Instances.FirstOrDefault();
        await LogViewerDialog.ShowAsync(Window, Service, initial);
    }

    [RelayCommand]
    private void OpenLogFile()
    {
        try
        {
            var dir = Service.Paths.Logs;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Notify("无法打开日志目录：" + ex.Message, true);
        }
    }

    [RelayCommand]
    private void SwitchAccount() => Navigate("accounts");

    // ---------------- 账户选择 / 更新 ----------------

    [ObservableProperty] private bool _hasUpdate;
    [ObservableProperty] private string _updateText = "";
    private UpdateInfo? _lastUpdate;

    /// <summary>按设置决定是否弹出账户选择。</summary>
    public async Task<Account?> PickAccountAsync(Account? preferred = null)
    {
        var accounts = Service.Config.Accounts;
        if (accounts.Count == 0) return null;

        var current = preferred
                      ?? Service.Config.GetAccount(Service.Config.Settings.SelectedAccountId)
                      ?? accounts[0];

        if (!Service.Config.Settings.ShowAccountPicker || accounts.Count <= 1 || Window == null)
            return current;

        return await AccountPickerDialog.PickAsync(Window, accounts, current);
    }

    public async Task CheckUpdatesAsync(bool silent = true)
    {
        var info = await Service.Updater.CheckAsync();
        if (info == null || !info.IsNewer)
        {
            if (!silent) Notify(info == null ? "暂时无法检查更新（网络或仓库未发布）" : "已经是最新版本");
            return;
        }
        if (info.LatestVersion == Service.Config.Settings.SkippedUpdateVersion)
        {
            if (!silent) Notify($"已跳过版本 {info.LatestVersion}");
            return;
        }

        _lastUpdate = info;
        UpdateText = $"新版本 {info.LatestVersion} 可用";
        HasUpdate = true;
    }

    [RelayCommand]
    private async Task InstallUpdate()
    {
        if (_lastUpdate == null || Window == null) return;
        var url = _lastUpdate.DownloadUrl ?? _lastUpdate.ReleaseUrl;
        if (string.IsNullOrWhiteSpace(url)) return;

        var confirmed = await Dialogs.ConfirmAsync(Window, "更新到 " + _lastUpdate.LatestVersion,
            "下载完成后启动器会退出，自动替换为新版本并重新打开。\n\n是否继续？", "下载并更新");
        if (!confirmed) return;

        Hozine.Core.Services.SelfUpdater.PreparedUpdate? prepared = null;
        await RunTaskAsync("下载新版本", async (progress, ct) =>
        {
            prepared = await Hozine.Core.Services.SelfUpdater.DownloadAsync(url!, _lastUpdate.LatestVersion,
                _lastUpdate.DownloadSha256, _lastUpdate.DownloadSize,
                new Progress<double>(p => SetProgress(p * 100, "下载新版本")), ct);
        });

        if (prepared == null) return;
        if (!prepared.CanApply)
        {
            Notify("已下载到 " + prepared.NewExecutable + "，请手动替换当前程序", true);
            return;
        }

        if (Hozine.Core.Services.SelfUpdater.ApplyAndRestart(prepared.NewExecutable, out var message))
        {
            Notify(message);
            await Task.Delay(900);
            ExitApplication();
        }
        else
        {
            Notify(message, true);
        }
    }

    [RelayCommand]
    private void OpenUpdate()
    {
        var url = _lastUpdate?.DownloadUrl ?? _lastUpdate?.ReleaseUrl
                  ?? "https://github.com/HBrOcean/Hozine/releases";
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }
}

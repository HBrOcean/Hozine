using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;

    public ObservableCollection<JavaInfo> JavaList { get; } = new();

    [ObservableProperty] private JavaInfo? _selectedJava;
    [ObservableProperty] private string _javaPath = "";
    [ObservableProperty] private double _maxMemory = 4096;
    [ObservableProperty] private double _minMemory = 512;
    [ObservableProperty] private string _extraJvmArgs = "";
    [ObservableProperty] private bool _useMirror;
    [ObservableProperty] private string _clientId = "";
    [ObservableProperty] private string _curseForgeApiKey = "";
    [ObservableProperty] private bool _closeAfterLaunch;
    [ObservableProperty] private string _dataDir = "";
    [ObservableProperty] private string _javaHint = "";
    [ObservableProperty] private bool _isInstallingJava;
    [ObservableProperty] private bool _isDarkTheme = true;
    [ObservableProperty] private string _mirrorBase = "";
    [ObservableProperty] private bool _showAccountPicker;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _launchFullscreen;
    [ObservableProperty] private int _launchSizeIndex;
    [ObservableProperty] private string _updateStatus = "";

    /// <summary>0=深色 1=浅色 2=跟随系统</summary>
    [ObservableProperty] private int _themeModeIndex;
    [ObservableProperty] private double _maxConcurrency = 16;
    [ObservableProperty] private double _maxDownloadKbps;
    /// <summary>0=中文 1=English</summary>
    [ObservableProperty] private int _languageIndex;
    [ObservableProperty] private string _memoryHint = "";
    /// <summary>0 自动 1 官方 2 镜像</summary>
    [ObservableProperty] private int _mirrorModeIndex;
    [ObservableProperty] private bool _verifyAllFiles;
    [ObservableProperty] private string _benchmarkText = "";
    [ObservableProperty] private bool _isBenchmarking;

    public string[] MirrorModeOptions { get; } = { "自动（测速选快的）", "只用官方源", "只用镜像" };
    [ObservableProperty] private string _storageHint = "";

    public string[] ThemeModeOptions { get; } = { "深色", "浅色", "跟随系统" };
    public string[] LanguageOptions { get; } = { "简体中文", "English (Beta)" };

    public string[] LaunchSizeOptions { get; } =
    {
        "默认（跟随游戏内设置）", "1280 × 720", "1600 × 900", "1920 × 1080", "2560 × 1440"
    };

    /// <summary>内存滑块上限：物理内存的 70%，限制在 4~32 GB。</summary>
    public double MemoryLimit
    {
        get
        {
            try
            {
                var totalMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024.0 / 1024.0;
                var limit = Math.Round(totalMb * 0.7 / 512) * 512;
                return Math.Clamp(limit, 4096, 32768);
            }
            catch
            {
                return 8192;
            }
        }
    }

    public SettingsViewModel(MainWindowViewModel shell)
    {
        _shell = shell;
        DataDir = _shell.Service.Paths.Root;
    }

    public void Refresh()
    {
        var s = _shell.Service.Config.Settings;
        MaxMemory = s.MaxMemoryMb;
        MinMemory = s.MinMemoryMb;
        ExtraJvmArgs = s.ExtraJvmArgs;
        UseMirror = s.UseMirror;
        MirrorModeIndex = s.MirrorMode switch { "official" => 1, "mirror" => 2, _ => 0 };
        VerifyAllFiles = s.VerifyAllFiles;
        BenchmarkText = string.IsNullOrWhiteSpace(s.LastBenchmarkText) ? "还没有测速" : s.LastBenchmarkText;
        ClientId = s.ClientId;
        CurseForgeApiKey = s.CurseForgeApiKey;
        CloseAfterLaunch = s.CloseAfterLaunch;
        JavaPath = s.JavaPath ?? "";
        ThemeModeIndex = Hozine.Desktop.Services.ThemeService.Normalize(s.Theme) switch
        {
            "light" => 1,
            "system" => 2,
            _ => 0
        };
        IsDarkTheme = ThemeModeIndex != 1;
        MaxConcurrency = Math.Clamp(s.MaxConcurrency, 0, 64); // 0 = 自适应
        MaxDownloadKbps = s.MaxDownloadKbps;
        LanguageIndex = string.Equals(s.Language, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        MemoryHint = MemoryAdvisor.Describe();
        UpdateStorageHint();
        MirrorBase = s.MirrorBase;
        ShowAccountPicker = s.ShowAccountPicker;
        MinimizeToTray = s.MinimizeToTray;
        LaunchFullscreen = s.LaunchFullscreen;
        LaunchSizeIndex = SizeIndexFromSettings(s.LaunchWidth, s.LaunchHeight);
        ReloadJava();
    }

    public void ReloadJava()
    {
        var selectedPath = SelectedJava?.Path ?? _shell.Service.Config.Settings.JavaPath;
        JavaList.Clear();
        foreach (var java in _shell.Service.CachedJava) JavaList.Add(java);
        SelectedJava = JavaList.FirstOrDefault(j => j.Path == selectedPath) ?? JavaList.FirstOrDefault();
        JavaHint = JavaList.Count == 0
            ? "没有检测到 Java。Minecraft 需要 Java 运行，可点击右侧「自动安装 Java 21」。"
            : $"已检测到 {JavaList.Count} 个 Java 运行时";
    }

    partial void OnSelectedJavaChanged(JavaInfo? value)
    {
        if (value != null) JavaPath = value.Path;
    }

    partial void OnThemeModeIndexChanged(int value)
    {
        var mode = value switch { 1 => "light", 2 => "system", _ => "dark" };
        IsDarkTheme = value != 1;
        _shell.Service.Config.Settings.Theme = mode;
        _shell.Service.Config.SaveSettings();
        if (Avalonia.Application.Current is { } app)
            Hozine.Desktop.Services.ThemeService.Apply(app, mode);
    }

    private static int SizeIndexFromSettings(int width, int height) => (width, height) switch
    {
        (1280, 720) => 1,
        (1600, 900) => 2,
        (1920, 1080) => 3,
        (2560, 1440) => 4,
        _ => 0
    };

    private static (int Width, int Height) SizeFromIndex(int index) => index switch
    {
        1 => (1280, 720),
        2 => (1600, 900),
        3 => (1920, 1080),
        4 => (2560, 1440),
        _ => (0, 0)
    };

    [RelayCommand]
    private async Task Save()
    {
        var s = _shell.Service.Config.Settings;
        s.MaxMemoryMb = (int)Math.Round(MaxMemory);
        s.MinMemoryMb = (int)Math.Round(Math.Min(MinMemory, MaxMemory));
        s.ExtraJvmArgs = ExtraJvmArgs ?? "";
        s.UseMirror = UseMirror;
        s.ClientId = ClientId?.Trim() ?? "";
        s.CurseForgeApiKey = CurseForgeApiKey?.Trim() ?? "";
        s.CloseAfterLaunch = CloseAfterLaunch;
        s.JavaPath = string.IsNullOrWhiteSpace(JavaPath) ? null : JavaPath.Trim();
        s.Theme = ThemeModeIndex switch { 1 => "light", 2 => "system", _ => "dark" };
        s.MaxConcurrency = (int)Math.Round(Math.Clamp(MaxConcurrency, 0, 64)); // 0 = 自适应
        s.MaxDownloadKbps = Math.Max(0, (int)Math.Round(MaxDownloadKbps));
        s.Language = LanguageIndex == 1 ? "en" : "zh";
        s.MirrorBase = MirrorBase?.Trim() ?? "";
        s.ShowAccountPicker = ShowAccountPicker;
        s.MinimizeToTray = MinimizeToTray;
        s.LaunchFullscreen = LaunchFullscreen;
        var (w, h) = SizeFromIndex(LaunchSizeIndex);
        s.LaunchWidth = w;
        s.LaunchHeight = h;
        s.MirrorMode = MirrorModeIndex switch { 1 => "official", 2 => "mirror", _ => "auto" };
        s.VerifyAllFiles = VerifyAllFiles;
        Hozine.Core.Services.Mirror.CustomBase = s.MirrorBase;
        _shell.Service.ApplyMirrorSettings();
        _shell.Service.Config.SaveSettings();
        _shell.Notify("设置已保存");
    }

    /// <summary>对官方 / 镜像测速，并按结果自动切换。</summary>
    [RelayCommand]
    private async Task Benchmark()
    {
        if (IsBenchmarking) return;
        IsBenchmarking = true;
        BenchmarkText = "正在测速（两个源各下载一小段）…";
        try
        {
            var report = await _shell.Service.BenchmarkAsync();
            BenchmarkText = report.Summary;
            UseMirror = Hozine.Core.Services.Mirror.UseMirror;
            _shell.Notify(report.Summary);
        }
        catch (Exception ex)
        {
            BenchmarkText = "测速失败：" + ex.Message;
        }
        finally
        {
            IsBenchmarking = false;
        }
    }

    [RelayCommand]
    private async Task RescanJava()
    {
        await _shell.RunBusyAsync("扫描 Java…", async () =>
        {
            await _shell.Service.ScanJavaAsync(force: true);
            ReloadJava();
            return true;
        });
        _shell.Notify($"扫描完成，找到 {JavaList.Count} 个 Java");
    }

    [RelayCommand]
    private async Task BrowseJava()
    {
        if (_shell.Window == null) return;
        var files = await _shell.Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择 java 可执行文件",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Java 可执行文件")
                {
                    Patterns = OperatingSystem.IsWindows() ? new[] { "java.exe" } : new[] { "java" }
                }
            }
        });
        var file = files.FirstOrDefault();
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        var info = await JavaScanner.ProbeAsync(path);
        if (info == null)
        {
            _shell.Notify("无法识别该文件为 Java", true);
            return;
        }
        JavaPath = path;
        _shell.Notify($"已选择 {info.Display}");
    }

    [RelayCommand]
    private async Task AutoInstallJava()
    {
        if (IsInstallingJava) return;
        IsInstallingJava = true;
        await _shell.RunTaskAsync("安装 Java 21", async (progress, ct) =>
        {
            var info = await _shell.Service.InstallJavaAsync(21, progress, ct);
            JavaPath = info.Path;
            ReloadJava();
            _shell.Notify($"已安装 {info.Display}");
        });
        IsInstallingJava = false;
    }

    [RelayCommand]
    private async Task CheckUpdate()
    {
        UpdateStatus = "正在检查…";
        await _shell.CheckUpdatesAsync(silent: false);
        UpdateStatus = _shell.HasUpdate ? _shell.UpdateText : "已是最新版本";
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(DataDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _shell.Notify("无法打开目录：" + ex.Message, true);
        }
    }

    private void UpdateStorageHint()
    {
        try
        {
            var free = DiskSpace.FreeBytes(_shell.Service.Paths.Root);
            StorageHint = $"剩余空间 {DiskSpace.Format(free)}";
        }
        catch { StorageHint = ""; }
    }

    /// <summary>按当前物理内存推荐内存分配。</summary>
    [RelayCommand]
    private void SuggestMemory()
    {
        var max = MemoryAdvisor.SuggestMaxMb();
        MaxMemory = max;
        MinMemory = MemoryAdvisor.SuggestMinMb(max);
        MemoryHint = MemoryAdvisor.Describe();
        _shell.Notify($"已填入建议值：最大 {max} MB");
    }

    /// <summary>删除没有被任何实例引用的版本目录与过期日志。</summary>
    [RelayCommand]
    private async Task Cleanup()
    {
        if (_shell.Window == null) return;
        var cleaner = _shell.Service.Cleaner;
        var plan = await Task.Run(() => cleaner.BuildPlan());
        if (!plan.HasWork)
        {
            _shell.Notify("没有可清理的内容，已经很干净了");
            return;
        }

        var confirmed = await Dialogs.ConfirmAsync(_shell.Window, "清理无用文件",
            $"将删除 {plan.VersionDirs.Count} 个未被实例使用的版本、{plan.LogFiles.Count} 个旧日志，" +
            $"预计释放 {DiskSpace.Format(plan.TotalBytes)}。\n\n" +
            "实例目录里的存档、模组不会被删除。",
            "立即清理");
        if (!confirmed) return;

        var result = await Task.Run(() => cleaner.Execute(plan));
        UpdateStorageHint();
        _shell.Notify(result.Errors.Count == 0
            ? $"已释放 {DiskSpace.Format(result.FreedBytes)}"
            : $"已释放 {DiskSpace.Format(result.FreedBytes)}，{result.Errors.Count} 项未能删除", result.Errors.Count > 0);
    }

    /// <summary>语言切换后立即生效（界面重新绑定即可）。</summary>
    partial void OnLanguageIndexChanged(int value)
    {
        var lang = value == 1 ? "en" : "zh";
        _shell.Service.Config.Settings.Language = lang;
        _shell.Service.Config.SaveSettings();
        _shell.SwitchLanguage(lang);
    }

    [RelayCommand]
    private async Task ShowClientIdHelp()
    {
        if (_shell.Window == null) return;
        await Dialogs.InfoAsync(_shell.Window, "如何获取 Azure client_id",
            "1. 打开 portal.azure.com，进入「Microsoft Entra ID → 应用注册 → 新注册」\n" +
            "2. 名称随意，账户类型选「个人 Microsoft 账户」\n" +
            "3. 注册后在「身份验证」里开启「允许公共客户端流」\n" +
            "4. 复制「应用程序(客户端) ID」粘贴到上面的输入框\n\n" +
            "整个过程免费，约 3 分钟。不填也可以正常玩离线模式。");
    }
}

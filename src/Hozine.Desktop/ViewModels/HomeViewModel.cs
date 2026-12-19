using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

public partial class InstanceItemViewModel : ObservableObject
{
    /// <summary>实例图标解码结果缓存（只在 UI 线程访问，容量很小）。</summary>
    private static readonly Dictionary<(string Path, DateTime Stamp), Bitmap> IconCache = new();
    private const int IconCacheLimit = 128;

    private readonly MainWindowViewModel _shell;
    public Instance Model { get; }

    public InstanceItemViewModel(Instance model, MainWindowViewModel shell, bool isRunning = false)
    {
        Model = model;
        _shell = shell;
        _isRunning = isRunning;
        _icon = LoadIcon();
    }

    public string Name => Model.Name;
    public string Subtitle => Model.Subtitle;
    public string LastPlayedText => Model.LastPlayedText;
    public string Initial => string.IsNullOrWhiteSpace(Model.Name) ? "?" : Model.Name[..1].ToUpperInvariant();
    public bool IsVanilla => Model.Loader == LoaderType.Vanilla;
    public string PlayTimeText => FormatDuration(Model.TotalPlaySeconds);
    public string VersionBadge => Model.GameVersion;

    [ObservableProperty] private Bitmap? _icon;
    [ObservableProperty] private bool _hasIcon;
    [ObservableProperty] private bool _isRunning;

    public static string FormatDuration(long seconds)
    {
        if (seconds < 60) return "未游玩";
        var ts = TimeSpan.FromSeconds(seconds);
        if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours} 小时 {ts.Minutes} 分";
        return $"{ts.Minutes} 分钟";
    }

    /// <summary>
    /// 稳定的字符串哈希（FNV-1a）。string.GetHashCode 每个进程都会加随机种子，
    /// 用它选配色会让同一实例每次启动换个颜色。
    /// </summary>
    private static int StableHash(string text)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in text)
            {
                hash ^= c;
                hash *= 16777619u;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }

    private Bitmap? LoadIcon()
    {
        try
        {
            var path = Model.IconPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                var guess = Path.Combine(_shell.Service.Paths.InstanceDir(Model.Id), "icon.png");
                path = File.Exists(guess) ? guess : null;
            }
            if (path != null && File.Exists(path))
            {
                // 主页每次 Refresh 都会重建卡片，图标按「路径 + 修改时间」复用，
                // 不再每次重新解码 PNG（换图标后修改时间变化，自然取到新图）。
                var key = (Path.GetFullPath(path), File.GetLastWriteTimeUtc(path));
                if (IconCache.TryGetValue(key, out var cached))
                {
                    HasIcon = true;
                    return cached;
                }

                var bitmap = new Bitmap(path);
                if (IconCache.Count >= IconCacheLimit) IconCache.Clear();
                IconCache[key] = bitmap;
                HasIcon = true;
                return bitmap;
            }
        }
        catch { }
        HasIcon = false;
        return null;
    }

    public void ReloadIcon()
    {
        Icon = LoadIcon();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Subtitle));
    }

    public IBrush IconBrush
    {
        get
        {
            // 只有 5 种配色，按名字选出的结果缓存起来复用；主页每次 Refresh 都会重取这个属性
            var palettes = new[]
            {
                new[] { "#2E7D5B", "#1C4B37" },
                new[] { "#3B5BA5", "#233566" },
                new[] { "#8A5B2E", "#4E3419" },
                new[] { "#6B3F8C", "#3E2452" },
                new[] { "#A34A4A", "#5E2A2A" }
            };
            var hash = StableHash(Model.Name);
            var index = hash % palettes.Length;
            if (BrushCache[index] is { } cached) return cached;

            var p = palettes[index];
            var brush = new LinearGradientBrush
            {
                StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
                EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse(p[0]), 0),
                    new GradientStop(Color.Parse(p[1]), 1)
                }
            };
            BrushCache[index] = brush;
            return brush;
        }
    }

    /// <summary>配色画刷缓存（只有 5 项，跨实例共享；画刷不可变，可以复用）。</summary>
    private static readonly IBrush?[] BrushCache = new IBrush?[5];

    [RelayCommand]
    private Task Launch() => _shell.Home.LaunchAsync(this);

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            var dir = _shell.Service.Paths.InstanceGameDir(Model.Id);
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _shell.Notify("无法打开目录：" + ex.Message, true);
        }
    }

    [RelayCommand]
    private Task Delete() => _shell.Home.DeleteAsync(this);

    [RelayCommand]
    private Task Edit() => _shell.Home.EditAsync(this);

    public bool IsFavorite => Model.IsFavorite;

    [RelayCommand]
    private void ToggleFavorite() => _shell.Home.ToggleFavorite(this);

    [RelayCommand]
    private Task Export() => _shell.Home.ExportModpackAsync(this);

    [RelayCommand]
    private Task Repair() => _shell.Home.RepairAsync(this);

    [RelayCommand]
    private Task Clone() => _shell.Home.CloneAsync(this);

    [RelayCommand]
    private Task SetIcon() => _shell.Home.SetIconAsync(this);

    [RelayCommand]
    private Task CheckPack() => _shell.Home.CheckPackUpdateAsync(this);
}

public partial class HomeViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private readonly List<InstanceItemViewModel> _all = new();
    private readonly HashSet<string> _running = new();
    /// <summary>正在从 settings 恢复排序，避免 OnSortModeChanged 又回写配置并重排。</summary>
    private bool _restoringSort;

    public ObservableCollection<InstanceItemViewModel> Instances { get; } = new();

    [ObservableProperty] private InstanceItemViewModel? _featured;
    [ObservableProperty] private bool _hasFeatured;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isFilterEmpty;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _activeFilter = "all";
    [ObservableProperty] private int _instanceCount;
    [ObservableProperty] private string _totalPlayTime = "0 分钟";
    [ObservableProperty] private string _javaText = "检测中";
    [ObservableProperty] private int _runningCount;
    [ObservableProperty] private bool _hasRunning;
    [ObservableProperty] private string _sortMode = "recent";
    [ObservableProperty] private bool _hasNewMcVersion;
    [ObservableProperty] private string _newMcVersionText = "";

    public bool SortRecent => SortMode == "recent";
    public bool SortName => SortMode == "name";
    public bool SortPlayTime => SortMode == "playtime";

    public bool FilterAll => ActiveFilter == "all";
    public bool FilterVanilla => ActiveFilter == "vanilla";
    public bool FilterMod => ActiveFilter == "mod";

    public HomeViewModel(MainWindowViewModel shell) => _shell = shell;

    public void Refresh()
    {
        RestoreSortFromSettings();
        _ = CheckNewMcVersionAsync();
        var source = _shell.Service.Config.Instances.AsEnumerable();
        source = SortMode switch
        {
            "name" => source.OrderBy(i => i.Name, StringComparer.CurrentCulture),
            "playtime" => source.OrderByDescending(i => i.TotalPlaySeconds),
            _ => source.OrderByDescending(i => i.LastPlayedAt ?? i.CreatedAt)
        };
        var models = source.OrderByDescending(i => i.IsFavorite).ToList();

        _all.Clear();
        foreach (var model in models)
            _all.Add(new InstanceItemViewModel(model, _shell, _running.Contains(model.Id)));

        Featured = _all.FirstOrDefault();
        HasFeatured = Featured != null;
        InstanceCount = _all.Count;
        RunningCount = _running.Count;
        HasRunning = _running.Count > 0;

        var totalSeconds = models.Sum(m => m.TotalPlaySeconds);
        TotalPlayTime = InstanceItemViewModel.FormatDuration(totalSeconds);

        var java = _shell.Service.CachedJava;
        JavaText = java.Count == 0 ? "未安装" : $"Java {java.Max(j => j.MajorVersion)}";

        ApplyFilter();
    }

    public void SetJavaText(string text) => JavaText = text;

    /// <summary>把 settings.json 里保存的排序恢复到界面（只在这里读一次，之后以 SortMode 为准）。</summary>
    private void RestoreSortFromSettings()
    {
        var saved = _shell.Service.Config.Settings.HomeSort;
        if (string.IsNullOrEmpty(saved) || SortMode == saved) return;
        _restoringSort = true;
        try { SortMode = saved; }
        finally { _restoringSort = false; }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSortModeChanged(string value)
    {
        OnPropertyChanged(nameof(SortRecent));
        OnPropertyChanged(nameof(SortName));
        OnPropertyChanged(nameof(SortPlayTime));
        // 由 RestoreSortFromSettings 触发的赋值不需要回写配置、也不必再排一次
        if (_restoringSort) return;
        _shell.Service.Config.Settings.HomeSort = value;
        _shell.Service.Config.SaveSettings();
        Refresh();
    }

    /// <summary>把主页搜索框里的词带到模组页去联网搜索。</summary>
    [RelayCommand]
    private void SearchMods()
    {
        var keyword = SearchText?.Trim();
        _shell.Navigate("mods");
        _shell.Mods.SearchFrom(keyword);
    }

    [RelayCommand]
    private void SetSort(string? mode)
    {
        if (!string.IsNullOrEmpty(mode)) SortMode = mode!;
    }

    [RelayCommand]
    public void ToggleFavorite(InstanceItemViewModel? item)
    {
        if (item == null) return;
        item.Model.IsFavorite = !item.Model.IsFavorite;
        _shell.Service.Config.SaveInstances();
        _shell.Service.SaveInstanceFile(item.Model);
        Refresh();
    }

    [RelayCommand]
    public async Task ExportModpackAsync(InstanceItemViewModel? item)
    {
        if (item == null || _shell.Window == null) return;
        var file = await _shell.Window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出整合包",
            SuggestedFileName = item.Model.Name + ".mrpack",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Modrinth 整合包") { Patterns = new[] { "*.mrpack" } }
            }
        });
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        await _shell.RunTaskAsync($"导出 {item.Model.Name}", async (progress, ct) =>
        {
            await Task.Run(() => _shell.Service.Exporter.Export(item.Model, _shell.Service.Paths, path!), ct);
            _shell.Notify("整合包已导出：" + Path.GetFileName(path));
        });
    }

    private async Task CheckNewMcVersionAsync()
    {
        try
        {
            var manifest = await _shell.Service.Mojang.GetManifestAsync();
            var latest = manifest.Latest?.Release;
            if (string.IsNullOrWhiteSpace(latest)) return;

            var mine = _shell.Service.Config.Instances
                .Select(i => i.GameVersion)
                .Where(v => !string.IsNullOrWhiteSpace(v) && v.StartsWith("1."))
                .ToList();
            if (mine.Count == 0)
            {
                HasNewMcVersion = false;
                return;
            }

            var newest = mine.OrderByDescending(v => v, Comparer<string>.Create(UpdateChecker.CompareVersions)).First();
            if (UpdateChecker.CompareVersions(latest!, newest) > 0)
            {
                HasNewMcVersion = true;
                NewMcVersionText = $"Minecraft {latest} 已发布";
            }
            else HasNewMcVersion = false;
        }
        catch
        {
            HasNewMcVersion = false;
        }
    }

    partial void OnActiveFilterChanged(string value)
    {
        OnPropertyChanged(nameof(FilterAll));
        OnPropertyChanged(nameof(FilterVanilla));
        OnPropertyChanged(nameof(FilterMod));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? "";
        Instances.Clear();
        foreach (var item in _all)
        {
            if (ActiveFilter == "vanilla" && !item.IsVanilla) continue;
            if (ActiveFilter == "mod" && item.IsVanilla) continue;
            if (query.Length > 0 &&
                !item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Model.GameVersion.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            Instances.Add(item);
        }
        IsEmpty = _all.Count == 0;
        IsFilterEmpty = _all.Count > 0 && Instances.Count == 0;
    }

    [RelayCommand]
    private void SetFilter(string? filter) => ActiveFilter = filter ?? "all";

    [RelayCommand]
    private void NewInstance() => _shell.Navigate("new");

    [RelayCommand]
    private Task LaunchFeatured() => Featured == null ? Task.CompletedTask : LaunchAsync(Featured);

    [RelayCommand]
    private Task EditFeatured() => Featured == null ? Task.CompletedTask : EditAsync(Featured);

    [RelayCommand]
    private async Task ImportModpack()
    {
        if (_shell.Window == null) return;
        var files = await _shell.Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择整合包",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Minecraft 整合包") { Patterns = new[] { "*.mrpack", "*.zip" } }
            }
        });

        var file = files.FirstOrDefault();
        if (file == null) return;
        var path = file.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        var name = Path.GetFileNameWithoutExtension(path);
        await _shell.RunTaskAsync($"导入整合包 {name}", async (progress, ct) =>
        {
            var result = await _shell.Service.ImportModpackAsync(path, name, progress, _shell.AppendLog, ct);
            _shell.Notify($"已导入「{result.Instance.Name}」，下载 {result.DownloadedFiles} 个文件" +
                          (result.Warnings.Count > 0 ? $"，{result.Warnings.Count} 个警告" : ""));
            foreach (var warning in result.Warnings.Take(20)) _shell.AppendLog("[警告] " + warning);
        });
        Refresh();
        _shell.Navigate("home");
    }

    public async Task LaunchAsync(InstanceItemViewModel item)
    {
        if (_running.Contains(item.Model.Id))
        {
            _shell.Notify("这个实例已经在运行了", true);
            _shell.ShowLogPanel(true);
            return;
        }

        var account = await _shell.PickAccountAsync();
        if (account == null)
        {
            _shell.Notify("请先在「账户」页面添加一个账户", true);
            _shell.Navigate("accounts");
            return;
        }

        _shell.ClearLog();
        _shell.ShowLogPanel(true);

        // 启动前快速预检：重复 modid 几乎必然崩溃，先确认一下
        if (item.Model.Loader != LoaderType.Vanilla && _shell.Window != null)
        {
            try
            {
                var modsDir = Path.Combine(_shell.Service.Paths.InstanceGameDir(item.Model.Id), "mods");
                var preflight = await Task.Run(() => ModPreflight.Scan(modsDir));
                if (preflight.HasFatal)
                {
                    var duplicates = preflight.Issues
                        .Where(i => i.Kind is ModIssueKind.DuplicateModId or ModIssueKind.UnreadableJar)
                        .Select(i => "· " + i.Title);
                    var proceed = await Dialogs.ConfirmAsync(_shell.Window, "开始前先看一眼",
                        "在「" + item.Name + "」的 mods 目录里发现了可能导致崩溃的问题：\n\n" +
                        string.Join("\n", duplicates) +
                        "\n\n建议先把重复的删掉再启动。是否仍然启动？", "仍然启动");
                    if (!proceed) return;
                }
            }
            catch { }
        }

        _shell.AppendLog($"=== 启动 {item.Name} ({item.Model.VersionId}) ===");

        var id = item.Model.Id;
        await _shell.RunTaskAsync($"启动 {item.Name}", async (progress, ct) =>
        {
            var result = await _shell.Service.LaunchAsync(
                item.Model, account, progress,
                log: _shell.AppendLog,
                gameLog: _shell.AppendLog,
                exited: code =>
                {
                    // Exited 回调来自线程池；_running 与界面状态只在 UI 线程读写
                    Dispatcher.UIThread.Post(() =>
                    {
                        _running.Remove(id);
                        item.IsRunning = false;
                        Refresh();
                        _shell.Notify($"{item.Name} 已退出（代码 {code}）");
                    });
                },
                onCrash: _shell.ShowCrash,
                stage: _shell.SetStatus,
                ct: ct);
            if (!result.Success) throw new InvalidOperationException(result.Message);
            _running.Add(id);
            item.IsRunning = true;
            RunningCount = _running.Count;
            HasRunning = _running.Count > 0;
            _shell.Notify($"正在启动 {item.Name}…");
        });

        Refresh();
        _shell.RefreshAccountChip();
    }

    public async Task DeleteAsync(InstanceItemViewModel item)
    {
        if (_shell.Window == null) return;
        var confirmed = await Dialogs.ConfirmAsync(_shell.Window, "删除实例",
            $"确定要删除「{item.Model.Name}」吗？\n实例目录中的存档与模组也会一并删除，此操作不可恢复。",
            "删除", danger: true);
        if (!confirmed) return;

        _shell.Service.DeleteInstance(item.Model, deleteFiles: true);
        _shell.Notify($"已删除「{item.Model.Name}」");
        Refresh();
    }

    public async Task EditAsync(InstanceItemViewModel item)
    {
        if (_shell.Window == null) return;
        var changed = await EditInstanceDialog.ShowAsync(_shell.Window, _shell, item);
        if (!changed) return;

        _shell.Service.Config.SaveInstances();
        _shell.Service.SaveInstanceFile(item.Model);
        item.ReloadIcon();
        Refresh();
        _shell.Notify($"已保存「{item.Model.Name}」的设置");
    }

    /// <summary>给实例换个图标：把选中的图片复制成实例目录下的 icon.png。</summary>
    public async Task SetIconAsync(InstanceItemViewModel item)
    {
        if (_shell.Window == null) return;
        try
        {
            var files = await _shell.Window.StorageProvider.OpenFilePickerAsync(
                new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "选择实例图标",
                    AllowMultiple = false,
                    FileTypeFilter = new[]
                    {
                        new Avalonia.Platform.Storage.FilePickerFileType("图片")
                        {
                            Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" }
                        }
                    }
                });
            if (files.Count == 0) return;
            var source = files[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(source)) return;

            var dest = Path.Combine(_shell.Service.Paths.InstanceDir(item.Model.Id), "icon.png");
            File.Copy(source, dest, true);
            item.Model.IconPath = null;
            _shell.Service.SaveInstanceFile(item.Model);
            item.ReloadIcon();
            Refresh();
            _shell.Notify("已更新实例图标");
        }
        catch (Exception ex)
        {
            _shell.Notify("设置图标失败：" + ex.Message, true);
        }
    }

    /// <summary>检查关联的 Modrinth 整合包是否有新版本；未关联时引导关联。</summary>
    public async Task CheckPackUpdateAsync(InstanceItemViewModel item)
    {
        if (_shell.Window == null) return;

        try
        {
            if (string.IsNullOrWhiteSpace(item.Model.PackProjectId))
            {
                var link = await PromptDialog.AskAsync(_shell.Window, "关联 Modrinth 整合包",
                    "粘贴整合包链接或 slug（例：modrinth.com/modpack/fabulously-optimized）", "");
                if (string.IsNullOrWhiteSpace(link)) return;
                var title = await _shell.Service.LinkPackAsync(item.Model, link);
                if (title == null)
                {
                    _shell.Notify("没有找到这个整合包，检查一下链接", true);
                    return;
                }
                _shell.Notify($"已关联「{title}」");
            }

            var latest = await _shell.Service.CheckPackUpdateAsync(item.Model);
            if (latest == null)
            {
                _shell.Notify($"「{item.Model.Name}」已是最新整合包版本");
                return;
            }

            await Dialogs.InfoAsync(_shell.Window, "整合包有新版本",
                $"当前版本：{item.Model.PackVersionNumber ?? "未知"}\n最新版本：{latest}\n\n" +
                "建议先备份存档，再重新导入新版本整合包。");
        }
        catch (Exception ex)
        {
            _shell.Notify("检查整合包更新失败：" + ex.Message, true);
        }
    }

    /// <summary>复制实例（含存档），用于同一个版本再开一个世界。</summary>
    public async Task CloneAsync(InstanceItemViewModel item)
    {
        if (_shell.Window == null) return;
        var name = await PromptDialog.AskAsync(_shell.Window, "创建副本", "新实例名称", item.Model.Name + " 副本");
        if (string.IsNullOrWhiteSpace(name)) return;

        var source = item.Model;
        try
        {
            var copy = await Task.Run(() => _shell.Service.CloneInstance(source, name));
            _shell.Notify($"已创建「{copy.Name}」");
            Refresh();
        }
        catch (Exception ex)
        {
            _shell.Notify("创建副本失败：" + ex.Message, true);
        }
    }

    public async Task RepairAsync(InstanceItemViewModel item)
    {
        await _shell.RunTaskAsync($"修复 {item.Model.Name}", async (progress, ct) =>
        {
            var resolved = await _shell.Service.Resolver.ResolveAsync(item.Model.VersionId, ct);
            var installer = new GameInstaller(_shell.Service.Paths, _shell.Service.Mojang)
            {
                MaxConcurrency = Math.Max(4, _shell.Service.Config.Settings.MaxConcurrency),
                MaxDownloadKbps = _shell.Service.Config.Settings.MaxDownloadKbps
            };
            installer.Log = _shell.AppendLog;
            installer.Progress = progress;
            await installer.InstallAsync(resolved, ct);
            _shell.Notify($"「{item.Model.Name}」文件检查完成");
        });
        Refresh();
    }
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;
using Hozine.Core.Services;
using Hozine.Core.Services.Modrinth;

namespace Hozine.Desktop.ViewModels;

public partial class ModsViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;

    public ObservableCollection<Instance> Instances { get; } = new();
    public ObservableCollection<ModProject> Results { get; } = new();
    public ObservableCollection<ModVersion> Versions { get; } = new();

    [ObservableProperty] private Instance? _selectedInstance;
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _contentType = "mod";
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private string _statusText = "输入关键词，搜索 Modrinth 上的项目";
    [ObservableProperty] private ModProject? _selectedProject;
    [ObservableProperty] private ModVersion? _selectedVersion;
    [ObservableProperty] private string _detailTitle = "选择左侧项目查看详情";
    [ObservableProperty] private string _detailDescription = "";
    [ObservableProperty] private string _detailMeta = "";
    [ObservableProperty] private string _installHint = "";
    /// <summary>当前选中项目是否已装到本实例（绑定到详情面板，避免嵌套路径在 null 时误显示）。</summary>
    [ObservableProperty] private bool _selectedIsInstalled;
    [ObservableProperty] private string _searchHint = "";
    [ObservableProperty] private int _totalHits;
    [ObservableProperty] private bool _canLoadMore;
    /// <summary>0 相关度 / 1 下载量 / 2 最新 / 3 关注</summary>
    [ObservableProperty] private int _sortIndex;

    public string[] SortOptions { get; } = { "相关度", "下载量", "最新发布", "最多关注" };

    private int _offset;
    private string _lastQuery = "";
    private readonly Dictionary<string, ModInstallRegistry> _registries = new(StringComparer.Ordinal);

    public bool IsMod => ContentType == "mod";
    public bool ShowVanillaWarning => ContentType == "mod" && SelectedInstance?.Loader == LoaderType.Vanilla;
    public bool IsResourcepack => ContentType == "resourcepack";
    public bool IsShader => ContentType == "shader";

    public ModsViewModel(MainWindowViewModel shell) => _shell = shell;

    public void Refresh()
    {
        _registries.Clear();
        var current = SelectedInstance?.Id;
        Instances.Clear();
        foreach (var instance in _shell.Service.Config.Instances) Instances.Add(instance);
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == current) ?? Instances.FirstOrDefault();
        if (Results.Count == 0 && SelectedInstance != null)
            StatusText = $"当前实例：{SelectedInstance.Name}（{SelectedInstance.GameVersion}）";
    }

    partial void OnSelectedInstanceChanged(Instance? value) =>
        OnPropertyChanged(nameof(ShowVanillaWarning));

    partial void OnContentTypeChanged(string value)
    {
        OnPropertyChanged(nameof(ShowVanillaWarning));
        OnPropertyChanged(nameof(IsMod));
        OnPropertyChanged(nameof(IsResourcepack));
        OnPropertyChanged(nameof(IsShader));
        Results.Clear();
        SelectedProject = null;
        _offset = 0;
        CanLoadMore = false;
        StatusText = "切换了类型，重新搜索吧";
    }

    [RelayCommand]
    private void SetType(string? type)
    {
        if (!string.IsNullOrEmpty(type)) ContentType = type!;
    }

    [RelayCommand]
    private Task Search() => RunSearchAsync(reset: true);

    [RelayCommand]
    private Task LoadMore() => RunSearchAsync(reset: false);

    /// <summary>从主页搜索框跳过来时调用：带上关键词并立即搜索。</summary>
    public void SearchFrom(string? keyword)
    {
        if (!string.IsNullOrWhiteSpace(keyword)) Query = keyword.Trim();
        _ = RunSearchAsync(reset: true);
    }

    private ModInstallRegistry RegistryFor(Instance instance)
    {
        if (_registries.TryGetValue(instance.Id, out var registry)) return registry;
        registry = new ModInstallRegistry(_shell.Service.Paths.InstanceDir(instance.Id));
        _registries[instance.Id] = registry;
        return registry;
    }

    private async Task RunSearchAsync(bool reset)
    {
        if (SelectedInstance == null)
        {
            _shell.Notify("请先选择一个实例", true);
            return;
        }
        if (IsSearching) return;

        var instance = SelectedInstance;
        var rawQuery = Query ?? "";
        var translated = KeywordTranslator.Translate(rawQuery);
        var effective = translated;

        // 没有关键词时直接看下载量最高的，相当于「热门推荐」
        var sort = SortIndex switch
        {
            1 => "downloads",
            2 => "newest",
            3 => "follows",
            _ => string.IsNullOrWhiteSpace(effective) ? "downloads" : "relevance"
        };

        if (reset)
        {
            _offset = 0;
            Results.Clear();
            SelectedProject = null;
        }
        _lastQuery = effective;

        IsSearching = true;
        StatusText = reset ? "搜索中…" : "加载更多…";
        try
        {
            var loader = ContentType == "mod" ? ModrinthApi.LoaderName(instance.Loader) : null;
            var result = await _shell.Service.Modrinth.SearchAsync(effective, ContentType,
                instance.GameVersion, loader, _offset, 25, sort);

            var registry = RegistryFor(instance);
            foreach (var hit in result.Hits)
            {
                hit.IsInstalled = registry.IsInstalled(hit.ProjectId);
                Results.Add(hit);
            }

            _offset += result.Hits.Count;
            TotalHits = (int)result.TotalHits;
            CanLoadMore = _offset < result.TotalHits && result.Hits.Count > 0;

            SearchHint = KeywordTranslator.Changed(rawQuery, translated)
                ? $"已把「{rawQuery.Trim()}」理解为 “{translated}”"
                : "";

            StatusText = Results.Count == 0
                ? "没有找到结果，换个关键词试试"
                : $"共 {TotalHits} 个结果，已显示 {Results.Count} 个";
        }
        catch (Exception ex)
        {
            StatusText = "搜索失败：" + ex.Message;
        }
        finally
        {
            IsSearching = false;
        }
    }

    partial void OnSelectedProjectChanged(ModProject? value)
    {
        if (value == null)
        {
            SelectedIsInstalled = false;
            return;
        }
        DetailTitle = value.Title;
        DetailDescription = value.Description;
        DetailMeta = $"{value.DownloadsText} · {value.CategoriesText}";
        InstallHint = "";
        SelectedIsInstalled = value.IsInstalled;
        _ = LoadVersionsAsync(value);
    }

    private async Task LoadVersionsAsync(ModProject project)
    {
        IsLoadingVersions = true;
        Versions.Clear();
        SelectedVersion = null;
        try
        {
            var instance = SelectedInstance;
            var loader = instance != null && ContentType == "mod" ? ModrinthApi.LoaderName(instance.Loader) : null;
            var list = await _shell.Service.Modrinth.GetVersionsAsync(project.ProjectId,
                instance?.GameVersion, loader);
            if (list.Count == 0)
            {
                var all = await _shell.Service.Modrinth.GetVersionsAsync(project.ProjectId, null, null);
                foreach (var v in all.Take(10)) Versions.Add(v);
                InstallHint = $"没有完全匹配 {instance?.GameVersion} 的版本，已列出最近版本";
            }
            else
            {
                foreach (var v in list.Take(20)) Versions.Add(v);
                InstallHint = $"共 {list.Count} 个匹配版本";
            }
            SelectedVersion = Versions.FirstOrDefault();
        }
        catch (Exception ex)
        {
            InstallHint = "获取版本失败：" + ex.Message;
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    [RelayCommand]
    private async Task Install()
    {
        if (SelectedInstance == null) { _shell.Notify("请先选择实例", true); return; }
        if (SelectedVersion == null) { _shell.Notify("请选择要安装的版本", true); return; }

        var version = SelectedVersion;
        var instance = SelectedInstance;
        var subDir = ContentType switch
        {
            "resourcepack" => "resourcepacks",
            "shader" => "shaderpacks",
            _ => "mods"
        };
        var target = Path.Combine(_shell.Service.Paths.InstanceGameDir(instance.Id), subDir);

        await _shell.RunTaskAsync($"安装 {version.Name}", async (progress, ct) =>
        {
            var loader = ModrinthApi.LoaderName(instance.Loader);
            var dependencyNames = new List<string>();
            var (installed, skipped) = await _shell.Service.Modrinth.InstallWithDependenciesAsync(
                version, target, instance.GameVersion, loader,
                onItem: name =>
                {
                    if (name.StartsWith("前置", StringComparison.Ordinal))
                        lock (dependencyNames) dependencyNames.Add(name[2..].Trim());
                    _shell.SetProgress(0, $"安装 {name}");
                },
                ct: ct).ConfigureAwait(false);

            var summary = installed.Count + skipped.Count;

            // 记下装过哪些项目，搜索结果里就能标「已安装」
            var registry = RegistryFor(instance);
            var mainFile = Path.GetFileName(installed.LastOrDefault() ?? version.Name);
            registry.Add(version.ProjectId, mainFile);
            SelectedProject!.IsInstalled = true;
            SelectedIsInstalled = true;
            foreach (var row in Results.Where(r => r.ProjectId == version.ProjectId))
                row.IsInstalled = true;

            _shell.Notify(dependencyNames.Count > 0
                ? $"已安装 {mainFile}，并自动补装 {dependencyNames.Count} 个前置"
                : summary > 0 ? $"已安装 {summary} 个文件" : "文件已存在，无需下载");
            InstallHint = dependencyNames.Count > 0
                ? $"已自动安装前置：{string.Join("、", dependencyNames.Take(4))}"
                : "已安装，重启游戏后生效";
        });
    }

    [RelayCommand]
    private void OpenTargetFolder()
    {
        if (SelectedInstance == null) return;
        var subDir = ContentType switch
        {
            "resourcepack" => "resourcepacks",
            "shader" => "shaderpacks",
            _ => "mods"
        };
        try
        {
            var dir = Path.Combine(_shell.Service.Paths.InstanceGameDir(SelectedInstance.Id), subDir);
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _shell.Notify("无法打开目录：" + ex.Message, true);
        }
    }

    [RelayCommand]
    private void OpenProjectPage()
    {
        if (SelectedProject == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = $"https://modrinth.com/{ContentType}/{SelectedProject.Slug}",
                UseShellExecute = true
            });
        }
        catch { }
    }

    [RelayCommand]
    private async Task InstallFromCurseForge()
    {
        if (SelectedInstance == null || _shell.Window == null)
        {
            _shell.Notify("请先选择一个实例", true);
            return;
        }
        await CurseForgeDialog.ShowAsync(_shell.Window, _shell.Service, SelectedInstance, ContentType,
            (message, isError) => _shell.Notify(message, isError));
    }

    // ---------------- 模组预检 ----------------

    [RelayCommand]
    private async Task CheckConflicts()
    {
        if (SelectedInstance == null || _shell.Window == null)
        {
            _shell.Notify("请先选择一个实例", true);
            return;
        }
        if (IsCheckingUpdates) return;

        var instance = SelectedInstance;
        var modsDir = Path.Combine(_shell.Service.Paths.InstanceGameDir(instance.Id), "mods");
        if (!Directory.Exists(modsDir))
        {
            _shell.Notify("这个实例还没有 mods 目录");
            return;
        }

        IsCheckingUpdates = true;
        StatusText = "正在检查模组冲突…";
        try
        {
            var result = await Task.Run(() => ModPreflight.Scan(modsDir));
            if (result.Scanned == 0)
            {
                _shell.Notify("这个实例还没有安装模组");
                return;
            }
            if (!result.HasIssues)
            {
                StatusText = $"已检查 {result.Scanned} 个模组，未发现重复或缺失前置";
                _shell.Notify(StatusText);
                return;
            }
            StatusText = $"检查 {result.Scanned} 个模组，发现 {result.Issues.Count} 个问题";
            await ModPreflightDialog.ShowAsync(_shell.Window, result);
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    // ---------------- 已装模组更新 ----------------

    [ObservableProperty] private bool _isCheckingUpdates;

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (SelectedInstance == null || _shell.Window == null)
        {
            _shell.Notify("请先选择一个实例", true);
            return;
        }
        if (IsCheckingUpdates) return;

        var instance = SelectedInstance;
        var modsDir = Path.Combine(_shell.Service.Paths.InstanceGameDir(instance.Id), "mods");
        if (!Directory.Exists(modsDir) || !Directory.EnumerateFiles(modsDir, "*.jar").Any())
        {
            _shell.Notify("这个实例还没有安装模组");
            return;
        }

        IsCheckingUpdates = true;
        StatusText = "正在核对已装模组的版本…";
        try
        {
            var scan = await _shell.Service.ModUpdates.CheckAsync(
                modsDir, instance.GameVersion, ModrinthApi.LoaderName(instance.Loader));
            StatusText = scan.Updates.Count == 0
                ? $"已检查 {scan.Total} 个文件，都是最新版本"
                : $"发现 {scan.Updates.Count} 个可更新的模组";
            await ModUpdatesDialog.ShowAsync(_shell.Window, scan, UpdateOneAsync, UpdateManyAsync);
        }
        catch (Exception ex)
        {
            StatusText = "检查更新失败：" + ex.Message;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private async Task UpdateOneAsync(ModUpdateInfo info)
    {
        var dir = Path.GetDirectoryName(info.FilePath);
        if (string.IsNullOrEmpty(dir)) throw new IOException("找不到模组所在目录");
        var newPath = Path.Combine(dir, info.LatestFileName ?? "");
        await _shell.Service.Modrinth.InstallAsync(info.Latest, dir);
        // 文件名变化时删掉旧版本，避免两个版本同时加载
        if (!string.Equals(info.FilePath, newPath, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(info.FilePath); } catch { }
        }
    }

    private async Task UpdateManyAsync(IReadOnlyList<ModUpdateInfo> list)
    {
        foreach (var item in list) await UpdateOneAsync(item);
    }
}

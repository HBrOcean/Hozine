using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;

namespace Hozine.Desktop.ViewModels;

public sealed class LoaderOption
{
    public LoaderType Type { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public override string ToString() => Name;
}

public partial class NewInstanceViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private List<VersionEntry> _allVersions = new();
    private int _loaderRequestId;
    private bool _loaded;

    public ObservableCollection<VersionEntry> Versions { get; } = new();
    public ObservableCollection<string> LoaderVersions { get; } = new();
    public ObservableCollection<LoaderOption> Loaders { get; } = new();

    [ObservableProperty] private VersionEntry? _selectedVersion;
    [ObservableProperty] private LoaderOption? _selectedLoader;
    [ObservableProperty] private string? _selectedLoaderVersion;
    [ObservableProperty] private string _instanceName = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _showSnapshots;
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private bool _isLoadingLoaderVersions;
    [ObservableProperty] private string _loaderHint = "";
    [ObservableProperty] private bool _canCreate;

    public NewInstanceViewModel(MainWindowViewModel shell)
    {
        _shell = shell;
        Loaders.Add(new LoaderOption { Type = LoaderType.Vanilla, Name = "原版", Description = "纯净的官方版本" });
        Loaders.Add(new LoaderOption { Type = LoaderType.Fabric, Name = "Fabric", Description = "轻量、更新快，模组生态活跃" });
        Loaders.Add(new LoaderOption { Type = LoaderType.Quilt, Name = "Quilt", Description = "Fabric 的衍生加载器" });
        Loaders.Add(new LoaderOption { Type = LoaderType.Forge, Name = "Forge", Description = "老牌加载器，大型整合包常用" });
        Loaders.Add(new LoaderOption { Type = LoaderType.NeoForge, Name = "NeoForge", Description = "Forge 的分支，1.20.1+ 主流" });
        SelectedLoader = Loaders[0];
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded || IsLoadingVersions) return;
        IsLoadingVersions = true;
        try
        {
            var manifest = await _shell.Service.Mojang.GetManifestAsync();
            _allVersions = manifest.Versions
                .OrderByDescending(v => v.IsRelease)
                .ThenByDescending(v => v.ReleaseTime)
                .ToList();
            ApplyFilter();
            _loaded = true;
        }
        catch (Exception ex)
        {
            _shell.Notify("获取版本列表失败：" + ex.Message, true);
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnShowSnapshotsChanged(bool value) => ApplyFilter();

    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? "";
        var release = Versions.FirstOrDefault(v => v.Id == SelectedVersion?.Id);

        Versions.Clear();
        foreach (var v in _allVersions)
        {
            if (!ShowSnapshots && !v.IsRelease) continue;
            if (query.Length > 0 && !v.Id.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            Versions.Add(v);
            if (Versions.Count >= 400) break;
        }

        if (release != null) SelectedVersion = Versions.FirstOrDefault(v => v.Id == release.Id);
        if (SelectedVersion == null) SelectedVersion = Versions.FirstOrDefault();
    }

    public string SelectedVersionText => SelectedVersion?.Id ?? "请选择左侧版本";
    public bool IsLoaderVersionVisible => SelectedLoader?.Type != LoaderType.Vanilla;

    partial void OnSelectedVersionChanged(VersionEntry? value)
    {
        OnPropertyChanged(nameof(SelectedVersionText));
        if (value != null && string.IsNullOrWhiteSpace(InstanceName))
            InstanceName = value.Id;
        UpdateCanCreate();
        _ = ReloadLoaderVersionsAsync();
    }

    partial void OnSelectedLoaderChanged(LoaderOption? value)
    {
        OnPropertyChanged(nameof(IsLoaderVersionVisible));
        UpdateCanCreate();
        _ = ReloadLoaderVersionsAsync();
    }

    partial void OnSelectedLoaderVersionChanged(string? value) => UpdateCanCreate();

    partial void OnInstanceNameChanged(string value) => UpdateCanCreate();

    private void UpdateCanCreate()
    {
        CanCreate = SelectedVersion != null && SelectedLoader != null &&
                    (SelectedLoader.Type == LoaderType.Vanilla || !string.IsNullOrWhiteSpace(SelectedLoaderVersion)) &&
                    !IsLoadingLoaderVersions;
    }

    private async Task ReloadLoaderVersionsAsync()
    {
        var requestId = ++_loaderRequestId;
        LoaderVersions.Clear();
        SelectedLoaderVersion = null;
        var version = SelectedVersion;
        var loader = SelectedLoader;
        if (version == null || loader == null) return;

        if (loader.Type == LoaderType.Vanilla)
        {
            LoaderHint = "原版无需额外安装";
            IsLoadingLoaderVersions = false;
            UpdateCanCreate();
            return;
        }

        IsLoadingLoaderVersions = true;
        LoaderHint = $"正在获取 {loader.Name} 版本…";
        try
        {
            var list = loader.Type switch
            {
                LoaderType.Fabric => await _shell.Service.Loaders.GetFabricLoaderVersionsAsync(version.Id, LoaderType.Fabric),
                LoaderType.Quilt => await _shell.Service.Loaders.GetFabricLoaderVersionsAsync(version.Id, LoaderType.Quilt),
                LoaderType.Forge => await _shell.Service.Loaders.GetForgeVersionsAsync(version.Id),
                LoaderType.NeoForge => await _shell.Service.Loaders.GetNeoForgeVersionsAsync(version.Id),
                _ => new List<string>()
            };
            if (requestId != _loaderRequestId) return;

            foreach (var v in list) LoaderVersions.Add(v);
            SelectedLoaderVersion = LoaderVersions.FirstOrDefault();
            LoaderHint = list.Count == 0
                ? $"{loader.Name} 没有适用于 {version.Id} 的版本"
                : $"共 {list.Count} 个可用版本，推荐最新的 {list[0]}";
        }
        catch (Exception ex)
        {
            if (requestId == _loaderRequestId)
                LoaderHint = "获取加载器版本失败：" + ex.Message;
        }
        finally
        {
            if (requestId == _loaderRequestId)
            {
                IsLoadingLoaderVersions = false;
                UpdateCanCreate();
            }
        }
    }

    [RelayCommand]
    private async Task Create()
    {
        if (!CanCreate) return;
        var version = SelectedVersion!;
        var loader = SelectedLoader!;
        var name = string.IsNullOrWhiteSpace(InstanceName) ? $"{version.Id} {loader.Name}".Trim() : InstanceName.Trim();

        await _shell.RunTaskAsync($"创建 {name}", async (progress, ct) =>
        {
            var instance = await _shell.Service.CreateInstanceAsync(
                name, version.Id, loader.Type, SelectedLoaderVersion, _shell.AppendLog, ct);
            _shell.Notify($"实例「{instance.Name}」已创建");
            InstanceName = "";
        });

        _shell.Navigate("home");
    }

    [RelayCommand]
    private async Task InstallJava()
    {
        var major = SelectedVersion?.Id is { } id && id.StartsWith("1.2") ? 21 : 21;
        await _shell.RunTaskAsync("安装 Java", async (progress, ct) =>
        {
            var info = await _shell.Service.InstallJavaAsync(major, progress, ct);
            _shell.Notify($"已安装 {info.Display}");
        });
    }
}

using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

public partial class ServersViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;

    public ObservableCollection<Instance> Instances { get; } = new();
    public ObservableCollection<ServerEntry> Servers { get; } = new();

    [ObservableProperty] private Instance? _selectedInstance;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newAddress = "";
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _hint = "";

    public ServersViewModel(MainWindowViewModel shell) => _shell = shell;

    public void Refresh()
    {
        var current = SelectedInstance?.Id;
        Instances.Clear();
        foreach (var instance in _shell.Service.Config.Instances) Instances.Add(instance);
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == current) ?? Instances.FirstOrDefault();
        if (SelectedInstance == null)
        {
            Servers.Clear();
            IsEmpty = true;
            Hint = "先创建一个实例，再来添加服务器";
        }
    }

    partial void OnSelectedInstanceChanged(Instance? value) => Load();

    private void Load()
    {
        Servers.Clear();
        if (SelectedInstance == null) { IsEmpty = true; return; }
        var gameDir = _shell.Service.Paths.InstanceGameDir(SelectedInstance.Id);
        foreach (var server in _shell.Service.Servers.Load(gameDir)) Servers.Add(server);
        IsEmpty = Servers.Count == 0;
        Hint = Servers.Count == 0 ? "这个实例还没有保存过服务器" : $"共 {Servers.Count} 个服务器";
    }

    [RelayCommand]
    private void Add()
    {
        if (SelectedInstance == null) { _shell.Notify("请先选择实例", true); return; }
        var address = NewAddress.Trim();
        if (string.IsNullOrWhiteSpace(address))
        {
            _shell.Notify("请填写服务器地址", true);
            return;
        }
        var name = string.IsNullOrWhiteSpace(NewName) ? address : NewName.Trim();
        Servers.Add(new ServerEntry { Name = name, Ip = address });
        Save();
        NewName = "";
        NewAddress = "";
        _shell.Notify($"已添加服务器 {name}");
    }

    [RelayCommand]
    private void Remove(ServerEntry? server)
    {
        if (server == null) return;
        Servers.Remove(server);
        Save();
        _shell.Notify($"已移除 {server.Name}");
    }

    private void Save()
    {
        if (SelectedInstance == null) return;
        var gameDir = _shell.Service.Paths.InstanceGameDir(SelectedInstance.Id);
        try
        {
            _shell.Service.Servers.Save(gameDir, Servers);
            IsEmpty = Servers.Count == 0;
            Hint = Servers.Count == 0 ? "这个实例还没有保存过服务器" : $"共 {Servers.Count} 个服务器";
        }
        catch (Exception ex)
        {
            _shell.Notify("保存 servers.dat 失败：" + ex.Message, true);
        }
    }

    [RelayCommand]
    private Task Join(ServerEntry? server) => server == null ? Task.CompletedTask : LaunchAsync(server);

    [RelayCommand]
    private void OpenFolder()
    {
        if (SelectedInstance == null) return;
        try
        {
            var dir = _shell.Service.Paths.InstanceGameDir(SelectedInstance.Id);
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch { }
    }

    private async Task LaunchAsync(ServerEntry server)
    {
        var instance = SelectedInstance;
        if (instance == null) return;

        var account = await _shell.PickAccountAsync();
        if (account == null)
        {
            _shell.Notify("请先在「账户」页面添加一个账户", true);
            _shell.Navigate("accounts");
            return;
        }

        _shell.ClearLog();
        _shell.ShowLogPanel(true);
        _shell.AppendLog($"=== 连接 {server.Name} ({server.Ip}) ===");

        await _shell.RunTaskAsync($"连接 {server.Name}", async (progress, ct) =>
        {
            var result = await _shell.Service.LaunchAsync(instance, account, progress,
                log: _shell.AppendLog,
                gameLog: _shell.AppendLog,
                exited: code => Dispatcher.UIThread.Post(() => _shell.Notify($"游戏已退出（代码 {code}）")),
                serverAddress: server.Ip,
                onCrash: _shell.ShowCrash,
                stage: _shell.SetStatus,
                ct: ct);
            if (!result.Success) throw new InvalidOperationException(result.Message);
            _shell.Notify($"正在启动并连接 {server.Name}…");
        });
    }
}

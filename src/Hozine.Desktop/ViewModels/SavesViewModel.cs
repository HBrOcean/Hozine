using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

public sealed class BackupItem
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string TimeText { get; init; } = "";
    public string SizeText { get; init; } = "";
}

public partial class SavesViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;

    public ObservableCollection<Instance> Instances { get; } = new();
    public ObservableCollection<SaveEntry> Saves { get; } = new();
    public ObservableCollection<BackupItem> Backups { get; } = new();

    [ObservableProperty] private Instance? _selectedInstance;
    [ObservableProperty] private bool _isSavesEmpty = true;
    [ObservableProperty] private bool _isBackupsEmpty = true;
    [ObservableProperty] private string _hint = "";

    public SavesViewModel(MainWindowViewModel shell) => _shell = shell;

    public void Refresh()
    {
        var current = SelectedInstance?.Id;
        Instances.Clear();
        foreach (var instance in _shell.Service.Config.Instances) Instances.Add(instance);
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == current) ?? Instances.FirstOrDefault();
        Load();
    }

    partial void OnSelectedInstanceChanged(Instance? value) => Load();

    private void Load()
    {
        Saves.Clear();
        Backups.Clear();
        if (SelectedInstance == null)
        {
            IsSavesEmpty = true;
            IsBackupsEmpty = true;
            Hint = "先创建一个实例";
            return;
        }

        foreach (var save in _shell.Service.Backups.ListSaves(SelectedInstance.Id)) Saves.Add(save);
        foreach (var path in _shell.Service.Backups.ListBackups(SelectedInstance.Id))
        {
            var info = new FileInfo(path);
            Backups.Add(new BackupItem
            {
                Path = path,
                TimeText = info.LastWriteTime.ToString("MM-dd HH:mm"),
                SizeText = info.Length >= 1024 * 1024
                    ? $"{info.Length / 1024.0 / 1024:0.#} MB"
                    : $"{info.Length / 1024.0:0.#} KB"
            });
        }

        IsSavesEmpty = Saves.Count == 0;
        IsBackupsEmpty = Backups.Count == 0;
        Hint = Saves.Count == 0 ? "这个实例还没有存档（进入游戏创建世界后会出现在这里）" : $"共 {Saves.Count} 个存档";
    }

    [RelayCommand]
    private async Task Backup(SaveEntry? save)
    {
        if (save == null || SelectedInstance == null) return;
        var instance = SelectedInstance;
        await _shell.RunTaskAsync($"备份 {save.Name}", async (progress, ct) =>
        {
            var path = await Task.Run(() => _shell.Service.Backups.Backup(instance.Id, save, ct), ct);
            _shell.Notify($"已备份到 {Path.GetFileName(path)}");
        });
        Load();
    }

    [RelayCommand]
    private async Task DeleteSave(SaveEntry? save)
    {
        if (save == null) return;
        if (_shell.Window == null) return;
        var ok = await Dialogs.ConfirmAsync(_shell.Window, "删除存档",
            $"确定删除存档「{save.Name}」吗？此操作不可恢复。", "删除", danger: true);
        if (!ok) return;
        try
        {
            _shell.Service.Backups.DeleteSave(save);
            _shell.Notify($"已删除 {save.Name}");
        }
        catch (Exception ex)
        {
            _shell.Notify("删除失败：" + ex.Message, true);
        }
        Load();
    }

    [RelayCommand]
    private async Task Restore(BackupItem? backup)
    {
        if (backup == null || SelectedInstance == null) return;
        if (_shell.Window == null) return;

        var name = Path.GetFileNameWithoutExtension(backup.FileName);
        var index = name.LastIndexOf('-');
        var targetName = index > 0 ? name[..index] : name;
        targetName += " (恢复)";

        var ok = await Dialogs.ConfirmAsync(_shell.Window, "还原备份",
            $"将备份还原为新存档「{targetName}」？不会覆盖现有存档。", "还原");
        if (!ok) return;

        try
        {
            _shell.Service.Backups.Restore(SelectedInstance.Id, backup.Path, targetName);
            _shell.Notify($"已还原为 {targetName}");
        }
        catch (Exception ex)
        {
            _shell.Notify("还原失败：" + ex.Message, true);
        }
        Load();
    }

    [RelayCommand]
    private void OpenSavesFolder()
    {
        if (SelectedInstance == null) return;
        try
        {
            var dir = _shell.Service.Backups.SavesDir(SelectedInstance.Id);
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private async Task RefreshAll() => await Task.Run(Load);
}

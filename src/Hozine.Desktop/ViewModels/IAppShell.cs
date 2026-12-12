using Avalonia.Controls;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>页面 ViewModel 与主窗口交互的契约。</summary>
public interface IAppShell
{
    LauncherService Service { get; }
    Window? Window { get; }

    /// <summary>执行一个带进度与错误提示的后台任务。</summary>
    Task RunTaskAsync(string title, Func<IProgress<DownloadProgressInfo>, CancellationToken, Task> work);

    /// <summary>执行一个无进度任务（仍显示忙碌状态）。</summary>
    Task<T> RunBusyAsync<T>(string status, Func<Task<T>> work);

    void Notify(string message, bool isError = false);
    void Navigate(string key);
    void AppendLog(string line);
    void ClearLog();
    void SetProgress(double percent, string status);
    void ShowLogPanel(bool show);
}

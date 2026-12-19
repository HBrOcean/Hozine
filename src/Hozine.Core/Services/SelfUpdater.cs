using System.Diagnostics;
using System.Text;

namespace Hozine.Core.Services;

/// <summary>
/// 启动器自更新：把新版本下载到临时目录，退出后由脚本替换当前 exe 并重启。
/// 只支持 Windows 与 Linux 的单文件发布；macOS / 开发环境只下载不替换。
/// </summary>
public static class SelfUpdater
{
    public sealed class PreparedUpdate
    {
        public string NewExecutable { get; init; } = "";
        public bool CanApply { get; init; }
    }

    public static string? CurrentExecutablePath()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path)) return null;
        return Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? null : path;
    }

    public static async Task<PreparedUpdate> DownloadAsync(string url, string version,
        string? expectedSha256 = null, long expectedSize = 0,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "horizon-update");
        Directory.CreateDirectory(dir);
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";
        var target = Path.Combine(dir, $"Hozine-{version}{ext}");

        using var resp = await Http.GetAsync(url, retries: 2, ct).ConfigureAwait(false);
        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(target);

        var buffer = new byte[1 << 16];
        long received = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            if (total > 0) progress?.Report((double)received / total);
        }
        await output.FlushAsync(ct).ConfigureAwait(false);

        // 要替换掉正在运行的可执行文件，校验不通过就不要碰磁盘上的旧版本
        if (expectedSize > 0 && received != expectedSize)
        {
            TryDelete(target);
            throw new InvalidDataException($"更新包大小不符（{received}/{expectedSize} 字节），已丢弃，请重试");
        }
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = await FileDownloader.ComputeSha256Async(target, ct).ConfigureAwait(false);
            if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(target);
                throw new InvalidDataException("更新包 SHA-256 校验失败，已丢弃，请重试");
            }
        }
        else if (received == 0)
        {
            TryDelete(target);
            throw new InvalidDataException("更新包为空，已丢弃，请重试");
        }

        var current = CurrentExecutablePath();
        var canApply = current != null && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());
        return new PreparedUpdate { NewExecutable = target, CanApply = canApply };
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Diagnostics.Warn("删除校验失败的更新包失败", ex); }
    }

    /// <summary>
    /// 启动一个延迟脚本：等待当前进程退出 → 用新文件替换旧 exe → 启动新版本 → 自删。
    /// 调用后主程序应当立即退出。
    /// </summary>
    public static bool ApplyAndRestart(string newExecutable, out string message)
    {
        var current = CurrentExecutablePath();
        if (current == null)
        {
            message = "当前是开发环境运行，无法自动替换。请手动用下载的文件覆盖。";
            return false;
        }
        if (!File.Exists(newExecutable))
        {
            message = "新版本文件不存在，请重新下载。";
            return false;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var script = Path.Combine(Path.GetTempPath(), "horizon-update", "apply.cmd");
                var content =
                    "@echo off\r\n" +
                    "timeout /t 2 /nobreak >nul\r\n" +
                    ":retry\r\n" +
                    $"del \"{current}\" >nul 2>&1\r\n" +
                    $"if exist \"{current}\" (timeout /t 1 /nobreak >nul & goto retry)\r\n" +
                    $"copy /y \"{newExecutable}\" \"{current}\" >nul\r\n" +
                    $"start \"\" \"{current}\"\r\n" +
                    "del \"%~f0\" >nul 2>&1\r\n";
                File.WriteAllText(script, content, Encoding.ASCII);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"{script}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                message = "启动器将退出，几秒后自动替换为新版本并重新打开。";
                return true;
            }

            if (OperatingSystem.IsLinux())
            {
                // Linux 允许替换正在运行的文件，直接复制再重启
                File.Copy(newExecutable, current, true);
                Process.Start(new ProcessStartInfo
                {
                    FileName = current,
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(current) ?? "/"
                });
                message = "已替换为新版本，正在重新启动。";
                return true;
            }

            message = "当前平台不支持自动替换。";
            return false;
        }
        catch (Exception ex)
        {
            message = "自动更新失败：" + ex.Message + "。请手动用下载的文件覆盖。";
            return false;
        }
    }
}

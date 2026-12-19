using System.Diagnostics;
using System.Text;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

/// <summary>
/// 一次启动要用的回调集合。放在参数里按次传递，而不是挂在 <see cref="GameLauncher"/> 上 —— 
/// 多个实例同时启动时，共享字段会被后一次启动覆盖，日志和退出事件就串到别的实例上去了。
/// </summary>
public sealed class LaunchCallbacks
{
    public IProgress<DownloadProgressInfo>? Progress { get; init; }
    public Action<string>? Log { get; init; }
    /// <summary>阶段回调：解析版本 / 检查 Java / 下载 / 启动。</summary>
    public Action<string>? Stage { get; init; }
    /// <summary>进程退出时回调（参数为退出码）。</summary>
    public Action<int>? Exited { get; init; }
}

/// <summary>准备文件并真正启动 Java 进程。</summary>
public sealed class GameLauncher
{
    private readonly AppPaths _paths;
    private readonly MojangApi _api;
    private readonly VersionResolver _resolver;
    private readonly JavaScanner _javaScanner;
    private readonly ConfigStore _config;

    public GameLauncher(AppPaths paths, MojangApi api, VersionResolver resolver, JavaScanner javaScanner, ConfigStore config)
    {
        _paths = paths;
        _api = api;
        _resolver = resolver;
        _javaScanner = javaScanner;
        _config = config;
    }

    public async Task<LaunchResult> LaunchAsync(Instance instance, Account account, LaunchOptions options,
        LaunchCallbacks? callbacks = null, string? instanceJavaPath = null, CancellationToken ct = default)
    {
        var progress = callbacks?.Progress;
        var log = callbacks?.Log;
        var stage = callbacks?.Stage;
        try
        {
            stage?.Invoke("解析版本");
            log?.Invoke($"解析版本 {instance.VersionId}…");
            var resolved = await _resolver.ResolveAsync(instance.VersionId, ct).ConfigureAwait(false);

            stage?.Invoke("检查 Java");
            var java = await PickJavaAsync(resolved.RequiredJavaMajor, instanceJavaPath, instance.JavaPath, ct).ConfigureAwait(false);
            if (java == null)
            {
                // 找不到合适版本的 Java：自动下载一个再继续，不让用户自己去找
                stage?.Invoke($"自动安装 Java {resolved.RequiredJavaMajor}");
                log?.Invoke($"未找到 Java {resolved.RequiredJavaMajor}，正在自动下载…");
                try
                {
                    java = await new JavaInstaller(_paths).InstallAsync(resolved.RequiredJavaMajor, progress, ct)
                        .ConfigureAwait(false);
                    log?.Invoke($"已安装 {java.Display}");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"找不到 Java {resolved.RequiredJavaMajor}，自动安装也失败了：{ex.Message}。" +
                        Environment.NewLine +
                        "可以在「设置 → Java」里手动指定一个 java 可执行文件。", ex);
                }
            }
            log?.Invoke($"使用 {java.Display}");

            var concurrency = ResolveConcurrency();
            var installer = new GameInstaller(_paths, _api)
            {
                MaxConcurrency = concurrency,
                MaxDownloadKbps = _config.Settings.MaxDownloadKbps,
                VerifySha1 = _config.Settings.VerifyAllFiles,
                Stage = stage
            };
            installer.Log = log;
            installer.Progress = progress;
            var assetIndex = await installer.InstallAsync(resolved, ct).ConfigureAwait(false);

            var gameDir = _paths.InstanceGameDir(instance.Id);
            if (assetIndex is { MapToResources: true })
                installer.CopyAssetsToResources(assetIndex, Path.Combine(gameDir, "resources"));

            var args = new LaunchCommandBuilder(_paths).Build(resolved, instance, account, java, options);

            // 保存启动脚本，方便排查问题
            var logDir = Path.Combine(_paths.Logs, instance.Id);
            Directory.CreateDirectory(logDir);
            WriteLaunchScript(java.Path, args, gameDir, Path.Combine(logDir, OperatingSystem.IsWindows() ? "launch.bat" : "launch.sh"));

            stage?.Invoke("启动游戏进程");
            log?.Invoke("启动游戏进程…");
            var latestLog = Path.Combine(logDir, "latest.log");
            RotateLogs(logDir);

            var psi = new ProcessStartInfo(java.Path)
            {
                WorkingDirectory = gameDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            // stdout 与 stderr 各有一个读线程往同一个文件写，而 StreamWriter 不是线程安全的
            var logGate = new object();
            var logWriter = new StreamWriter(latestLog, false, new UTF8Encoding(false)) { AutoFlush = true };
            var logClosed = false;

            void WriteGameLog(string? line)
            {
                if (line == null) return;
                lock (logGate)
                {
                    if (logClosed) return;
                    try { logWriter.WriteLine(line); }
                    catch (Exception ex) { Diagnostics.Warn("写 latest.log 失败", ex); }
                }
                log?.Invoke(line);
            }

            void CloseLog()
            {
                lock (logGate)
                {
                    try { logWriter.Dispose(); } catch { }
                    logClosed = true;
                }
            }

            process.OutputDataReceived += (_, e) => WriteGameLog(e.Data);
            process.ErrorDataReceived += (_, e) => WriteGameLog(e.Data);
            process.Exited += (_, _) =>
            {
                // Exited 经常早于两个读线程读完：先等输出排空再收尾，
                // 否则 latest.log 会缺最后几行 —— 崩溃原因恰恰在那里，崩溃诊断也就读不到。
                DrainOutput(process);
                CloseLog();
                try { callbacks?.Exited?.Invoke(process.ExitCode); } catch (Exception ex) { Diagnostics.Error("退出回调异常", ex); }
            };

            // 启动失败时必须放开 latest.log，否则文件一直被占着，之后的启动都打不开它
            try
            {
                if (!process.Start())
                {
                    CloseLog();
                    return LaunchResult.Fail("进程启动失败");
                }
            }
            catch
            {
                CloseLog();
                throw;
            }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            log?.Invoke($"游戏已启动（PID {process.Id}）");

            return LaunchResult.Ok(process.Id);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 用户主动取消：原样向上传递，界面才能显示「已取消」而不是「任务失败」
            throw;
        }
        catch (Exception ex)
        {
            Diagnostics.Error($"启动 {instance.VersionId} 失败", ex);
            log?.Invoke("启动失败：" + ex.Message);
            return LaunchResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// 等 BeginOutputReadLine / BeginErrorReadLine 的异步读线程读到 EOF 并派发完所有行。
    /// 加超时是因为游戏若派生了继承管道的子进程，EOF 可能一直不来。
    /// </summary>
    private static void DrainOutput(Process process)
    {
        try
        {
            if (!Task.Run(() => process.WaitForExit()).Wait(TimeSpan.FromSeconds(5)))
                Diagnostics.Warn("等待游戏输出排空超时，latest.log 可能缺少最后几行");
        }
        catch (Exception ex)
        {
            Diagnostics.Warn("等待游戏输出排空失败", ex);
        }
    }

    /// <summary>并发数：设置为 0 时按上次测速的带宽自动选（8 / 16 / 32）。</summary>
    private int ResolveConcurrency()
    {
        var configured = _config.Settings.MaxConcurrency;
        if (configured > 0) return Math.Clamp(configured, 1, 64);
        var kbps = Math.Max(0, _config.Settings.LastBenchmarkKbps);
        return kbps switch
        {
            0 => 16,
            < 2048 => 8,
            < 8192 => 16,
            _ => 32
        };
    }

    public async Task<JavaInfo?> PickJavaAsync(int requiredMajor, string? instanceJava, string? explicitPath = null, CancellationToken ct = default)
    {
        var candidates = new List<string?>();
        if (instanceJava != null) candidates.Add(instanceJava);
        if (explicitPath != null) candidates.Add(explicitPath);
        if (!string.IsNullOrWhiteSpace(_config.Settings.JavaPath)) candidates.Add(_config.Settings.JavaPath);

        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var info = File.Exists(c) ? await JavaScanner.ProbeAsync(c, ct).ConfigureAwait(false) : null;
            if (info != null && info.MajorVersion >= requiredMajor) return info;
        }

        var installed = await _javaScanner.ScanAsync(ct: ct).ConfigureAwait(false);
        return installed.Where(j => j.MajorVersion >= requiredMajor).OrderBy(j => j.MajorVersion).FirstOrDefault()
               ?? installed.OrderByDescending(j => j.MajorVersion).FirstOrDefault();
    }

    private static void WriteLaunchScript(string javaPath, List<string> args, string gameDir, string scriptPath)
    {
        try
        {
            var sb = new StringBuilder();
            if (OperatingSystem.IsWindows())
            {
                sb.AppendLine("@echo off");
                sb.AppendLine($"cd /d \"{gameDir}\"");
                sb.Append('"').Append(javaPath).Append('"');
                foreach (var a in args) sb.Append(" \"").Append(a.Replace("\"", "\\\"")).Append('"');
                sb.AppendLine();
                sb.AppendLine("pause");
                File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));
            }
            else
            {
                sb.AppendLine("#!/bin/sh");
                sb.Append("cd \"").Append(gameDir).AppendLine("\" || exit 1");
                sb.Append('"').Append(javaPath).Append('"');
                foreach (var a in args) sb.Append(" '").Append(a.Replace("'", "'\\''")).Append('\'');
                sb.AppendLine();
                var text = sb.ToString();
                File.WriteAllText(scriptPath, text, new UTF8Encoding(false));
                File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Warn("写启动脚本失败", ex);
        }
    }

    private static void RotateLogs(string logDir)
    {
        try
        {
            var latest = Path.Combine(logDir, "latest.log");
            if (!File.Exists(latest)) return;
            var stamp = File.GetLastWriteTime(latest).ToString("yyyyMMdd-HHmmss");
            var dest = Path.Combine(logDir, $"game-{stamp}.log");
            if (!File.Exists(dest)) File.Move(latest, dest);
            var old = Directory.GetFiles(logDir, "game-*.log").OrderByDescending(File.GetLastWriteTime).Skip(9).ToList();
            foreach (var f in old) { try { File.Delete(f); } catch { } }
        }
        catch { }
    }
}

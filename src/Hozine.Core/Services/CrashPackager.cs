using System.IO.Compression;
using System.Text;

namespace Hozine.Core.Services;

public sealed class CrashPackResult
{
    public string Path { get; init; } = "";
    public int FileCount { get; init; }
    public long SizeBytes { get; init; }
}

/// <summary>
/// 把崩溃现场打包成一个 zip：latest.log、最近几个 crash-report、启动脚本和一行环境信息。
/// 用户直接把这个文件发给模组作者即可。
/// </summary>
public static class CrashPackager
{
    public static CrashPackResult Package(AppPaths paths, string instanceId, string instanceName,
        string? summary = null)
    {
        var logDir = System.IO.Path.Combine(paths.Logs, instanceId);
        var reportsDir = System.IO.Path.Combine(paths.InstanceGameDir(instanceId), "crash-reports");
        var outputDir = System.IO.Path.Combine(paths.Root, "reports");
        Directory.CreateDirectory(outputDir);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var safeName = string.Concat(instanceName.Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = instanceId;
        var zipPath = System.IO.Path.Combine(outputDir, $"crash-{safeName}-{stamp}.zip");

        var added = 0;
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            void AddFile(string? file, string entryName)
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
                try
                {
                    zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                    added++;
                }
                catch { }
            }

            AddFile(System.IO.Path.Combine(logDir, "latest.log"), "latest.log");
            AddFile(System.IO.Path.Combine(logDir, OperatingSystem.IsWindows() ? "launch.bat" : "launch.sh"), OperatingSystem.IsWindows() ? "launch.bat" : "launch.sh");

            if (Directory.Exists(reportsDir))
            {
                var recent = Directory.GetFiles(reportsDir, "*.txt")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Take(3);
                foreach (var report in recent)
                    AddFile(report, "crash-reports/" + System.IO.Path.GetFileName(report));
            }

            // 日志目录里如果有 hs_err_pid*.log 也带上
            if (Directory.Exists(logDir))
            {
                foreach (var hsErr in Directory.GetFiles(logDir, "hs_err_pid*.log").Take(2))
                    AddFile(hsErr, "jvm/" + System.IO.Path.GetFileName(hsErr));
            }

            var info = new StringBuilder();
            info.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            info.AppendLine($"实例：{instanceName} ({instanceId})");
            info.AppendLine($"系统：{Environment.OSVersion} / {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
            info.AppendLine($"运行时：.NET {Environment.Version}");
            if (!string.IsNullOrWhiteSpace(summary)) info.AppendLine($"诊断：{summary}");
            info.AppendLine();
            info.AppendLine("把整个 zip 发给模组作者或贴到 issue 里即可。");

            var entry = zip.CreateEntry("info.txt");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(info.ToString());
            added++;
        }

        return new CrashPackResult
        {
            Path = zipPath,
            FileCount = added,
            SizeBytes = new FileInfo(zipPath).Length
        };
    }
}

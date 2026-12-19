using System.Text;

namespace Hozine.Core.Services;

/// <summary>
/// 启动器自身的诊断日志（logs/launcher.log）。
/// 游戏日志之外，那些「被吞掉的异常」写到这里，出问题时才有据可查。
/// </summary>
public static class Diagnostics
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _logFile;

    public static string? LogFile => _logFile;

    /// <summary>绑定日志目录；重复调用同一目录不会重开文件。</summary>
    public static void Init(string logDir)
    {
        if (string.IsNullOrWhiteSpace(logDir)) return;
        lock (Gate)
        {
            try { Directory.CreateDirectory(logDir); }
            catch { return; }

            var file = Path.Combine(logDir, "launcher.log");
            if (string.Equals(_logFile, file, StringComparison.OrdinalIgnoreCase)) return;
            _logFile = file;
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    public static void Error(Exception ex, string? message = null) => Write("ERROR", message ?? ex.Message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                var file = _logFile;
                if (file == null) return;
                Rotate(file);

                var sb = new StringBuilder();
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] [")
                    .Append(level).Append("] ").Append(message);
                if (ex != null) sb.AppendLine().Append(ex);
                sb.AppendLine();
                File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
        }
        catch
        {
            // 日志本身失败不能再抛异常
        }
    }

    /// <summary>超过 2 MB 时把旧日志挪到 launcher.1.log，只保留一份历史。</summary>
    private static void Rotate(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length < MaxBytes) return;
            File.Copy(file, Path.Combine(Path.GetDirectoryName(file)!, "launcher.1.log"), true);
            File.WriteAllText(file, "");
        }
        catch { }
    }
}

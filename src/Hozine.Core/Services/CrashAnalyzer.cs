using System.Text;
using Hozine.Core.Services.Native;

namespace Hozine.Core.Services;

/// <summary>一次异常退出的诊断结论。</summary>
public sealed class CrashReport
{
    public int ExitCode { get; init; }
    /// <summary>一句话结论，例如「内存不足（Java 堆溢出）」。</summary>
    public string Summary { get; init; } = "";
    /// <summary>可执行的建议，逐条展示。</summary>
    public List<string> Advices { get; } = new();
    /// <summary>日志尾部（已按行切分）。</summary>
    public List<string> Tail { get; } = new();
    public string? LogPath { get; init; }
    public string? MatchedLine { get; init; }
    /// <summary>日志尾部的行数（由汇编 CountByte 统计换行符得出）。</summary>
    public int LogLines { get; init; }
    /// <summary>出问题的实例（用于打包日志）。</summary>
    public string? InstanceId { get; set; }
    public string? InstanceName { get; set; }

    public bool HasAdvice => Advices.Count > 0;
}

/// <summary>
/// 读取游戏日志尾部并对常见崩溃做关键字归类。
/// 关键字匹配走原生扫描（<see cref="NativeFast.FindSubstring"/>）：
/// 整段日志只做一遍字节扫描，避免逐行逐关键字地调用 string.Contains。
/// </summary>
public static class CrashAnalyzer
{
    private sealed record Rule(string Name, string[] Patterns, string[] Advices);

    private static readonly Rule[] Rules =
    {
        new("内存不足（Java 堆溢出）",
            new[] { "java.lang.OutOfMemoryError", "Java heap space", "GC overhead limit exceeded",
                    "unable to create new native thread" },
            new[] { "在实例设置里把最大内存调大（建议 4096–8192 MB），或减少同时加载的模组数量。",
                    "32 位 Java 最多只能用约 1.5 GB，请确认使用的是 64 位 Java。" }),

        new("Java 版本不匹配",
            new[] { "UnsupportedClassVersionError", "has been compiled by a more recent version",
                    "class file version" },
            new[] { "该版本需要的 Java 比你当前的更新，请在设置里指定相符的 Java 或让启动器自动下载。",
                    "Minecraft 1.17+ 需要 Java 17，1.20.5+ 需要 Java 21。" }),

        new("模组依赖冲突",
            new[] { "ModResolutionException", "Incompatible mod set", "requires any version of",
                    "requires version", "Missing or unsupported mandatory dependencies",
                    "which is missing", "Dependency resolution failed" },
            new[] { "某个模组缺少前置或版本不兼容。看下面日志里 requires 前后的模组名，补装对应前置。",
                    "也可以在「模组与资源」页重新安装该模组，启动器会自动带上必需依赖。" }),

        new("模组与游戏版本不匹配",
            new[] { "NoSuchMethodError", "NoClassDefFoundError", "ClassNotFoundException",
                    "java.lang.AbstractMethodError", "MixinApplyError", "Mixin transformation" },
            new[] { "通常是模组为别的游戏/加载器版本编译的。请确认所有模组都支持当前游戏版本。",
                    "可以先把 mods 目录整个移走，用原版启动一次，确认是哪个模组引起的。" }),

        new("JVM 崩溃（非 Java 异常）",
            new[] { "A fatal error has been detected by the Java Runtime Environment",
                    "EXCEPTION_ACCESS_VIOLATION", "SIGSEGV", "Internal Error" },
            new[] { "这类崩溃多数来自显卡驱动或图形类模组（光影、渲染优化）。",
                    "尝试更新显卡驱动，或暂时移除 OptiFine / Iris / Sodium 等渲染模组。",
                    "日志同目录下若有 hs_err_pid*.log，可以直接提交给模组作者。" }),

        new("游戏文件损坏或缺失",
            new[] { "java.io.FileNotFoundException", "The system cannot find the file specified",
                    "Failed to download", "Couldn't download", "corrupt" },
            new[] { "在实例菜单里点「修复文件」，重新校验并补齐缺失的资源。" }),

        new("账户验证失败",
            new[] { "Invalid session", "AuthenticationException", "Failed to verify username",
                    "Invalid credentials" },
            new[] { "正版账户的登录状态已过期，请到「账户」页重新登录。" })
    };

    public static CrashReport? Analyze(int exitCode, string? logPath)
    {
        // 正常退出不做诊断（长按 Alt+F4 也可能留下警告）
        if (exitCode == 0) return null;

        var tail = ReadTail(logPath, 500);
        var text = string.Join('\n', tail);
        var bytes = Encoding.UTF8.GetBytes(text);
        var lines = bytes.Length == 0 ? 0 : NativeFast.CountByte(bytes, bytes.Length, (byte)'\n') + 1;

        if (MatchAny(bytes, text) is { } match)
        {
            var report = new CrashReport
            {
                ExitCode = exitCode,
                LogPath = logPath,
                Summary = match.Rule.Name,
                MatchedLine = match.Line,
                LogLines = lines
            };
            report.Advices.AddRange(match.Rule.Advices);
            report.Tail.AddRange(tail.TakeLast(40));
            return report;
        }

        var fallback = new CrashReport
        {
            ExitCode = exitCode,
            LogPath = logPath,
            LogLines = lines,
            Summary = exitCode switch
            {
                -1073741819 => "游戏进程崩溃（访问冲突，通常是驱动或原生库问题）",
                1 => "游戏以错误码 1 退出（多为模组或配置错误）",
                _ => $"游戏异常退出（错误码 {exitCode}）"
            }
        };
        fallback.Advices.Add("先看下面的日志尾部，通常最后十几行就是原因。");
        fallback.Advices.Add("如果日志里没有明显报错，试试在实例菜单里点「修复文件」。");
        fallback.Tail.AddRange(tail.TakeLast(40));
        return fallback;
    }

    /// <summary>
    /// 把所有规则的关键字一次性扫过整段日志，取「出现位置最靠后」的那条作为结论
    /// （最后一次报错通常才是根因）。
    /// 关键字统一转小写后匹配，与原来的忽略大小写语义一致。
    /// </summary>
    private static (Rule Rule, string Line)? MatchAny(byte[] bytes, string text)
    {
        if (bytes.Length == 0) return null;

        var lower = ToAsciiLower(bytes);
        Rule? bestRule = null;
        var bestPos = -1;
        var bestLine = "";

        foreach (var rule in Rules)
        {
            foreach (var pattern in rule.Patterns)
            {
                var needle = Encoding.UTF8.GetBytes(pattern.ToLowerInvariant());
                var index = NativeFast.FindSubstring(lower, lower.Length, needle);
                if (index < 0 || index <= bestPos) continue;

                bestPos = index;
                bestRule = rule;
                bestLine = ExtractLine(bytes, index);
            }
        }

        return bestRule == null ? null : (bestRule, bestLine);
    }

    /// <summary>只把 A-Z 转成小写，其余字节（含 UTF-8 多字节序列）原样保留，长度不变。</summary>
    private static byte[] ToAsciiLower(byte[] source)
    {
        var result = new byte[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            var b = source[i];
            result[i] = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
        }
        return result;
    }

    private static string ExtractLine(byte[] bytes, int position)
    {
        var start = position;
        while (start > 0 && bytes[start - 1] != (byte)'\n') start--;

        var end = position;
        while (end < bytes.Length && bytes[end] != (byte)'\n') end++;

        return Encoding.UTF8.GetString(bytes, start, end - start).Trim();
    }

    /// <summary>读日志最后 N 行；文件不存在返回空列表。</summary>
    public static List<string> ReadTail(string? path, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return new List<string>();
        try
        {
            // 日志可能很大，只读尾部 512 KB
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            const int chunk = 512 * 1024;
            var start = Math.Max(0, fs.Length - chunk);
            fs.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, true);
            var text = reader.ReadToEnd();
            var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
            // 起点若在文件中间，丢掉第一行残片
            if (start > 0 && lines.Count > 0) lines.RemoveAt(0);
            return lines.Count <= maxLines ? lines : lines.Skip(lines.Count - maxLines).ToList();
        }
        catch
        {
            return new List<string>();
        }
    }
}

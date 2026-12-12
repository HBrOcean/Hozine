namespace Hozine.Core.Services;

/// <summary>磁盘空间检查与小工具。</summary>
public static class DiskSpace
{
    /// <summary>某个路径所在卷的剩余字节数；无法获取时返回 long.MaxValue（不阻塞）。</summary>
    public static long FreeBytes(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return long.MaxValue;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return long.MaxValue;
        }
    }

    public static string Format(long bytes)
    {
        if (bytes < 0) return "未知";
        double gb = bytes / 1024.0 / 1024 / 1024;
        if (gb >= 1) return $"{gb:0.#} GB";
        double mb = bytes / 1024.0 / 1024;
        return mb >= 1 ? $"{mb:0} MB" : $"{bytes / 1024} KB";
    }

    /// <summary>空间不足时抛出带友好提示的异常。</summary>
    public static void Ensure(string path, long requiredBytes, string action)
    {
        var free = FreeBytes(path);
        if (free != long.MaxValue && free < requiredBytes)
        {
            throw new InvalidOperationException(
                $"磁盘空间不足，{action}至少需要 {Format(requiredBytes)}，当前剩余 {Format(free)}。" +
                "可以在设置里清理无用文件，或换一个数据目录。");
        }
    }
}

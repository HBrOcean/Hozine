namespace Hozine.Core.Services;

/// <summary>根据物理内存给出分配建议。</summary>
public static class MemoryAdvisor
{
    /// <summary>系统可用物理内存（MB）。.NET 无法直接读取物理内存总量，
    /// 用 GC 报告的可寻址上限近似；该值在容器/沙箱内会被裁剪，但足够用来给建议值。</summary>
    public static int TotalPhysicalMb
    {
        get
        {
            try
            {
                var bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
                if (bytes <= 0) return 8192;
                var mb = (int)(bytes / 1024 / 1024);
                // 该值通常是 GC 堆上限（物理内存的 ~75%），换算回物理内存
                return Math.Max(2048, (int)(mb / 0.75));
            }
            catch
            {
                return 8192;
            }
        }
    }

    /// <summary>建议最大内存：物理内存的一半，向上取整到 512 MB，限制在 2048–12288。</summary>
    public static int SuggestMaxMb(int? totalMb = null)
    {
        var total = totalMb ?? TotalPhysicalMb;
        var half = total / 2;
        var rounded = (int)(Math.Ceiling(half / 512.0) * 512);
        return Math.Clamp(rounded, 2048, 12288);
    }

    /// <summary>建议最小内存：最大内存的 1/8，向上取整到 256 MB，至少 512。</summary>
    public static int SuggestMinMb(int maxMb) => Math.Max(512, (int)(Math.Ceiling(maxMb / 8.0 / 256) * 256));

    public static string Describe()
    {
        var total = TotalPhysicalMb;
        var max = SuggestMaxMb(total);
        return $"检测到约 {total / 1024.0:0.#} GB 内存，建议分配 {max} MB";
    }
}

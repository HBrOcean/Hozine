using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Hozine.Core.Services.Native;

/// <summary>
/// 高频字节扫描的加速入口。
///
/// 底层由 x86-64 汇编实现（<c>native/hznative.asm</c>）：
///   - <c>hzn_count_byte</c>      SSE2 一次比较 16 字节，统计某个字节出现次数
///   - <c>hzn_find_substring</c>  SSE2 并行比较首字节，再逐字节核对，返回首次出现位置
///
/// 原生库以嵌入资源随程序发布，首次调用时解压到临时目录再加载；
/// 平台/架构/CPU 不满足条件时（macOS、ARM64、缺少 POPCNT）自动回退到托管实现，
/// 调用方不需要关心当前跑的是哪条路径。
/// </summary>
public static class NativeFast
{
    private const string LibName = "hznative";
    private const string ResourceVersion = "1.2.1";

    private static readonly object Gate = new();
    private static bool _probed;
    private static bool _available;
    private static bool _avx2;

    public static bool IsAvailable
    {
        get { EnsureProbed(); return _available; }
    }

    public static string Backend
    {
        get
        {
            EnsureProbed();
            if (!_available) return "托管回退";
            return _avx2 ? "x86-64 AVX2 汇编" : "x86-64 SSE2 汇编";
        }
    }

    private static void EnsureProbed()
    {
        if (_probed) return;
        lock (Gate)
        {
            if (_probed) return;
            _probed = true;
            try { _available = Probe(); }
            catch { _available = false; }
        }
    }

    private static bool Probe()
    {
        // 只支持 x86-64；ARM64（含 Apple Silicon）走托管路径
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return false;
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return false;
        if (!Popcnt.X64.IsSupported) return false;

        NativeLibrary.SetDllImportResolver(typeof(NativeFast).Assembly, Resolve);

        _avx2 = Avx2.IsSupported;

        var sample = new byte[] { 1, 2, 3, 2, 2 };
        var count = CountByteNative(sample, (nuint)sample.Length, 2);
        var index = _avx2
            ? FindSubstringAvx2Native(sample, (nuint)sample.Length, new byte[] { 3, 2 }, 2)
            : FindSubstringNative(sample, (nuint)sample.Length, new byte[] { 3, 2 }, 2);
        return count == 3 && index == 2;
    }

    /// <summary>原生库解析：先找程序同目录，再解压嵌入资源。</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (!string.Equals(name, LibName, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
        var file = OperatingSystem.IsWindows() ? "hznative.dll" : "libhznative.so";

        foreach (var dir in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                var local = Path.Combine(dir, file);
                if (File.Exists(local)) return NativeLibrary.Load(local);
            }
            catch { }
        }

        try
        {
            var resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(file, StringComparison.OrdinalIgnoreCase));
            if (resource == null) return IntPtr.Zero;

            var dir = Path.Combine(Path.GetTempPath(), "hznative", ResourceVersion);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, file);
            using (var stream = assembly.GetManifestResourceStream(resource)!)
            {
                // 长度不一致说明程序集里的是新库，覆盖旧的解压结果
                if (!File.Exists(dest) || new FileInfo(dest).Length != stream.Length)
                {
                    var temp = dest + "." + Environment.ProcessId + ".tmp";
                    using (var output = File.Create(temp)) stream.CopyTo(output);
                    File.Move(temp, dest, true);
                }
            }
            return NativeLibrary.Load(dest);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    [DllImport(LibName, EntryPoint = "hzn_count_byte")]
    private static extern long CountByteNative(byte[] buffer, nuint length, byte value);

    [DllImport(LibName, EntryPoint = "hzn_find_substring")]
    private static extern long FindSubstringNative(byte[] haystack, nuint haystackLength,
        byte[] needle, nuint needleLength);

    [DllImport(LibName, EntryPoint = "hzn_find_substring_avx2")]
    private static extern long FindSubstringAvx2Native(byte[] haystack, nuint haystackLength,
        byte[] needle, nuint needleLength);

    /// <summary>统计 buffer 前 length 个字节里 value 出现的次数。</summary>
    public static int CountByte(byte[] buffer, int length, byte value)
    {
        if (length <= 0) return 0;
        EnsureProbed();
        if (_available)
        {
            try { return (int)CountByteNative(buffer, (nuint)length, value); }
            catch { }
        }
        return CountByteManaged(buffer.AsSpan(0, length), value);
    }

    /// <summary>统计 ReadOnlySpan 里字节出现的次数（始终走托管路径，避免复制）。</summary>
    public static int CountByte(ReadOnlySpan<byte> data, byte value) => CountByteManaged(data, value);

    private static int CountByteManaged(ReadOnlySpan<byte> data, byte value)
    {
        var count = 0;
        var rest = data;
        while (true)
        {
            var i = rest.IndexOf(value);
            if (i < 0) break;
            count++;
            rest = rest[(i + 1)..];
        }
        return count;
    }

    /// <summary>
    /// 在 haystack 前 haystackLength 个字节里查找 needle，返回首次出现的下标，找不到返回 -1。
    /// needle 为空返回 0。
    /// </summary>
    public static int FindSubstring(byte[] haystack, int haystackLength, byte[] needle)
    {
        if (needle.Length == 0) return 0;
        if (haystackLength < needle.Length) return -1;
        EnsureProbed();
        if (_available)
        {
            try
            {
                return _avx2
                    ? (int)FindSubstringAvx2Native(haystack, (nuint)haystackLength, needle, (nuint)needle.Length)
                    : (int)FindSubstringNative(haystack, (nuint)haystackLength, needle, (nuint)needle.Length);
            }
            catch { }
        }
        return haystack.AsSpan(0, haystackLength).IndexOf(needle);
    }
}

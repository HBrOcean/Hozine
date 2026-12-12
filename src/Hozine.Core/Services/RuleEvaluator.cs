using System.Text.RegularExpressions;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

public sealed class LaunchFeatures
{
    public bool IsDemoUser { get; set; }
    public bool HasCustomResolution { get; set; }
    public bool HasQuickPlaysSupport { get; set; }
    public bool IsQuickPlaySingleplayer { get; set; }
    public bool IsQuickPlayMultiplayer { get; set; }
    public bool IsQuickPlayRealms { get; set; }

    public bool Get(string name) => name switch
    {
        "is_demo_user" => IsDemoUser,
        "has_custom_resolution" => HasCustomResolution,
        "has_quick_plays_support" => HasQuickPlaysSupport,
        "is_quick_play_singleplayer" => IsQuickPlaySingleplayer,
        "is_quick_play_multiplayer" => IsQuickPlayMultiplayer,
        "is_quick_play_realms" => IsQuickPlayRealms,
        _ => false
    };
}

public static class RuleEvaluator
{
    /// <summary>按 Minecraft 规则语义评估：默认拒绝，按顺序匹配则应用 action。</summary>
    public static bool IsAllowed(List<Rule>? rules, LaunchFeatures? features = null)
    {
        if (rules == null || rules.Count == 0) return true;
        features ??= new LaunchFeatures();
        var allowed = false;
        foreach (var rule in rules)
        {
            if (!Matches(rule, features)) continue;
            allowed = !string.Equals(rule.Action, "disallow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed;
    }

    private static bool Matches(Rule rule, LaunchFeatures features)
    {
        if (rule.Os != null)
        {
            if (!string.IsNullOrEmpty(rule.Os.Name) && !OsNameMatches(rule.Os.Name)) return false;
            if (!string.IsNullOrEmpty(rule.Os.Arch) && !ArchMatches(rule.Os.Arch)) return false;
            if (!string.IsNullOrEmpty(rule.Os.Version))
            {
                try
                {
                    if (!Regex.IsMatch(Environment.OSVersion.Version.ToString(), rule.Os.Version)) return false;
                }
                catch { /* 无效正则时忽略该条件 */ }
            }
        }

        if (rule.Features != null)
        {
            foreach (var (key, value) in rule.Features)
                if (features.Get(key) != value) return false;
        }
        return true;
    }

    private static bool OsNameMatches(string name)
    {
        if (name.Equals("windows", StringComparison.OrdinalIgnoreCase)) return OperatingSystem.IsWindows();
        if (name.Equals("osx", StringComparison.OrdinalIgnoreCase) || name.Equals("macos", StringComparison.OrdinalIgnoreCase))
            return OperatingSystem.IsMacOS();
        if (name.Equals("linux", StringComparison.OrdinalIgnoreCase)) return OperatingSystem.IsLinux();
        if (name.Equals("freebsd", StringComparison.OrdinalIgnoreCase))
            return System.Runtime.InteropServices.RuntimeInformation.OSDescription.Contains("FreeBSD", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static bool ArchMatches(string arch)
    {
        var current = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
        return arch switch
        {
            "x86" => current is System.Runtime.InteropServices.Architecture.X86 && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
                is System.Runtime.InteropServices.Architecture.X86,
            "x86_64" or "amd64" => current is System.Runtime.InteropServices.Architecture.X64 && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
                is System.Runtime.InteropServices.Architecture.X64,
            "arm64" or "aarch64" => current is System.Runtime.InteropServices.Architecture.Arm64
                && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is System.Runtime.InteropServices.Architecture.Arm64,
            "arm32" => current is System.Runtime.InteropServices.Architecture.Arm or System.Runtime.InteropServices.Architecture.Armv6,
            _ => false
        };
    }

    /// <summary>当前平台在 library.natives 映射里的键（windows / macos / linux）。</summary>
    public static string NativesOsKey
    {
        get
        {
            if (OperatingSystem.IsWindows()) return "windows";
            if (OperatingSystem.IsMacOS()) return "macos";
            return "linux";
        }
    }

    /// <summary>当前平台对应的 natives 键（如 natives-windows）。</summary>
    public static string NativesKey
    {
        get
        {
            if (OperatingSystem.IsWindows()) return "natives-windows";
            if (OperatingSystem.IsMacOS())
            {
                var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;
                return arch is System.Runtime.InteropServices.Architecture.Arm64 ? "natives-macos-arm64" : "natives-macos";
            }
            return "natives-linux";
        }
    }
}

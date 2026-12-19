using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hozine.Core.Services;

public sealed class JavaInfo
{
    public string Path { get; init; } = "";
    public string Home { get; init; } = "";
    public int MajorVersion { get; init; }
    public string VersionText { get; init; } = "";
    public string Vendor { get; init; } = "";
    public bool IsAutoInstalled { get; init; }

    public string Display => $"Java {MajorVersion}  ·  {Vendor}  ·  {VersionText}".TrimEnd(' ', '·');
    public string ShortDisplay => $"Java {MajorVersion}";
}

/// <summary>查找本机 Java 运行时。</summary>
public sealed class JavaScanner
{
    private readonly AppPaths _paths;
    private List<JavaInfo>? _cache;

    public JavaScanner(AppPaths paths) => _paths = paths;

    public async Task<List<JavaInfo>> ScanAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && _cache != null) return _cache;
        var candidates = new List<string>();

        // PATH 中的 java
        var pathJava = FindOnPath();
        if (pathJava != null) candidates.Add(pathJava);

        if (OperatingSystem.IsWindows())
        {
            foreach (var pf in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                     })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                AddGlobs(candidates, Path.Combine(pf, "Java"), "*");
                AddGlobs(candidates, Path.Combine(pf, "Eclipse Adoptium"), "*");
                AddGlobs(candidates, Path.Combine(pf, "Eclipse Foundation"), "*");
                AddGlobs(candidates, Path.Combine(pf, "Microsoft"), "jdk*");
                AddGlobs(candidates, Path.Combine(pf, "Amazon Corretto"), "*");
                AddGlobs(candidates, Path.Combine(pf, "Zulu"), "*");
                AddGlobs(candidates, Path.Combine(pf, "BellSoft"), "*");
                AddGlobs(candidates, Path.Combine(pf, "Semeru"), "*");
                AddGlobs(candidates, pf, "jdk*");
                AddGlobs(candidates, pf, "jre*");
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            AddGlobs(candidates, "/Library/Java/JavaVirtualMachines", "*");
            AddGlobs(candidates, "/opt/homebrew/opt", "openjdk*");
            AddGlobs(candidates, "/usr/local/opt", "openjdk*");
            AddGlobs(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Java", "JavaVirtualMachines"), "*");
        }
        else
        {
            AddGlobs(candidates, "/usr/lib/jvm", "*");
            AddGlobs(candidates, "/usr/java", "*");
            AddGlobs(candidates, "/opt", "jdk*");
            AddGlobs(candidates, "/opt", "java*");
            AddGlobs(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jdks"), "*");
            if (File.Exists("/usr/bin/java")) candidates.Add("/usr/bin/java");
        }

        // 本启动器自动安装的 JDK
        if (Directory.Exists(_paths.Runtimes))
        {
            foreach (var dir in Directory.GetDirectories(_paths.Runtimes))
            {
                var home = FindJavaHome(dir);
                if (home != null) candidates.Add(Path.Combine(home, "bin", JavaExe));
            }
        }

        var results = new List<JavaInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var exe = ResolveJavaExe(candidate);
            if (exe == null || !seen.Add(exe)) continue;
            var info = await ProbeAsync(exe, ct).ConfigureAwait(false);
            if (info != null) results.Add(info);
        }

        _cache = results.OrderByDescending(j => j.MajorVersion).ToList();
        return _cache;
    }

    public static async Task<JavaInfo?> ProbeAsync(string javaExe, CancellationToken ct = default)
    {
        if (!File.Exists(javaExe)) return null;
        var home = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(javaExe)!, ".."));
        var versionText = "";
        var major = 0;
        var vendor = "";

        var releaseFile = Path.Combine(home, "release");
        if (File.Exists(releaseFile))
        {
            try
            {
                foreach (var line in await File.ReadAllLinesAsync(releaseFile, ct).ConfigureAwait(false))
                {
                    if (line.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase))
                        versionText = line["JAVA_VERSION=".Length..].Trim('"', ' ');
                    else if (line.StartsWith("IMPLEMENTOR=", StringComparison.OrdinalIgnoreCase))
                        vendor = line["IMPLEMENTOR=".Length..].Trim('"', ' ');
                }
            }
            catch { }
        }

        if (string.IsNullOrEmpty(versionText) || major == 0)
        {
            try
            {
                var psi = new ProcessStartInfo(javaExe, "-version")
                {
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p != null)
                {
                    var err = await p.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
                    var output = err + "\n" + await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
                    var m = Regex.Match(output, "version \"([^\"]+)\"");
                    if (m.Success) versionText = m.Groups[1].Value;
                    var vm = Regex.Match(output, "(OpenJDK|Java\\(TM\\)|GraalVM|Zulu|Corretto|Microsoft|Liberica)", RegexOptions.IgnoreCase);
                    if (!string.IsNullOrEmpty(vm.Value) && vendor.Length == 0) vendor = vm.Value;
                    await p.WaitForExitAsync(ct).ConfigureAwait(false);
                }
            }
            catch { }
        }

        major = ParseMajor(versionText);
        if (major <= 0) return null;

        return new JavaInfo
        {
            Path = javaExe,
            Home = home,
            MajorVersion = major,
            VersionText = versionText,
            Vendor = string.IsNullOrWhiteSpace(vendor) ? GuessVendor(home) : vendor,
            IsAutoInstalled = home.Contains(Path.DirectorySeparatorChar + "runtimes" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        };
    }

    public static int ParseMajor(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return 0;
        var m = Regex.Match(version, @"^(\d+)");
        if (!m.Success) return 0;
        var first = int.Parse(m.Groups[1].Value);
        if (first == 1)
        {
            var m2 = Regex.Match(version, @"^1\.(\d+)");
            return m2.Success ? int.Parse(m2.Groups[1].Value) : 0;
        }
        return first;
    }

    private static string GuessVendor(string home)
    {
        var h = home.ToLowerInvariant();
        if (h.Contains("temurin") || h.Contains("adoptium")) return "Eclipse Temurin";
        if (h.Contains("zulu")) return "Azul Zulu";
        if (h.Contains("corretto")) return "Amazon Corretto";
        if (h.Contains("microsoft")) return "Microsoft";
        if (h.Contains("liberica")) return "BellSoft Liberica";
        if (h.Contains("graal")) return "GraalVM";
        if (h.Contains("semeru")) return "IBM Semeru";
        return "未知发行版";
    }

    private static string JavaExe => OperatingSystem.IsWindows() ? "java.exe" : "java";

    private static string? ResolveJavaExe(string candidate)
    {
        try
        {
            if (File.Exists(candidate) && Path.GetFileName(candidate).StartsWith("java"))
                return Path.GetFullPath(candidate);
            var home = FindJavaHome(candidate);
            if (home == null) return null;
            var exe = Path.Combine(home, "bin", JavaExe);
            return File.Exists(exe) ? Path.GetFullPath(exe) : null;
        }
        catch { return null; }
    }

    /// <summary>从任意目录回溯找到包含 bin/java 的 JAVA_HOME。</summary>
    private static string? FindJavaHome(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var direct = Path.Combine(dir, "bin", JavaExe);
            if (File.Exists(direct)) return dir;
            // macOS: xxx.jdk/Contents/Home
            var contentsHome = Path.Combine(dir, "Contents", "Home");
            if (File.Exists(Path.Combine(contentsHome, "bin", JavaExe))) return contentsHome;
            // 一层子目录
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (File.Exists(Path.Combine(sub, "bin", JavaExe))) return sub;
                var macSub = Path.Combine(sub, "Contents", "Home");
                if (File.Exists(Path.Combine(macSub, "bin", JavaExe))) return macSub;
            }
        }
        catch { }
        return null;
    }

    private static void AddGlobs(List<string> output, string baseDir, string pattern)
    {
        try
        {
            if (!Directory.Exists(baseDir)) return;
            foreach (var d in Directory.GetDirectories(baseDir, pattern))
                output.Add(Path.Combine(d, "bin", JavaExe));
        }
        catch { }
    }

    private static string? FindOnPath()
    {
        var name = JavaExe;
        var paths = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? Array.Empty<string>();
        foreach (var p in paths)
        {
            try
            {
                var full = Path.Combine(p, name);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }
}

/// <summary>从 Adoptium 下载并解压 JDK。</summary>
public sealed class JavaInstaller
{
    private readonly AppPaths _paths;

    public JavaInstaller(AppPaths paths) => _paths = paths;

    private sealed class AssetEntry
    {
        public BinaryInfo? Binary { get; set; }
    }

    private sealed class BinaryInfo
    {
        public string? Os { get; set; }
        public string? Architecture { get; set; }
        public PackageInfo? Package { get; set; }
    }

    private sealed class PackageInfo
    {
        public string? Name { get; set; }
        public string? Link { get; set; }
        public long Size { get; set; }
        public string? Checksum { get; set; }
    }

    public async Task<JavaInfo> InstallAsync(int major, IProgress<DownloadProgressInfo>? progress = null, CancellationToken ct = default)
    {
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => "x64",
            System.Runtime.InteropServices.Architecture.Arm64 => "aarch64",
            System.Runtime.InteropServices.Architecture.X86 => "x86",
            System.Runtime.InteropServices.Architecture.Arm => "arm",
            _ => "x64"
        };

        var url = $"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?os={os}&architecture={arch}&image_type=jdk&vendor=eclipse";
        var json = await Http.GetStringAsync(Mirror.Rewrite(url), ct: ct).ConfigureAwait(false);
        var list = JsonSerializer.Deserialize<List<AssetEntry>>(json) ?? new List<AssetEntry>();
        var package = list.FirstOrDefault()?.Binary?.Package
                      ?? throw new InvalidOperationException($"Adoptium 没有适用于 {os}/{arch} 的 Java {major} 包");

        var fileName = string.IsNullOrWhiteSpace(package.Name) ? $"jdk{major}.zip" : package.Name!;
        var targetDirName = Path.GetFileNameWithoutExtension(fileName.Replace(".tar.gz", ""));
        var destDir = Path.Combine(_paths.Runtimes, targetDirName);
        var archive = Path.Combine(_paths.Cache, fileName);

        if (File.Exists(archive) && package.Size > 0 && new FileInfo(archive).Length != package.Size)
            File.Delete(archive);

        if (!File.Exists(archive))
        {
            var dl = new FileDownloader { MaxConcurrency = 1 };
            if (progress != null) dl.Progress += p => progress.Report(p);
            await dl.DownloadOneAsync(new DownloadTaskItem
            {
                Url = package.Link ?? throw new InvalidOperationException("下载链接为空"),
                Destination = archive,
                Size = package.Size,
                Name = fileName
            }, ct).ConfigureAwait(false);
        }

        // Adoptium 会给出 SHA-256，安装包解压后会直接执行，必须校验
        if (!string.IsNullOrWhiteSpace(package.Checksum))
        {
            var actual = await FileDownloader.ComputeSha256Async(archive, ct).ConfigureAwait(false);
            if (!actual.Equals(package.Checksum, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(archive); }
                catch (Exception ex) { Diagnostics.Warn("删除校验失败的 Java 安装包失败", ex); }
                throw new InvalidDataException("Java 安装包 SHA-256 校验失败，已删除，请重试");
            }
        }

        if (!Directory.Exists(destDir) || !Directory.EnumerateFileSystemEntries(destDir).Any())
        {
            Directory.CreateDirectory(destDir);
            ExtractArchive(archive, destDir);
        }

        var home = FindJavaHome(destDir) ?? destDir;
        var exe = Path.Combine(home, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
        if (!OperatingSystem.IsWindows() && File.Exists(exe))
        {
            try { File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                             UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                             UnixFileMode.OtherRead | UnixFileMode.OtherExecute); }
            catch { }
        }

        return await JavaScanner.ProbeAsync(exe, ct).ConfigureAwait(false)
               ?? throw new InvalidOperationException("JDK 安装后无法识别版本");
    }

    private static string? FindJavaHome(string dir)
    {
        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";
        if (File.Exists(Path.Combine(dir, "bin", exe))) return dir;
        foreach (var sub in Directory.GetDirectories(dir))
        {
            if (File.Exists(Path.Combine(sub, "bin", exe))) return sub;
            var mac = Path.Combine(sub, "Contents", "Home");
            if (File.Exists(Path.Combine(mac, "bin", exe))) return mac;
        }
        return null;
    }

    public static void ExtractArchive(string archive, string destDir)
    {
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archive, destDir, true);
            return;
        }
        using var fs = File.OpenRead(archive);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(gz, destDir, true);
    }
}

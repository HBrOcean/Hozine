using System.IO.Compression;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

/// <summary>准备一次启动所需的全部文件：客户端 jar、依赖库、资源索引、natives。</summary>
public sealed class GameInstaller
{
    private readonly AppPaths _paths;
    private readonly MojangApi _api;

    public int MaxConcurrency { get; set; } = 16;

    /// <summary>总下载限速（KB/s），0 表示不限。</summary>
    public int MaxDownloadKbps { get; set; }

    /// <summary>对已存在文件重算 SHA1（发现同大小的损坏文件）。</summary>
    public bool VerifySha1 { get; set; }

    /// <summary>阶段回调：告诉界面现在在做什么（解析 / 下载 / 解压…）。</summary>
    public Action<string>? Stage { get; set; }
    public IProgress<DownloadProgressInfo>? Progress { get; set; }
    public Action<string>? Log { get; set; }

    public GameInstaller(AppPaths paths, MojangApi api)
    {
        _paths = paths;
        _api = api;
    }

    public async Task<AssetIndexFile?> InstallAsync(ResolvedVersion version, CancellationToken ct = default)
    {
        var tasks = new List<DownloadTaskItem>();
        var nativeJars = new List<(string Path, ExtractRule? Extract)>();

        // 1. 客户端 jar
        if (version.BaseVersion.Downloads != null &&
            version.BaseVersion.Downloads.TryGetValue("client", out var client) &&
            !string.IsNullOrWhiteSpace(client.Url))
        {
            var jarPath = _paths.VersionJar(version.BaseVersionId);
            tasks.Add(new DownloadTaskItem
            {
                Url = client.Url, Destination = jarPath, Sha1 = client.Sha1, Size = client.Size,
                Name = $"{version.BaseVersionId}.jar"
            });
        }

        // 2. 依赖库
        foreach (var lib in version.Libraries)
        {
            if (!RuleEvaluator.IsAllowed(lib.Rules)) continue;
            var maven = lib.GetMavenName();

            // 2a. 旧式 natives（classifiers）
            if (lib.Natives != null)
            {
                var osKey = RuleEvaluator.NativesOsKey;
                string? nativeName = null;
                if (lib.Natives.TryGetValue(osKey, out var found)) nativeName = found;
                else if (osKey == "macos" && lib.Natives.TryGetValue("osx", out var osxName)) nativeName = osxName;

                if (nativeName != null)
                {
                    var classifier = nativeName.Replace("${arch}", Environment.Is64BitProcess ? "64" : "32");
                    if (lib.Downloads?.Classifiers != null &&
                        lib.Downloads.Classifiers.TryGetValue(classifier, out var nativeDl) &&
                        !string.IsNullOrWhiteSpace(nativeDl.Url))
                    {
                        var rel = nativeDl.Path ?? maven.ToPath(classifier);
                        var dest = Path.Combine(_paths.Libraries, rel);
                        tasks.Add(new DownloadTaskItem
                        {
                            Url = nativeDl.Url, Destination = dest, Sha1 = nativeDl.Sha1, Size = nativeDl.Size,
                            Name = Path.GetFileName(rel)
                        });
                        nativeJars.Add((dest, lib.Extract));
                    }
                }
            }

            var artifact = lib.Downloads?.Artifact;

            // 只有 natives 容器、没有主 artifact 的库（如 jinput-platform）不该进 classpath
            if (lib.Natives != null && artifact == null) continue;
            string? artifactPath = artifact?.Path;
            string? artifactUrl = artifact?.Url;

            if (string.IsNullOrWhiteSpace(artifactUrl))
            {
                if (OperatingSystem.IsWindows() && lib.ClientReq == false) continue;
                var rel = lib.MavenPath();
                var baseUrl = string.IsNullOrWhiteSpace(lib.Url) ? "https://libraries.minecraft.net/" : lib.Url!;
                artifactUrl = baseUrl.TrimEnd('/') + "/" + rel;
                artifactPath = rel;
            }

            if (string.IsNullOrWhiteSpace(artifactPath)) artifactPath = lib.MavenPath();
            var destPath = Path.Combine(_paths.Libraries, artifactPath);

            // 现代版本的 natives jar 也通过 artifact 下发，需要解压而不是进 classpath
            var isNativeArtifact = HasNativeExtension(artifactPath);
            tasks.Add(new DownloadTaskItem
            {
                Url = artifactUrl, Destination = destPath, Sha1 = artifact?.Sha1, Size = artifact?.Size ?? 0,
                Name = Path.GetFileName(artifactPath)
            });
            if (isNativeArtifact) nativeJars.Add((destPath, lib.Extract));
        }

        // 3. 资源索引
        AssetIndexFile? assetIndex = null;
        if (version.AssetIndex != null)
        {
            assetIndex = await _api.GetAssetIndexAsync(version.AssetIndex, ct).ConfigureAwait(false);
            foreach (var (name, obj) in assetIndex.Objects)
            {
                if (string.IsNullOrEmpty(obj.Hash) || obj.Hash.Length < 2) continue;
                var rel = $"{obj.Hash[..2]}/{obj.Hash}";
                tasks.Add(new DownloadTaskItem
                {
                    Url = $"https://resources.download.minecraft.net/{rel}",
                    Destination = Path.Combine(_paths.AssetObjects, rel),
                    Sha1 = obj.Hash, Size = obj.Size, Name = name
                });
            }
        }

        // 4. 日志配置
        if (version.Logging?.Client?.File is { } logFile && !string.IsNullOrWhiteSpace(logFile.Url))
        {
            tasks.Add(new DownloadTaskItem
            {
                Url = logFile.Url,
                Destination = Path.Combine(_paths.LogConfigDir, string.IsNullOrEmpty(logFile.Id) ? "client-1.12.xml" : logFile.Id),
                Sha1 = logFile.Sha1, Size = logFile.Size, Name = "log4j 配置"
            });
        }

        // 上千个文件逐个同步 stat 会把启动前的等待拉得很长，这里并行异步统计
        var concurrency = Math.Max(1, MaxConcurrency);
        var needDownload = await FileDownloader
            .CountOutdatedAsync(tasks, VerifySha1, concurrency, ct).ConfigureAwait(false);
        Stage?.Invoke(needDownload == 0 ? "校验游戏文件" : $"下载游戏文件（{needDownload} 个）");
        Log?.Invoke($"需要下载/校验 {tasks.Count} 个文件…");
        var downloader = new FileDownloader { MaxConcurrency = MaxConcurrency, VerifySha1 = VerifySha1 };
        // 总限速按并发数均摊到每个连接
        if (MaxDownloadKbps > 0)
            downloader.MaxBytesPerSecond = Math.Max(8L * 1024, MaxDownloadKbps * 1024L / Math.Max(1, MaxConcurrency));
        if (Progress != null) downloader.Progress += p => Progress.Report(p);
        var summary = await downloader.DownloadAllAsync(tasks, ct).ConfigureAwait(false);

        if (!summary.Success)
        {
            var names = string.Join("、", summary.Failed.Take(3).Select(f => f.Name));
            throw new IOException($"有 {summary.Failed.Count} 个文件下载失败（{names}{(summary.Failed.Count > 3 ? " 等" : "")}），请检查网络或开启镜像后重试。");
        }

        // 5. 解压 natives
        var nativesDir = _paths.NativesDir(version.VersionId);
        PrepareNativesDir(nativesDir);
        foreach (var (jarPath, extract) in nativeJars.DistinctBy(x => x.Path))
        {
            if (!File.Exists(jarPath)) continue;
            ExtractNatives(jarPath, nativesDir, extract);
        }

        // 6. 旧版本虚拟资源目录
        if (assetIndex != null && assetIndex.Virtual)
            CopyVirtualAssets(assetIndex, _paths.AssetVirtual(version.Assets ?? version.AssetIndex?.Id ?? "legacy"));

        return assetIndex;
    }

    private static bool HasNativeExtension(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        return name.Contains("natives") && name.EndsWith(".jar");
    }

    private static void PrepareNativesDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            try { Directory.Delete(dir, true); } catch { }
        }
        Directory.CreateDirectory(dir);
    }

    private static void ExtractNatives(string jarPath, string nativesDir, ExtractRule? extract)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var name = entry.FullName;
                if (name.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;
                if (extract?.Exclude != null && extract.Exclude.Any(e => name.StartsWith(e, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var dest = Path.Combine(nativesDir, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
        }
        catch { /* 单个 natives 包损坏不应阻断启动 */ }
    }

    private void CopyVirtualAssets(AssetIndexFile index, string virtualDir)
    {
        foreach (var (name, obj) in index.Objects)
        {
            if (string.IsNullOrEmpty(obj.Hash) || obj.Hash.Length < 2) continue;
            var src = Path.Combine(_paths.AssetObjects, obj.Hash[..2], obj.Hash);
            var dest = Path.Combine(virtualDir, name.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(src) || File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            try { File.Copy(src, dest); } catch { }
        }
    }

    /// <summary>把 assets/objects 映射到 <paramref name="targetResources"/>（旧版本 map_to_resources）。</summary>
    public void CopyAssetsToResources(AssetIndexFile index, string targetResources)
    {
        foreach (var (name, obj) in index.Objects)
        {
            if (string.IsNullOrEmpty(obj.Hash) || obj.Hash.Length < 2) continue;
            var src = Path.Combine(_paths.AssetObjects, obj.Hash[..2], obj.Hash);
            var dest = Path.Combine(targetResources, name.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(src) || File.Exists(dest)) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest);
            }
            catch { }
        }
    }
}

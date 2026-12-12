using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Hozine.Core.Models;

namespace Hozine.Core.Services.Loaders;

public sealed class LoaderInstallResult
{
    public required string VersionId { get; init; }
    public required string LoaderVersion { get; init; }
}

public sealed class LoaderException : Exception
{
    public LoaderException(string message) : base(message) { }
}

/// <summary>Fabric / Quilt / Forge / NeoForge 安装。</summary>
public sealed class LoaderInstaller
{
    private readonly AppPaths _paths;
    private readonly MojangApi _api;
    private readonly JavaScanner _java;

    public Action<string>? Log { get; set; }

    public LoaderInstaller(AppPaths paths, MojangApi api, JavaScanner java)
    {
        _paths = paths;
        _api = api;
        _java = java;
    }

    // ---------------- Fabric / Quilt ----------------

    private sealed class FabricLoaderEntry
    {
        [JsonPropertyName("loader")] public FabricLoaderVersion? Loader { get; set; }
    }

    private sealed class FabricLoaderVersion
    {
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("stable")] public bool Stable { get; set; }
    }

    public async Task<List<string>> GetFabricLoaderVersionsAsync(string gameVersion, LoaderType type, CancellationToken ct = default)
    {
        var url = type == LoaderType.Quilt
            ? $"https://meta.quiltmc.org/v3/versions/loader/{gameVersion}"
            : $"https://meta.fabricmc.net/v2/versions/loader/{gameVersion}";
        var list = await MojangApi.GetJsonAsync<List<FabricLoaderEntry>>(url, ct).ConfigureAwait(false);
        return list.Where(x => !string.IsNullOrEmpty(x.Loader?.Version)).Select(x => x.Loader!.Version).Distinct().ToList();
    }

    public async Task<LoaderInstallResult> InstallFabricLikeAsync(string gameVersion, LoaderType type, string? loaderVersion,
        CancellationToken ct = default)
    {
        var versions = await GetFabricLoaderVersionsAsync(gameVersion, type, ct).ConfigureAwait(false);
        if (versions.Count == 0) throw new LoaderException($"没有适用于 {gameVersion} 的 {type} 版本");
        loaderVersion ??= versions[0];

        var baseUrl = type == LoaderType.Quilt ? "https://meta.quiltmc.org/v3" : "https://meta.fabricmc.net/v2";
        var url = $"{baseUrl}/versions/loader/{gameVersion}/{loaderVersion}/profile/json";
        Log?.Invoke($"获取 {type} profile json…");
        var detail = await MojangApi.GetJsonAsync<VersionDetail>(url, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(detail.Id))
            detail.Id = type == LoaderType.Quilt
                ? $"quilt-loader-{loaderVersion}-{gameVersion}"
                : $"fabric-loader-{loaderVersion}-{gameVersion}";
        if (string.IsNullOrWhiteSpace(detail.InheritsFrom)) detail.InheritsFrom = gameVersion;

        await _api.SaveVersionDetailAsync(detail, ct: ct).ConfigureAwait(false);
        return new LoaderInstallResult { VersionId = detail.Id, LoaderVersion = loaderVersion };
    }

    // ---------------- Forge ----------------

    public async Task<List<string>> GetForgeVersionsAsync(string gameVersion, CancellationToken ct = default)
    {
        const string url = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.json";
        var text = await Http.GetStringAsync(Mirror.Rewrite(url), ct: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(text);
        var result = new List<string>();
        if (doc.RootElement.TryGetProperty(gameVersion, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var v = item.GetString();
                if (!string.IsNullOrEmpty(v)) result.Add(v);
            }
        }
        return result;
    }

    public async Task<LoaderInstallResult> InstallForgeAsync(string gameVersion, string? forgeVersion,
        CancellationToken ct = default)
    {
        var versions = await GetForgeVersionsAsync(gameVersion, ct).ConfigureAwait(false);
        if (versions.Count == 0) throw new LoaderException($"Forge 没有适用于 {gameVersion} 的版本");
        forgeVersion ??= versions[^1];
        if (forgeVersion.Contains('-')) forgeVersion = forgeVersion[(forgeVersion.IndexOf('-') + 1)..];

        var full = $"{gameVersion}-{forgeVersion}";
        var url = $"https://maven.minecraftforge.net/net/minecraftforge/forge/{full}/forge-{full}-installer.jar";
        var jar = Path.Combine(_paths.Cache, $"forge-{full}-installer.jar");

        Log?.Invoke($"下载 Forge 安装器 {full}…");
        await new FileDownloader { MaxConcurrency = 1 }.DownloadOneAsync(new DownloadTaskItem
        {
            Url = url, Destination = jar, Name = Path.GetFileName(jar)
        }, ct).ConfigureAwait(false);

        var expectedDir = Path.Combine(_paths.Versions, full);
        if (!Directory.Exists(expectedDir))
        {
            var java = await PickJavaAsync(17, ct).ConfigureAwait(false)
                       ?? throw new LoaderException("安装 Forge 需要 Java 17 或更高版本，请先在设置里指定 Java");
            Log?.Invoke("运行 Forge 安装器（首次可能需要数分钟）…");
            await RunInstallerAsync(java.Path, new[] { "-jar", jar, "--installClient", _paths.Root }, ct).ConfigureAwait(false);
        }

        var versionId = FindInstalledVersion("forge", full) ?? full;
        if (!File.Exists(_paths.VersionJson(versionId)))
            throw new LoaderException("Forge 安装器执行完毕但没有生成版本 json，请查看日志重试");
        return new LoaderInstallResult { VersionId = versionId, LoaderVersion = forgeVersion };
    }

    // ---------------- NeoForge ----------------

    public async Task<List<string>> GetNeoForgeVersionsAsync(string gameVersion, CancellationToken ct = default)
    {
        const string url = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";
        var xml = await Http.GetStringAsync(Mirror.Rewrite(url), ct: ct).ConfigureAwait(false);
        var doc = XDocument.Parse(xml);
        var all = doc.Descendants("version").Select(x => x.Value).Where(v => !v.Contains("beta") || true).ToList();
        var prefix = NeoForgePrefix(gameVersion);
        return all.Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>1.21.1 → "21.1."；1.20.4 → "20.4."；1.21 → "21.0."</summary>
    private static string NeoForgePrefix(string gameVersion)
    {
        var parts = gameVersion.Split('.');
        if (parts.Length >= 3) return $"{parts[1]}.{parts[2]}.";
        if (parts.Length == 2) return $"{parts[1]}.0.";
        return gameVersion + ".";
    }

    public async Task<LoaderInstallResult> InstallNeoForgeAsync(string gameVersion, string? neoVersion,
        CancellationToken ct = default)
    {
        var versions = await GetNeoForgeVersionsAsync(gameVersion, ct).ConfigureAwait(false);
        if (versions.Count == 0) throw new LoaderException($"NeoForge 没有适用于 {gameVersion} 的版本");
        neoVersion ??= versions[^1];

        var url = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{neoVersion}/neoforge-{neoVersion}-installer.jar";
        var jar = Path.Combine(_paths.Cache, $"neoforge-{neoVersion}-installer.jar");

        Log?.Invoke($"下载 NeoForge 安装器 {neoVersion}…");
        await new FileDownloader { MaxConcurrency = 1 }.DownloadOneAsync(new DownloadTaskItem
        {
            Url = url, Destination = jar, Name = Path.GetFileName(jar)
        }, ct).ConfigureAwait(false);

        var expectedDir = Path.Combine(_paths.Versions, $"{gameVersion}-neoforge-{neoVersion}");
        if (!Directory.Exists(expectedDir))
        {
            var java = await PickJavaAsync(21, ct).ConfigureAwait(false)
                       ?? await PickJavaAsync(17, ct).ConfigureAwait(false)
                       ?? throw new LoaderException("安装 NeoForge 需要 Java 17+，请先在设置里指定 Java");
            Log?.Invoke("运行 NeoForge 安装器（首次可能需要数分钟）…");
            await RunInstallerAsync(java.Path, new[] { "-jar", jar, "--installClient", _paths.Root }, ct).ConfigureAwait(false);
        }

        var versionId = FindInstalledVersion("neoforge", neoVersion) ?? Path.GetFileName(expectedDir);
        if (!File.Exists(_paths.VersionJson(versionId)))
            throw new LoaderException("NeoForge 安装器执行完毕但没有生成版本 json，请查看日志重试");
        return new LoaderInstallResult { VersionId = versionId, LoaderVersion = neoVersion };
    }

    // ---------------- 公共 ----------------

    private string? FindInstalledVersion(string keyword, string expectedName)
    {
        if (File.Exists(_paths.VersionJson(expectedName))) return expectedName;
        try
        {
            foreach (var dir in Directory.GetDirectories(_paths.Versions))
            {
                var name = Path.GetFileName(dir);
                if (!name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(Path.Combine(dir, name + ".json"))) return name;
            }
        }
        catch { }
        return null;
    }

    private async Task<JavaInfo?> PickJavaAsync(int minMajor, CancellationToken ct)
    {
        var list = await _java.ScanAsync(ct: ct).ConfigureAwait(false);
        return list.Where(j => j.MajorVersion >= minMajor).OrderBy(j => j.MajorVersion).FirstOrDefault();
    }

    private async Task RunInstallerAsync(string javaPath, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(javaPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _paths.Root
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new LoaderException("无法启动 Java 安装器");
        var output = new System.Text.StringBuilder();
        process.OutputDataReceived += (_, e) => AppendLog(output, e.Data);
        process.ErrorDataReceived += (_, e) => AppendLog(output, e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var timeout = TimeSpan.FromMinutes(15);
        var exited = await Task.Run(() => process.WaitForExit((int)timeout.TotalMilliseconds), ct).ConfigureAwait(false);
        if (!exited)
        {
            try { process.Kill(true); } catch { }
            throw new LoaderException("安装器运行超时（15 分钟），请检查网络后重试");
        }

        if (process.ExitCode != 0)
        {
            var tail = output.ToString();
            if (tail.Length > 1200) tail = tail[^1200..];
            throw new LoaderException($"安装器返回错误码 {process.ExitCode}：\n{tail}");
        }
    }

    private void AppendLog(System.Text.StringBuilder sb, string? line)
    {
        if (line == null) return;
        lock (sb)
        {
            if (sb.Length > 20000) sb.Remove(0, 10000);
            sb.AppendLine(line);
        }
        Log?.Invoke(line);
    }
}

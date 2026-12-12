using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Hozine.Core.Models;
using Hozine.Core.Services.Loaders;

namespace Hozine.Core.Services.Modpack;

public sealed class ModpackImportResult
{
    public required Instance Instance { get; init; }
    public List<string> Warnings { get; } = new();
    public int DownloadedFiles { get; set; }
}

/// <summary>整合包导入：Modrinth .mrpack 与 CurseForge zip。</summary>
public sealed class ModpackImporter
{
    private readonly AppPaths _paths;
    private readonly LoaderInstaller _loaders;
    private readonly ConfigStore _config;

    public IProgress<DownloadProgressInfo>? Progress { get; set; }
    public Action<string>? Log { get; set; }

    public ModpackImporter(AppPaths paths, LoaderInstaller loaders, ConfigStore config)
    {
        _paths = paths;
        _loaders = loaders;
        _config = config;
    }

    public async Task<ModpackImportResult> ImportAsync(string archivePath, Instance instance, CancellationToken ct = default)
    {
        if (!File.Exists(archivePath)) throw new FileNotFoundException("整合包文件不存在", archivePath);

        using var zip = System.IO.Compression.ZipFile.OpenRead(archivePath);
        var mrIndex = zip.GetEntry("modrinth.index.json");
        var cfManifest = zip.GetEntry("manifest.json");

        if (mrIndex != null) return await ImportModrinthAsync(zip, mrIndex, instance, ct).ConfigureAwait(false);
        if (cfManifest != null) return await ImportCurseForgeAsync(zip, cfManifest, instance, ct).ConfigureAwait(false);
        throw new InvalidDataException("无法识别的整合包格式（需要 modrinth.index.json 或 manifest.json）");
    }

    // ---------------- Modrinth ----------------

    private sealed class MrIndex
    {
        public string? Name { get; set; }
        public string? VersionId { get; set; }
        public List<MrFile>? Files { get; set; }
        public Dictionary<string, string>? Dependencies { get; set; }
    }

    private sealed class MrFile
    {
        public string? Path { get; set; }
        public List<string>? Downloads { get; set; }
        public long FileSize { get; set; }
        public Dictionary<string, MrEnv>? Env { get; set; }
    }

    private sealed class MrEnv
    {
        public string? Client { get; set; }
    }

    private async Task<ModpackImportResult> ImportModrinthAsync(System.IO.Compression.ZipArchive zip,
        System.IO.Compression.ZipArchiveEntry indexEntry, Instance instance, CancellationToken ct)
    {
        MrIndex index;
        using (var stream = indexEntry.Open())
            index = await JsonSerializer.DeserializeAsync<MrIndex>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct)
                    .ConfigureAwait(false) ?? new MrIndex();

        // 记下整合包版本，之后可以比对是否有新版
        instance.PackVersionId = index.VersionId;
        instance.PackVersionNumber = index.VersionId;

        var deps = index.Dependencies ?? new Dictionary<string, string>();
        if (deps.TryGetValue("minecraft", out var mcVersion) && !string.IsNullOrEmpty(mcVersion))
            instance.GameVersion = mcVersion;

        var (loaderType, loaderVersion) = ResolveLoader(deps);
        instance.Loader = loaderType;
        Log?.Invoke($"整合包：{index.Name ?? instance.Name}（MC {instance.GameVersion} / {instance.LoaderName} {loaderVersion}）");

        if (loaderType != LoaderType.Vanilla)
        {
            var installed = await InstallLoaderAsync(instance.GameVersion, loaderType, loaderVersion, ct).ConfigureAwait(false);
            instance.VersionId = installed.VersionId;
            instance.LoaderVersion = installed.LoaderVersion;
        }
        else
        {
            instance.VersionId = instance.GameVersion;
        }

        var gameDir = _paths.InstanceGameDir(instance.Id);
        Directory.CreateDirectory(gameDir);
        Directory.CreateDirectory(Path.Combine(gameDir, "mods"));

        var result = new ModpackImportResult { Instance = instance };
        var tasks = new List<DownloadTaskItem>();
        foreach (var file in index.Files ?? new List<MrFile>())
        {
            if (string.IsNullOrWhiteSpace(file.Path)) continue;
            if (file.Env != null && file.Env.TryGetValue("client", out var env) &&
                string.Equals(env.Client, "unsupported", StringComparison.OrdinalIgnoreCase))
                continue;
            var url = file.Downloads?.FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
            if (string.IsNullOrWhiteSpace(url))
            {
                result.Warnings.Add($"缺少下载地址：{file.Path}");
                continue;
            }
            var rel = file.Path.Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(gameDir, rel));
            if (!dest.StartsWith(Path.GetFullPath(gameDir), StringComparison.OrdinalIgnoreCase))
            {
                result.Warnings.Add($"跳过可疑路径：{file.Path}");
                continue;
            }
            tasks.Add(new DownloadTaskItem { Url = url, Destination = dest, Size = file.FileSize, Name = Path.GetFileName(rel) });
        }

        if (tasks.Count > 0)
        {
            Log?.Invoke($"下载 {tasks.Count} 个整合包文件…");
            var downloader = CreateDownloader();
            if (Progress != null) downloader.Progress += p => Progress.Report(p);
            var summary = await downloader.DownloadAllAsync(tasks, ct).ConfigureAwait(false);
            result.DownloadedFiles = summary.Downloaded + summary.Skipped;
            foreach (var f in summary.Failed)
                result.Warnings.Add($"下载失败：{f.Name}");
        }

        ExtractOverrides(zip, gameDir, "overrides/");
        ExtractOverrides(zip, gameDir, "client-overrides/");
        return result;
    }

    private static (LoaderType Type, string? Version) ResolveLoader(Dictionary<string, string> deps)
    {
        if (deps.TryGetValue("fabric-loader", out var fabric)) return (LoaderType.Fabric, fabric);
        if (deps.TryGetValue("quilt-loader", out var quilt)) return (LoaderType.Quilt, quilt);
        if (deps.TryGetValue("neoforge", out var neo)) return (LoaderType.NeoForge, neo);
        if (deps.TryGetValue("forge", out var forge)) return (LoaderType.Forge, forge);
        return (LoaderType.Vanilla, null);
    }

    private async Task<LoaderInstallResult> InstallLoaderAsync(string mcVersion, LoaderType type, string? version, CancellationToken ct)
    {
        Log?.Invoke($"安装 {type} {version} (MC {mcVersion})…");
        return type switch
        {
            LoaderType.Fabric => await _loaders.InstallFabricLikeAsync(mcVersion, LoaderType.Fabric, version, ct).ConfigureAwait(false),
            LoaderType.Quilt => await _loaders.InstallFabricLikeAsync(mcVersion, LoaderType.Quilt, version, ct).ConfigureAwait(false),
            LoaderType.Forge => await _loaders.InstallForgeAsync(mcVersion, version, ct).ConfigureAwait(false),
            LoaderType.NeoForge => await _loaders.InstallNeoForgeAsync(mcVersion, version, ct).ConfigureAwait(false),
            _ => new LoaderInstallResult { VersionId = mcVersion, LoaderVersion = "" }
        };
    }

    // ---------------- CurseForge ----------------

    private sealed class CfManifest
    {
        public CfMinecraft? Minecraft { get; set; }
        public string? Name { get; set; }
        public string? Version { get; set; }
        public List<CfFile>? Files { get; set; }
        public string? Overrides { get; set; }
    }

    private sealed class CfMinecraft
    {
        public string? Version { get; set; }
        public List<CfModLoader>? ModLoaders { get; set; }
    }

    private sealed class CfModLoader
    {
        public string? Id { get; set; }
        public bool Primary { get; set; }
    }

    private sealed class CfFile
    {
        public int ProjectID { get; set; }
        public int FileID { get; set; }
        public bool Required { get; set; }
    }

    private async Task<ModpackImportResult> ImportCurseForgeAsync(System.IO.Compression.ZipArchive zip,
        System.IO.Compression.ZipArchiveEntry manifestEntry, Instance instance, CancellationToken ct)
    {
        CfManifest manifest;
        using (var stream = manifestEntry.Open())
            manifest = await JsonSerializer.DeserializeAsync<CfManifest>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct)
                           .ConfigureAwait(false) ?? new CfManifest();

        var result = new ModpackImportResult { Instance = instance };
        if (!string.IsNullOrEmpty(manifest.Minecraft?.Version)) instance.GameVersion = manifest.Minecraft!.Version!;

        var loaderTag = manifest.Minecraft?.ModLoaders?.FirstOrDefault(m => m.Primary)?.Id
                        ?? manifest.Minecraft?.ModLoaders?.FirstOrDefault()?.Id;
        var (loaderType, loaderVersion) = ParseCurseForgeLoader(loaderTag);
        instance.Loader = loaderType;
        Log?.Invoke($"整合包：{manifest.Name ?? instance.Name}（MC {instance.GameVersion} / {instance.LoaderName} {loaderVersion}）");

        if (loaderType != LoaderType.Vanilla)
        {
            var installed = await InstallLoaderAsync(instance.GameVersion, loaderType, loaderVersion, ct).ConfigureAwait(false);
            instance.VersionId = installed.VersionId;
            instance.LoaderVersion = installed.LoaderVersion;
        }
        else instance.VersionId = instance.GameVersion;

        var gameDir = _paths.InstanceGameDir(instance.Id);
        Directory.CreateDirectory(gameDir);
        Directory.CreateDirectory(Path.Combine(gameDir, "mods"));

        var apiKey = _config.Settings.CurseForgeApiKey?.Trim();
        var tasks = new List<DownloadTaskItem>();
        foreach (var file in manifest.Files ?? new List<CfFile>())
        {
            if (file.FileID <= 0) continue;
            try
            {
                var resolved = await CurseForgeClient.ResolveFileAsync(file.ProjectID, file.FileID, apiKey, ct).ConfigureAwait(false);
                if (resolved == null)
                {
                    if (file.Required) result.Warnings.Add($"无法解析 CurseForge 文件 {file.ProjectID}/{file.FileID}");
                    continue;
                }
                var dest = Path.Combine(gameDir, "mods", resolved.Value.FileName);
                tasks.Add(new DownloadTaskItem { Url = resolved.Value.Url, Destination = dest, Name = resolved.Value.FileName });
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"解析 {file.ProjectID}/{file.FileID} 失败：{ex.Message}");
            }
        }

        if (tasks.Count > 0)
        {
            Log?.Invoke($"下载 {tasks.Count} 个模组…");
            var downloader = CreateDownloader();
            if (Progress != null) downloader.Progress += p => Progress.Report(p);
            var summary = await downloader.DownloadAllAsync(tasks, ct).ConfigureAwait(false);
            result.DownloadedFiles = summary.Downloaded + summary.Skipped;
            foreach (var f in summary.Failed) result.Warnings.Add($"下载失败：{f.Name}");
        }

        var overridesDir = string.IsNullOrWhiteSpace(manifest.Overrides) ? "overrides" : manifest.Overrides!.TrimEnd('/');
        ExtractOverrides(zip, gameDir, overridesDir + "/");
        return result;
    }

    private static (LoaderType, string?) ParseCurseForgeLoader(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return (LoaderType.Vanilla, null);
        var idx = tag.IndexOf('-');
        var kind = idx > 0 ? tag[..idx] : tag;
        var ver = idx > 0 ? tag[(idx + 1)..] : null;
        return kind.ToLowerInvariant() switch
        {
            "forge" => (LoaderType.Forge, ver),
            "neoforge" => (LoaderType.NeoForge, ver),
            "fabric" or "fabric-loader" => (LoaderType.Fabric, ver),
            "quilt" or "quilt-loader" => (LoaderType.Quilt, ver),
            _ => (LoaderType.Vanilla, null)
        };
    }

    private FileDownloader CreateDownloader()
    {
        var concurrency = Math.Max(4, _config.Settings.MaxConcurrency);
        var downloader = new FileDownloader { MaxConcurrency = concurrency };
        if (_config.Settings.MaxDownloadKbps > 0)
            downloader.MaxBytesPerSecond =
                Math.Max(8L * 1024, _config.Settings.MaxDownloadKbps * 1024L / concurrency);
        return downloader;
    }

    private static void ExtractOverrides(System.IO.Compression.ZipArchive zip, string gameDir, string prefix)
    {
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var rel = entry.FullName[prefix.Length..].Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(gameDir, rel));
            if (!dest.StartsWith(Path.GetFullPath(gameDir), StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            try { entry.ExtractToFile(dest, true); } catch { }
        }
    }
}

public sealed class CfFileInfo
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Display { get; init; }
    public long FileSize { get; init; }
    public List<string> Versions { get; init; } = new();

    /// <summary>forgecdn 直链（无需 API key）。</summary>
    public string DirectUrl =>
        $"https://mediafilez.forgecdn.net/files/{Id / 1000}/{Id % 1000}/{Uri.EscapeDataString(Name)}";

    public string SizeText => FileSize >= 1024 * 1024
        ? $"{FileSize / 1024.0 / 1024:0.#} MB"
        : $"{Math.Max(1, FileSize / 1024)} KB";

    public string Subtitle => $"{(string.IsNullOrWhiteSpace(Display) ? Name : Display)} · {SizeText}";
}

/// <summary>
/// CurseForge 文件解析：有 key 时走官方 API；没有 key 时回退到 cfwidget 公共接口。
/// cfwidget 单个项目返回的 JSON 可达数 MB，因此按 projectId 缓存在内存里，
/// 一个整合包里同一个项目只请求一次。
/// </summary>
public static class CurseForgeClient
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Dictionary<int, (string? Url, string? Name)>>
        Cache = new();

    private static async Task<Dictionary<int, (string?, string?)>?> LoadPublicFileListAsync(int projectId, CancellationToken ct)
    {
        if (Cache.TryGetValue(projectId, out var cached)) return cached;
        try
        {
            var text = await Http.GetStringAsync($"https://api.cfwidget.com/minecraft/mc-mods/{projectId}", 1, ct)
                .ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                return null;

            var map = new Dictionary<int, (string?, string?)>();
            foreach (var f in files.EnumerateArray())
            {
                var id = f.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                if (id <= 0) continue;
                var name = f.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                var url = f.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
                map[id] = (url, name);
            }
            Cache[projectId] = map;
            return map;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 按项目 id 或 slug 拉取文件列表（cfwidget 公共接口，无需 key）。
    /// 只返回最近 60 个，避免几 MB 的 JSON 和上千条列表拖慢界面。
    /// </summary>
    public static async Task<(string Title, List<CfFileInfo> Files)?> GetProjectFilesAsync(string projectKey,
        CancellationToken ct = default)
    {
        try
        {
            var text = await Http.GetStringAsync(
                $"https://api.cfwidget.com/minecraft/mc-mods/{Uri.EscapeDataString(projectKey)}", 1, ct)
                .ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var title = doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() ?? projectKey : projectKey;

            var files = new List<CfFileInfo>();
            if (doc.RootElement.TryGetProperty("files", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in arr.EnumerateArray())
                {
                    var id = f.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                    var name = f.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                    if (id <= 0 || string.IsNullOrWhiteSpace(name)) continue;

                    var versions = new List<string>();
                    if (f.TryGetProperty("versions", out var vArr) && vArr.ValueKind == JsonValueKind.Array)
                        versions.AddRange(vArr.EnumerateArray()
                            .Select(x => x.GetString())
                            .Where(x => !string.IsNullOrWhiteSpace(x))!);

                    files.Add(new CfFileInfo
                    {
                        Id = id,
                        Name = name!,
                        Display = f.TryGetProperty("display", out var dEl) ? dEl.GetString() : null,
                        FileSize = f.TryGetProperty("filesize", out var sEl) ? sEl.GetInt64() : 0,
                        Versions = versions
                    });
                }
            }
            // cfwidget 一般按时间倒序，取最近的即可
            return (title ?? projectKey, files.Take(60).ToList());
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(string Url, string FileName)?> ResolveFileAsync(int projectId, int fileId, string? apiKey, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.curseforge.com/v1/mods/{projectId}/files/{fileId}");
            req.Headers.Add("x-api-key", apiKey);
            using var resp = await Http.Client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("data", out var data))
                {
                    var url = data.TryGetProperty("downloadUrl", out var u) ? u.GetString() : null;
                    var name = data.TryGetProperty("fileName", out var n) ? n.GetString() : null;
                    if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(name)) return (url!, name!);
                    if (!string.IsNullOrEmpty(name))
                        return ($"https://mediafilez.forgecdn.net/files/{fileId / 1000}/{fileId % 1000}/{Uri.EscapeDataString(name!)}", name!);
                }
            }
        }

        // 回退：cfwidget 提供公开的文件信息（无 key 也能导入）
        var publicMap = await LoadPublicFileListAsync(projectId, ct).ConfigureAwait(false);
        if (publicMap != null && publicMap.TryGetValue(fileId, out var entry))
        {
            var (directUrl, name) = entry;
            if (!string.IsNullOrEmpty(directUrl)) return (directUrl!, name ?? Path.GetFileName(directUrl)!);
            if (!string.IsNullOrEmpty(name))
                return ($"https://mediafilez.forgecdn.net/files/{fileId / 1000}/{fileId % 1000}/{Uri.EscapeDataString(name!)}", name!);
        }

        return null;
    }
}

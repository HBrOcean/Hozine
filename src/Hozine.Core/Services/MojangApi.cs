using System.Text.Json;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

/// <summary>Mojang 版本元数据 API，带本地缓存。</summary>
public sealed class MojangApi
{
    public const string ManifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json";

    private readonly AppPaths _paths;
    private VersionManifest? _manifest;
    /// <summary>主页、新建实例页常常同时进来取清单，只发一个请求，其余等结果。</summary>
    private static readonly SemaphoreSlim ManifestGate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public MojangApi(AppPaths paths) => _paths = paths;

    public string ManifestCache => Path.Combine(_paths.Cache, "version_manifest_v2.json");

    public async Task<VersionManifest> GetManifestAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && _manifest is { Versions.Count: > 0 }) return _manifest;

        if (!force && File.Exists(ManifestCache) && File.GetLastWriteTimeUtc(ManifestCache) > DateTime.UtcNow.AddHours(-12))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<VersionManifest>(await File.ReadAllTextAsync(ManifestCache, ct), JsonOpts);
                if (cached is { Versions.Count: > 0 })
                {
                    _manifest = cached;
                    return cached;
                }
            }
            catch { /* 缓存损坏则重新下载 */ }
        }

        await ManifestGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 排到锁后面时可能已经有别的请求下载好了
            if (!force && _manifest is { Versions.Count: > 0 }) return _manifest;

            var text = await Http.GetStringAsync(Mirror.Rewrite(ManifestUrl), ct: ct).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(ManifestCache)!);
            await File.WriteAllTextAsync(ManifestCache, text, ct).ConfigureAwait(false);
            _manifest = JsonSerializer.Deserialize<VersionManifest>(text, JsonOpts) ?? new VersionManifest();
            return _manifest;
        }
        finally
        {
            ManifestGate.Release();
        }
    }

    public async Task<VersionDetail> GetVersionDetailAsync(string versionId, bool force = false, CancellationToken ct = default)
    {
        var path = _paths.VersionJson(versionId);
        if (!force && File.Exists(path))
        {
            try
            {
                var local = JsonSerializer.Deserialize<VersionDetail>(await File.ReadAllTextAsync(path, ct), JsonOpts);
                if (local is { MainClass.Length: > 0 } || local?.InheritsFrom != null)
                {
                    if (local != null) local.LocalJsonPath = path;
                    return local!;
                }
            }
            catch { /* 落到网络获取 */ }
        }

        var manifest = await GetManifestAsync(ct: ct).ConfigureAwait(false);
        var entry = manifest.Versions.FirstOrDefault(v => v.Id.Equals(versionId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"版本清单中不存在 {versionId}");
        return await DownloadVersionDetailAsync(entry.Url, versionId, ct).ConfigureAwait(false);
    }

    public async Task<VersionDetail> DownloadVersionDetailAsync(string url, string versionId, CancellationToken ct = default)
    {
        var text = await Http.GetStringAsync(Mirror.Rewrite(url), ct: ct).ConfigureAwait(false);
        var detail = JsonSerializer.Deserialize<VersionDetail>(text, JsonOpts)
                     ?? throw new InvalidDataException($"版本 {versionId} 的 json 无法解析");
        await SaveVersionDetailAsync(detail, text, ct).ConfigureAwait(false);
        return detail;
    }

    public async Task SaveVersionDetailAsync(VersionDetail detail, string? rawJson = null, CancellationToken ct = default)
    {
        var dir = _paths.VersionDir(detail.Id);
        Directory.CreateDirectory(dir);
        var path = _paths.VersionJson(detail.Id);
        var json = rawJson ?? JsonSerializer.Serialize(detail, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
        detail.LocalJsonPath = path;
    }

    public async Task<AssetIndexFile> GetAssetIndexAsync(AssetIndexInfo info, CancellationToken ct = default)
    {
        var path = Path.Combine(_paths.AssetIndexes, info.Id + ".json");
        if (File.Exists(path))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<AssetIndexFile>(await File.ReadAllTextAsync(path, ct), JsonOpts);
                if (cached is { Objects.Count: > 0 }) return cached;
            }
            catch { }
        }

        var text = await Http.GetStringAsync(Mirror.Rewrite(info.Url), ct: ct).ConfigureAwait(false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<AssetIndexFile>(text, JsonOpts) ?? new AssetIndexFile();
    }

    /// <summary>请求任意 Mojo 风格 json 并反序列化（用于 Fabric 等）。</summary>
    public static async Task<T> GetJsonAsync<T>(string url, CancellationToken ct = default)
    {
        var text = await Http.GetStringAsync(Mirror.Rewrite(url), ct: ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(text, JsonOpts) ?? throw new InvalidDataException($"无法解析 {url}");
    }
}

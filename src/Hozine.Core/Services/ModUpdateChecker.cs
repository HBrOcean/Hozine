using Hozine.Core.Services.Modrinth;

namespace Hozine.Core.Services;

public sealed class ModUpdateInfo
{
    public required string FilePath { get; init; }
    public string FileName => Path.GetFileName(FilePath);
    public required string ProjectId { get; init; }
    public string ProjectTitle { get; init; } = "";
    public string CurrentVersion { get; init; } = "";
    public required ModVersion Latest { get; init; }
    public string LatestVersion => Latest.VersionNumber;
    public string? DownloadUrl => (Latest.Files.FirstOrDefault(f => f.Primary) ?? Latest.Files.FirstOrDefault())?.Url;
    public string? LatestFileName => (Latest.Files.FirstOrDefault(f => f.Primary) ?? Latest.Files.FirstOrDefault())?.FileName;
    public bool CanUpdate => !string.IsNullOrEmpty(DownloadUrl);
}

public sealed class ModUpdateScanResult
{
    public List<ModUpdateInfo> Updates { get; } = new();
    /// <summary>本地有但 Modrinth 上查不到的文件数（CurseForge 模组或手动放的）。</summary>
    public int Unknown { get; set; }
    /// <summary>已是最新。</summary>
    public int UpToDate { get; set; }
    public int Total { get; set; }
}

/// <summary>
/// 扫描实例 mods 目录，用 SHA1 反查 Modrinth 上的对应项目，
/// 再查该项目当前游戏版本下的最新版本，判断是否有更新。
/// </summary>
public sealed class ModUpdateChecker
{
    private readonly ModrinthApi _api;

    public ModUpdateChecker(ModrinthApi api) => _api = api;

    public async Task<ModUpdateScanResult> CheckAsync(string modsDir, string? gameVersion, string? loader,
        IProgress<(int done, int total)>? progress = null, CancellationToken ct = default)
    {
        var result = new ModUpdateScanResult();
        if (!Directory.Exists(modsDir)) return result;

        var files = Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly);
        result.Total = files.Length;
        var done = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sha1 = await FileDownloader.ComputeSha1Async(file, ct).ConfigureAwait(false);
                var current = await _api.GetVersionByHashAsync(sha1, ct).ConfigureAwait(false);
                if (current == null || string.IsNullOrEmpty(current.ProjectId))
                {
                    result.Unknown++;
                    continue;
                }

                List<ModVersion> latestList;
                try
                {
                    latestList = await _api.GetVersionsAsync(current.ProjectId, gameVersion, loader, ct)
                        .ConfigureAwait(false);
                }
                catch
                {
                    result.Unknown++;
                    continue;
                }

                var latest = latestList.FirstOrDefault();
                if (latest == null || latest.Id == current.Id)
                {
                    result.UpToDate++;
                    continue;
                }

                result.Updates.Add(new ModUpdateInfo
                {
                    FilePath = file,
                    ProjectId = current.ProjectId,
                    CurrentVersion = current.VersionNumber,
                    Latest = latest
                });
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                result.Unknown++;
            }
            finally
            {
                done++;
                progress?.Report((done, result.Total));
            }
        }
        return result;
    }
}

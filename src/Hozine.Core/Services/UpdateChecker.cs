using System.Text.Json;

namespace Hozine.Core.Services;

public sealed class UpdateInfo
{
    public string CurrentVersion { get; init; } = "";
    public string LatestVersion { get; init; } = "";
    public string ReleaseUrl { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string? DownloadUrl { get; init; }
    /// <summary>GitHub 提供的资产 SHA-256（十六进制），用于下载后校验。</summary>
    public string? DownloadSha256 { get; init; }
    public long DownloadSize { get; init; }
    public bool IsNewer { get; init; }
}

/// <summary>检查 GitHub Releases 上的新版本。</summary>
public sealed class UpdateChecker
{
    public const string Repository = "HBrOcean/Hozine";
    public static string CurrentVersion { get; set; } = AppVersion.Current;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{Repository}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            req.Headers.UserAgent.ParseAdd("Hozine/" + CurrentVersion);
            using var resp = await Http.Client.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var latest = tag.TrimStart('v', 'V');
            if (string.IsNullOrWhiteSpace(latest)) return null;

            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";

            string? download = null;
            string? sha256 = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                var wanted = OperatingSystem.IsWindows() ? "windows"
                    : OperatingSystem.IsMacOS() ? "macos" : "linux";
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.Contains(wanted, StringComparison.OrdinalIgnoreCase)) continue;

                    download = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    if (download == null) continue;

                    // GitHub 会给每个资产附带 digest（形如 sha256:xxx），有就拿来校验
                    var digest = asset.TryGetProperty("digest", out var dg) ? dg.GetString() : null;
                    if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha256 = digest["sha256:".Length..];
                    if (asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var value)) size = value;
                    break;
                }
            }

            return new UpdateInfo
            {
                CurrentVersion = CurrentVersion,
                LatestVersion = latest,
                ReleaseUrl = url,
                ReleaseNotes = notes,
                DownloadUrl = download,
                DownloadSha256 = sha256,
                DownloadSize = size,
                IsNewer = CompareVersions(latest, CurrentVersion) > 0
            };
        }
        catch (Exception ex)
        {
            Diagnostics.Warn("检查更新失败", ex);
            return null;
        }
    }

    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.', '-', '+');
        var pb = b.Split('.', '-', '+');
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var sa = i < pa.Length ? pa[i] : "0";
            var sb = i < pb.Length ? pb[i] : "0";
            var na = int.TryParse(sa, out var x) ? x : 0;
            var nb = int.TryParse(sb, out var y) ? y : 0;
            if (na != nb) return na.CompareTo(nb);
        }
        return 0;
    }
}

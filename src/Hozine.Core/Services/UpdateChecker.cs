using System.Text.Json;

namespace Hozine.Core.Services;

public sealed class UpdateInfo
{
    public string CurrentVersion { get; init; } = "";
    public string LatestVersion { get; init; } = "";
    public string ReleaseUrl { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string? DownloadUrl { get; init; }
    public bool IsNewer { get; init; }
}

/// <summary>检查 GitHub Releases 上的新版本。</summary>
public sealed class UpdateChecker
{
    public const string Repository = "HBrOcean/Hozine";
    public static string CurrentVersion { get; set; } = "1.0.1";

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
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                var wanted = OperatingSystem.IsWindows() ? "windows"
                    : OperatingSystem.IsMacOS() ? "macos" : "linux";
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.Contains(wanted, StringComparison.OrdinalIgnoreCase)) continue;
                    download = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    if (download != null) break;
                }
            }

            return new UpdateInfo
            {
                CurrentVersion = CurrentVersion,
                LatestVersion = latest,
                ReleaseUrl = url,
                ReleaseNotes = notes,
                DownloadUrl = download,
                IsNewer = CompareVersions(latest, CurrentVersion) > 0
            };
        }
        catch
        {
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

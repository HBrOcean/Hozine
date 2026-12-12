using System.Diagnostics;

namespace Hozine.Core.Services;

public sealed class SourceProbe
{
    public string Name { get; init; } = "";
    public bool Ok { get; set; }
    public double LatencyMs { get; set; }
    public double ThroughputKbps { get; set; }
    public string? Error { get; set; }

    public string Text => Ok
        ? $"{Name} {ThroughputKbps:0} KB/s · {LatencyMs:0} ms"
        : $"{Name} 不可用";
}

public sealed class BenchmarkReport
{
    public List<SourceProbe> Probes { get; } = new();
    public bool RecommendMirror { get; set; }
    public bool AnySucceeded => Probes.Any(p => p.Ok);
    public string Summary { get; set; } = "";
}

/// <summary>
/// 对官方源与 BMCLAPI 做一次轻量测速：
/// 下载 version_manifest_v2.json（约 300 KB）并计时，得到延迟与实际吞吐。
/// 两个源并行测，各自的超时互不影响。
/// </summary>
public sealed class SourceBenchmark
{
    private const string OfficialUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private const string OfficialJar = "https://libraries.minecraft.net/com/mojang/brigadier/1.0.18/brigadier-1.0.18.jar";
    private const string DefaultMirrorBase = "https://bmclapi2.bangbang93.com";
    private const string MirrorJar = "/maven/com/mojang/brigadier/1.0.18/brigadier-1.0.18.jar";

    /// <summary>吞吐差距小于该比例视为持平，避免在两源之间来回切换。</summary>
    private const double TieRatio = 1.15;

    public async Task<BenchmarkReport> RunAsync(string? customBase = null, CancellationToken ct = default)
    {
        var mirrorRoot = string.IsNullOrWhiteSpace(customBase)
            ? DefaultMirrorBase
            : customBase.Trim().TrimEnd('/');
        var mirrorUrl = mirrorRoot + "/mc/game/version_manifest_v2.json";
        var mirrorJar = mirrorRoot + MirrorJar;

        // 主样本是 version manifest；镜像有时会因为 CDN 调度跳转失败，再用一个小 jar 兜底
        var official = ProbeAsync("官方", new[] { OfficialUrl, OfficialJar }, ct);
        var mirror = ProbeAsync("BMCLAPI", new[] { mirrorUrl, mirrorJar }, ct);
        await Task.WhenAll(official, mirror).ConfigureAwait(false);

        var report = new BenchmarkReport();
        report.Probes.Add(official.Result);
        report.Probes.Add(mirror.Result);

        var of = official.Result;
        var mf = mirror.Result;
        if (!of.Ok && !mf.Ok)
        {
            report.Summary = "两个源都测不通，保持当前设置";
            return report;
        }
        if (of.Ok && !mf.Ok)
        {
            report.RecommendMirror = false;
            report.Summary = $"{of.Text}；镜像不可用，使用官方源";
        }
        else if (!of.Ok && mf.Ok)
        {
            report.RecommendMirror = true;
            report.Summary = $"{mf.Text}；官方源不可用，使用镜像";
        }
        else
        {
            report.RecommendMirror = mf.ThroughputKbps > of.ThroughputKbps * TieRatio;
            var ratio = of.ThroughputKbps > 0 ? mf.ThroughputKbps / of.ThroughputKbps : 0;
            report.Summary = report.RecommendMirror
                ? $"{mf.Text}（比官方快 {ratio:0.0}x）"
                : $"{of.Text}（已是最快，镜像 {ratio:0.0}x）";
        }
        return report;
    }

    private static async Task<SourceProbe> ProbeAsync(string name, string[] urls, CancellationToken ct)
    {
        SourceProbe? lastFailure = null;
        foreach (var url in urls)
        {
            var probe = await ProbeOneAsync(name, url, ct).ConfigureAwait(false);
            if (probe.Ok) return probe;
            lastFailure = probe;
        }
        return lastFailure ?? new SourceProbe { Name = name, Error = "没有可用样本" };
    }

    private static async Task<SourceProbe> ProbeOneAsync(string name, string url, CancellationToken ct)
    {
        var probe = new SourceProbe { Name = name };
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            var requestUrl = url + (url.Contains('?') ? "&" : "?") + "bench=" + Guid.NewGuid().ToString("N")[..8];
            var clock = Stopwatch.StartNew();
            using var resp = await Http.Client
                .GetAsync(requestUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            probe.LatencyMs = clock.Elapsed.TotalMilliseconds;

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];
            long total = 0;
            var readClock = Stopwatch.StartNew();
            while (readClock.Elapsed.TotalMilliseconds < 1500)
            {
                var read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
                if (read <= 0) break;
                total += read;
            }

            var seconds = Math.Max(0.05, readClock.Elapsed.TotalSeconds);
            probe.ThroughputKbps = total / 1024.0 / seconds;
            probe.Ok = total > 0;
            if (!probe.Ok) probe.Error = "没有读到数据";
        }
        catch (Exception ex)
        {
            probe.Ok = false;
            probe.Error = ex.GetBaseException().Message;
        }
        return probe;
    }
}

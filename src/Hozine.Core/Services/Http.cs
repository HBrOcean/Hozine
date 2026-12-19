using System.Net;
using System.Net.Http.Headers;

namespace Hozine.Core.Services;

public static class Http
{
    public static readonly HttpClient Client;

    static Http()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 64,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AllowAutoRedirect = true
        };
        Client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        Client.DefaultRequestHeaders.UserAgent.ParseAdd($"Hozine/{AppVersion.Current} (+https://github.com/HBrOcean/Hozine)");
        Client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        Client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("deflate"));
    }

    /// <summary>带重试的 GET，返回成功响应；失败抛出最后一次异常。</summary>
    public static async Task<HttpResponseMessage> GetAsync(string url, int retries = 3, CancellationToken ct = default)
    {
        Exception? last = null;
        for (var attempt = 0; attempt <= retries; attempt++)
        {
            try
            {
                var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)resp.StatusCode is >= 200 and < 300) return resp;
                resp.Dispose();
                last = new HttpRequestException($"HTTP {(int)resp.StatusCode} for {url}");
                if ((int)resp.StatusCode is 400 or 401 or 403 or 404) break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
            }
            if (attempt < retries) await Task.Delay(400 * (attempt + 1), ct);
        }
        throw last ?? new HttpRequestException(url);
    }

    public static async Task<string> GetStringAsync(string url, int retries = 3, CancellationToken ct = default)
    {
        using var resp = await GetAsync(url, retries, ct);
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public static async Task<byte[]> GetBytesAsync(string url, int retries = 3, CancellationToken ct = default)
    {
        using var resp = await GetAsync(url, retries, ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public static async Task<System.Text.Json.JsonDocument> GetJsonAsync(string url, int retries = 3, CancellationToken ct = default)
    {
        var text = await GetStringAsync(url, retries, ct);
        return System.Text.Json.JsonDocument.Parse(text);
    }
}

/// <summary>下载源选择：自动（按测速结果）/ 强制官方 / 强制镜像。</summary>
public enum MirrorMode
{
    Auto,
    Official,
    Mirror
}

/// <summary>
/// 国内镜像（BMCLAPI）URL 改写与源选择。
/// 历史代码里的 <see cref="Enabled"/> 仍然可用，读写等价于 Official / Mirror 两档。
/// </summary>
public static class Mirror
{
    private static readonly (string From, string To)[] Mappings =
    {
        ("https://launchermeta.mojang.com", "https://bmclapi2.bangbang93.com"),
        ("https://piston-meta.mojang.com", "https://bmclapi2.bangbang93.com"),
        ("https://piston-data.mojang.com", "https://bmclapi2.bangbang93.com"),
        ("https://launcher.mojang.com", "https://bmclapi2.bangbang93.com"),
        ("https://resources.download.minecraft.net", "https://bmclapi2.bangbang93.com/assets"),
        ("https://libraries.minecraft.net", "https://bmclapi2.bangbang93.com/maven"),
        ("https://files.minecraftforge.net/maven", "https://bmclapi2.bangbang93.com/maven"),
        ("https://maven.minecraftforge.net", "https://bmclapi2.bangbang93.com/maven"),
        ("https://maven.fabricmc.net", "https://bmclapi2.bangbang93.com/maven"),
        ("https://meta.fabricmc.net", "https://bmclapi2.bangbang93.com/fabric-meta"),
        ("https://meta.quiltmc.org", "https://bmclapi2.bangbang93.com/quilt-meta"),
        ("https://maven.neoforged.net/releases", "https://bmclapi2.bangbang93.com/maven"),
    };

    private const string MirrorRoot = "https://bmclapi2.bangbang93.com";

    public static MirrorMode Mode { get; set; } = MirrorMode.Auto;

    /// <summary>自定义镜像根地址（兼容 BMCLAPI 路径规则），为空则使用默认映射。</summary>
    public static string CustomBase { get; set; } = "";

    /// <summary>自动模式下测速选出的结果：true 表示用镜像。</summary>
    public static bool AutoPickedMirror { get; set; }

    /// <summary>最近一次测速摘要，供界面直接显示。</summary>
    public static string LastBenchmarkText { get; set; } = "";

    /// <summary>兼容旧代码：true = 强制镜像，false = 强制官方。读取时反映当前实际选择。</summary>
    public static bool Enabled
    {
        get => UseMirror;
        set => Mode = value ? MirrorMode.Mirror : MirrorMode.Official;
    }

    /// <summary>当前实际是否走镜像。</summary>
    public static bool UseMirror => Mode switch
    {
        MirrorMode.Mirror => true,
        MirrorMode.Official => false,
        _ => AutoPickedMirror
    };

    public static string CurrentSourceName => UseMirror ? "BMCLAPI" : "官方";

    public static string Rewrite(string url) => Rewrite(url, UseMirror);

    public static string Rewrite(string url, bool mirror)
    {
        if (!mirror || string.IsNullOrEmpty(url)) return url;

        var custom = CustomBase?.Trim().TrimEnd('/') ?? "";
        if (!string.IsNullOrEmpty(custom))
        {
            foreach (var (from, to) in Mappings)
            {
                if (!url.StartsWith(from, StringComparison.OrdinalIgnoreCase)) continue;
                var prefix = to.Replace(MirrorRoot, "");
                return custom + prefix + url[from.Length..];
            }
            return url;
        }

        foreach (var (from, to) in Mappings)
            if (url.StartsWith(from, StringComparison.OrdinalIgnoreCase))
                return to + url[from.Length..];
        return url;
    }

    /// <summary>把可能已被改写成镜像的 URL 还原成官方地址，用于「换源重试」。</summary>
    public static string ToOfficial(string url)
    {
        if (string.IsNullOrEmpty(url)) return url;

        var custom = CustomBase?.Trim().TrimEnd('/') ?? "";
        if (!string.IsNullOrEmpty(custom) && url.StartsWith(custom, StringComparison.OrdinalIgnoreCase))
            url = MirrorRoot + url[custom.Length..];

        foreach (var (from, to) in Mappings)
            if (url.StartsWith(to, StringComparison.OrdinalIgnoreCase))
                return from + url[to.Length..];

        return url;
    }

    /// <summary>
    /// 换源：当前走的是镜像就返回原始官方地址，否则返回镜像地址。
    /// 镜像把多个官方域名合并成一个主机，无法从 URL 反推原域名，
    /// 因此这里需要调用方把「原始地址」一起传进来。
    /// </summary>
    public static string Alternate(string originalUrl, string currentUrl)
    {
        return IsMirrored(currentUrl) ? originalUrl : Rewrite(originalUrl, true);
    }

    private static bool IsMirrored(string url)
    {
        var custom = CustomBase?.Trim().TrimEnd('/') ?? "";
        if (!string.IsNullOrEmpty(custom) && url.StartsWith(custom, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var (_, to) in Mappings)
            if (url.StartsWith(to, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

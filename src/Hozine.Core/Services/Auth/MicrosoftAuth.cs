using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hozine.Core.Models;

namespace Hozine.Core.Services.Auth;

public sealed class DeviceCodeInfo
{
    public string DeviceCode { get; init; } = "";
    public string UserCode { get; init; } = "";
    public string VerificationUri { get; init; } = "";
    public string Message { get; init; } = "";
    public int Interval { get; init; } = 5;
    public int ExpiresIn { get; init; } = 900;
}

public sealed class MicrosoftAuthException : Exception
{
    public MicrosoftAuthException(string message) : base(message) { }
}

/// <summary>微软账户 OAuth 设备码登录 → Xbox Live → XSTS → Minecraft Services。</summary>
public sealed class MicrosoftAuth
{
    private const string DeviceCodeEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    private const string TokenEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    private const string Scope = "XboxLive.signin offline_access";

    private readonly Func<string> _clientIdProvider;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public MicrosoftAuth(Func<string> clientIdProvider) => _clientIdProvider = clientIdProvider;

    private string ClientId
    {
        get
        {
            var id = _clientIdProvider()?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(id))
                throw new MicrosoftAuthException(
                    "尚未配置 Azure 应用 (client_id)。请到设置页填写，或在 README 中查看 3 分钟申请步骤。");
            return id;
        }
    }

    public async Task<DeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken ct = default)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["scope"] = Scope
        });
        using var resp = await Http.Client.PostAsync(DeviceCodeEndpoint, content, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new MicrosoftAuthException($"获取设备码失败（HTTP {(int)resp.StatusCode}）：{ExtractError(text)}");

        var dto = JsonSerializer.Deserialize<DeviceCodeResponse>(text, JsonOpts)
                  ?? throw new MicrosoftAuthException("设备码响应无法解析");
        return new DeviceCodeInfo
        {
            DeviceCode = dto.DeviceCode ?? "",
            UserCode = dto.UserCode ?? "",
            VerificationUri = dto.VerificationUri ?? "https://microsoft.com/link",
            Message = dto.Message ?? "",
            Interval = dto.Interval <= 0 ? 5 : dto.Interval,
            ExpiresIn = dto.ExpiresIn <= 0 ? 900 : dto.ExpiresIn
        };
    }

    /// <summary>轮询设备码授权结果，成功后完成整条 MC 认证链。</summary>
    public async Task<Account> WaitForLoginAsync(DeviceCodeInfo code, Action<string>? status = null, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(code.ExpiresIn);
        var interval = Math.Max(2, code.Interval);
        string? refreshToken = null;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = ClientId,
                ["device_code"] = code.DeviceCode
            });
            using var resp = await Http.Client.PostAsync(TokenEndpoint, content, ct).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (resp.IsSuccessStatusCode)
            {
                var token = JsonSerializer.Deserialize<TokenResponse>(text, JsonOpts);
                refreshToken = token?.RefreshToken;
                if (string.IsNullOrEmpty(token?.AccessToken))
                    throw new MicrosoftAuthException("微软返回的访问令牌为空");
                status?.Invoke("已授权，正在登录 Xbox Live…");
                var account = await CompleteMinecraftLoginAsync(token.AccessToken!, refreshToken, ct).ConfigureAwait(false);
                return account;
            }

            var error = ExtractErrorCode(text);
            switch (error)
            {
                case "authorization_pending":
                    status?.Invoke("等待浏览器中完成授权…");
                    continue;
                case "slow_down":
                    interval += 5;
                    continue;
                case "expired_token":
                    throw new MicrosoftAuthException("设备码已过期，请重新登录");
                case "authorization_declined":
                    throw new MicrosoftAuthException("授权被拒绝");
                case "bad_verification_code":
                    throw new MicrosoftAuthException("设备码无效，请重新登录");
                default:
                    throw new MicrosoftAuthException($"登录失败：{ExtractError(text)}");
            }
        }

        throw new MicrosoftAuthException("登录超时，请重试");
    }

    public async Task<Account> RefreshAsync(Account account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account.RefreshToken))
            throw new MicrosoftAuthException("账户缺少刷新令牌，请重新登录");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = ClientId,
            ["refresh_token"] = account.RefreshToken!,
            ["scope"] = Scope
        });
        using var resp = await Http.Client.PostAsync(TokenEndpoint, content, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new MicrosoftAuthException($"刷新登录已失效，请重新登录（{ExtractErrorCode(text)}）");

        var token = JsonSerializer.Deserialize<TokenResponse>(text, JsonOpts);
        if (string.IsNullOrEmpty(token?.AccessToken))
            throw new MicrosoftAuthException("刷新令牌响应无效");

        var refreshed = await CompleteMinecraftLoginAsync(token.AccessToken!, token.RefreshToken ?? account.RefreshToken, ct).ConfigureAwait(false);
        refreshed.Id = account.Id;
        return refreshed;
    }

    private async Task<Account> CompleteMinecraftLoginAsync(string msAccessToken, string? msRefreshToken, CancellationToken ct)
    {
        // 1. Xbox Live
        var xbl = await PostJsonAsync("https://user.auth.xboxlive.com/user/authenticate", new
        {
            Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + msAccessToken },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        }, ct).ConfigureAwait(false);

        var xblToken = xbl.TryGetProperty("Token", out var t1) ? t1.GetString() : null;
        var uhs = xbl.TryGetProperty("DisplayClaims", out var dc) && dc.TryGetProperty("xui", out var xui) &&
                  xui.ValueKind == JsonValueKind.Array && xui.GetArrayLength() > 0 &&
                  xui[0].TryGetProperty("uhs", out var uhsEl)
            ? uhsEl.GetString()
            : null;
        if (string.IsNullOrEmpty(xblToken) || string.IsNullOrEmpty(uhs))
            throw new MicrosoftAuthException("Xbox Live 认证失败（可能该微软账户未创建 Xbox 档案）");

        // 2. XSTS
        HttpResponseMessage xstsResp;
        string xstsText;
        using (var xstsContent = new StringContent(JsonSerializer.Serialize(new
               {
                   Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
                   RelyingParty = "rp://api.minecraftservices.com/",
                   TokenType = "JWT"
               }), Encoding.UTF8, "application/json"))
        {
            xstsResp = await SendWithRetryAsync("https://xsts.auth.xboxlive.com/xsts/authorize", xstsContent, ct).ConfigureAwait(false);
            xstsText = await xstsResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }

        if (!xstsResp.IsSuccessStatusCode)
        {
            var xerr = "";
            try
            {
                using var doc = JsonDocument.Parse(xstsText);
                if (doc.RootElement.TryGetProperty("XErr", out var xe)) xerr = xe.ToString();
            }
            catch { }
            throw xerr switch
            {
                "2148916233" => new MicrosoftAuthException("此微软账户还没有 Xbox 档案，请先在 xbox.com 创建"),
                "2148916235" => new MicrosoftAuthException("该地区不支持 Xbox Live"),
                "2148916238" => new MicrosoftAuthException("未成年账户需要在家长同意后使用（家庭组）"),
                _ => new MicrosoftAuthException($"XSTS 认证失败（XErr {xerr}）")
            };
        }

        using var xstsDoc = JsonDocument.Parse(xstsText);
        var xstsToken = xstsDoc.RootElement.TryGetProperty("Token", out var t2) ? t2.GetString() : null;
        var xuid = xstsDoc.RootElement.TryGetProperty("DisplayClaims", out var dc2) &&
                   dc2.TryGetProperty("xui", out var xui2) && xui2.ValueKind == JsonValueKind.Array &&
                   xui2.GetArrayLength() > 0 && xui2[0].TryGetProperty("xid", out var xidEl)
            ? xidEl.GetString()
            : null;

        // 3. Minecraft 登录
        var mc = await PostJsonAsync("https://api.minecraftservices.com/authentication/login_with_xbox", new
        {
            identityToken = $"XBL3.0 x={uhs};{xstsToken}"
        }, ct).ConfigureAwait(false);

        var mcToken = mc.TryGetProperty("access_token", out var at) ? at.GetString() : null;
        var expiresIn = mc.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 86400;
        if (string.IsNullOrEmpty(mcToken))
            throw new MicrosoftAuthException("Minecraft 服务登录失败");

        // 4. 档案
        using var profileReq = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        profileReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mcToken);
        using var profileResp = await Http.Client.SendAsync(profileReq, ct).ConfigureAwait(false);

        if (profileResp.StatusCode == HttpStatusCode.NotFound)
            throw new MicrosoftAuthException("该账户尚未购买 Minecraft: Java Edition");
        if (!profileResp.IsSuccessStatusCode)
            throw new MicrosoftAuthException($"读取 Minecraft 档案失败（HTTP {(int)profileResp.StatusCode}）");

        var profileText = await profileResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var profileDoc = JsonDocument.Parse(profileText);
        var id = profileDoc.RootElement.GetProperty("id").GetString() ?? "";
        var name = profileDoc.RootElement.GetProperty("name").GetString() ?? "Player";
        string? skinUrl = null;
        if (profileDoc.RootElement.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array &&
            skins.GetArrayLength() > 0 && skins[0].TryGetProperty("url", out var skinEl))
            skinUrl = skinEl.GetString();

        return new Account
        {
            Type = AccountType.Microsoft,
            Name = name,
            Uuid = id,
            AccessToken = mcToken,
            RefreshToken = msRefreshToken,
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(60, expiresIn - 120),
            Xuid = xuid,
            SkinUrl = skinUrl
        };
    }

    private static async Task<JsonElement> PostJsonAsync(string url, object body, CancellationToken ct)
    {
        using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var resp = await SendWithRetryAsync(url, content, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new MicrosoftAuthException($"请求 {new Uri(url).Host} 失败（HTTP {(int)resp.StatusCode}）");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> SendWithRetryAsync(string url, HttpContent content, CancellationToken ct)
    {
        // HttpContent 不可重复使用，这里只发一次；网络抖动由调用层重试
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await Http.Client.SendAsync(req, ct).ConfigureAwait(false);
    }

    private static string ExtractErrorCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";
        }
        catch { return ""; }
    }

    private static string ExtractError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error_description", out var d)) return d.GetString() ?? json;
            if (doc.RootElement.TryGetProperty("error", out var e)) return e.GetString() ?? json;
        }
        catch { }
        return json.Length > 200 ? json[..200] : json;
    }

    private sealed class DeviceCodeResponse
    {
        [JsonPropertyName("device_code")] public string? DeviceCode { get; set; }
        [JsonPropertyName("user_code")] public string? UserCode { get; set; }
        [JsonPropertyName("verification_uri")] public string? VerificationUri { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("interval")] public int Interval { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    }
}

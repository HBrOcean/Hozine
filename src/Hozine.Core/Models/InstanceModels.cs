using System.Text.Json.Serialization;

namespace Hozine.Core.Models;

public enum LoaderType
{
    Vanilla,
    Fabric,
    Quilt,
    Forge,
    NeoForge
}

public sealed class Instance
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    [JsonPropertyName("name")] public string Name { get; set; } = "新的实例";
    [JsonPropertyName("gameVersion")] public string GameVersion { get; set; } = "";
    /// <summary>实际启动的版本 id（加载器版本如 fabric-loader-0.16.9-1.21.1）。</summary>
    [JsonPropertyName("versionId")] public string VersionId { get; set; } = "";
    [JsonPropertyName("loader")] public LoaderType Loader { get; set; } = LoaderType.Vanilla;
    [JsonPropertyName("loaderVersion")] public string? LoaderVersion { get; set; }
    [JsonPropertyName("iconPath")] public string? IconPath { get; set; }
    [JsonPropertyName("javaPath")] public string? JavaPath { get; set; }
    [JsonPropertyName("memoryMb")] public int? MemoryMb { get; set; }
    [JsonPropertyName("extraJvmArgs")] public string? ExtraJvmArgs { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.Now;
    [JsonPropertyName("lastPlayedAt")] public DateTime? LastPlayedAt { get; set; }
    [JsonPropertyName("totalPlaySeconds")] public long TotalPlaySeconds { get; set; }
    [JsonPropertyName("favorite")] public bool IsFavorite { get; set; }
    /// <summary>若由 .mrpack 导入，记录来源项目 id，用于检测整合包更新。</summary>
    [JsonPropertyName("packProjectId")] public string? PackProjectId { get; set; }
    [JsonPropertyName("packVersionId")] public string? PackVersionId { get; set; }
    [JsonPropertyName("packVersionNumber")] public string? PackVersionNumber { get; set; }

    [JsonIgnore] public string LoaderName => Loader switch
    {
        LoaderType.Vanilla => "原版",
        LoaderType.Fabric => "Fabric",
        LoaderType.Quilt => "Quilt",
        LoaderType.Forge => "Forge",
        LoaderType.NeoForge => "NeoForge",
        _ => Loader.ToString()
    };

    [JsonIgnore] public string Subtitle => Loader == LoaderType.Vanilla
        ? GameVersion
        : $"{GameVersion} · {LoaderName}";

    [JsonIgnore] public string LastPlayedText => LastPlayedAt is { } t
        ? $"上次启动 {t:MM-dd HH:mm}"
        : "尚未启动";
}

public enum AccountType
{
    Offline,
    Microsoft
}

public sealed class Account
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    [JsonPropertyName("type")] public AccountType Type { get; set; } = AccountType.Offline;
    [JsonPropertyName("name")] public string Name { get; set; } = "Steve";
    [JsonPropertyName("uuid")] public string Uuid { get; set; } = "";
    [JsonPropertyName("accessToken")]
    [JsonConverter(typeof(Hozine.Core.Services.ProtectedStringConverter))]
    public string? AccessToken { get; set; }

    [JsonPropertyName("refreshToken")]
    [JsonConverter(typeof(Hozine.Core.Services.ProtectedStringConverter))]
    public string? RefreshToken { get; set; }
    [JsonPropertyName("expiresAt")] public long ExpiresAt { get; set; }
    [JsonPropertyName("xuid")] public string? Xuid { get; set; }
    [JsonPropertyName("skinUrl")] public string? SkinUrl { get; set; }

    [JsonIgnore] public bool IsMicrosoft => Type == AccountType.Microsoft;
    [JsonIgnore] public string TypeText => IsMicrosoft ? "正版账户" : "离线账户";
    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    [JsonIgnore] public bool HasValidToken => IsMicrosoft && !string.IsNullOrEmpty(AccessToken) && ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60;
}

public sealed class AppSettings
{
    [JsonPropertyName("javaPath")] public string? JavaPath { get; set; }
    [JsonPropertyName("maxMemoryMb")] public int MaxMemoryMb { get; set; } = 4096;
    [JsonPropertyName("minMemoryMb")] public int MinMemoryMb { get; set; } = 512;
    [JsonPropertyName("extraJvmArgs")] public string ExtraJvmArgs { get; set; } = "";
    [JsonPropertyName("maxConcurrency")] public int MaxConcurrency { get; set; } = 16;
    [JsonPropertyName("clientId")] public string ClientId { get; set; } = "";
    [JsonPropertyName("curseForgeApiKey")] public string CurseForgeApiKey { get; set; } = "";
    [JsonPropertyName("useMirror")] public bool UseMirror { get; set; }
    [JsonPropertyName("windowWidth")] public int WindowWidth { get; set; } = 1280;
    [JsonPropertyName("windowHeight")] public int WindowHeight { get; set; } = 820;
    [JsonPropertyName("closeAfterLaunch")] public bool CloseAfterLaunch { get; set; }
    [JsonPropertyName("showGameLog")] public bool ShowGameLog { get; set; } = true;
    [JsonPropertyName("lastInstanceId")] public string? LastInstanceId { get; set; }
    [JsonPropertyName("selectedAccountId")] public string? SelectedAccountId { get; set; }
    [JsonPropertyName("firstRun")] public bool FirstRun { get; set; } = true;
    [JsonPropertyName("theme")] public string Theme { get; set; } = "dark";
    [JsonPropertyName("mirrorBase")] public string MirrorBase { get; set; } = "";
    [JsonPropertyName("showAccountPicker")] public bool ShowAccountPicker { get; set; }
    [JsonPropertyName("minimizeToTray")] public bool MinimizeToTray { get; set; }
    [JsonPropertyName("launchWidth")] public int LaunchWidth { get; set; }
    [JsonPropertyName("launchHeight")] public int LaunchHeight { get; set; }
    [JsonPropertyName("launchFullscreen")] public bool LaunchFullscreen { get; set; }
    [JsonPropertyName("homeSort")] public string HomeSort { get; set; } = "recent";
    [JsonPropertyName("lastUpdateCheckUtc")] public long LastUpdateCheckUtc { get; set; }
    [JsonPropertyName("skippedUpdateVersion")] public string SkippedUpdateVersion { get; set; } = "";
    /// <summary>总下载限速（KB/s），0 表示不限速。</summary>
    [JsonPropertyName("maxDownloadKbps")] public int MaxDownloadKbps { get; set; }
    /// <summary>界面语言：zh / en。</summary>
    [JsonPropertyName("language")] public string Language { get; set; } = "zh";
    /// <summary>下载源：auto / official / mirror。</summary>
    [JsonPropertyName("mirrorMode")] public string MirrorMode { get; set; } = "auto";
    /// <summary>是否在启动时自动测速。</summary>
    [JsonPropertyName("autoBenchmark")] public bool AutoBenchmark { get; set; } = true;
    /// <summary>上次测速得到的镜像吞吐（KB/s），0 表示没测过。</summary>
    [JsonPropertyName("lastBenchmarkKbps")] public int LastBenchmarkKbps { get; set; }
    [JsonPropertyName("lastBenchmarkUtc")] public long LastBenchmarkUtc { get; set; }
    /// <summary>自动模式上次选中的是否镜像。</summary>
    [JsonPropertyName("autoPickedMirror")] public bool AutoPickedMirror { get; set; }
    /// <summary>上次测速的摘要文字，设置页直接显示。</summary>
    [JsonPropertyName("lastBenchmarkText")] public string LastBenchmarkText { get; set; } = "";
    /// <summary>校验已存在文件的 SHA1（慢，但能发现损坏文件）。</summary>
    [JsonPropertyName("verifyAllFiles")] public bool VerifyAllFiles { get; set; }
}

public sealed class AccountStore
{
    [JsonPropertyName("accounts")] public List<Account> Accounts { get; set; } = new();
}

public sealed class LaunchResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public int ProcessId { get; init; }
    public static LaunchResult Ok(int pid) => new() { Success = true, ProcessId = pid };
    public static LaunchResult Fail(string message) => new() { Success = false, Message = message };
}

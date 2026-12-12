using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hozine.Core.Models;

public sealed class VersionManifest
{
    [JsonPropertyName("latest")] public LatestVersions? Latest { get; set; }
    [JsonPropertyName("versions")] public List<VersionEntry> Versions { get; set; } = new();
}

public sealed class LatestVersions
{
    [JsonPropertyName("release")] public string Release { get; set; } = "";
    [JsonPropertyName("snapshot")] public string Snapshot { get; set; } = "";
}

public sealed class VersionEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("time")] public string Time { get; set; } = "";
    [JsonPropertyName("releaseTime")] public string ReleaseTime { get; set; } = "";
    [JsonPropertyName("sha1")] public string Sha1 { get; set; } = "";

    public bool IsRelease => Type == "release";
    public bool IsSnapshot => Type == "snapshot";

    [JsonIgnore] public string DisplayName => Id;
    [JsonIgnore] public string ReleaseDateText =>
        DateTimeOffset.TryParse(ReleaseTime, out var d) ? d.ToLocalTime().ToString("yyyy-MM-dd") : "";
}

public sealed class VersionDetail
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "release";
    [JsonPropertyName("mainClass")] public string MainClass { get; set; } = "";
    [JsonPropertyName("inheritsFrom")] public string? InheritsFrom { get; set; }
    [JsonPropertyName("minecraftArguments")] public string? MinecraftArguments { get; set; }
    [JsonPropertyName("arguments")] public ArgumentsBlock? Arguments { get; set; }
    [JsonPropertyName("assetIndex")] public AssetIndexInfo? AssetIndex { get; set; }
    [JsonPropertyName("assets")] public string? Assets { get; set; }
    [JsonPropertyName("downloads")] public Dictionary<string, DownloadInfo>? Downloads { get; set; }
    [JsonPropertyName("libraries")] public List<Library>? Libraries { get; set; }
    [JsonPropertyName("javaVersion")] public JavaVersionInfo? JavaVersion { get; set; }
    [JsonPropertyName("logging")] public LoggingBlock? Logging { get; set; }
    [JsonPropertyName("complianceLevel")] public int? ComplianceLevel { get; set; }
    [JsonPropertyName("releaseTime")] public string? ReleaseTime { get; set; }
    [JsonPropertyName("time")] public string? Time { get; set; }
    [JsonPropertyName("minimumLauncherVersion")] public int? MinimumLauncherVersion { get; set; }

    /// <summary>本地保存该 json 的路径（用于 classpath 中的版本 jar 定位），由加载器写入。</summary>
    [JsonIgnore] public string? LocalJsonPath { get; set; }
}

public sealed class ArgumentsBlock
{
    [JsonPropertyName("game")] public List<JsonElement>? Game { get; set; }
    [JsonPropertyName("jvm")] public List<JsonElement>? Jvm { get; set; }
}

public sealed class AssetIndexInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("sha1")] public string Sha1 { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("totalSize")] public long TotalSize { get; set; }
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

public sealed class AssetIndexFile
{
    [JsonPropertyName("objects")] public Dictionary<string, AssetObject> Objects { get; set; } = new();
    [JsonPropertyName("map_to_resources")] public bool MapToResources { get; set; }
    [JsonPropertyName("virtual")] public bool Virtual { get; set; }
}

public sealed class AssetObject
{
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
}

public sealed class DownloadInfo
{
    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("path")] public string? Path { get; set; }
}

public sealed class Library
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("downloads")] public LibraryDownloads? Downloads { get; set; }
    [JsonPropertyName("natives")] public Dictionary<string, string>? Natives { get; set; }
    [JsonPropertyName("rules")] public List<Rule>? Rules { get; set; }
    [JsonPropertyName("extract")] public ExtractRule? Extract { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("serverreq")] public bool? ServerReq { get; set; }
    [JsonPropertyName("clientreq")] public bool? ClientReq { get; set; }

    /// <summary>解析 maven 坐标 group:artifact:version[:classifier][@ext]。</summary>
    public MavenName GetMavenName() => MavenName.Parse(Name);

    /// <summary>相对 maven 路径，如 org/lwjgl/lwjgl/3.3.1/lwjgl-3.3.1.jar。</summary>
    public string MavenPath(string? classifier = null, string extension = "jar")
    {
        var maven = GetMavenName();
        return maven.ToPath(classifier ?? maven.Classifier, extension);
    }
}

public sealed class LibraryDownloads
{
    [JsonPropertyName("artifact")] public DownloadInfo? Artifact { get; set; }
    [JsonPropertyName("classifiers")] public Dictionary<string, DownloadInfo>? Classifiers { get; set; }
}

public sealed class ExtractRule
{
    [JsonPropertyName("exclude")] public List<string>? Exclude { get; set; }
}

public sealed class Rule
{
    [JsonPropertyName("action")] public string Action { get; set; } = "allow";
    [JsonPropertyName("os")] public OsRule? Os { get; set; }
    [JsonPropertyName("features")] public Dictionary<string, bool>? Features { get; set; }
}

public sealed class OsRule
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("arch")] public string? Arch { get; set; }
}

public sealed class JavaVersionInfo
{
    [JsonPropertyName("component")] public string Component { get; set; } = "jre";
    [JsonPropertyName("majorVersion")] public int MajorVersion { get; set; }
}

public sealed class LoggingBlock
{
    [JsonPropertyName("client")] public LoggingClient? Client { get; set; }
}

public sealed class LoggingClient
{
    [JsonPropertyName("argument")] public string Argument { get; set; } = "";
    [JsonPropertyName("file")] public LoggingFile? File { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "log4j2-xml";
}

public sealed class LoggingFile
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

/// <summary>maven 坐标解析。</summary>
public sealed class MavenName
{
    public string Group { get; init; } = "";
    public string Artifact { get; init; } = "";
    public string Version { get; init; } = "";
    public string? Classifier { get; init; }
    public string Extension { get; init; } = "jar";

    public static MavenName Parse(string name)
    {
        // group:artifact:version[:classifier][@ext]
        var ext = "jar";
        var at = name.IndexOf('@');
        if (at >= 0)
        {
            ext = name[(at + 1)..];
            name = name[..at];
        }
        var parts = name.Split(':');
        return new MavenName
        {
            Group = parts.Length > 0 ? parts[0] : "",
            Artifact = parts.Length > 1 ? parts[1] : "",
            Version = parts.Length > 2 ? parts[2] : "",
            Classifier = parts.Length > 3 ? parts[3] : null,
            Extension = ext
        };
    }

    public string ToPath(string? classifier = null, string? extension = null)
    {
        var ext = extension ?? Extension;
        var fileName = $"{Artifact}-{Version}{(string.IsNullOrEmpty(classifier) ? "" : "-" + classifier)}.{ext}";
        return $"{Group.Replace('.', '/')}/{Artifact}/{Version}/{fileName}";
    }
}

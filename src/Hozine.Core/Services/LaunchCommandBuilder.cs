using System.Text.Json;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

public sealed class LaunchOptions
{
    public int MemoryMb { get; set; } = 4096;
    public int MinMemoryMb { get; set; } = 512;
    public string? ExtraJvmArgs { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public bool DemoMode { get; set; }
    /// <summary>启动后自动连接的服务器，格式 host 或 host:port。</summary>
    public string? ServerAddress { get; set; }
}

/// <summary>把版本 json + 账户信息拼成 JVM 命令行。</summary>
public sealed class LaunchCommandBuilder
{
    public const string LauncherName = "Hozine";
    public static readonly string LauncherVersion = AppVersion.Current;

    private readonly AppPaths _paths;

    public LaunchCommandBuilder(AppPaths paths) => _paths = paths;

    public List<string> Build(ResolvedVersion version, Instance instance, Account account,
        JavaInfo java, LaunchOptions options)
    {
        var gameDir = _paths.InstanceGameDir(instance.Id);
        Directory.CreateDirectory(gameDir);
        var nativesDir = _paths.NativesDir(version.VersionId);
        var clientJar = _paths.VersionJar(version.BaseVersionId);

        var classpathEntries = new List<string>();
        foreach (var lib in version.Libraries)
        {
            if (!RuleEvaluator.IsAllowed(lib.Rules)) continue;
            var artifact = lib.Downloads?.Artifact;
            if (lib.Natives != null && artifact == null) continue; // 纯 natives 容器
            var path = artifact?.Path ?? lib.MavenPath();
            if (path.Contains("natives-", StringComparison.OrdinalIgnoreCase)) continue;
            classpathEntries.Add(Path.Combine(_paths.Libraries, path));
        }
        classpathEntries.Add(clientJar);
        var classpath = string.Join(Path.PathSeparator, classpathEntries);

        var features = new LaunchFeatures
        {
            IsDemoUser = options.DemoMode,
            HasCustomResolution = options.Width is > 0 && options.Height is > 0
        };

        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = LauncherName,
            ["launcher_version"] = LauncherVersion,
            ["classpath"] = classpath,
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = _paths.Libraries,
            ["version_name"] = version.VersionId,
            ["version_type"] = version.Version.Type,
            ["game_directory"] = gameDir,
            ["assets_root"] = _paths.Assets,
            ["game_assets"] = _paths.AssetVirtual(version.Assets ?? version.AssetIndex?.Id ?? "legacy"),
            ["assets_index_name"] = version.Assets ?? version.AssetIndex?.Id ?? "legacy",
            ["auth_player_name"] = account.Name,
            ["auth_uuid"] = FormatUuid(account.Uuid),
            ["auth_access_token"] = string.IsNullOrWhiteSpace(account.AccessToken) ? "0" : account.AccessToken!,
            ["auth_session"] = string.IsNullOrWhiteSpace(account.AccessToken) ? "0" : account.AccessToken!,
            ["clientid"] = "0",
            ["auth_xuid"] = account.Xuid ?? "0",
            ["user_type"] = account.IsMicrosoft ? "msa" : "legacy",
            ["user_properties"] = "{}",
            ["resolution_width"] = (options.Width ?? 854).ToString(),
            ["resolution_height"] = (options.Height ?? 480).ToString(),
            ["quickPlayPath"] = "", ["quickPlaySingleplayer"] = "", ["quickPlayMultiplayer"] = "",
            ["quickPlayRealms"] = "", ["game_assets_root"] = _paths.Assets
        };

        var args = new List<string>();

        // JVM 参数（json 中的），必要时补全
        var jvmFromJson = ExpandArgs(version.JvmArgs, vars, features).ToList();
        var hasMemory = jvmFromJson.Any(a => a.StartsWith("-Xmx", StringComparison.OrdinalIgnoreCase));
        var hasNatives = jvmFromJson.Any(a => a.StartsWith("-Djava.library.path", StringComparison.OrdinalIgnoreCase));

        args.Add($"-Xmx{Math.Max(512, options.MemoryMb)}M");
        args.Add($"-Xms{Math.Max(256, options.MinMemoryMb)}M");
        args.Add($"-Djava.library.path={nativesDir}");
        args.Add("-Dminecraft.launcher.brand=" + LauncherName);
        args.Add("-Dminecraft.launcher.version=" + LauncherVersion);
        args.Add("-Dfile.encoding=UTF-8");
        args.Add("-Dlog4j2.formatMsgNoLookups=true");

        foreach (var a in jvmFromJson)
        {
            if (hasMemory && a.StartsWith("-Xmx", StringComparison.OrdinalIgnoreCase)) continue;
            if (hasMemory && a.StartsWith("-Xms", StringComparison.OrdinalIgnoreCase)) continue;
            if (hasNatives && a.StartsWith("-Djava.library.path", StringComparison.OrdinalIgnoreCase)) continue;
            args.Add(a);
        }

        if (!string.IsNullOrWhiteSpace(options.ExtraJvmArgs))
        {
            foreach (var part in SplitArgs(options.ExtraJvmArgs!))
                args.Add(part);
        }

        if (!jvmFromJson.Any(a => a == "-cp" || a == "-classpath"))
        {
            args.Add("-cp");
            args.Add(classpath);
        }

        args.Add(version.MainClass);

        // 游戏参数
        var gameArgs = new List<string>();
        if (!string.IsNullOrWhiteSpace(version.LegacyMinecraftArguments))
        {
            gameArgs.AddRange(SplitArgs(version.LegacyMinecraftArguments!));
        }
        else
        {
            gameArgs.AddRange(ExpandArgs(version.GameArgs, vars, features));
        }

        // 某些旧版本 json 未提供 --username 等，补全必需参数
        void Ensure(string flag, string value)
        {
            if (!gameArgs.Contains(flag)) { gameArgs.Add(flag); gameArgs.Add(value); }
        }
        Ensure("--username", account.Name);
        Ensure("--version", version.VersionId);
        Ensure("--gameDir", gameDir);
        Ensure("--assetsDir", _paths.Assets);
        if (version.AssetIndex != null || version.Assets != null)
            Ensure("--assetIndex", version.Assets ?? version.AssetIndex!.Id);
        Ensure("--uuid", FormatUuid(account.Uuid));
        Ensure("--accessToken", vars["auth_access_token"]);
        Ensure("--userType", account.IsMicrosoft ? "msa" : "legacy");
        Ensure("--versionType", version.Version.Type);

        if (!string.IsNullOrWhiteSpace(options.ServerAddress))
        {
            var (host, port) = ParseServer(options.ServerAddress!);
            gameArgs.Add("--server");
            gameArgs.Add(host);
            gameArgs.Add("--port");
            gameArgs.Add(port.ToString());
        }

        args.AddRange(gameArgs);
        return args;
    }

    public static (string Host, int Port) ParseServer(string address)
    {
        address = address.Trim();
        var idx = address.LastIndexOf(':');
        if (idx > 0 && int.TryParse(address[(idx + 1)..], out var port))
            return (address[..idx], port);
        return (address, 25565);
    }

    public static IEnumerable<string> ExpandArgs(List<JsonElement>? elements, Dictionary<string, string> vars, LaunchFeatures features)
    {
        if (elements == null) yield break;
        foreach (var el in elements)
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                var value = Substitute(el.GetString() ?? "", vars);
                if (!string.IsNullOrEmpty(value)) yield return value;
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                var rules = el.TryGetProperty("rules", out var r) && r.ValueKind == JsonValueKind.Array
                    ? JsonSerializer.Deserialize<List<Rule>>(r.GetRawText())
                    : null;
                if (!RuleEvaluator.IsAllowed(rules, features)) continue;

                if (!el.TryGetProperty("value", out var v)) continue;
                if (v.ValueKind == JsonValueKind.String)
                {
                    var value = Substitute(v.GetString() ?? "", vars);
                    if (!string.IsNullOrEmpty(value)) yield return value;
                }
                else if (v.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in v.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String) continue;
                        var value = Substitute(item.GetString() ?? "", vars);
                        if (!string.IsNullOrEmpty(value)) yield return value;
                    }
                }
            }
        }
    }

    public static string Substitute(string input, Dictionary<string, string> vars)
    {
        if (!input.Contains("${")) return input;
        foreach (var (key, value) in vars)
            input = input.Replace("${" + key + "}", value);
        return input;
    }

    /// <summary>按空白拆分，支持双引号包裹。</summary>
    public static List<string> SplitArgs(string command)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        foreach (var ch in command)
        {
            if (ch == '"') { inQuotes = !inQuotes; continue; }
            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(ch);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }

    public static string FormatUuid(string uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid)) return Guid.NewGuid().ToString("N");
        var clean = uuid.Replace("-", "");
        if (clean.Length != 32) return clean;
        return $"{clean[..8]}-{clean[8..12]}-{clean[12..16]}-{clean[16..20]}-{clean[20..]}";
    }
}

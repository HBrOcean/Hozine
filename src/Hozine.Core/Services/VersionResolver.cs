using System.Text.Json;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

public sealed class ResolvedVersion
{
    public required VersionDetail Version { get; init; }
    public required List<VersionDetail> Chain { get; init; }
    public required VersionDetail BaseVersion { get; init; }
    public required List<Library> Libraries { get; init; }
    public required List<JsonElement> JvmArgs { get; init; }
    public required List<JsonElement> GameArgs { get; init; }
    public string? LegacyMinecraftArguments { get; init; }
    public required string MainClass { get; init; }
    public AssetIndexInfo? AssetIndex { get; init; }
    public string? Assets { get; init; }
    public JavaVersionInfo? JavaVersion { get; init; }
    public LoggingBlock? Logging { get; init; }

    public string VersionId => Version.Id;
    public string BaseVersionId => BaseVersion.Id;
    public int RequiredJavaMajor => JavaVersion?.MajorVersion ?? 8;
}

/// <summary>处理 inheritsFrom 版本继承（原版 ← 加载器 的 json 链）。</summary>
public sealed class VersionResolver
{
    private readonly MojangApi _api;

    public VersionResolver(MojangApi api) => _api = api;

    public async Task<ResolvedVersion> ResolveAsync(string versionId, CancellationToken ct = default)
    {
        var chain = new List<VersionDetail>();
        var current = versionId;
        var guard = 0;
        while (true)
        {
            if (++guard > 10) throw new InvalidOperationException("版本继承链过深，可能存在循环继承");
            var detail = await _api.GetVersionDetailAsync(current, ct: ct).ConfigureAwait(false);
            chain.Add(detail);
            if (string.IsNullOrWhiteSpace(detail.InheritsFrom)) break;
            current = detail.InheritsFrom!;
        }

        var root = chain[0];
        var baseVersion = chain[^1];

        // 库：父版本在前，子版本相同 group:artifact 覆盖
        var libraries = new List<Library>();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            foreach (var lib in chain[i].Libraries ?? new List<Library>())
            {
                var maven = lib.GetMavenName();
                var key = $"{maven.Group}:{maven.Artifact}";
                if (index.TryGetValue(key, out var pos)) libraries[pos] = lib;
                else
                {
                    index[key] = libraries.Count;
                    libraries.Add(lib);
                }
            }
        }

        var jvmArgs = new List<JsonElement>();
        var gameArgs = new List<JsonElement>();
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var args = chain[i].Arguments;
            if (args?.Jvm is { Count: > 0 }) jvmArgs.AddRange(args.Jvm);
            if (args?.Game is { Count: > 0 }) gameArgs.AddRange(args.Game);
        }

        string? legacy = null;
        foreach (var d in chain)
        {
            if (!string.IsNullOrWhiteSpace(d.MinecraftArguments))
            {
                legacy = d.MinecraftArguments;
                break;
            }
        }

        var mainClass = chain.Select(c => c.MainClass).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
        var assetIndex = chain.Select(c => c.AssetIndex).FirstOrDefault(a => a != null);
        var assets = chain.Select(c => c.Assets).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        var javaVersion = chain.Select(c => c.JavaVersion).FirstOrDefault(j => j != null);
        var logging = chain.Select(c => c.Logging).FirstOrDefault(l => l?.Client != null);

        return new ResolvedVersion
        {
            Version = root,
            Chain = chain,
            BaseVersion = baseVersion,
            Libraries = libraries,
            JvmArgs = jvmArgs,
            GameArgs = gameArgs,
            LegacyMinecraftArguments = legacy,
            MainClass = mainClass,
            AssetIndex = assetIndex,
            Assets = assets,
            JavaVersion = javaVersion,
            Logging = logging
        };
    }
}

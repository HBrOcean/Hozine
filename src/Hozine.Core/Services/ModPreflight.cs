using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hozine.Core.Services;

public enum ModIssueKind
{
    /// <summary>同一个 modid 出现在多个 jar 里 —— 几乎一定会崩。</summary>
    DuplicateModId,
    /// <summary>声明的必需前置没有安装 —— 可能是误报（子模块包含在主包里）。</summary>
    MissingDependency,
    /// <summary>jar 无法读取，通常是下载不完整。</summary>
    UnreadableJar
}

public sealed class ModIssue
{
    public ModIssueKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public List<string> Files { get; } = new();
}

public sealed class ModPreflightResult
{
    public int Scanned { get; set; }
    public List<ModIssue> Issues { get; } = new();
    public bool HasIssues => Issues.Count > 0;
    public bool HasFatal => Issues.Any(i => i.Kind is ModIssueKind.DuplicateModId or ModIssueKind.UnreadableJar);
}

/// <summary>
/// 启动前的模组静态检查：只读 jar 里的元数据，不加载任何模组代码。
/// 能发现最常见的一类崩溃原因 —— 同一个 modid 装了多个版本。
/// </summary>
public static class ModPreflight
{
    private sealed record ModMeta(string File, string ModId, string? Version, List<string> Depends);

    // Fabric 生态里这些 id 由主包提供，单独出现的子模块名不应算作缺失
    private static readonly string[] ProvidedByFabricApi =
    {
        "fabric-api", "fabricloader", "minecraft", "java", "quilt_loader"
    };

    public static ModPreflightResult Scan(string modsDir)
    {
        var result = new ModPreflightResult();
        if (!Directory.Exists(modsDir)) return result;

        var jars = Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly);
        result.Scanned = jars.Length;

        var metas = new List<ModMeta>();
        foreach (var jar in jars)
        {
            try
            {
                var meta = ReadMeta(jar);
                if (meta != null) metas.Add(meta);
            }
            catch
            {
                result.Issues.Add(new ModIssue
                {
                    Kind = ModIssueKind.UnreadableJar,
                    Title = "无法读取的模组文件",
                    Detail = "jar 可能下载不完整，建议删除后重新安装。",
                    Files = { Path.GetFileName(jar) }
                });
            }
        }

        // 1) 重复 modid
        foreach (var group in metas.GroupBy(m => m.ModId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var issue = new ModIssue
            {
                Kind = ModIssueKind.DuplicateModId,
                Title = $"重复安装：{group.Key}",
                Detail = $"同一个模组存在 {group.Count()} 个文件，只保留一个（通常是版本更高的那个）。"
            };
            foreach (var m in group) issue.Files.Add($"{m.File}  ({m.Version ?? "未知版本"})");
            result.Issues.Add(issue);
        }

        // 2) 缺失前置
        var installed = new HashSet<string>(metas.Select(m => m.ModId), StringComparer.OrdinalIgnoreCase);
        var hasFabricApi = installed.Contains("fabric-api") || installed.Contains("fabric");
        var hasQuiltApi = installed.Contains("quilted-fabric-api") || installed.Contains("qsl");

        foreach (var meta in metas)
        {
            foreach (var dep in meta.Depends.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (installed.Contains(dep)) continue;
                if (ProvidedByFabricApi.Contains(dep, StringComparer.OrdinalIgnoreCase)) continue;
                if (hasFabricApi && dep.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase)) continue;
                if (hasQuiltApi && dep.StartsWith("quilt", StringComparison.OrdinalIgnoreCase)) continue;
                if (dep.Equals("cloth-config", StringComparison.OrdinalIgnoreCase) && installed.Contains("cloth-config2")) continue;

                result.Issues.Add(new ModIssue
                {
                    Kind = ModIssueKind.MissingDependency,
                    Title = $"可能缺少前置：{dep}",
                    Detail = $"{meta.File} 声明依赖 {dep}，但 mods 目录里没找到。若游戏能正常启动，可忽略此提示。",
                    Files = { meta.File }
                });
            }
        }

        return result;
    }

    private static ModMeta? ReadMeta(string jarPath)
    {
        using var zip = ZipFile.OpenRead(jarPath);
        var fileName = Path.GetFileName(jarPath);

        // Fabric / Quilt
        var fabric = zip.GetEntry("fabric.mod.json");
        if (fabric != null)
        {
            using var stream = fabric.Open();
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("id", out var idElement)) return null;
            var id = idElement.GetString();
            if (string.IsNullOrWhiteSpace(id)) return null;

            string? version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;

            var depends = new List<string>();
            if (doc.RootElement.TryGetProperty("depends", out var dep) && dep.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in dep.EnumerateObject())
                {
                    if (property.Name.Equals("minecraft", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Equals("java", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Equals("quilt_loader", StringComparison.OrdinalIgnoreCase))
                        continue;
                    depends.Add(property.Name);
                }
            }
            return new ModMeta(fileName, id!, version, depends);
        }

        // Forge / NeoForge：从 mods.toml 里抓 modId
        var toml = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
        if (toml != null)
        {
            using var reader = new StreamReader(toml.Open());
            var text = reader.ReadToEnd();
            var ids = Regex.Matches(text, @"modId\s*=\s*""([^""]+)""")
                .Select(m => m.Groups[1].Value)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (ids.Count == 0) return null;

            var versionMatch = Regex.Match(text, @"version\s*=\s*""([^""]+)""");
            var self = ids[0];
            var deps = ids.Skip(1)
                .Where(d => !d.Equals("minecraft", StringComparison.OrdinalIgnoreCase) &&
                            !d.Equals("forge", StringComparison.OrdinalIgnoreCase) &&
                            !d.Equals("neoforge", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return new ModMeta(fileName, self, versionMatch.Success ? versionMatch.Groups[1].Value : null, deps);
        }

        return null;
    }
}

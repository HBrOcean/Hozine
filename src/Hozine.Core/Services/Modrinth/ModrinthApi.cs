using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hozine.Core.Services.Modrinth;

public sealed class ModProject
{
    [JsonPropertyName("project_id")] public string ProjectId { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("icon_url")] public string? IconUrl { get; set; }
    [JsonPropertyName("downloads")] public long Downloads { get; set; }
    [JsonPropertyName("follows")] public long Follows { get; set; }
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = "mod";
    [JsonPropertyName("categories")] public List<string> Categories { get; set; } = new();
    [JsonPropertyName("versions")] public List<string> Versions { get; set; } = new();

    public string DownloadsText => Downloads >= 1_000_000
        ? $"{Downloads / 1_000_000.0:0.#}M 下载"
        : Downloads >= 1000 ? $"{Downloads / 1000.0:0.#}k 下载" : $"{Downloads} 下载";

    public string CategoriesText => string.Join(" · ", Categories.Take(3));
    /// <summary>本地是否已安装（由界面层根据安装记录填充，不参与序列化）。</summary>
    [JsonIgnore] public bool IsInstalled { get; set; }
    [JsonIgnore] public string InstallBadge => IsInstalled ? "已安装" : "";
    public string Initial => string.IsNullOrEmpty(Title) ? "?" : Title[..1].ToUpperInvariant();
}

public sealed class ModFile
{
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("filename")] public string FileName { get; set; } = "";
    [JsonPropertyName("primary")] public bool Primary { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("hashes")] public ModHashes? Hashes { get; set; }
    public string? Sha1 => Hashes?.Sha1;
}

public sealed class ModHashes
{
    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }
    [JsonPropertyName("sha512")] public string? Sha512 { get; set; }
}

public sealed class ModVersion
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("project_id")] public string ProjectId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version_number")] public string VersionNumber { get; set; } = "";
    [JsonPropertyName("game_versions")] public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("loaders")] public List<string> Loaders { get; set; } = new();
    [JsonPropertyName("date_published")] public DateTime DatePublished { get; set; }
    [JsonPropertyName("downloads")] public long Downloads { get; set; }
    [JsonPropertyName("files")] public List<ModFile> Files { get; set; } = new();
    [JsonPropertyName("dependencies")] public List<ModDependency> Dependencies { get; set; } = new();

    public string Subtitle => $"{VersionNumber} · {string.Join("/", Loaders)} · {DatePublished:yyyy-MM-dd}";
}

public sealed class ModDependency
{
    [JsonPropertyName("project_id")] public string? ProjectId { get; set; }
    [JsonPropertyName("dependency_type")] public string DependencyType { get; set; } = "required";
}

public sealed class ModSearchResult
{
    [JsonPropertyName("hits")] public List<ModProject> Hits { get; set; } = new();
    [JsonPropertyName("offset")] public int Offset { get; set; }
    [JsonPropertyName("limit")] public int Limit { get; set; }
    [JsonPropertyName("total_hits")] public long TotalHits { get; set; }
}

/// <summary>Modrinth 开放 API 客户端（无需 key）。</summary>
public sealed class ModrinthApi
{
    private const string Base = "https://api.modrinth.com/v2";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>projectType: mod / resourcepack / shader / datapack / modpack。</summary>
    /// <param name="sort">relevance / downloads / follows / newest / updated</param>
    public async Task<ModSearchResult> SearchAsync(string query, string projectType, string? gameVersion,
        string? loader, int offset = 0, int limit = 20, string sort = "relevance", CancellationToken ct = default)
    {
        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (!string.IsNullOrWhiteSpace(gameVersion))
            facets.Add($"[\"versions:{gameVersion}\"]");
        if (!string.IsNullOrWhiteSpace(loader))
            facets.Add($"[\"categories:{loader}\"]");

        var index = sort switch
        {
            "downloads" or "follows" or "newest" or "updated" => sort,
            _ => "relevance"
        };
        var url = $"{Base}/search?query={Uri.EscapeDataString(query ?? "")}&limit={limit}&offset={offset}" +
                  $"&index={index}&facets={Uri.EscapeDataString("[" + string.Join(",", facets) + "]")}";
        var text = await Http.GetStringAsync(url, ct: ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ModSearchResult>(text, JsonOpts) ?? new ModSearchResult();
    }

    public async Task<List<ModVersion>> GetVersionsAsync(string projectId, string? gameVersion,
        string? loader, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameVersion))
            query.Add($"game_versions={Uri.EscapeDataString($"[\"{gameVersion}\"]")}");
        if (!string.IsNullOrWhiteSpace(loader))
            query.Add($"loaders={Uri.EscapeDataString($"[\"{loader}\"]")}");
        var url = $"{Base}/project/{Uri.EscapeDataString(projectId)}/version" +
                  (query.Count > 0 ? "?" + string.Join("&", query) : "");
        var text = await Http.GetStringAsync(url, ct: ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<List<ModVersion>>(text, JsonOpts) ?? new List<ModVersion>();
    }

    /// <summary>下载版本主文件到目标目录，返回保存路径。</summary>
    public async Task<string> InstallAsync(ModVersion version, string targetDir, CancellationToken ct = default)
    {
        var file = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault()
                   ?? throw new InvalidOperationException("该版本没有可下载文件");
        Directory.CreateDirectory(targetDir);
        var dest = Path.Combine(targetDir, file.FileName);
        var downloader = new FileDownloader { MaxConcurrency = 1 };
        await downloader.DownloadOneAsync(new DownloadTaskItem
        {
            Url = file.Url, Destination = dest, Sha1 = file.Sha1, Size = file.Size, Name = file.FileName
        }, ct).ConfigureAwait(false);
        return dest;
    }

    /// <summary>按 slug 或 id 取项目信息（用于「关联整合包」时把链接转成 projectId）。</summary>
    public async Task<ModProject?> GetProjectAsync(string slugOrId, CancellationToken ct = default)
    {
        try
        {
            var text = await Http.GetStringAsync($"{Base}/project/{Uri.EscapeDataString(slugOrId)}", ct: ct)
                .ConfigureAwait(false);
            return JsonSerializer.Deserialize<ModProject>(text, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>用文件 SHA1 反查它在 Modrinth 上属于哪个项目/版本；未收录时返回 null。</summary>
    public async Task<ModVersion?> GetVersionByHashAsync(string sha1, CancellationToken ct = default)
    {
        try
        {
            var text = await Http.GetStringAsync($"{Base}/version_file/{sha1}?algorithm=sha1", ct: ct)
                .ConfigureAwait(false);
            return JsonSerializer.Deserialize<ModVersion>(text, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public sealed class InstallPlanItem
    {
        public required ModVersion Version { get; init; }
        public bool IsDependency { get; init; }
    }

    /// <summary>
    /// 解析「这个版本 + 它所有必需前置」，按依赖优先排序。
    /// 只装 dependency_type == required 的项，最多递归 3 层，带环检测。
    /// </summary>
    public async Task<List<InstallPlanItem>> ResolveDependenciesAsync(ModVersion root, string? gameVersion,
        string? loader, CancellationToken ct = default)
    {
        var plan = new List<InstallPlanItem>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.ProjectId };
        var missing = 0;

        async Task WalkAsync(ModVersion current, int depth)
        {
            if (depth >= 3) return;
            foreach (var dep in current.Dependencies)
            {
                if (!string.Equals(dep.DependencyType, "required", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrWhiteSpace(dep.ProjectId)) continue;
                if (!visited.Add(dep.ProjectId!)) continue;

                List<ModVersion> candidates;
                try
                {
                    candidates = await GetVersionsAsync(dep.ProjectId!, gameVersion, loader, ct).ConfigureAwait(false);
                }
                catch
                {
                    missing++;
                    continue;
                }
                var pick = candidates.FirstOrDefault();
                if (pick == null)
                {
                    missing++;
                    continue;
                }
                // 先递归装它自己的前置，再加自己，保证安装顺序正确
                await WalkAsync(pick, depth + 1).ConfigureAwait(false);
                plan.Add(new InstallPlanItem { Version = pick, IsDependency = true });
            }
        }

        await WalkAsync(root, 0).ConfigureAwait(false);
        plan.Add(new InstallPlanItem { Version = root, IsDependency = false });
        return plan;
    }

    /// <summary>
    /// 安装目标版本及其必需前置。返回实际写入的文件路径，以及被跳过的（已存在）文件。
    /// </summary>
    public async Task<(List<string> Installed, List<string> Skipped)> InstallWithDependenciesAsync(
        ModVersion version, string targetDir, string? gameVersion, string? loader,
        Action<string>? onItem = null, CancellationToken ct = default)
    {
        var plan = await ResolveDependenciesAsync(version, gameVersion, loader, ct).ConfigureAwait(false);
        var installed = new List<string>();
        var skipped = new List<string>();
        Directory.CreateDirectory(targetDir);

        foreach (var item in plan)
        {
            ct.ThrowIfCancellationRequested();
            var file = item.Version.Files.FirstOrDefault(f => f.Primary) ?? item.Version.Files.FirstOrDefault();
            if (file == null) continue;

            var dest = Path.Combine(targetDir, file.FileName);
            var label = item.IsDependency ? $"前置 {file.FileName}" : file.FileName;
            onItem?.Invoke(label);

            if (File.Exists(dest) && (file.Size <= 0 || new FileInfo(dest).Length == file.Size))
            {
                skipped.Add(dest);
                continue;
            }

            var downloader = new FileDownloader { MaxConcurrency = 1 };
            await downloader.DownloadOneAsync(new DownloadTaskItem
            {
                Url = file.Url, Destination = dest, Sha1 = file.Sha1, Size = file.Size, Name = file.FileName
            }, ct).ConfigureAwait(false);
            installed.Add(dest);
        }
        return (installed, skipped);
    }

    /// <summary>把界面上的加载器类型映射为 Modrinth 的 loader 名称。</summary>
    public static string? LoaderName(Models.LoaderType type) => type switch
    {
        Models.LoaderType.Fabric => "fabric",
        Models.LoaderType.Quilt => "quilt",
        Models.LoaderType.Forge => "forge",
        Models.LoaderType.NeoForge => "neoforge",
        _ => null
    };
}

using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

/// <summary>把实例打包成 Modrinth .mrpack（外部文件全部放进 overrides）。</summary>
public sealed class ModpackExporter
{
    private sealed class IndexFile
    {
        [JsonPropertyName("formatVersion")] public int FormatVersion { get; set; } = 1;
        [JsonPropertyName("game")] public string Game { get; set; } = "minecraft";
        [JsonPropertyName("versionId")] public string VersionId { get; set; } = "1.0.0";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("summary")] public string Summary { get; set; } = "";
        [JsonPropertyName("files")] public List<object> Files { get; set; } = new();
        [JsonPropertyName("dependencies")] public Dictionary<string, string> Dependencies { get; set; } = new();
    }

    public string Export(Instance instance, AppPaths paths, string targetPath)
    {
        var gameDir = paths.InstanceGameDir(instance.Id);
        var index = new IndexFile
        {
            Name = instance.Name,
            VersionId = "1.0.0",
            Summary = "Exported from Hozine"
        };
        index.Dependencies["minecraft"] = instance.GameVersion;
        if (instance.Loader != LoaderType.Vanilla && !string.IsNullOrWhiteSpace(instance.LoaderVersion))
        {
            var key = instance.Loader switch
            {
                LoaderType.Fabric => "fabric-loader",
                LoaderType.Quilt => "quilt-loader",
                LoaderType.Forge => "forge",
                LoaderType.NeoForge => "neoforge",
                _ => ""
            };
            if (!string.IsNullOrEmpty(key)) index.Dependencies[key] = instance.LoaderVersion!;
        }

        using var zip = ZipFile.Open(targetPath, ZipArchiveMode.Create);

        var json = JsonSerializer.Serialize(index, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        var entry = zip.CreateEntry("modrinth.index.json", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(false)))
            writer.Write(json);

        // 拷贝游戏内容（跳过日志、存档与版本缓存）
        var skipTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "logs", "crash-reports", "saves", "screenshots", "backups", ".fabric", "logs.zip"
        };

        foreach (var file in Directory.EnumerateFiles(gameDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(gameDir, file);
            var top = rel.Split(Path.DirectorySeparatorChar, '/')[0];
            if (skipTop.Contains(top)) continue;
            var arcName = "overrides/" + rel.Replace('\\', '/');
            zip.CreateEntryFromFile(file, arcName, CompressionLevel.Optimal);
        }

        return targetPath;
    }
}

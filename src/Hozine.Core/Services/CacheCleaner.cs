using System.Text.Json;

namespace Hozine.Core.Services;

public sealed class CleanupPlan
{
    /// <summary>要删除的目录（未引用的版本）。</summary>
    public List<string> VersionDirs { get; } = new();
    /// <summary>要删除的过期日志文件。</summary>
    public List<string> LogFiles { get; } = new();
    public long VersionBytes { get; set; }
    public long LogBytes { get; set; }
    public long TotalBytes => VersionBytes + LogBytes;
    public bool HasWork => VersionDirs.Count > 0 || LogFiles.Count > 0;
}

public sealed class CleanupResult
{
    public long FreedBytes { get; set; }
    public int DeletedItems { get; set; }
    public List<string> Errors { get; } = new();
}

/// <summary>
/// 清理没有被任何实例引用的版本目录，以及过期日志。
/// 只动「确定无用」的东西：实例引用的版本、其 inheritsFrom 父版本、以及所有实例存档都不会被触碰。
/// </summary>
public sealed class CacheCleaner
{
    private readonly AppPaths _paths;
    private readonly ConfigStore _config;

    public CacheCleaner(AppPaths paths, ConfigStore config)
    {
        _paths = paths;
        _config = config;
    }

    public CleanupPlan BuildPlan(int logRetentionDays = 30)
    {
        var plan = new CleanupPlan();
        var keep = CollectReferencedVersions();

        if (Directory.Exists(_paths.Versions))
        {
            foreach (var dir in Directory.GetDirectories(_paths.Versions))
            {
                var id = Path.GetFileName(dir);
                if (keep.Contains(id)) continue;
                plan.VersionDirs.Add(dir);
                plan.VersionBytes += DirSize(dir);
            }
        }

        var cutoff = DateTime.Now.AddDays(-Math.Max(1, logRetentionDays));
        foreach (var logRoot in new[] { _paths.Logs })
        {
            if (!Directory.Exists(logRoot)) continue;
            foreach (var file in Directory.EnumerateFiles(logRoot, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.LastWriteTime >= cutoff) continue;
                    plan.LogFiles.Add(file);
                    plan.LogBytes += info.Length;
                }
                catch { }
            }
        }
        return plan;
    }

    public CleanupResult Execute(CleanupPlan plan)
    {
        var result = new CleanupResult();
        foreach (var dir in plan.VersionDirs)
        {
            try
            {
                var size = DirSize(dir);
                Directory.Delete(dir, true);
                result.FreedBytes += size;
                result.DeletedItems++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{Path.GetFileName(dir)}：{ex.Message}");
            }
        }
        foreach (var file in plan.LogFiles)
        {
            try
            {
                var size = new FileInfo(file).Length;
                File.Delete(file);
                result.FreedBytes += size;
                result.DeletedItems++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{Path.GetFileName(file)}：{ex.Message}");
            }
        }
        return result;
    }

    /// <summary>收集所有实例直接或间接（inheritsFrom 链）用到的版本 id。</summary>
    public HashSet<string> CollectReferencedVersions()
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in _config.Instances)
        {
            var id = instance.VersionId;
            var guard = 0;
            while (!string.IsNullOrWhiteSpace(id) && keep.Add(id) && guard++ < 16)
            {
                var json = _paths.VersionJson(id);
                if (!File.Exists(json)) break;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(json));
                    id = doc.RootElement.TryGetProperty("inheritsFrom", out var p) ? p.GetString() : null;
                }
                catch { break; }
            }
        }
        return keep;
    }

    public static long DirSize(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(f =>
                {
                    try { return new FileInfo(f).Length; } catch { return 0L; }
                });
        }
        catch { return 0; }
    }
}

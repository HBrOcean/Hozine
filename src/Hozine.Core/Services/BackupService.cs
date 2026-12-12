using System.IO.Compression;

namespace Hozine.Core.Services;

public sealed class SaveEntry
{
    public required string Name { get; init; }
    public required string Path { get; init; }
    public long SizeBytes { get; init; }
    public DateTime LastWrite { get; init; }

    public string SizeText => SizeBytes >= 1024L * 1024 * 1024
        ? $"{SizeBytes / 1024.0 / 1024 / 1024:0.##} GB"
        : SizeBytes >= 1024 * 1024 ? $"{SizeBytes / 1024.0 / 1024:0.#} MB" : $"{SizeBytes / 1024.0:0.#} KB";

    public string LastWriteText => $"最后修改 {LastWrite:yyyy-MM-dd HH:mm}";
}

/// <summary>存档列表、备份、还原、删除。</summary>
public sealed class BackupService
{
    private readonly AppPaths _paths;

    public BackupService(AppPaths paths) => _paths = paths;

    public string SavesDir(string instanceId) => Path.Combine(_paths.InstanceGameDir(instanceId), "saves");

    public string BackupDir(string instanceId) => Path.Combine(_paths.InstanceDir(instanceId), "backups", "saves");

    public List<SaveEntry> ListSaves(string instanceId)
    {
        var result = new List<SaveEntry>();
        var dir = SavesDir(instanceId);
        if (!Directory.Exists(dir)) return result;

        foreach (var save in Directory.GetDirectories(dir))
        {
            try
            {
                var size = Directory.EnumerateFiles(save, "*", SearchOption.AllDirectories)
                    .Sum(f => new FileInfo(f).Length);
                result.Add(new SaveEntry
                {
                    Name = Path.GetFileName(save),
                    Path = save,
                    SizeBytes = size,
                    LastWrite = Directory.GetLastWriteTime(save)
                });
            }
            catch { }
        }

        return result.OrderByDescending(s => s.LastWrite).ToList();
    }

    public string Backup(string instanceId, SaveEntry save, CancellationToken ct = default)
    {
        var backupDir = BackupDir(instanceId);
        Directory.CreateDirectory(backupDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var safeName = string.Join("_", save.Name.Split(Path.GetInvalidFileNameChars()));
        var zipPath = Path.Combine(backupDir, $"{safeName}-{stamp}.zip");

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(save.Path, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(save.Path, file);
            zip.CreateEntryFromFile(file, rel.Replace('\\', '/'), CompressionLevel.Optimal);
        }
        return zipPath;
    }

    public void Restore(string instanceId, string zipPath, string targetName)
    {
        var savesDir = SavesDir(instanceId);
        Directory.CreateDirectory(savesDir);
        var target = Path.Combine(savesDir, targetName);
        if (Directory.Exists(target)) throw new InvalidOperationException("同名存档已存在，请先重命名或删除");
        Directory.CreateDirectory(target);
        ZipFile.ExtractToDirectory(zipPath, target);
    }

    public void DeleteSave(SaveEntry save)
    {
        if (Directory.Exists(save.Path)) Directory.Delete(save.Path, true);
    }

    public List<string> ListBackups(string instanceId)
    {
        var dir = BackupDir(instanceId);
        if (!Directory.Exists(dir)) return new List<string>();
        return Directory.GetFiles(dir, "*.zip").OrderByDescending(File.GetLastWriteTime).ToList();
    }
}

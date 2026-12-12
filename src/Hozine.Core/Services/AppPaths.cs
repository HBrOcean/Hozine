namespace Hozine.Core.Services;

/// <summary>应用数据目录布局。可用环境变量 HOZINE_HOME 覆盖（便于测试）。</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Versions { get; }
    public string Libraries { get; }
    public string Assets { get; }
    public string Instances { get; }
    public string Logs { get; }
    public string Runtimes { get; }
    public string Cache { get; }

    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string AccountsFile => Path.Combine(Root, "accounts.json");
    public string InstancesFile => Path.Combine(Root, "instances.json");

    public static AppPaths Default { get; } = new();

    public AppPaths(string? root = null)
    {
        Root = root ?? ResolveRoot();
        Versions = Path.Combine(Root, "versions");
        Libraries = Path.Combine(Root, "libraries");
        Assets = Path.Combine(Root, "assets");
        Instances = Path.Combine(Root, "instances");
        Logs = Path.Combine(Root, "logs");
        Runtimes = Path.Combine(Root, "runtimes");
        Cache = Path.Combine(Root, "cache");
        foreach (var dir in new[] { Root, Versions, Libraries, Assets, Instances, Logs, Runtimes, Cache })
            Directory.CreateDirectory(dir);
    }

    private static string ResolveRoot()
    {
        var env = Environment.GetEnvironmentVariable("HOZINE_HOME");
        // 兼容改名前的变量名，老脚本不用改
        if (string.IsNullOrWhiteSpace(env)) env = Environment.GetEnvironmentVariable("HORIZON_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);

        if (OperatingSystem.IsWindows())
            return WithMigration(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        if (OperatingSystem.IsMacOS())
            return WithMigration(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support"));

        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var baseDir = string.IsNullOrWhiteSpace(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdg;
        return WithMigration(baseDir);
    }

    /// <summary>首次以新名字启动时，把旧品牌目录整体接过来，不丢实例和存档。</summary>
    private static string WithMigration(string baseDir)
    {
        var target = Path.Combine(baseDir, "Hozine");
        var legacy = Path.Combine(baseDir, "HorizonLauncher");
        try
        {
            if (!Directory.Exists(target) && Directory.Exists(legacy))
            {
                try { Directory.Move(legacy, target); }
                catch { CopyDirectory(legacy, target); }
            }
        }
        catch { }
        return target;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
        foreach (var file in Directory.GetFiles(source))
        {
            try { File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false); }
            catch { }
        }
    }

    public string InstanceDir(string id) => Path.Combine(Instances, id);
    public string InstanceFile(string id) => Path.Combine(Instances, id, "instance.json");
    /// <summary>实例独立的游戏目录（mods/saves/config 都在这里）。</summary>
    public string InstanceGameDir(string id) => Path.Combine(Instances, id, "minecraft");
    public string VersionDir(string versionId) => Path.Combine(Versions, versionId);
    public string VersionJson(string versionId) => Path.Combine(Versions, versionId, versionId + ".json");
    public string VersionJar(string versionId) => Path.Combine(Versions, versionId, versionId + ".jar");
    public string LibraryDir => Libraries;
    public string NativesDir(string versionId) => Path.Combine(Versions, versionId, "natives");
    public string AssetObjects => Path.Combine(Assets, "objects");
    public string AssetIndexes => Path.Combine(Assets, "indexes");
    public string AssetVirtual(string id) => Path.Combine(Assets, "virtual", id);
    public string LogConfigDir => Path.Combine(Assets, "log_configs");
}

using Hozine.Core.Models;
using Hozine.Core.Services.Auth;
using Hozine.Core.Services.Loaders;
using Hozine.Core.Services.Modpack;
using Hozine.Core.Services.Modrinth;

namespace Hozine.Core.Services;

/// <summary>面向 UI 的门面：实例、账户、启动、整合包的统一入口。</summary>
public sealed class LauncherService
{
    public AppPaths Paths { get; }
    public ConfigStore Config { get; }
    public MojangApi Mojang { get; }
    public VersionResolver Resolver { get; }
    public JavaScanner Java { get; }
    public LoaderInstaller Loaders { get; }
    public MicrosoftAuth Microsoft { get; }
    public ModpackImporter Modpacks { get; }
    public GameLauncher Launcher { get; }
    public BackupService Backups { get; }
    public ServerListService Servers { get; }
    public ModpackExporter Exporter { get; }
    public UpdateChecker Updater { get; }
    public ModrinthApi Modrinth { get; }
    public ModUpdateChecker ModUpdates { get; }
    public CacheCleaner Cleaner { get; }

    private List<JavaInfo>? _javaCache;

    public LauncherService(AppPaths? paths = null)
    {
        Paths = paths ?? AppPaths.Default;
        Config = new ConfigStore(Paths);
        Mojang = new MojangApi(Paths);
        Resolver = new VersionResolver(Mojang);
        Java = new JavaScanner(Paths);
        Loaders = new LoaderInstaller(Paths, Mojang, Java);
        Modpacks = new ModpackImporter(Paths, Loaders, Config);
        Launcher = new GameLauncher(Paths, Mojang, Resolver, Java, Config);
        Microsoft = new MicrosoftAuth(() => Config.Settings.ClientId);
        Backups = new BackupService(Paths);
        Servers = new ServerListService();
        Exporter = new ModpackExporter();
        Updater = new UpdateChecker();
        Modrinth = new ModrinthApi();
        ModUpdates = new ModUpdateChecker(Modrinth);
        Cleaner = new CacheCleaner(Paths, Config);
        ApplyMirrorSettings();
    }

    public void Initialize()
    {
        Config.Load();
        ApplyMirrorSettings();
    }

    /// <summary>把设置里的源选择同步到 Mirror 静态状态。</summary>
    public void ApplyMirrorSettings()
    {
        var s = Config.Settings;
        Mirror.Mode = s.MirrorMode switch
        {
            "official" => MirrorMode.Official,
            "mirror" => MirrorMode.Mirror,
            _ => MirrorMode.Auto
        };
        Mirror.CustomBase = s.MirrorBase ?? "";
        Mirror.AutoPickedMirror = s.AutoPickedMirror;
    }

    /// <summary>对官方 / 镜像测速，并在自动模式下切换到更快的那个。</summary>
    public async Task<BenchmarkReport> BenchmarkAsync(CancellationToken ct = default)
    {
        var report = await new SourceBenchmark().RunAsync(Config.Settings.MirrorBase, ct).ConfigureAwait(false);
        if (report.AnySucceeded)
        {
            var s = Config.Settings;
            s.AutoPickedMirror = report.RecommendMirror;
            s.LastBenchmarkUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            s.LastBenchmarkKbps = (int)(report.Probes.FirstOrDefault(p => p.Name == "BMCLAPI")?.ThroughputKbps ?? 0);
            s.LastBenchmarkText = report.Summary;
            Mirror.AutoPickedMirror = report.RecommendMirror;
            Config.SaveSettings();
        }
        return report;
    }

    public async Task<List<JavaInfo>> ScanJavaAsync(bool force = false, CancellationToken ct = default)
    {
        _javaCache = await Java.ScanAsync(force, ct).ConfigureAwait(false);
        return _javaCache;
    }

    public List<JavaInfo> CachedJava => _javaCache ?? new List<JavaInfo>();

    public async Task<JavaInfo> InstallJavaAsync(int major, IProgress<DownloadProgressInfo>? progress, CancellationToken ct = default)
    {
        var installer = new JavaInstaller(Paths);
        var info = await installer.InstallAsync(major, progress, ct).ConfigureAwait(false);
        await Java.ScanAsync(true, ct).ConfigureAwait(false);
        return info;
    }

    // ---------------- 实例 ----------------

    public async Task<Instance> CreateInstanceAsync(string name, string gameVersion, LoaderType loader,
        string? loaderVersion, Action<string>? log = null, CancellationToken ct = default)
    {
        DiskSpace.Ensure(Paths.Root, 1L * 1024 * 1024 * 1024, "创建实例");
        var instance = new Instance
        {
            Id = NewInstanceId(),
            Name = string.IsNullOrWhiteSpace(name) ? $"{gameVersion} {loader}" : name.Trim(),
            GameVersion = gameVersion,
            Loader = loader
        };
        Directory.CreateDirectory(Paths.InstanceDir(instance.Id));
        Directory.CreateDirectory(Paths.InstanceGameDir(instance.Id));

        Loaders.Log = log;
        if (loader == LoaderType.Vanilla)
        {
            instance.VersionId = gameVersion;
            // 提前下载版本 json，尽早发现版本不存在
            await Mojang.GetVersionDetailAsync(gameVersion, ct: ct).ConfigureAwait(false);
        }
        else
        {
            var result = loader switch
            {
                LoaderType.Fabric => await Loaders.InstallFabricLikeAsync(gameVersion, LoaderType.Fabric, loaderVersion, ct).ConfigureAwait(false),
                LoaderType.Quilt => await Loaders.InstallFabricLikeAsync(gameVersion, LoaderType.Quilt, loaderVersion, ct).ConfigureAwait(false),
                LoaderType.Forge => await Loaders.InstallForgeAsync(gameVersion, loaderVersion, ct).ConfigureAwait(false),
                LoaderType.NeoForge => await Loaders.InstallNeoForgeAsync(gameVersion, loaderVersion, ct).ConfigureAwait(false),
                _ => throw new ArgumentOutOfRangeException(nameof(loader))
            };
            instance.VersionId = result.VersionId;
            instance.LoaderVersion = result.LoaderVersion;
        }

        Config.Instances.Add(instance);
        Config.SaveInstances();
        SaveInstanceFile(instance);
        return instance;
    }

    public void SaveInstanceFile(Instance instance)
    {
        try
        {
            var dir = Paths.InstanceDir(instance.Id);
            Directory.CreateDirectory(dir);
            var json = System.Text.Json.JsonSerializer.Serialize(instance,
                new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
            File.WriteAllText(Paths.InstanceFile(instance.Id), json);
        }
        catch (Exception ex)
        {
            Diagnostics.Warn($"写实例文件 {instance.Id} 失败", ex);
        }
    }

    public void DeleteInstance(Instance instance, bool deleteFiles)
    {
        Config.Instances.RemoveAll(i => i.Id == instance.Id);
        Config.SaveInstances();
        if (deleteFiles)
        {
            try { Directory.Delete(Paths.InstanceDir(instance.Id), true); }
            catch (Exception ex) { Diagnostics.Warn($"删除实例目录 {instance.Id} 失败", ex); }
        }
    }

    /// <summary>复制一个实例（默认连同存档），用于「同一个版本再开一个」。</summary>
    public Instance CloneInstance(Instance source, string? newName = null, bool copySaves = true)
    {
        var clone = new Instance
        {
            Id = NewInstanceId(),
            Name = string.IsNullOrWhiteSpace(newName) ? source.Name + " 副本" : newName.Trim(),
            GameVersion = source.GameVersion,
            VersionId = source.VersionId,
            Loader = source.Loader,
            LoaderVersion = source.LoaderVersion,
            MemoryMb = source.MemoryMb,
            ExtraJvmArgs = source.ExtraJvmArgs,
            JavaPath = source.JavaPath,
            IconPath = null // 目录里的 icon.png 会被一起复制，LoadIcon 会自动找到
        };
        Directory.CreateDirectory(Paths.InstanceDir(clone.Id));
        CopyDirectory(Paths.InstanceGameDir(source.Id), Paths.InstanceGameDir(clone.Id), copySaves);

        Config.Instances.Add(clone);
        Config.SaveInstances();
        SaveInstanceFile(clone);
        return clone;
    }

    private static void CopyDirectory(string source, string dest, bool copySaves)
    {
        if (!Directory.Exists(source)) { Directory.CreateDirectory(dest); return; }
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (name.Equals("logs", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Equals("crash-reports", StringComparison.OrdinalIgnoreCase)) continue;
            if (!copySaves && name.Equals("saves", StringComparison.OrdinalIgnoreCase)) continue;
            CopyDirectory(dir, Path.Combine(dest, name), copySaves);
        }
        foreach (var file in Directory.GetFiles(source))
        {
            try { File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true); }
            catch (Exception ex) { Diagnostics.Warn($"复制文件 {file} 失败", ex); }
        }
    }

    public string NewInstanceId()
    {
        string id;
        do
        {
            id = "i" + Guid.NewGuid().ToString("N")[..10];
        } while (Config.Instances.Any(x => x.Id == id) || Directory.Exists(Paths.InstanceDir(id)));
        return id;
    }

    // ---------------- 账户 ----------------

    public Account AddOfflineAccount(string name)
    {
        var account = OfflineAuth.Create(name);
        if (Config.Accounts.Any(a => a.Type == AccountType.Offline &&
                                     a.Name.Equals(account.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("已存在同名离线账户");
        Config.Accounts.Add(account);
        Config.SaveAccounts();
        return account;
    }

    public void RemoveAccount(Account account)
    {
        Config.Accounts.RemoveAll(a => a.Id == account.Id);
        if (Config.Settings.SelectedAccountId == account.Id) Config.Settings.SelectedAccountId = null;
        Config.SaveAccounts();
        Config.SaveSettings();
    }

    public async Task<Account> EnsureFreshAccountAsync(Account account, CancellationToken ct = default)
    {
        if (!account.IsMicrosoft || account.HasValidToken) return account;
        var refreshed = await Microsoft.RefreshAsync(account, ct).ConfigureAwait(false);
        var idx = Config.Accounts.FindIndex(a => a.Id == account.Id);
        if (idx >= 0) Config.Accounts[idx] = refreshed;
        Config.SaveAccounts();
        return refreshed;
    }

    // ---------------- 整合包 ----------------

    public async Task<ModpackImportResult> ImportModpackAsync(string archivePath, string? name,
        IProgress<DownloadProgressInfo>? progress = null, Action<string>? log = null, CancellationToken ct = default)
    {
        var instance = new Instance
        {
            Id = NewInstanceId(),
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(archivePath) : name.Trim()
        };
        Directory.CreateDirectory(Paths.InstanceDir(instance.Id));
        Directory.CreateDirectory(Paths.InstanceGameDir(instance.Id));

        Loaders.Log = log;
        Modpacks.Progress = progress;
        Modpacks.Log = log;
        var result = await Modpacks.ImportAsync(archivePath, instance, ct).ConfigureAwait(false);

        Config.Instances.Add(instance);
        Config.SaveInstances();
        SaveInstanceFile(instance);
        return result;
    }

    // ---------------- 整合包更新 ----------------

    /// <summary>从 Modrinth 链接里取出 slug / id。</summary>
    public static string? ExtractModrinthSlug(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return null;
        var marker = "/modpack/";
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            var rest = text[(index + marker.Length)..].Trim('/');
            var slash = rest.IndexOfAny(new[] { '/', '?', '#' });
            return slash > 0 ? rest[..slash] : rest;
        }
        text = text.TrimEnd('/');
        return text;
    }

    /// <summary>把 Modrinth 整合包链接/slug 关联到实例，返回项目名；失败返回 null。</summary>
    public async Task<string?> LinkPackAsync(Instance instance, string? urlOrSlug, CancellationToken ct = default)
    {
        var slug = ExtractModrinthSlug(urlOrSlug);
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var project = await Modrinth.GetProjectAsync(slug, ct).ConfigureAwait(false);
        if (project == null) return null;

        instance.PackProjectId = project.ProjectId;
        if (string.IsNullOrWhiteSpace(instance.PackVersionNumber))
            instance.PackVersionNumber = instance.Name;
        Config.SaveInstances();
        SaveInstanceFile(instance);
        return project.Title;
    }

    /// <summary>检查关联的整合包是否有新版本；有则返回最新版本号。</summary>
    public async Task<string?> CheckPackUpdateAsync(Instance instance, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instance.PackProjectId)) return null;
        try
        {
            var versions = await Modrinth.GetVersionsAsync(instance.PackProjectId!, null, null, ct)
                .ConfigureAwait(false);
            var latest = versions.OrderByDescending(v => v.DatePublished).FirstOrDefault();
            if (latest == null) return null;
            if (!string.IsNullOrWhiteSpace(instance.PackVersionId) &&
                string.Equals(latest.Id, instance.PackVersionId, StringComparison.OrdinalIgnoreCase))
                return null;
            return latest.VersionNumber;
        }
        catch
        {
            return null;
        }
    }

    // ---------------- 启动 ----------------

    public async Task<LaunchResult> LaunchAsync(Instance instance, Account account,
        IProgress<DownloadProgressInfo>? progress = null, Action<string>? log = null,
        Action<string>? gameLog = null, Action<int>? exited = null, string? serverAddress = null,
        Action<CrashReport>? onCrash = null, Action<string>? stage = null, CancellationToken ct = default)
    {
        // 首次启动要下载游戏文件，先确认磁盘还有空间
        DiskSpace.Ensure(Paths.Root, 1L * 1024 * 1024 * 1024, "启动游戏");

        account = await EnsureFreshAccountAsync(account, ct).ConfigureAwait(false);

        var options = new LaunchOptions
        {
            MemoryMb = instance.MemoryMb ?? Config.Settings.MaxMemoryMb,
            MinMemoryMb = Config.Settings.MinMemoryMb,
            ExtraJvmArgs = !string.IsNullOrWhiteSpace(instance.ExtraJvmArgs) ? instance.ExtraJvmArgs : Config.Settings.ExtraJvmArgs,
            Width = Config.Settings.LaunchWidth > 0 ? Config.Settings.LaunchWidth : null,
            Height = Config.Settings.LaunchHeight > 0 ? Config.Settings.LaunchHeight : null,
            ServerAddress = serverAddress
        };

        if (Config.Settings.LaunchFullscreen)
            ApplyFullscreen(Paths.InstanceGameDir(instance.Id), true);

        var startedAt = DateTime.Now;
        var callbacks = new LaunchCallbacks
        {
            Progress = progress,
            Log = gameLog ?? log,
            Stage = stage,
            Exited = code =>
            {
                try
                {
                    var seconds = (long)(DateTime.Now - startedAt).TotalSeconds;
                    if (seconds > 0)
                    {
                        instance.TotalPlaySeconds += seconds;
                        Config.SaveInstances();
                    }
                }
                catch (Exception ex) { Diagnostics.Warn("记录游玩时长失败", ex); }

                // 非正常退出：读日志尾部做一次归类，把结论交给界面
                try
                {
                    if (code != 0 && onCrash != null)
                    {
                        var logPath = Path.Combine(Paths.Logs, instance.Id, "latest.log");
                        var report = CrashAnalyzer.Analyze(code, logPath);
                        if (report != null)
                        {
                            report.InstanceId = instance.Id;
                            report.InstanceName = instance.Name;
                            onCrash(report);
                        }
                    }
                }
                catch (Exception ex) { Diagnostics.Error("崩溃诊断失败", ex); }

                exited?.Invoke(code);
            }
        };
        var result = await Launcher.LaunchAsync(instance, account, options, callbacks, null, ct).ConfigureAwait(false);

        if (result.Success)
        {
            instance.LastPlayedAt = startedAt;
            Config.SaveInstances();
            Config.SaveSettings();
        }
        return result;
    }

    /// <summary>通过改写 options.txt 实现全屏启动（游戏没有 --fullscreen 参数）。</summary>
    private static void ApplyFullscreen(string gameDir, bool fullscreen)
    {
        try
        {
            Directory.CreateDirectory(gameDir);
            var path = Path.Combine(gameDir, "options.txt");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var index = lines.FindIndex(l => l.StartsWith("fullscreen:", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) lines[index] = "fullscreen:" + (fullscreen ? "true" : "false");
            else lines.Add("fullscreen:" + (fullscreen ? "true" : "false"));
            File.WriteAllLines(path, lines);
        }
        catch { }
    }
}

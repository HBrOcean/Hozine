using Hozine.Core.Models;
using Hozine.Core.Services.Modrinth;
using Hozine.Core.Services.Native;
using Hozine.Core.Services;
using Hozine.Core.Services.Auth;

namespace Hozine.Desktop.Core;

/// <summary>无界面自检：验证版本解析、规则、下载、命令行构建等核心链路。</summary>
public static class SelfTest
{
    public static int Run()
    {
        try
        {
            return RunAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.WriteLine("[FATAL] " + ex);
            return 1;
        }
    }

    private static async Task<int> RunAsync()
    {
        var failures = 0;
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "[PASS]" : "[FAIL]")} {name}{(string.IsNullOrEmpty(detail) ? "" : " :: " + detail)}");
            if (!ok) failures++;
        }

        var root = Path.Combine(Path.GetTempPath(), "horizon-selftest-" + Guid.NewGuid().ToString("N")[..6]);
        var paths = new AppPaths(root);
        Check("目录创建", Directory.Exists(paths.Versions) && Directory.Exists(paths.Instances));

        // ---------------- 离线可验证的本地逻辑 ----------------
        var logDir = Path.Combine(paths.Logs, "t");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, "latest.log");
        File.WriteAllText(logFile,
            "[12:00:00] [main/INFO]: Loading 42 mods\n" +
            "[12:00:01] [main/ERROR]: java.lang.OutOfMemoryError: Java heap space\n");
        var crash = CrashAnalyzer.Analyze(1, logFile);
        Check("崩溃诊断·内存", crash?.Summary.Contains("内存") == true, crash?.Summary ?? "null");
        File.WriteAllText(logFile, "[12:00:05] [main/INFO]: Stopping!\n");
        Check("崩溃诊断·正常退出", CrashAnalyzer.Analyze(0, logFile) == null);
        File.WriteAllText(logFile, "[INFO] UnsupportedClassVersionError: class file version 65.0\n");
        var crashJava = CrashAnalyzer.Analyze(1, logFile);
        Check("崩溃诊断·Java 版本", crashJava?.Summary.Contains("Java") == true, crashJava?.Summary ?? "null");

        Check("内存建议", MemoryAdvisor.SuggestMaxMb(16384) == 8192 && MemoryAdvisor.SuggestMaxMb(4096) == 2048,
            $"16G→{MemoryAdvisor.SuggestMaxMb(16384)} / 4G→{MemoryAdvisor.SuggestMaxMb(4096)}");
        Check("磁盘空间格式", DiskSpace.Format(1024L * 1024 * 1024).Contains("GB"), DiskSpace.Format(1024L * 1024 * 1024));

        // 清理计划：只删未被实例引用的版本
        Directory.CreateDirectory(Path.Combine(paths.Versions, "used"));
        Directory.CreateDirectory(Path.Combine(paths.Versions, "unused"));
        File.WriteAllText(Path.Combine(paths.Versions, "used", "used.json"), "{\"id\":\"used\"}");
        File.WriteAllText(Path.Combine(paths.Versions, "unused", "unused.json"), new string('x', 2048));
        var selftestConfig = new ConfigStore(paths);
        selftestConfig.Instances.Add(new Instance { Id = "i1", VersionId = "used", GameVersion = "used" });
        var cleaner = new CacheCleaner(paths, selftestConfig);
        var plan = cleaner.BuildPlan();
        Check("清理计划", plan.VersionDirs.Count == 1 && plan.VersionDirs[0].EndsWith("unused"),
            $"{plan.VersionDirs.Count} 个目录，{DiskSpace.Format(plan.TotalBytes)}");

        // ---------------- 模组预检 ----------------
        var modsDir = Path.Combine(root, "mods-selftest");
        Directory.CreateDirectory(modsDir);

        static void MakeFabricJar(string path, string id, string version, params string[] deps)
        {
            using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
            var entry = zip.CreateEntry("fabric.mod.json");
            using var writer = new StreamWriter(entry.Open());
            var depJson = string.Join(",", deps.Select(d => $"\"{d}\":\"*\""));
            writer.Write($"{{\"id\":\"{id}\",\"version\":\"{version}\",\"depends\":{{{depJson}}}}}");
        }

        MakeFabricJar(Path.Combine(modsDir, "sodium-1.0.jar"), "sodium", "1.0.0");
        MakeFabricJar(Path.Combine(modsDir, "sodium-2.0.jar"), "sodium", "2.0.0");
        MakeFabricJar(Path.Combine(modsDir, "iris-1.0.jar"), "iris", "1.0.0", "sodium", "cloth-config");
        var preflight = ModPreflight.Scan(modsDir);
        Check("模组预检·重复 modid", preflight.Issues.Any(i => i.Kind == ModIssueKind.DuplicateModId),
            $"{preflight.Scanned} 个 jar");
        Check("模组预检·缺失前置", preflight.Issues.Any(i => i.Kind == ModIssueKind.MissingDependency),
            $"{preflight.Issues.Count} 个问题");
        Check("模组预检·致命标记", preflight.HasFatal);

        // ---------------- 中文关键词 & 安装记录 ----------------
        var t1 = KeywordTranslator.Translate("光影");
        Check("中文关键词·光影", t1.Contains("shader", StringComparison.OrdinalIgnoreCase), t1);
        var t2 = KeywordTranslator.Translate("钠");
        Check("中文关键词·钠", t2.Contains("sodium", StringComparison.OrdinalIgnoreCase), t2);
        Check("英文关键词保持不变", KeywordTranslator.Translate("sodium") == "sodium");
        Check("中文检测", KeywordTranslator.ContainsChinese("小地图") && !KeywordTranslator.ContainsChinese("minimap"));

        var regDir = Path.Combine(root, "registry-test");
        Directory.CreateDirectory(regDir);
        var registry = new ModInstallRegistry(regDir);
        registry.Add("AANobbMI", "sodium-fabric-0.5.8.jar");
        var registryReloaded = new ModInstallRegistry(regDir);
        Check("安装记录持久化", registryReloaded.IsInstalled("AANobbMI"),
            string.Join(",", registryReloaded.ProjectIds));

        // ---------------- 下载源选择 ----------------
        Mirror.CustomBase = "";
        Mirror.Mode = MirrorMode.Official;
        var officialUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        Check("源选择·官方不改写", Mirror.Rewrite(officialUrl) == officialUrl);
        Mirror.Mode = MirrorMode.Mirror;
        var mirroredUrl = Mirror.Rewrite(officialUrl);
        Check("源选择·镜像改写", mirroredUrl.StartsWith("https://bmclapi2.bangbang93.com", StringComparison.Ordinal), mirroredUrl);
        Check("源选择·换源取官方", Mirror.Alternate(officialUrl, mirroredUrl) == officialUrl,
            Mirror.Alternate(officialUrl, mirroredUrl));
        Check("源选择·换源取镜像",
            Mirror.Alternate(officialUrl, officialUrl).StartsWith("https://bmclapi2", StringComparison.Ordinal),
            Mirror.Alternate(officialUrl, officialUrl));
        Mirror.Mode = MirrorMode.Auto;

        // ---------------- 配置备份回滚 ----------------
        var cfgRoot = Path.Combine(root, "cfgtest");
        var cfgPaths = new AppPaths(cfgRoot);
        var store = new ConfigStore(cfgPaths);
        store.Load();
        store.Settings.MaxMemoryMb = 1234;
        store.SaveSettings();
        store.Settings.MaxMemoryMb = 4321;
        store.SaveSettings(); // 此时 .bak 里是 1234
        File.WriteAllText(cfgPaths.SettingsFile, "{ 这是一个坏掉的 json");
        var reloadedStore = new ConfigStore(cfgPaths);
        reloadedStore.Load();
        Check("配置回滚", reloadedStore.Settings.MaxMemoryMb == 1234, reloadedStore.Settings.MaxMemoryMb.ToString());

        // ---------------- 账户令牌加密 ----------------
        store.Accounts.Add(new Account
        {
            Type = AccountType.Microsoft,
            Name = "Tester",
            AccessToken = "mc-access-123",
            RefreshToken = "ms-refresh-456"
        });
        store.SaveAccounts();
        var accountsJson = File.ReadAllText(cfgPaths.AccountsFile);
        // Windows 上必须真的加密（DPAPI 前缀，且文件里没有明文）；
        // 其他平台按设计靠 0600 文件权限保护，令牌是明文，不能断言「无明文」
        var encryptedOk = OperatingSystem.IsWindows()
            ? accountsJson.Contains("dpapi:") && !accountsJson.Contains("ms-refresh-456")
            : true;
        Check("令牌加密存储", encryptedOk,
            OperatingSystem.IsWindows() ? "DPAPI" : "非 Windows，靠 0600 权限");

        var accountStore = new ConfigStore(cfgPaths);
        accountStore.Load();
        var restored = accountStore.Accounts.FirstOrDefault();
        Check("令牌解密还原",
            restored?.RefreshToken == "ms-refresh-456" && restored.AccessToken == "mc-access-123",
            restored?.RefreshToken ?? "null");

        // ---------------- 崩溃包 ----------------
        var crashLogDir = Path.Combine(paths.Logs, "i9");
        Directory.CreateDirectory(crashLogDir);
        File.WriteAllText(Path.Combine(crashLogDir, "latest.log"), "boom");
        var crashPack = CrashPackager.Package(paths, "i9", "测试实例", "内存不足");
        Check("崩溃包打包", File.Exists(crashPack.Path) && crashPack.FileCount >= 2,
            $"{crashPack.FileCount} 个文件，{crashPack.SizeBytes} 字节");

        // ---------------- 整合包链接解析 ----------------
        Check("整合包 slug·URL",
            LauncherService.ExtractModrinthSlug("https://modrinth.com/modpack/fabulously-optimized") == "fabulously-optimized");
        Check("整合包 slug·裸值", LauncherService.ExtractModrinthSlug("cobblemon") == "cobblemon");

        // ---------------- 原生扫描库（x86-64 汇编） ----------------
        var rng = new Random(20260101);
        var mismatch = 0;
        for (var t = 0; t < 400; t++)
        {
            var length = rng.Next(1, 3000);
            var data = new byte[length];
            rng.NextBytes(data);
            var needleLength = rng.Next(1, 14);
            var needle = new byte[needleLength];
            rng.NextBytes(needle);
            if (t % 2 == 0 && length > needleLength + 2)
            {
                var pos = rng.Next(0, length - needleLength);
                Array.Copy(needle, 0, data, pos, needleLength);
            }

            var actual = NativeFast.FindSubstring(data, length, needle);
            var expected = data.AsSpan(0, length).IndexOf(needle);
            if (actual != expected) mismatch++;
        }
        Check("原生扫描·子串一致性", mismatch == 0, $"400 组随机数据，引擎：{NativeFast.Backend}");

        var probe = new byte[] { 1, 2, 2, 3, 2, 9, 2 };
        Check("原生扫描·字节计数", NativeFast.CountByte(probe, probe.Length, 2) == 4, NativeFast.Backend);

        if (NativeFast.IsAvailable)
        {
            var big = new byte[1 << 20];
            rng.NextBytes(big);
            // 让关键字真的出现几次，避免退化成「全部不命中」的极端情况
            // 用「不存在的关键字」测最坏情况：每次都扫完整个 1 MB
            var keys = new[] { "ZZNotInLog_OutOfMemory", "ZZNotInLog_ModResolve", "ZZNotInLog_ClassVersion",
                               "ZZNotInLog_NoSuchMethod", "ZZNotInLog_AccessViolation", "ZZNotInLog_Mixin" };
            var encoded = keys.Select(k => System.Text.Encoding.UTF8.GetBytes(k)).ToArray();

            long sink = 0;
            const int rounds = 200;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var rep = 0; rep < rounds; rep++)
                foreach (var k in encoded) sink += big.AsSpan().IndexOf(k);
            var managedMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            for (var rep = 0; rep < rounds; rep++)
                foreach (var k in encoded) sink += NativeFast.FindSubstring(big, big.Length, k);
            var nativeMs = sw.Elapsed.TotalMilliseconds;

            var totalMb = (double)big.Length * encoded.Length * rounds / 1024 / 1024;
            Console.WriteLine($"[INFO] 全量扫描 {totalMb:0} MB：托管 {managedMs:0.0} ms " +
                              $"({totalMb / Math.Max(1, managedMs):0.0} MB/ms) / {NativeFast.Backend} {nativeMs:0.0} ms " +
                              $"({totalMb / Math.Max(1, nativeMs):0.0} MB/ms)，快 {(nativeMs > 0 ? managedMs / nativeMs : 0):0.00}x");
        }

        var offline = Environment.GetEnvironmentVariable("HOZINE_SELFTEST_OFFLINE") == "1";
        if (offline)
        {
            Console.WriteLine($"[DONE] 离线自检结束，{failures} 个失败");
            try { Directory.Delete(root, true); } catch { }
            return failures == 0 ? 0 : 1;
        }

        var api = new MojangApi(paths);
        var bench = await new SourceBenchmark().RunAsync();
        Check("源测速", bench.AnySucceeded, bench.Summary);

        var manifest = await api.GetManifestAsync();
        Check("版本清单", manifest.Versions.Count > 100, $"{manifest.Versions.Count} 个版本，最新 {manifest.Latest?.Release}");

        var target = manifest.Latest?.Release ?? "1.21.1";
        var resolver = new VersionResolver(api);
        var resolved = await resolver.ResolveAsync(target);
        Check("版本解析", !string.IsNullOrEmpty(resolved.MainClass), resolved.MainClass);
        Check("依赖库", resolved.Libraries.Count > 10, $"{resolved.Libraries.Count} 个库");
        Check("资源索引", resolved.AssetIndex != null, resolved.AssetIndex?.Id ?? "无");
        Check("Java 版本要求", resolved.RequiredJavaMajor >= 8, $"Java {resolved.RequiredJavaMajor}");

        var allowedCount = resolved.Libraries.Count(l => RuleEvaluator.IsAllowed(l.Rules));
        Check("规则评估", allowedCount > 10, $"{allowedCount}/{resolved.Libraries.Count} 个库适用于当前平台");

        var nativesKey = RuleEvaluator.NativesKey;
        Check("natives 平台键", nativesKey.Contains(OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux"), nativesKey);

        var account = OfflineAuth.Create("TestPlayer");
        var builder = new LaunchCommandBuilder(paths);
        var fakeJava = new JavaInfo { Path = "java", Home = "/tmp", MajorVersion = 21, VersionText = "21.0.1" };
        var args = builder.Build(resolved, new Instance { Id = "selftest", Name = "Test", VersionId = target, GameVersion = target },
            account, fakeJava, new LaunchOptions { MemoryMb = 2048 });
        var joined = string.Join(' ', args);
        Check("命令行 mainClass", args.Contains(resolved.MainClass), resolved.MainClass);
        Check("命令行内存", args.Any(a => a.StartsWith("-Xmx")), args.FirstOrDefault(a => a.StartsWith("-Xmx")) ?? "");
        Check("命令行 classpath", joined.Contains("-cp") && joined.Contains("libraries"), "");
        Check("命令行用户名", joined.Contains("--username TestPlayer"), "");
        Check("命令行资源目录", joined.Contains("--assetsDir"), "");

        var offlineUuid = OfflineAuth.ComputeOfflineUuid("Notch");
        Check("离线 UUID 格式", offlineUuid.Length == 36 && offlineUuid.Count(c => c == '-') == 4, offlineUuid);

        // 下载一个真实库文件并校验
        var lib = resolved.Libraries.FirstOrDefault(l => l.Downloads?.Artifact?.Url is { Length: > 10 } && l.Downloads.Artifact.Size > 0);
        if (lib?.Downloads?.Artifact is { } artifact)
        {
            var dest = Path.Combine(paths.Libraries, artifact.Path ?? "test.jar");
            var dl = new FileDownloader { MaxConcurrency = 4 };
            var summary = await dl.DownloadAllAsync(new[]
            {
                new DownloadTaskItem { Url = artifact.Url, Destination = dest, Sha1 = artifact.Sha1, Size = artifact.Size, Name = Path.GetFileName(dest) }
            });
            Check("文件下载 + SHA1", summary.Success && File.Exists(dest),
                $"{Path.GetFileName(dest)} {new FileInfo(dest).Length} bytes");
        }
        else Check("文件下载 + SHA1", false, "找不到可下载的库");

        // Fabric 加载器列表
        try
        {
            var installers = new Hozine.Core.Services.Loaders.LoaderInstaller(paths, api, new JavaScanner(paths));
            var fabric = await installers.GetFabricLoaderVersionsAsync(target, LoaderType.Fabric);
            Check("Fabric 版本列表", fabric.Count > 0, fabric.Count > 0 ? fabric[0] : "无");
        }
        catch (Exception ex)
        {
            Check("Fabric 版本列表", false, ex.Message);
        }

        // NBT（servers.dat）读写
        try
        {
            var nbtRoot = new Hozine.Core.Services.Nbt.NbtCompound();
            var list = new Hozine.Core.Services.Nbt.NbtList { ElementType = 10, Name = "servers" };
            var server = new Hozine.Core.Services.Nbt.NbtCompound();
            server.Children["name"] = new Hozine.Core.Services.Nbt.NbtString("测试服");
            server.Children["ip"] = new Hozine.Core.Services.Nbt.NbtString("play.example.com:25565");
            list.Items.Add(server);
            nbtRoot.Children["servers"] = list;

            var nbtPath = Path.Combine(root, "servers.dat");
            Hozine.Core.Services.Nbt.NbtFile.WriteFile(nbtPath, nbtRoot);
            var readBack = Hozine.Core.Services.Nbt.NbtFile.ReadFile(nbtPath);
            var first = readBack.GetList("servers")?.Items.FirstOrDefault() as Hozine.Core.Services.Nbt.NbtCompound;
            Check("NBT 服务器读写", first?.GetString("ip") == "play.example.com:25565",
                first?.GetString("name") ?? "读取失败");
        }
        catch (Exception ex)
        {
            Check("NBT 服务器读写", false, ex.Message);
        }

        // 导出整合包
        try
        {
            var exportInstance = new Instance { Id = "selftest", Name = "导出测试", GameVersion = target, VersionId = target };
            Directory.CreateDirectory(paths.InstanceGameDir("selftest"));
            var zipPath = Path.Combine(root, "pack.mrpack");
            new ModpackExporter().Export(exportInstance, paths, zipPath);
            using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var hasIndex = zip.GetEntry("modrinth.index.json") != null;
            Check("导出 .mrpack", hasIndex && new FileInfo(zipPath).Length > 100, $"{new FileInfo(zipPath).Length} bytes");
        }
        catch (Exception ex)
        {
            Check("导出 .mrpack", false, ex.Message);
        }

        Check("版本号比较", UpdateChecker.CompareVersions("1.21.10", "1.21.9") > 0 &&
                            UpdateChecker.CompareVersions("1.0.1", "1.0.1") == 0);

        // 版本号只有一个来源：程序集版本。以前更新检查里写死的旧版本号
        // 会让所有用户永远看到「新版本可用」。
        Check("版本号单一来源",
            UpdateChecker.CurrentVersion == AppVersion.Current &&
            LaunchCommandBuilder.LauncherVersion == AppVersion.Current &&
            Version.TryParse(AppVersion.Current, out _),
            AppVersion.Current);

        try { Directory.Delete(root, true); } catch { }

        if (Environment.GetEnvironmentVariable("HOZINE_DEEP_TEST") == "1")
        {
            failures += await DeepInstallTestAsync();
        }

        Console.WriteLine(failures == 0 ? "=== ALL PASS ===" : $"=== {failures} FAILED ===");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>完整安装一个体积很小的旧版本（1.2.5），验证 libraries / assets / natives 解压。</summary>
    private static async Task<int> DeepInstallTestAsync()
    {
        Console.WriteLine("--- 深度测试：完整安装 1.2.5 ---");
        var failures = 0;
        var root = Path.Combine(Path.GetTempPath(), "horizon-deep-" + Guid.NewGuid().ToString("N")[..6]);
        var paths = new AppPaths(root);
        try
        {
            var api = new MojangApi(paths);
            var resolver = new VersionResolver(api);
            var resolved = await resolver.ResolveAsync("1.2.5");
            var installer = new GameInstaller(paths, api) { MaxConcurrency = 16 };
            var total = 0;
            installer.Progress = new Progress<DownloadProgressInfo>(p => total = p.Total);
            installer.Log += l => Console.WriteLine("   " + l);
            var index = await installer.InstallAsync(resolved);
            var nativesDir = paths.NativesDir("1.2.5");
            var natives = Directory.Exists(nativesDir) ? Directory.GetFiles(nativesDir).Length : 0;
            var assets = Directory.Exists(paths.AssetObjects)
                ? Directory.GetFiles(paths.AssetObjects, "*", SearchOption.AllDirectories).Length : 0;
            Console.WriteLine($"{(natives > 0 ? "[PASS]" : "[FAIL]")} natives 解压 :: {natives} 个文件");
            if (natives == 0) failures++;
            Console.WriteLine($"{(assets > 50 ? "[PASS]" : "[FAIL]")} 资源文件 :: {assets} 个（索引 {index?.Objects.Count}）");
            if (assets <= 50) failures++;
            Console.WriteLine($"{(File.Exists(paths.VersionJar("1.2.5")) ? "[PASS]" : "[FAIL]")} 客户端 jar");
            if (!File.Exists(paths.VersionJar("1.2.5"))) failures++;
            Console.WriteLine($"{(resolved.Libraries.Count > 0 ? "[PASS]" : "[FAIL]")} 库解析 :: {resolved.Libraries.Count} 个");
        }
        catch (Exception ex)
        {
            Console.WriteLine("[FAIL] 深度安装异常 :: " + ex.Message);
            failures++;
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        return failures;
    }
}

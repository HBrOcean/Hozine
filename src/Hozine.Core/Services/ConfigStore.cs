using System.Text.Encodings.Web;
using System.Text.Json;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

/// <summary>settings / accounts / instances 三个 json 的读写（原子写入）。</summary>
public sealed class ConfigStore
{
    private readonly AppPaths _paths;
    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };
    /// <summary>界面线程（关窗口时保存）和线程池（游戏退出时记录时长）可能同时写同一个文件。</summary>
    private static readonly object WriteGate = new();

    public AppSettings Settings { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();
    public List<Instance> Instances { get; private set; } = new();

    public ConfigStore(AppPaths paths)
    {
        _paths = paths;
        Diagnostics.Init(paths.Logs);
    }

    public void Load()
    {
        Settings = Read<AppSettings>(_paths.SettingsFile) ?? new AppSettings();
        Accounts = Read<AccountStore>(_paths.AccountsFile)?.Accounts ?? new List<Account>();
        Instances = Read<List<Instance>>(_paths.InstancesFile) ?? new List<Instance>();
        Mirror.Enabled = Settings.UseMirror;
    }

    public void SaveSettings() => Write(_paths.SettingsFile, Settings);
    public void SaveAccounts()
    {
        lock (WriteGate)
        {
            Write(_paths.AccountsFile, new AccountStore { Accounts = Accounts });
            // 令牌虽然是加密存的，Unix 上仍然把权限收紧到本人可读
            if (!OperatingSystem.IsWindows())
            {
                try { File.SetUnixFileMode(_paths.AccountsFile, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
                catch (Exception ex) { Diagnostics.Warn("accounts.json 权限设置失败", ex); }
            }
        }
    }

    public void SaveInstances() => Write(_paths.InstancesFile, Instances);

    public Account? GetAccount(string? id) =>
        string.IsNullOrEmpty(id) ? null : Accounts.FirstOrDefault(a => a.Id == id);

    public Instance? GetInstance(string? id) =>
        string.IsNullOrEmpty(id) ? null : Instances.FirstOrDefault(i => i.Id == id);

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            // 空文件或半截 JSON 都不要直接覆盖，先试备份
            if (!string.IsNullOrWhiteSpace(text))
                return JsonSerializer.Deserialize<T>(text, ReadOpts);
        }
        catch (Exception ex)
        {
            Diagnostics.Warn($"读取 {Path.GetFileName(path)} 失败，尝试回滚备份", ex);
        }

        // 主文件读不出来（手动编辑出错 / 写入中断）时回滚到 .bak
        try
        {
            var backup = path + ".bak";
            if (File.Exists(backup))
            {
                var text = File.ReadAllText(backup);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var restored = JsonSerializer.Deserialize<T>(text, ReadOpts);
                    Diagnostics.Info($"{Path.GetFileName(path)} 已从备份恢复");
                    return restored;
                }
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Error($"备份 {Path.GetFileName(path)}.bak 也无法读取", ex);
        }
        return null;
    }

    private static void Write<T>(string path, T value)
    {
        lock (WriteGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var json = JsonSerializer.Serialize(value, WriteOpts);
                // 覆盖前留一份备份，配置写坏时可以回滚
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 2)
                        File.Copy(path, path + ".bak", true);
                }
                catch { }
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, true);
            }
            catch (Exception ex)
            {
                // 配置写入失败不应崩溃界面，但必须留下证据
                Diagnostics.Error($"写入 {Path.GetFileName(path)} 失败", ex);
            }
        }
    }
}

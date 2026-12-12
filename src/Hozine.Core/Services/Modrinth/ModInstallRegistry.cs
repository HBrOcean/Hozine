using System.Text;
using System.Text.Json;

namespace Hozine.Core.Services.Modrinth;

/// <summary>
/// 记录「某个实例装过哪些 Modrinth 项目」，用于在搜索结果里标出「已安装」。
/// 写在实例目录下的 .hzn-installed.json，不影响游戏读取 mods 目录。
/// </summary>
public sealed class ModInstallRegistry
{
    private sealed class Payload
    {
        public Dictionary<string, List<string>> Projects { get; set; } = new();
    }

    private readonly string _file;
    private readonly object _gate = new();
    private Dictionary<string, List<string>> _projects = new(StringComparer.OrdinalIgnoreCase);

    public ModInstallRegistry(string instanceDir)
    {
        _file = Path.Combine(instanceDir, ".hzn-installed.json");
        Load();
    }

    public IReadOnlyCollection<string> ProjectIds
    {
        get { lock (_gate) return _projects.Keys.ToList(); }
    }

    public bool IsInstalled(string projectId)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return false;
        lock (_gate) return _projects.ContainsKey(projectId);
    }

    public void Add(string projectId, string fileName)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return;
        lock (_gate)
        {
            if (!_projects.TryGetValue(projectId, out var files))
            {
                files = new List<string>();
                _projects[projectId] = files;
            }
            if (!files.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                files.Add(fileName);
            Save();
        }
    }

    public void Remove(string projectId)
    {
        lock (_gate)
        {
            if (_projects.Remove(projectId)) Save();
        }
    }

    public void Reload() => Load();

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var payload = JsonSerializer.Deserialize<Payload>(File.ReadAllText(_file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (payload?.Projects != null)
                _projects = new Dictionary<string, List<string>>(payload.Projects, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(new Payload { Projects = _projects },
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_file, json, new UTF8Encoding(false));
        }
        catch { }
    }
}

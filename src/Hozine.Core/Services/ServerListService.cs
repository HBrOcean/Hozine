using Hozine.Core.Services.Nbt;

namespace Hozine.Core.Services;

public sealed class ServerEntry
{
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public string? IconBase64 { get; set; }
    public bool AcceptTextures { get; set; }
}

/// <summary>读写实例目录下的 servers.dat（gzip NBT）。</summary>
public sealed class ServerListService
{
    public string FilePath(string gameDir) => Path.Combine(gameDir, "servers.dat");

    public List<ServerEntry> Load(string gameDir)
    {
        var result = new List<ServerEntry>();
        var path = FilePath(gameDir);
        if (!File.Exists(path)) return result;

        try
        {
            var root = NbtFile.ReadFile(path);
            var list = root.GetList("servers");
            if (list == null) return result;
            foreach (var item in list.Items)
            {
                if (item is not NbtCompound compound) continue;
                result.Add(new ServerEntry
                {
                    Name = compound.GetString("name"),
                    Ip = compound.GetString("ip"),
                    IconBase64 = compound["icon"] is NbtString icon ? icon.Value : null,
                    AcceptTextures = compound["acceptTextures"] is NbtByte b && b.Value != 0
                });
            }
        }
        catch
        {
            // 文件损坏时返回空列表，下次保存会覆盖
        }
        return result;
    }

    public void Save(string gameDir, IEnumerable<ServerEntry> servers)
    {
        var root = new NbtCompound();
        var list = new NbtList { ElementType = 10, Name = "servers" };
        foreach (var server in servers)
        {
            var compound = new NbtCompound();
            compound.Children["name"] = new NbtString(server.Name);
            compound.Children["ip"] = new NbtString(server.Ip);
            if (!string.IsNullOrEmpty(server.IconBase64))
                compound.Children["icon"] = new NbtString(server.IconBase64!);
            compound.Children["acceptTextures"] = new NbtByte((sbyte)(server.AcceptTextures ? 1 : 0));
            list.Items.Add(compound);
        }
        root.Children["servers"] = list;

        Directory.CreateDirectory(gameDir);
        NbtFile.WriteFile(FilePath(gameDir), root);
    }
}

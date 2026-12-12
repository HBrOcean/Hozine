using System.Security.Cryptography;
using System.Text;
using Hozine.Core.Models;

namespace Hozine.Core.Services.Auth;

public static class OfflineAuth
{
    /// <summary>按 Minecraft 离线 UUID 规则生成（MD5("OfflinePlayer:"+name)，Java 大端表示）。</summary>
    public static string ComputeOfflineUuid(string name)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x30);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(bytes).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public static Account Create(string name)
    {
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("用户名不能为空");
        if (name.Length > 16) throw new ArgumentException("用户名最长 16 个字符");
        return new Account
        {
            Type = AccountType.Offline,
            Name = name,
            Uuid = ComputeOfflineUuid(name),
            AccessToken = "0"
        };
    }
}

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hozine.Core.Services;

/// <summary>
/// 账户令牌的静态保护。Windows 用 DPAPI（CryptProtectData，密钥绑定当前用户）
/// 加密后写入 accounts.json；其他平台交给文件权限（0600）保护。
/// 旧版本留下的明文令牌会在下次保存时自动迁移成密文。
/// </summary>
public static class TokenProtector
{
    private const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;

    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return plain;
        if (plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;
        if (!OperatingSystem.IsWindows()) return plain;

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            var encrypted = Dpapi(bytes, protect: true);
            return encrypted == null ? plain : Prefix + Convert.ToBase64String(encrypted);
        }
        catch (Exception ex)
        {
            Diagnostics.Warn("令牌加密失败，将按原样保存", ex);
            return plain;
        }
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return stored;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;

        if (!OperatingSystem.IsWindows())
        {
            Diagnostics.Warn("令牌是 Windows DPAPI 密文，当前平台无法解密，需要重新登录");
            return null;
        }

        try
        {
            var encrypted = Convert.FromBase64String(stored[Prefix.Length..]);
            var plain = Dpapi(encrypted, protect: false);
            if (plain == null)
            {
                Diagnostics.Warn("令牌解密失败（换了 Windows 账户或机器？），需要重新登录");
                return null;
            }
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            Diagnostics.Error("令牌解密异常，需要重新登录", ex);
            return null;
        }
    }

    private static byte[]? Dpapi(byte[] data, bool protect)
    {
        var input = new DataBlob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        try
        {
            Marshal.Copy(data, 0, input.Data, data.Length);
            DataBlob output;
            var ok = protect
                ? CryptProtectData(ref input, "Hozine", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output);
            if (!ok || output.Data == IntPtr.Zero) return null;

            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description,
        IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description,
        IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr handle);
}

/// <summary>把字符串字段在 JSON 读写时自动加解密，模型代码保持原样。</summary>
public sealed class ProtectedStringConverter : JsonConverter<string>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.Null ? null : TokenProtector.Unprotect(reader.GetString());

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(TokenProtector.Protect(value) ?? value);
    }
}

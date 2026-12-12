using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>下载微软账户皮肤并裁出头部（8×8 区域），用于账户头像。</summary>
public static class SkinService
{
    private static readonly Dictionary<string, IImage> Cache = new();
    private static readonly SemaphoreSlim Gate = new(2);

    public static async Task<IImage?> GetHeadAsync(AppPaths paths, Account account, CancellationToken ct = default)
    {
        if (account.Type != AccountType.Microsoft || string.IsNullOrWhiteSpace(account.SkinUrl)) return null;
        var key = account.Uuid + "|" + account.SkinUrl;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var hit)) return hit;
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var hit)) return hit;
            }

            var dir = Path.Combine(paths.Cache, "skins");
            Directory.CreateDirectory(dir);
            var safeName = string.Join("_", account.Uuid.Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrEmpty(safeName)) safeName = "skin";
            var file = Path.Combine(dir, safeName + ".png");

            if (!File.Exists(file))
            {
                var bytes = await Http.GetBytesAsync(account.SkinUrl, ct: ct).ConfigureAwait(false);
                await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
            }

            var full = new Bitmap(file);
            var head = new CroppedBitmap(full, new PixelRect(8, 8, 8, 8));
            lock (Cache) Cache[key] = head;
            return head;
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}

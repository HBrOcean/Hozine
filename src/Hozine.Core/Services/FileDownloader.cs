using System.Diagnostics;
using System.Security.Cryptography;
using Hozine.Core.Models;

namespace Hozine.Core.Services;

public sealed class DownloadTaskItem
{
    public required string Url { get; init; }
    public required string Destination { get; init; }
    public string? Sha1 { get; init; }
    public long Size { get; init; }
    public string Name { get; init; } = "";

    public static DownloadTaskItem From(DownloadInfo info, string dest, string? name = null) => new()
    {
        Url = info.Url, Destination = dest, Sha1 = info.Sha1, Size = info.Size,
        Name = name ?? Path.GetFileName(dest)
    };
}

public sealed class DownloadProgressInfo
{
    public int Total { get; set; }
    public int Finished { get; set; }
    public int Failed { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public string? Current { get; set; }
    public double Percent => Total <= 0 ? 0 : Math.Clamp((double)Finished / Total, 0, 1);
    public string SpeedText { get; set; } = "";
    /// <summary>瞬时速度（字节/秒），用于速度曲线。</summary>
    public double SpeedBps { get; set; }
}

public sealed class DownloadSummary
{
    public int Total { get; init; }
    public int Downloaded { get; init; }
    public int Skipped { get; init; }
    public List<DownloadTaskItem> Failed { get; } = new();
    public bool Success => Failed.Count == 0;
}

/// <summary>并发文件下载器：本地已存在且大小一致的文件直接跳过，下载后校验 SHA1。</summary>
public sealed class FileDownloader
{
    public int MaxConcurrency { get; set; } = 16;

    /// <summary>单个文件下载的限速（字节/秒），0 表示不限速。</summary>
    public long MaxBytesPerSecond { get; set; }

    /// <summary>为 true 时对已存在的文件也重算 SHA1，能发现损坏但仍保持原大小的文件。</summary>
    public bool VerifySha1 { get; set; }

    /// <summary>进度回调（可能在工作线程调用）。</summary>
    public event Action<DownloadProgressInfo>? Progress;

    public async Task<DownloadSummary> DownloadAllAsync(IEnumerable<DownloadTaskItem> source, CancellationToken ct = default)
    {
        var tasks = source
            .GroupBy(t => t.Destination, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        // 首次安装要检查上千个资源文件，逐个 await 会把启动前的准备时间拉得很长；
        // 这里用有限并发并行检查（顺序仍然保留，进度和去重逻辑不受影响）。
        var upToDate = new bool[tasks.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, tasks.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(MaxConcurrency, 1, 8),
                CancellationToken = ct
            },
            async (index, token) =>
                upToDate[index] = await IsUpToDateAsync(tasks[index], VerifySha1, token).ConfigureAwait(false)
        ).ConfigureAwait(false);

        var skipped = 0;
        var pending = new List<DownloadTaskItem>(tasks.Count);
        for (var i = 0; i < tasks.Count; i++)
        {
            if (upToDate[i]) skipped++;
            else pending.Add(tasks[i]);
        }

        var total = tasks.Count;
        var finished = skipped;
        var failed = 0;
        long bytesDone = 0;
        var bytesTotal = pending.Where(t => !string.IsNullOrEmpty(t.Sha1)).Sum(t => Math.Max(0, t.Size));
        var state = new DownloadProgressInfo { Total = total, Finished = finished, BytesTotal = bytesTotal };
        var sw = Stopwatch.StartNew();
        long lastBytes = 0;
        double lastTick = 0;
        var reportLock = new object();

        void Report(string? current = null)
        {
            lock (reportLock)
            {
                var elapsed = sw.Elapsed.TotalSeconds;
                if (elapsed - lastTick < 0.2 && finished != total) return;
                var speed = (bytesDone - lastBytes) / Math.Max(0.001, elapsed - lastTick);
                lastTick = elapsed;
                lastBytes = bytesDone;
                state.Finished = finished;
                state.Failed = failed;
                state.BytesDone = bytesDone;
                state.Current = current;
                state.SpeedText = FormatSpeed(speed);
                state.SpeedBps = speed;
                Progress?.Invoke(state);
            }
        }

        Report();
        using var gate = new SemaphoreSlim(Math.Max(1, MaxConcurrency));
        var failures = new List<DownloadTaskItem>();
        var failLock = new object();

        var workers = pending.Select(async task =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                await DownloadOneAsync(task, ct).ConfigureAwait(false);
                Interlocked.Add(ref bytesDone, Math.Max(0, task.Size));
                Interlocked.Increment(ref finished);
                Report(task.Name);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                Interlocked.Increment(ref failed);
                Interlocked.Increment(ref finished);
                lock (failLock) failures.Add(task);
                Report(task.Name);
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 用户取消：已下载的部分留在磁盘上供下次续传，但不能把它当成「下载成功」，
            // 否则上层会拿着缺文件的目录继续启动游戏。
            throw;
        }

        state.Finished = total;
        state.Failed = failed;
        Progress?.Invoke(state);

        var summary = new DownloadSummary { Total = total, Downloaded = pending.Count - failures.Count, Skipped = skipped };
        summary.Failed.AddRange(failures);
        return summary;
    }

    public async Task DownloadOneAsync(DownloadTaskItem task, CancellationToken ct = default)
    {
        var dest = task.Destination;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";
        Exception? last = null;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // 第一次用当前选定的源，重试时换到另一个源（很多失败是某个源对这类资源不可用）
                var primary = Mirror.Rewrite(task.Url);
                var url = attempt == 0 ? primary : Mirror.Alternate(task.Url, primary);

                long existing = 0;
                try { if (File.Exists(tmp)) existing = new FileInfo(tmp).Length; } catch { }
                var wantResume = existing > 0 && (task.Size <= 0 || existing < task.Size);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (wantResume)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);

                using var resp = await Http.Client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {url}");

                // 只有服务端真的返回 206 才追加，否则从头写
                var append = wantResume && resp.StatusCode == System.Net.HttpStatusCode.PartialContent;

                await using (var fs = new FileStream(tmp, append ? FileMode.Append : FileMode.Create,
                                 FileAccess.Write, FileShare.None, 1 << 16, true))
                await using (var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                {
                    if (MaxBytesPerSecond <= 0)
                    {
                        await stream.CopyToAsync(fs, 1 << 16, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        var buffer = new byte[1 << 16];
                        var clock = Stopwatch.StartNew();
                        long received = 0;
                        int read;
                        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)
                                   .ConfigureAwait(false)) > 0)
                        {
                            await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                            received += read;
                            var budgetMs = received * 1000.0 / MaxBytesPerSecond;
                            var behindMs = budgetMs - clock.Elapsed.TotalMilliseconds;
                            if (behindMs > 5)
                                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(250, behindMs)), ct)
                                    .ConfigureAwait(false);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(task.Sha1))
                {
                    var actual = await ComputeSha1Async(tmp, ct).ConfigureAwait(false);
                    if (!actual.Equals(task.Sha1, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"SHA1 校验失败: {task.Name}");
                }

                File.Move(tmp, dest, true);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex;
                // 校验失败说明 .part 内容不可信；网络中断则保留，供下次续传
                if (ex is InvalidDataException) TryDelete(tmp);
                if (attempt < 2) await Task.Delay(300 * (attempt + 1), ct).ConfigureAwait(false);
            }
        }
        throw last ?? new IOException($"下载失败: {task.Url}");
    }

    public static bool IsUpToDate(DownloadTaskItem t) => IsUpToDateAsync(t, false).GetAwaiter().GetResult();

    /// <summary>
    /// 并行统计还有多少个文件需要下载。只在状态栏显示「要下几个」用，
    /// 就绪检查本身在 <see cref="DownloadAllAsync"/> 里还会做一次（那边带进度与去重）。
    /// </summary>
    public static async Task<int> CountOutdatedAsync(IReadOnlyList<DownloadTaskItem> tasks, bool verifySha1,
        int maxConcurrency, CancellationToken ct = default)
    {
        var outdated = 0;
        await Parallel.ForEachAsync(tasks,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(maxConcurrency, 1, 8),
                CancellationToken = ct
            },
            async (task, token) =>
            {
                if (!await IsUpToDateAsync(task, verifySha1, token).ConfigureAwait(false))
                    Interlocked.Increment(ref outdated);
            }).ConfigureAwait(false);
        return outdated;
    }

    /// <summary>verifySha1 = true 时即使大小一致也会重新计算哈希（慢，但能发现损坏文件）。</summary>
    public static async Task<bool> IsUpToDateAsync(DownloadTaskItem t, bool verifySha1, CancellationToken ct = default)
    {
        try
        {
            var fi = new FileInfo(t.Destination);
            if (!fi.Exists) return false;
            if (t.Size > 0 && fi.Length == t.Size)
            {
                if (!verifySha1 || string.IsNullOrEmpty(t.Sha1)) return true;
                var actual = await ComputeSha1Async(t.Destination, ct).ConfigureAwait(false);
                return actual.Equals(t.Sha1, StringComparison.OrdinalIgnoreCase);
            }
            // 大小未知时，存在且非空即视为可用
            return t.Size <= 0 && fi.Length > 0;
        }
        catch { return false; }
    }

    public static async Task<string> ComputeSha1Async(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        var hash = await SHA1.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>可执行内容（更新包、JDK 安装包）用 SHA-256 校验。</summary>
    public static async Task<string> ComputeSha256Async(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "";
        string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
        var v = bytesPerSecond;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {units[i]}";
    }
}

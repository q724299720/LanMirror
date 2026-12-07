namespace LanMirror;

public enum SaveQueueStatus
{
    Queued,
    Resolving,
    Downloading,
    Done,
    Skipped,
    Failed,
    Canceled
}

public sealed record SaveQueueItemSnapshot(
    string Id,
    string ShareText,
    string NormalizedUrl,
    string MediaId,
    string Kind,
    string Title,
    SaveQueueStatus Status,
    int ProgressPercent,
    string StatusText,
    string[] Files,
    string Error,
    int Attempts,
    DateTimeOffset EnqueuedAt);

public sealed record QueueSummary(
    int Active,
    int Queued,
    int Completed,
    int Skipped,
    int Failed,
    int CurrentPercent,
    string CurrentText,
    string LastSavedFile,
    string LastSavedDir);

public sealed class DouyinSaveQueue : IDisposable
{
    private sealed class Entry
    {
        public required string Id { get; init; }
        public required string ShareText { get; init; }
        public required string NormalizedUrl { get; init; }
        public string MediaId { get; set; } = "";
        public string Kind { get; set; } = "unknown";
        public string Title { get; set; } = "";
        public SaveQueueStatus Status { get; set; } = SaveQueueStatus.Queued;
        public int ProgressPercent { get; set; }
        public string StatusText { get; set; } = "排队中…";
        public string[] Files { get; set; } = [];
        public string Error { get; set; } = "";
        public int Attempts { get; set; }
        public DateTimeOffset EnqueuedAt { get; init; } = DateTimeOffset.UtcNow;
        public CancellationTokenSource? Cts { get; set; }
    }

    private readonly object gate = new();
    private readonly List<Entry> items = [];
    private readonly SemaphoreSlim concurrency;
    private readonly Func<string, CancellationToken, Task<ContentInspection>> resolveAsync;
    private readonly Func<DouyinMedia, string, IProgress<string>, Action<int>, CancellationToken, Task<string[]>> downloadAsync;
    private readonly Func<string, SaveRecord?> findExisting;
    private readonly Func<bool> shouldSkipDuplicates;
    private readonly Action<SaveRecord> recordSaved;
    private readonly Action<string>? onLiveLink;
    private string lastSavedFile = "";
    private string lastSavedDir = "";
    private int totalCompleted;
    private int totalSkipped;
    private bool disposed;

    public event Action? Changed;

    public DouyinSaveQueue(
        Func<string, CancellationToken, Task<ContentInspection>> resolveAsync,
        Func<DouyinMedia, string, IProgress<string>, Action<int>, CancellationToken, Task<string[]>> downloadAsync,
        Func<string, SaveRecord?> findExisting,
        Func<bool> shouldSkipDuplicates,
        Action<SaveRecord> recordSaved,
        Action<string>? onLiveLink = null,
        int maxConcurrency = 2)
    {
        this.resolveAsync = resolveAsync;
        this.downloadAsync = downloadAsync;
        this.findExisting = findExisting;
        this.shouldSkipDuplicates = shouldSkipDuplicates;
        this.recordSaved = recordSaved;
        this.onLiveLink = onLiveLink;
        concurrency = new SemaphoreSlim(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
    }

    public (bool Enqueued, string Message) Enqueue(string shareText)
    {
        var uri = DouyinDownload.ShareUri(shareText);
        var normalized = uri.AbsoluteUri;
        Entry entry;
        lock (gate)
        {
            if (disposed) return (false, "队列已关闭");
            var existing = items.FirstOrDefault(e =>
                string.Equals(e.NormalizedUrl, normalized, StringComparison.OrdinalIgnoreCase) &&
                (e.Status is SaveQueueStatus.Queued or SaveQueueStatus.Resolving or SaveQueueStatus.Downloading ||
                 (shouldSkipDuplicates() && e.Status is SaveQueueStatus.Done or SaveQueueStatus.Skipped)));
            if (existing is not null)
            {
                if (existing.Status is SaveQueueStatus.Done or SaveQueueStatus.Skipped)
                {
                    totalSkipped++;
                    NotifyChanged();
                    return (false, "该作品已在本次会话保存，已自动跳过。");
                }
                return (false, "该作品已在后台下载队列中。");
            }
            entry = new Entry
            {
                Id = Guid.NewGuid().ToString("N")[..10],
                ShareText = shareText.Trim(),
                NormalizedUrl = normalized,
                Title = ShortLabel(shareText, normalized)
            };
            items.Insert(0, entry);
            if (items.Count > 200)
            {
                var removeIdx = items.FindLastIndex(e => e.Status is SaveQueueStatus.Done or SaveQueueStatus.Skipped or SaveQueueStatus.Canceled);
                if (removeIdx >= 0) items.RemoveAt(removeIdx);
            }
        }
        NotifyChanged();
        _ = ProcessEntryAsync(entry);
        return (true, "已加入后台下载队列");
    }

    public int RetryFailed()
    {
        List<Entry> toRetry;
        lock (gate)
        {
            if (disposed) return 0;
            toRetry = items.Where(e => e.Status == SaveQueueStatus.Failed).ToList();
            foreach (var e in toRetry)
            {
                e.Status = SaveQueueStatus.Queued;
                e.ProgressPercent = 0;
                e.Error = "";
                e.StatusText = "重新排队中…";
            }
        }
        if (toRetry.Count > 0) NotifyChanged();
        foreach (var e in toRetry) _ = ProcessEntryAsync(e);
        return toRetry.Count;
    }

    public bool RetryItem(string id)
    {
        Entry? entry;
        lock (gate)
        {
            if (disposed) return false;
            entry = items.FirstOrDefault(e => e.Id == id && e.Status is SaveQueueStatus.Failed or SaveQueueStatus.Canceled);
            if (entry is null) return false;
            entry.Status = SaveQueueStatus.Queued;
            entry.ProgressPercent = 0;
            entry.Error = "";
            entry.StatusText = "重新排队中…";
        }
        NotifyChanged();
        _ = ProcessEntryAsync(entry);
        return true;
    }

    public bool CancelItem(string id)
    {
        CancellationTokenSource? cts = null;
        lock (gate)
        {
            var entry = items.FirstOrDefault(e => e.Id == id);
            if (entry is null || entry.Status is not (SaveQueueStatus.Queued or SaveQueueStatus.Resolving or SaveQueueStatus.Downloading))
                return false;
            entry.Status = SaveQueueStatus.Canceled;
            entry.StatusText = "已取消";
            cts = entry.Cts;
        }
        try { cts?.Cancel(); } catch { }
        NotifyChanged();
        return true;
    }

    public void CancelAllPending()
    {
        List<CancellationTokenSource> toCancel = [];
        lock (gate)
        {
            foreach (var entry in items)
            {
                if (entry.Status is SaveQueueStatus.Queued or SaveQueueStatus.Resolving or SaveQueueStatus.Downloading)
                {
                    entry.Status = SaveQueueStatus.Canceled;
                    entry.StatusText = "已取消";
                    if (entry.Cts is not null) toCancel.Add(entry.Cts);
                }
            }
        }
        foreach (var cts in toCancel)
        {
            try { cts.Cancel(); } catch { }
        }
        NotifyChanged();
    }

    public void ClearFinished()
    {
        lock (gate)
            items.RemoveAll(e => e.Status is SaveQueueStatus.Done or SaveQueueStatus.Skipped or SaveQueueStatus.Canceled);
        NotifyChanged();
    }

    public SaveQueueItemSnapshot[] Snapshot()
    {
        lock (gate)
        {
            return items.Select(e => new SaveQueueItemSnapshot(
                e.Id, e.ShareText, e.NormalizedUrl, e.MediaId, e.Kind, e.Title,
                e.Status, e.ProgressPercent, e.StatusText, e.Files, e.Error, e.Attempts, e.EnqueuedAt)).ToArray();
        }
    }

    public QueueSummary Summary()
    {
        lock (gate)
        {
            var active = 0;
            var queued = 0;
            var failed = 0;
            Entry? current = null;
            foreach (var e in items)
            {
                if (e.Status is SaveQueueStatus.Resolving or SaveQueueStatus.Downloading)
                {
                    active++;
                    current ??= e;
                }
                else if (e.Status == SaveQueueStatus.Queued) queued++;
                else if (e.Status == SaveQueueStatus.Failed) failed++;
            }
            return new QueueSummary(
                active,
                queued,
                totalCompleted,
                totalSkipped,
                failed,
                current?.ProgressPercent ?? 0,
                current?.StatusText ?? "",
                lastSavedFile,
                lastSavedDir);
        }
    }

    private async Task ProcessEntryAsync(Entry entry)
    {
        using var cts = new CancellationTokenSource();
        lock (gate)
        {
            if (disposed || entry.Status == SaveQueueStatus.Canceled) return;
            entry.Cts = cts;
        }
        var acquired = false;
        try
        {
            await concurrency.WaitAsync(cts.Token).ConfigureAwait(false);
            acquired = true;
            const int maxAttempts = 3;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cts.Token.ThrowIfCancellationRequested();
                UpdateEntry(entry, e =>
                {
                    e.Attempts = attempt;
                    e.Status = SaveQueueStatus.Resolving;
                    e.ProgressPercent = 8;
                    e.StatusText = attempt == 1 ? "后台解析链接…" : $"第 {attempt} 次重试解析…";
                    e.Error = "";
                });

                try
                {
                    var resolved = await resolveAsync(entry.ShareText, cts.Token).ConfigureAwait(false);
                    var media = resolved.Media;
                    if (media is null)
                    {
                        var err = string.IsNullOrWhiteSpace(resolved.ParseError) ? "未解析出媒体地址" : resolved.ParseError;
                        throw new IOException(err);
                    }
                    if (media.Kind == "live")
                    {
                        UpdateEntry(entry, e =>
                        {
                            e.Kind = "live";
                            e.MediaId = media.Id;
                            e.Title = string.IsNullOrWhiteSpace(media.Title) ? e.Title : media.Title;
                            e.Status = SaveQueueStatus.Skipped;
                            e.ProgressPercent = 100;
                            e.StatusText = "直播间请通过投屏录制保存";
                        });
                        onLiveLink?.Invoke(entry.ShareText);
                        return;
                    }
                    if (shouldSkipDuplicates() && findExisting(media.Id) is { } existing)
                    {
                        var existingFile = existing.Files.FirstOrDefault() ?? "";
                        lock (gate)
                        {
                            totalSkipped++;
                            if (!string.IsNullOrEmpty(existingFile))
                            {
                                lastSavedFile = existingFile;
                                lastSavedDir = Path.GetDirectoryName(existingFile) ?? lastSavedDir;
                            }
                            entry.MediaId = media.Id;
                            entry.Kind = media.Kind;
                            entry.Title = string.IsNullOrWhiteSpace(media.Title) ? media.Id : media.Title;
                            entry.Files = existing.Files;
                            entry.Status = SaveQueueStatus.Skipped;
                            entry.ProgressPercent = 100;
                            entry.StatusText = $"已存在（自动跳过）：{entry.Title}";
                        }
                        NotifyChanged();
                        return;
                    }

                    UpdateEntry(entry, e =>
                    {
                        e.MediaId = media.Id;
                        e.Kind = media.Kind;
                        e.Title = string.IsNullOrWhiteSpace(media.Title) ? media.Id : media.Title;
                        e.Status = SaveQueueStatus.Downloading;
                        e.ProgressPercent = 15;
                        e.StatusText = media.Kind == "images"
                            ? $"正在下载图集 ({media.Files.Length} 张)…"
                            : "正在下载原画视频…";
                    });

                    var progress = new Progress<string>(text =>
                    {
                        UpdateEntry(entry, e => { if (e.Status == SaveQueueStatus.Downloading) e.StatusText = text; });
                    });
                    var files = await downloadAsync(
                        media,
                        entry.ShareText,
                        progress,
                        pct => UpdateEntry(entry, e => { if (e.Status == SaveQueueStatus.Downloading) e.ProgressPercent = Math.Clamp(15 + (int)(pct * 0.85), 15, 99); }),
                        cts.Token).ConfigureAwait(false);

                    var record = new SaveRecord(media.Id, media.Kind, media.Title, files, DateTimeOffset.UtcNow, entry.ShareText);
                    recordSaved(record);
                    lock (gate)
                    {
                        totalCompleted++;
                        entry.Files = files;
                        entry.Status = SaveQueueStatus.Done;
                        entry.ProgressPercent = 100;
                        entry.StatusText = media.Kind == "images"
                            ? $"已保存图集（{files.Length} 张）"
                            : "原画视频已保存";
                        if (files.Length > 0)
                        {
                            lastSavedFile = files[0];
                            lastSavedDir = Path.GetDirectoryName(files[0]) ?? lastSavedDir;
                        }
                    }
                    NotifyChanged();
                    return;
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested || disposed)
                {
                    throw;
                }
                catch (Exception ex) when (attempt < maxAttempts && IsTransient(ex))
                {
                    UpdateEntry(entry, e =>
                    {
                        e.StatusText = $"网络波动，{attempt * 1.5:F1}s 后自动重试…";
                        e.Error = ex.Message;
                    });
                    await Task.Delay(TimeSpan.FromMilliseconds(1500 * attempt), cts.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            UpdateEntry(entry, e =>
            {
                if (e.Status is SaveQueueStatus.Queued or SaveQueueStatus.Resolving or SaveQueueStatus.Downloading)
                {
                    e.Status = SaveQueueStatus.Canceled;
                    e.StatusText = "已取消";
                }
            });
        }
        catch (Exception ex)
        {
            UpdateEntry(entry, e =>
            {
                e.Status = SaveQueueStatus.Failed;
                e.Error = ex.Message;
                e.StatusText = "失败：" + ex.Message;
            });
        }
        finally
        {
            lock (gate)
            {
                if (ReferenceEquals(entry.Cts, cts)) entry.Cts = null;
            }
            if (acquired) concurrency.Release();
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or IOException or TimeoutException or TaskCanceledException;

    private static string ShortLabel(string shareText, string normalized)
    {
        var cleaned = shareText.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var urlIdx = cleaned.IndexOf("https://", StringComparison.OrdinalIgnoreCase);
        if (urlIdx > 4)
        {
            var prefix = cleaned[..urlIdx].Trim();
            if (prefix.Length > 28) prefix = prefix[..28] + "…";
            if (!string.IsNullOrWhiteSpace(prefix)) return prefix;
        }
        return normalized.Length > 36 ? normalized[^36..] : normalized;
    }

    private void UpdateEntry(Entry entry, Action<Entry> mutate)
    {
        lock (gate) mutate(entry);
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    public void Dispose()
    {
        lock (gate) disposed = true;
        CancelAllPending();
        concurrency.Dispose();
    }
}

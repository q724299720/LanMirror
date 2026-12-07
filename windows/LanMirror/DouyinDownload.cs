using System.Text.RegularExpressions;

namespace LanMirror;

public sealed record DouyinMedia(string Id, string Kind, string Title, Uri[] Files);
public sealed class DouyinDownload : IDisposable
{
    public static bool ValidMedia(DouyinMedia media) => media.Id is not null && Regex.IsMatch(media.Id, @"^\d{10,25}$") &&
        media.Kind is "video" or "images" && media.Files is { Length: > 0 and <= 200 } &&
        (media.Kind != "video" || media.Files.Length == 1) && media.Files.All(uri => uri is not null && Allowed(uri, true));
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5) };
    internal const string MobileAgent = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Version/17.0 Mobile/15E148 Safari/604.1";
    private static bool Domain(string host, string domain) => host == domain || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    public static bool Allowed(Uri uri, bool media = false) => uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo == "" &&
        (new[] { "douyin.com", "iesdouyin.com" }.Any(d => Domain(uri.IdnHost, d)) || media &&
         new[] { "douyinvod.com", "douyinpic.com", "byteimg.com", "ibyteimg.com", "pstatp.com", "snssdk.com", "amemv.com", "bytecdn.cn" }.Any(d => Domain(uri.IdnHost, d)));

    public static bool TryShareUri(string text, out Uri? uri)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (Match match in Regex.Matches(text, @"https://[^\s<>""，。；！）]+"))
                if (Uri.TryCreate(match.Value.TrimEnd('.', ',', ';', '!', ')'), UriKind.Absolute, out var found) && Allowed(found))
                {
                    uri = found;
                    return true;
                }
        }
        uri = null;
        return false;
    }

    public static Uri ShareUri(string text) =>
        TryShareUri(text, out var uri) && uri is not null
            ? uri
            : throw new IOException("未找到有效的抖音分享链接，请粘贴“分享 → 复制链接”得到的完整内容。");

    private async Task<HttpResponseMessage> GetAsync(Uri uri, bool media, CancellationToken token)
    {
        for (var i = 0; i < 8; i++)
        {
            if (!Allowed(uri, media)) throw new IOException("抖音返回了不支持的下载地址。");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", MobileAgent);
            request.Headers.Referrer = new Uri("https://www.douyin.com/");
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                uri = new Uri(uri, next); response.Dispose(); continue;
            }
            response.EnsureSuccessStatusCode();
            return response;
        }
        throw new IOException("分享链接重定向次数过多。");
    }

    public static string SanitizeFileNamePart(string raw, int maxLength = 40)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder(Math.Min(raw.Length, maxLength));
        var lastSpace = false;
        foreach (var ch in raw)
        {
            if (char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0) continue;
            if (char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0 && !lastSpace) { sb.Append(' '); lastSpace = true; }
                continue;
            }
            sb.Append(ch);
            lastSpace = false;
            if (sb.Length >= maxLength) break;
        }
        return sb.ToString().Trim(' ', '.');
    }

    public async Task<string[]> SaveAsync(DouyinMedia media, string root, IProgress<string>? progress, CancellationToken token,
        bool includeTitle = false, bool saveCaption = false, string shareText = "", Action<int>? onPercent = null)
    {
        if (media.Kind == "live") throw new InvalidOperationException("直播应使用投屏录制");
        if (!ValidMedia(media)) throw new InvalidDataException("当前作品的媒体清单无效，未开始下载。");
        var titlePart = includeTitle ? SanitizeFileNamePart(media.Title) : "";
        var name = string.IsNullOrEmpty(titlePart)
            ? $"抖音-{media.Id}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}"
            : $"抖音-{titlePart}-{media.Id}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var directory = media.Kind == "video" ? Path.GetFullPath(root) : Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        var result = new string[media.Files.Length];

        if (media.Kind == "images" && media.Files.Length > 1)
        {
            var done = 0;
            using var sem = new SemaphoreSlim(4, 4);
            var tasks = Enumerable.Range(0, media.Files.Length).Select(async i =>
            {
                await sem.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    result[i] = await DownloadSingleAsync(media.Files[i], directory, name, media.Kind, i, null, null, token).ConfigureAwait(false);
                    var current = Interlocked.Increment(ref done);
                    var pct = (int)Math.Round(current * 100.0 / media.Files.Length);
                    onPercent?.Invoke(pct);
                    progress?.Report($"并行下载图集 {current}/{media.Files.Length} 张 ({pct}%)…");
                }
                finally { sem.Release(); }
            }).ToArray();
            progress?.Report($"正在并行下载图集 0/{media.Files.Length} 张…");
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        else
        {
            for (var i = 0; i < media.Files.Length; i++)
            {
                progress?.Report($"正在下载{(media.Kind == "images" ? "图片" : "视频")}…");
                result[i] = await DownloadSingleAsync(media.Files[i], directory, name, media.Kind, i, progress, onPercent, token).ConfigureAwait(false);
                onPercent?.Invoke(100);
            }
        }

        if (saveCaption && result.Length > 0)
        {
            var captionPath = media.Kind == "video"
                ? Path.ChangeExtension(result[0], ".txt")
                : Path.Combine(directory, "文案.txt");
            var lines = new List<string>
            {
                $"作品ID：{media.Id}",
                $"类型：{(media.Kind == "images" ? "图集" : "视频")}",
                $"保存时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}"
            };
            if (!string.IsNullOrWhiteSpace(media.Title)) lines.Add($"标题/文案：{media.Title}");
            if (!string.IsNullOrWhiteSpace(shareText)) lines.Add($"分享内容：{shareText}");
            try { await File.WriteAllLinesAsync(captionPath, lines, System.Text.Encoding.UTF8, token).ConfigureAwait(false); }
            catch (IOException) { }
        }
        return result;
    }

    private async Task<string> DownloadSingleAsync(Uri uri, string directory, string name, string kind, int index,
        IProgress<string>? progress, Action<int>? onPercent, CancellationToken token)
    {
        using var response = await GetAsync(uri, true, token).ConfigureAwait(false);
        var mime = response.Content.Headers.ContentType?.MediaType ?? "";
        if (mime.StartsWith("text/")) throw new IOException("媒体地址未返回有效内容，未将网页保存为视频。");
        var extension = kind == "video" ? ".mp4" : mime switch { "image/png" => ".png", "image/webp" => ".webp", "image/avif" => ".avif", _ => ".jpg" };
        var file = Path.Combine(directory, kind == "video" ? name + ".mp4" : $"图片-{index + 1:000}{extension}");
        var partial = file + ".part";
        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        long received = 0;
        var lastTick = Environment.TickCount64;
        var buffer = new byte[65536];
        await using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
        await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, true))
        {
            while (true)
            {
                var read = await input.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                received += read;
                if (progress is not null || onPercent is not null)
                {
                    var now = Environment.TickCount64;
                    if (now - lastTick >= 150)
                    {
                        lastTick = now;
                        if (totalBytes > 0)
                        {
                            var pct = Math.Clamp((int)(received * 100 / totalBytes), 1, 99);
                            onPercent?.Invoke(pct);
                            progress?.Report($"下载视频 {pct}% ({received / 1048576.0:F1}/{totalBytes / 1048576.0:F1} MB)");
                        }
                        else
                        {
                            progress?.Report($"下载视频 {received / 1048576.0:F1} MB…");
                        }
                    }
                }
            }
        }
        if (new FileInfo(partial).Length < 32) throw new IOException("下载内容为空或不完整，已保留临时文件供检查。");
        using (var check = File.OpenRead(partial))
        {
            var header = new byte[12]; check.ReadExactly(header);
            var mp4 = header.AsSpan(4, 4).SequenceEqual("ftyp"u8);
            var image = header[0] == 0xff && header[1] == 0xd8 || header.AsSpan(1, 3).SequenceEqual("PNG"u8) ||
                header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8) || mp4;
            if (kind == "video" ? !mp4 : !image) throw new InvalidDataException("下载内容不是预期媒体格式，临时文件已保留，未标记保存成功。");
        }
        File.Move(partial, file);
        return file;
    }
    public void Dispose() => http.Dispose();
}

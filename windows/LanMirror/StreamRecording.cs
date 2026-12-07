using System.Net.Http.Json;

namespace LanMirror;

public sealed class StreamRecording : IDisposable
{
    private readonly HttpClient http = new() { BaseAddress = new Uri("http://127.0.0.1:9997"), Timeout = TimeSpan.FromSeconds(5) };
    private readonly SemaphoreSlim gate = new(1, 1);
    private string streamPath = "";
    private string filePrefix = "直播";
    private int segmentMinutes = 30;
    private readonly List<(string Pattern, int Width, int Height)> parts = [];
    public bool Active { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public string DirectoryPath { get; private set; } = "";
    public string Error { get; private set; } = "";
    public string[] Files { get; private set; } = [];

    public async Task StartAsync(string path, string root, int screenWidth, int screenHeight, int segmentDurationMinutes = 30, string prefix = "直播")
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Active) throw new IOException("已有录屏正在进行，请先停止。");
            if (screenWidth <= 0 || screenHeight <= 0) throw new IOException("尚未收到手机屏幕尺寸，请等待画面就绪后再录制。");
            if (root.Contains('%')) throw new IOException("录屏保存路径暂不支持 % 字符，请选择其他目录。");
            var directory = Path.GetFullPath(root);
            var recordingId = Guid.NewGuid().ToString("N")[..6];
            Directory.CreateDirectory(directory);
            var check = Path.Combine(directory, ".write-check-" + recordingId);
            using (File.Create(check)) { }
            File.Delete(check);
            streamPath = path; DirectoryPath = directory; parts.Clear();
            filePrefix = string.IsNullOrWhiteSpace(prefix) ? "直播" : prefix.Trim();
            segmentMinutes = Math.Clamp(segmentDurationMinutes, 5, 180);
            await StartPartAsync(screenWidth, screenHeight).ConfigureAwait(false);
            StartedAt = DateTimeOffset.UtcNow;
            Files = []; Error = ""; Active = true;
        }
        finally { gate.Release(); }
    }

    private async Task StartPartAsync(int width, int height)
    {
        var id = Guid.NewGuid().ToString("N")[..6];
        using var response = await http.PatchAsJsonAsync($"/v3/config/paths/patch/{streamPath}", new
        {
            record = true, recordPath = DirectoryPath.Replace('\\', '/') + $"/{filePrefix}-%Y%m%d-%H%M%S-%f-" + id + "_%path",
            recordFormat = "fmp4", recordPartDuration = "1s", recordSegmentDuration = $"{segmentMinutes}m", recordDeleteAfter = "0s"
        }).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        parts.Add(($"{filePrefix}-*-" + id + "_" + streamPath + ".mp4", width, height));
    }

    public async Task UpdateScreenAsync(int width, int height)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Active || width <= 0 || height <= 0 || Math.Abs((double)width / height - (double)parts[^1].Width / parts[^1].Height) < .002) return;
            using var response = await http.PatchAsJsonAsync($"/v3/config/paths/patch/{streamPath}", new { record = false }).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await StartPartAsync(width, height).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<string[]> StopAsync(Action? onRecordingHalted = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Active) return Files;
            using var response = await http.PatchAsJsonAsync($"/v3/config/paths/patch/{streamPath}", new { record = false }).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            Active = false;
            try { onRecordingHalted?.Invoke(); } catch { }
            try
            {
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (true)
                {
                    try { CollectFiles(); break; }
                    catch (IOException) when (DateTime.UtcNow < deadline) { await Task.Delay(100).ConfigureAwait(false); }
                }
                await FinalizeFilesAsync().ConfigureAwait(false);
            }
            catch (IOException e) { Error = "去除录屏留白失败，原始文件保留在 " + DirectoryPath + "：" + e.Message; throw new IOException(Error, e); }
            return Files;
        }
        finally { gate.Release(); }
    }

    private string[] CollectFiles()
    {
        var files = parts.SelectMany(part => System.IO.Directory.GetFiles(DirectoryPath, part.Pattern, SearchOption.TopDirectoryOnly)).Order().ToArray();
        foreach (var file in files) using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        return files;
    }

    private async Task FinalizeFilesAsync()
    {
        Files = CollectFiles();
        foreach (var part in parts)
            foreach (var file in System.IO.Directory.GetFiles(DirectoryPath, part.Pattern, SearchOption.TopDirectoryOnly))
                await RecordingCrop.ApplyAsync(file, part.Width, part.Height).ConfigureAwait(false);
    }

    // Called after the owned media process has stopped, including a reset or failed stop request.
    public void MediaClosed()
    {
        gate.Wait();
        try
        {
            if (!Active) return;
            try { FinalizeFilesAsync().GetAwaiter().GetResult(); }
            catch (IOException e) { Error = "视频原文件保留在 " + DirectoryPath + "：" + e.Message; }
            Active = false;
        }
        finally { gate.Release(); }
    }
    public void Dispose() => http.Dispose();
}

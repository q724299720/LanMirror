using System.Diagnostics;
using System.ComponentModel;
using System.Text.Json;

namespace LanMirror;

public static class RecordingCrop
{
    public static async Task ApplyAsync(string file, int screenWidth, int screenHeight)
    {
        var (width, height) = await SizeAsync(file).ConfigureAwait(false);
        var ratio = (double)screenWidth / screenHeight;
        if (Math.Abs((double)width / height - ratio) < .002) return;
        var outputWidth = (int)Math.Min(width, height * ratio) & ~1;
        var outputHeight = (int)Math.Min(height, width / ratio) & ~1;
        var left = ((width - outputWidth) / 2) & ~1;
        var top = ((height - outputHeight) / 2) & ~1;
        var right = width - outputWidth - left;
        var bottom = height - outputHeight - top;
        var temporary = file + ".crop-" + Guid.NewGuid().ToString("N") + ".mp4";
        try
        {
            await RunAsync("ffmpeg", ["-v", "error", "-nostdin", "-copyts", "-i", file, "-map", "0", "-c", "copy",
                "-bsf:v", $"h264_metadata=crop_left={left}:crop_right={right}:crop_top={top}:crop_bottom={bottom}",
                "-avoid_negative_ts", "disabled", "-movie_timescale", "1000000", "-movflags", "+faststart", "-n", temporary]).ConfigureAwait(false);
            var size = await SizeAsync(temporary).ConfigureAwait(false);
            if (size != (outputWidth, outputHeight)) throw new IOException("录屏裁剪尺寸校验失败。");
            File.Move(temporary, file, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static async Task<string> ExtractMp3Async(string videoFile)
    {
        if (!File.Exists(videoFile)) throw new IOException("源视频文件不存在。");
        var mp3Path = Path.ChangeExtension(videoFile, ".mp3");
        if (string.Equals(mp3Path, videoFile, StringComparison.OrdinalIgnoreCase)) mp3Path = videoFile + ".mp3";
        var temporary = mp3Path + ".tmp-" + Guid.NewGuid().ToString("N")[..6] + ".mp3";
        try
        {
            await RunAsync("ffmpeg", ["-v", "error", "-nostdin", "-i", videoFile, "-vn", "-c:a", "libmp3lame", "-q:a", "2", "-y", temporary]).ConfigureAwait(false);
            if (!File.Exists(temporary) || new FileInfo(temporary).Length < 128)
                throw new IOException("音频提取结果为空，视频可能没有音轨。");
            File.Move(temporary, mp3Path, true);
            return mp3Path;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static async Task<(int Width, int Height)> SizeAsync(string file)
    {
        using var probe = JsonDocument.Parse(await RunAsync("ffprobe", ["-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height", "-of", "json", file]).ConfigureAwait(false));
        var streams = probe.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() == 0) throw new IOException("录屏没有有效视频轨道，已保留原文件。");
        var video = streams[0];
        if (video.GetProperty("codec_name").GetString() != "h264") throw new IOException("当前录屏不是 H.264，已保留原文件。");
        return (video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32());
    }

    private static async Task<string> RunAsync(string tool, string[] arguments)
    {
        var executable = Path.GetFullPath(Path.Combine("media", tool + ".exe"));
        if (!File.Exists(executable)) throw new IOException("录屏组件缺失，请完整解压新版安装包。");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process? launched;
        try { launched = Process.Start(start); }
        catch (Win32Exception e) { throw new IOException("无法启动录屏整理组件：" + e.Message, e); }
        using var process = launched ?? throw new IOException("无法启动录屏整理组件。");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        var message = await error.ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException("录屏整理失败：" + message[..Math.Min(message.Length, 300)]);
        return await output.ConfigureAwait(false);
    }
}

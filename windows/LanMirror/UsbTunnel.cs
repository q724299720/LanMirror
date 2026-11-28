using System.ComponentModel;
using System.Diagnostics;

namespace LanMirror;

public static class UsbTunnel
{
    public static string? FindAdb()
    {
        var candidates = new List<string>
        {
            Path.GetFullPath(Path.Combine("media", "adb.exe")),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe")
        };
        var envSdk = Environment.GetEnvironmentVariable("ANDROID_HOME") ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(envSdk))
            candidates.Insert(1, Path.Combine(envSdk, "platform-tools", "adb.exe"));
        foreach (var path in candidates)
            if (File.Exists(path)) return path;
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var full = Path.Combine(dir.Trim(), "adb.exe");
            if (File.Exists(full)) return full;
        }
        return null;
    }

    public static async Task<string> EnableAsync(int port = ReceiverEngine.PairPort)
    {
        var adb = FindAdb() ?? throw new IOException("未找到 adb.exe，请安装 Android Platform-Tools 或将其放入 media 目录。");
        var devices = await RunAsync(adb, ["devices"]).ConfigureAwait(false);
        var serial = devices.Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.EndsWith("\tdevice", StringComparison.Ordinal))
            ?.Split('\t')[0];
        if (string.IsNullOrEmpty(serial))
            throw new IOException("未检测到已授权 USB 调试的手机，请插好数据线并在手机上允许 USB 调试。");
        await RunAsync(adb, ["-s", serial, "reverse", $"tcp:{port}", $"tcp:{port}"]).ConfigureAwait(false);
        return serial;
    }

    public static async Task DisableAsync(int port = ReceiverEngine.PairPort)
    {
        var adb = FindAdb();
        if (adb is null) return;
        try { await RunAsync(adb, ["reverse", "--remove", $"tcp:{port}"]).ConfigureAwait(false); }
        catch (IOException) { }
    }

    private static async Task<string> RunAsync(string adb, string[] args)
    {
        var start = new ProcessStartInfo(adb)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        Process? launched;
        try { launched = Process.Start(start); }
        catch (Win32Exception e) { throw new IOException("无法启动 ADB：" + e.Message, e); }
        using var process = launched ?? throw new IOException("无法启动 ADB。");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        var err = await stderr.ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException("ADB 执行失败：" + err.Trim());
        return await stdout.ConfigureAwait(false);
    }
}

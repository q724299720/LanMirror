using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Buffers;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace LanMirror;

public sealed class ReceiverEngine : IDisposable
{
    public const int PairPort = 8787;
    public const int DiscoveryPort = 8788;
    private readonly object gate = new();
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(1) };
    private WebApplication? server;
    private Process? media;
    private CancellationTokenSource? discoveryCts;
    private Task? discoveryTask;
    public Func<string, bool>? IsDeviceTrusted { get; set; }
    public Action<string, string>? TrustDevice { get; set; }
    public Func<string, string, CancellationToken, Task<(bool Allowed, bool Trust)>>? PairApprovalHandler { get; set; }
    public Func<string>? UploadDirectoryProvider { get; set; }
    public event Action<string>? FileReceived;
    private readonly Dictionary<string, (string Path, string Name)> stagedFiles = new(StringComparer.Ordinal);
    private PhoneTelemetry? telemetry;
    public PhoneTelemetry? Telemetry { get { lock (gate) return telemetry; } }
    private string token = "", path = "", password = "", control = "";
    private bool claimed;
    private DateTimeOffset expires;
    private DateTimeOffset pairingDeadline;
    private bool published;
    private readonly LinkedList<ControlCommand> commands = new();
    private readonly SemaphoreSlim commandSignal = new(0, 1);
    private DateTimeOffset controlSeen;
    private bool controlAvailable;
    public bool? PhoneDimmed { get; private set; }
    private bool audioAvailable;
    private int screenWidth, screenHeight;
    private BrowseStatus browse = new();
    public BrowseStatus Browser { get { lock (gate) return browse; } }
    private string saveStatus = "";
    private bool saveBusy;
    public void ReportSaveStatus(string text, bool busy) { lock (gate) { saveStatus = text; saveBusy = busy; } }
    public (int Width, int Height) ScreenSize { get { lock (gate) return (screenWidth, screenHeight); } }
    private string audioRoute = "computer", deliveredAudioRoute = "";
    private object? playback;
    private PlaybackStats? latestPlayback;
    private DateTimeOffset playbackUpdatedAt;
    public (PlaybackStats? Stats, DateTimeOffset UpdatedAt) LatestPlayback { get { lock (gate) return (latestPlayback, playbackUpdatedAt); } }
    public StreamRecording Recording { get; } = new();
    private string inspectionId = "";
    private TaskCompletionSource<ContentInspection>? inspection;
    public bool HasAudio { get { lock (gate) return claimed && audioAvailable && DateTimeOffset.UtcNow - controlSeen < TimeSpan.FromSeconds(6); } }
    public bool CanControl { get { lock (gate) return claimed && controlAvailable && Status == "正在投屏" && DateTimeOffset.UtcNow - controlSeen < TimeSpan.FromSeconds(6); } }
    public string Host { get; private set; } = Addresses().FirstOrDefault() ?? "127.0.0.1";
    public bool LowLatencyMode { get; set; } = true;
    public string PairUri { get { lock (gate) return $"lanmirror://pair?v=1&host={Host}&port={PairPort}&token={token}"; } }
    public string PlayerUri { get { lock (gate) return $"http://127.0.0.1:8889/{path}?muted=false&autoplay=true&controls=false&lowLatency={(LowLatencyMode ? "1" : "0")}"; } }
    public string Status { get; private set; } = "正在启动";
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string[] Addresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
        .ThenByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))
        .Select(a => a.Address.ToString()).Distinct().ToArray();

    private static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    public async Task StartAsync()
    {
        Directory.CreateDirectory(".runtime");
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 8192;
            options.Listen(IPAddress.Any, PairPort, listener =>
                listener.Use(next => connection => RouteConnectionAsync(connection, next)));
        });
        server = builder.Build();
        server.MapPost("/api/pair", async (HttpContext context) =>
        {
            if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
            PairRequest? request;
            try { request = await context.Request.ReadFromJsonAsync<PairRequest>(); }
            catch (JsonException) { return Results.BadRequest(); }
            catch (BadHttpRequestException e) { return Results.StatusCode(e.StatusCode); }
            lock (gate)
            {
                RefreshExpiredQr();
                if (request?.Token != token || claimed || DateTimeOffset.UtcNow >= expires)
                    return Results.Json(new { error = "二维码已自动更新或已使用，请扫描电脑当前二维码" }, statusCode: 409);
                claimed = true;
                pairingDeadline = DateTimeOffset.UtcNow.AddMinutes(3);
                Status = "等待手机确认屏幕共享";
                if (!string.IsNullOrWhiteSpace(request.DeviceId))
                    TrustDevice?.Invoke(request.DeviceId.Trim(), (request.DeviceName ?? "").Trim());
                return Results.Json(new { streamUrl = $"rtsp://{Host}:{PairPort}/{path}", user = "phone", password, controlToken = control });
            }
        });
        server.MapPost("/api/pair-request", async (HttpContext context) =>
        {
            if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
            DirectPairRequest? request;
            try { request = await context.Request.ReadFromJsonAsync<DirectPairRequest>(); }
            catch (JsonException) { return Results.BadRequest(); }
            catch (BadHttpRequestException e) { return Results.StatusCode(e.StatusCode); }
            var deviceId = request?.DeviceId?.Trim() ?? "";
            var deviceName = request?.DeviceName?.Trim() ?? "";
            if (deviceId.Length is < 1 or > 80 || deviceName.Length > 80) return Results.BadRequest();
            lock (gate)
            {
                if (claimed) return Results.Json(new { error = "电脑当前正在投屏，请先停止现有会话" }, statusCode: 409);
            }
            var trusted = IsDeviceTrusted?.Invoke(deviceId) ?? false;
            if (!trusted)
            {
                var handler = PairApprovalHandler;
                if (handler is null) return Results.StatusCode(403);
                using var approvalTimeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                approvalTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                (bool Allowed, bool Trust) decision;
                try { decision = await handler(deviceId, string.IsNullOrEmpty(deviceName) ? "局域网手机" : deviceName, approvalTimeout.Token); }
                catch (OperationCanceledException) { return Results.StatusCode(403); }
                if (!decision.Allowed) return Results.StatusCode(403);
                if (decision.Trust) TrustDevice?.Invoke(deviceId, deviceName);
            }
            lock (gate)
            {
                if (claimed) return Results.Json(new { error = "电脑当前正在投屏，请先停止现有会话" }, statusCode: 409);
                claimed = true;
                pairingDeadline = DateTimeOffset.UtcNow.AddMinutes(3);
                Status = "等待手机确认屏幕共享";
                var streamHost = request?.Usb == true ? "127.0.0.1" : Host;
                return Results.Json(new { streamUrl = $"rtsp://{streamHost}:{PairPort}/{path}", user = "phone", password, controlToken = control });
            }
        });
        server.MapGet("/api/files/{fileId}", (HttpContext context, string fileId) =>
        {
            (string Path, string Name) entry;
            lock (gate)
            {
                if (!claimed || context.Request.Headers["X-Session-Key"] != control) return Results.Unauthorized();
                if (!stagedFiles.TryGetValue(fileId, out entry) || !File.Exists(entry.Path)) return Results.NotFound();
            }
            return Results.File(entry.Path, "application/octet-stream", entry.Name);
        });
        server.MapPost("/api/upload", async (HttpContext context) =>
        {
            lock (gate)
                if (!claimed || context.Request.Headers["X-Session-Key"] != control) return Results.Unauthorized();
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 200 * 1024 * 1024;
            var rawHeader = WebUtility.UrlDecode(context.Request.Headers["X-File-Name"].ToString());
            var ext = Path.GetExtension(rawHeader);
            if (ext.Length > 12 || ext.Any(c => Path.GetInvalidFileNameChars().Contains(c))) ext = "";
            var stem = DouyinDownload.SanitizeFileNamePart(Path.GetFileNameWithoutExtension(rawHeader), 60);
            if (string.IsNullOrWhiteSpace(stem)) stem = "手机文件-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dir = UploadDirectoryProvider?.Invoke() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LanMirror");
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, stem + ext);
            for (var n = 1; File.Exists(dest) && n < 1000; n++)
                dest = Path.Combine(dir, $"{stem}-{n}{ext}");
            var temp = dest + ".part";
            try
            {
                await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, true))
                    await context.Request.Body.CopyToAsync(fs, context.RequestAborted);
                File.Move(temp, dest);
            }
            catch
            {
                if (File.Exists(temp)) try { File.Delete(temp); } catch { }
                throw;
            }
            FileReceived?.Invoke(dest);
            return Results.Ok(new { file = Path.GetFileName(dest) });
        });
        server.MapPost("/api/release", (HttpContext context) =>
        {
            lock (gate)
            {
                if (!claimed || context.Request.Headers["X-Session-Key"] != control) return Results.Unauthorized();
                Reset(Host);
                return Results.Ok();
            }
        });
        server.MapPost("/api/content", async (HttpContext context) =>
        {
            if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
            lock (gate)
                if (!claimed || context.Request.Headers["X-Session-Key"] != control) return Results.Unauthorized();
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 1_048_576;
            ContentInspection? result;
            try { result = await context.Request.ReadFromJsonAsync<ContentInspection>(); }
            catch (JsonException) { return Results.BadRequest(); }
            lock (gate)
            {
                if (!claimed || context.Request.Headers["X-Session-Key"] != control) return Results.Unauthorized();
                if (result is null || result.RequestId != inspectionId || inspection is null ||
                    result.Kind is not ("video" or "images" or "live" or "unknown") || result.ShareText is null || result.Error is null ||
                    result.ShareText.Length > 2000 || result.Error.Length > 500 || result.Media is not null && !DouyinDownload.ValidMedia(result.Media))
                    return Results.BadRequest();
                inspection.TrySetResult(result);
                return Results.Ok();
            }
        });
        server.MapGet("/api/control", async (HttpContext context) =>
        {
            var key = context.Request.Headers["X-Session-Key"].ToString();
            lock (gate)
            {
                if (!claimed || key != control) return Results.Unauthorized();
                controlAvailable = context.Request.Query["enabled"] == "true";
                PhoneDimmed = bool.TryParse(context.Request.Query["dimmed"], out var dimmed) ? dimmed : null;
                controlSeen = DateTimeOffset.UtcNow;
                audioAvailable = context.Request.Query["audio"] == "true";
                if (int.TryParse(context.Request.Query["width"], out var width) && int.TryParse(context.Request.Query["height"], out var height) &&
                    width is > 0 and <= 16384 && height is > 0 and <= 16384)
                { screenWidth = width; screenHeight = height; }
                var browseState = context.Request.Query["browseState"].ToString();
                var browseKind = context.Request.Query["browseKind"].ToString();
                if (context.Request.Query["browseV"] == "1" && browseState is "off" or "running" or "paused" or "next" or "outside" or "blocked" &&
                    browseKind is "video" or "images" or "live" or "unknown" && int.TryParse(context.Request.Query["browseSeconds"], out var seconds) && seconds is >= 0 and <= 120)
                    browse = new(true, browseState, seconds, browseKind);
                if (int.TryParse(context.Request.Query["battery"], out var bat) && bat is >= 0 and <= 100)
                {
                    var charging = context.Request.Query["charging"] == "true";
                    var tempC = int.TryParse(context.Request.Query["temp"], out var t) && t is > -200 and < 1000 ? t / 10.0 : double.NaN;
                    telemetry = new(bat, charging, tempC);
                }
                QueueAudioRoute();
            }
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            wait.CancelAfter(TimeSpan.FromSeconds(1));
            try { await commandSignal.WaitAsync(wait.Token); }
            catch (OperationCanceledException) { }
            lock (gate)
            {
                if (!claimed || key != control) return Results.Unauthorized();
                var batch = commands.ToArray(); commands.Clear();
                return Results.Json(new { commands = batch });
            }
        });
        // Only local desktop diagnostics can read the pairing URI; no credentials are returned.
        server.MapGet("/api/info", (HttpContext context) =>
            IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None)
                ? Results.Json(new { pairUri = PairUri, playerUri = PlayerUri, status = Status, canControl = CanControl, hasAudio = HasAudio, audioRoute, lowLatencyMode = LowLatencyMode, playback,
                    telemetry = Telemetry, recording = Recording.Active, recordingDirectory = Recording.DirectoryPath, qrExpiresAt = expires,
                    screenWidth = ScreenSize.Width, screenHeight = ScreenSize.Height, browse = Browser, saveStatus, saveBusy })
                : Results.StatusCode(403));
        try
        {
            await server.StartAsync();
            Reset(Host);
            discoveryCts = new CancellationTokenSource();
            discoveryTask = RunDiscoveryBroadcastAsync(discoveryCts.Token);
        }
        catch { Dispose(); throw; }
    }

    private async Task RunDiscoveryBroadcastAsync(CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient { EnableBroadcast = true };
            var endpoint = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
            while (!ct.IsCancellationRequested)
            {
                string? currentHost = null;
                lock (gate) { if (!claimed) currentHost = Host; }
                if (!string.IsNullOrEmpty(currentHost) && currentHost != "127.0.0.1")
                {
                    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { v = 1, name = Environment.MachineName, host = currentHost, port = PairPort }));
                    try { await udp.SendAsync(bytes, bytes.Length, endpoint); }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { break; }
                }
                await Task.Delay(2000, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
    }

    public void Reset(string host)
    {
        lock (gate)
        {
            StopMedia();
            inspection?.TrySetException(new IOException("投屏会话已结束")); inspection = null; inspectionId = "";
            Host = host;
            token = Secret(); path = "phone_" + Secret(); password = Secret(); control = Secret();
            expires = DateTimeOffset.UtcNow.AddMinutes(3);
            claimed = false;
            PhoneDimmed = null;
            published = false;
            commands.Clear(); stagedFiles.Clear(); controlAvailable = false; audioAvailable = false; deliveredAudioRoute = ""; playback = null; latestPlayback = null; telemetry = null;
            screenWidth = screenHeight = 0;
            browse = new();
            Status = "等待手机扫码（过期自动更新）";
            var config = $$"""
                logLevel: warn
                logDestinations: [stdout]
                writeQueueSize: 512
                rtsp: true
                rtspAddress: 127.0.0.1:8554
                rtspTransports: [tcp]
                rtspTrustedProxies: [127.0.0.1]
                rtmp: false
                hls: false
                srt: false
                moq: false
                webrtc: true
                webrtcAddress: 127.0.0.1:8889
                webrtcLocalUDPAddress: 127.0.0.1:8189
                webrtcIPsFromInterfaces: false
                webrtcAdditionalHosts: [127.0.0.1]
                webrtcICEServers2: []
                api: true
                apiAddress: 127.0.0.1:9997
                authInternalUsers:
                  - user: phone
                    pass: {{password}}
                    permissions:
                      - action: publish
                        path: {{path}}
                  - user: any
                    ips: [127.0.0.1, '::1']
                    permissions:
                      - action: read
                        path: {{path}}
                      - action: api
                paths:
                  {{path}}:
                    source: publisher
                    overridePublisher: false
                """;
            File.WriteAllText(".runtime/mediamtx.yml", config);
            var start = new ProcessStartInfo(Path.GetFullPath("media/mediamtx.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add(Path.GetFullPath(".runtime/mediamtx.yml"));
            media = Process.Start(start) ?? throw new IOException("无法启动媒体服务");
            media.OutputDataReceived += (_, e) => Log(e.Data);
            media.ErrorDataReceived += (_, e) => Log(e.Data);
            media.BeginOutputReadLine(); media.BeginErrorReadLine();
        }
    }

    public bool StageFileForPhone(string localPath)
    {
        if (!File.Exists(localPath)) return false;
        var fileId = Guid.NewGuid().ToString("N");
        var name = Path.GetFileName(localPath);
        lock (gate)
        {
            if (!claimed || Status != "正在投屏") return false;
            if (stagedFiles.Count >= 16) stagedFiles.Remove(stagedFiles.Keys.First());
            stagedFiles[fileId] = (Path.GetFullPath(localPath), name);
        }
        return SendControl(new ControlCommand("pull-file", RequestId: fileId, Text: name));
    }

    public bool SendControl(ControlCommand command)
    {
        lock (gate)
        {
            var allowed = command.Action is "resolve" or "bitrate" or "vol-up" or "vol-down" or "pull-file"
                ? claimed && Status == "正在投屏" && DateTimeOffset.UtcNow - controlSeen < TimeSpan.FromSeconds(6)
                : CanControl;
            if (!allowed || !command.Valid()) return false;
            if (command.Action is "up" or "cancel")
            {
                for (var node = commands.First; node is not null;)
                {
                    var next = node.Next;
                    if (node.Value.Action == "move" && node.Value.TouchId == command.TouchId ||
                        command.Action == "cancel" && command.TouchId == 0 && node.Value.IsTouch)
                        commands.Remove(node);
                    node = next;
                }
            }
            if (command.Action == "move" && commands.Last?.Value is { Action: "move" } last && last.TouchId == command.TouchId)
                commands.Last.Value = command;
            else if (commands.Count < 16) commands.AddLast(command);
            else
            {
                // Overflow must release an in-flight pointer rather than lose its up event.
                commands.Clear();
                commands.AddLast(new ControlCommand("cancel"));
                deliveredAudioRoute = ""; QueueAudioRoute();
            }
            if (commandSignal.CurrentCount == 0) commandSignal.Release();
            return true;
        }
    }

    public Task<ContentInspection> InspectContentAsync(CancellationToken token) => RequestContentAsync("", token);
    public Task<ContentInspection> ResolveContentAsync(string share, CancellationToken token) => RequestContentAsync(share, token);

    private async Task<ContentInspection> RequestContentAsync(string share, CancellationToken token)
    {
        TaskCompletionSource<ContentInspection> pending;
        lock (gate)
        {
            if (share == "" && !CanControl) throw new IOException("请先连接投屏，并在手机开启电脑控制与智能保存无障碍服务。");
            if (share != "") DouyinDownload.ShareUri(share);
            if (inspection is not null) throw new IOException("正在识别，请稍候。");
            inspectionId = Guid.NewGuid().ToString("N");
            inspection = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!SendControl(new ControlCommand(share == "" ? "inspect" : "resolve", RequestId: inspectionId, ShareText: share)))
            { inspection = null; throw new IOException("无法发送识别请求，请重试。"); }
        }
        try { return await pending.Task.WaitAsync(TimeSpan.FromSeconds(120), token).ConfigureAwait(false); }
        finally
        {
            lock (gate) if (inspection == pending)
            {
                if (token.IsCancellationRequested) SendControl(new ControlCommand("cancel"));
                inspection = null; inspectionId = "";
            }
        }
    }

    public Task StartRecordingAsync(string root, int segmentMinutes = 30, string prefix = "直播")
    {
        lock (gate)
        {
            if (Status != "正在投屏") throw new IOException("请先连接手机投屏。");
            return Recording.StartAsync(path, root, ScreenSize.Width, ScreenSize.Height, segmentMinutes, prefix);
        }
    }

    public void ReportPlayback(PlaybackStats stats)
    {
        var now = DateTimeOffset.UtcNow;
        lock (gate)
        {
            latestPlayback = stats;
            playbackUpdatedAt = now;
            playback = new { updatedAt = now, stats };
        }
    }

    public void SetAudioRoute(string route)
    {
        if (route is not ("phone" or "computer")) return;
        lock (gate) { audioRoute = route; QueueAudioRoute(); }
    }

    private void QueueAudioRoute()
    {
        if (!audioAvailable || deliveredAudioRoute == audioRoute || commands.Count >= 16) return;
        commands.AddLast(new ControlCommand("audio", Route: audioRoute));
        deliveredAudioRoute = audioRoute;
        if (commandSignal.CurrentCount == 0) commandSignal.Release();
    }

    private static async Task RouteConnectionAsync(ConnectionContext connection, ConnectionDelegate httpHandler)
    {
        // Inspect without consuming: HTTP pairing and interleaved RTSP share one reachable app port.
        var input = connection.Transport.Input;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionClosed);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            string firstLine;
            while (true)
            {
                var result = await input.ReadAsync(timeout.Token);
                var buffer = result.Buffer;
                firstLine = Encoding.ASCII.GetString(buffer.Slice(0, Math.Min(buffer.Length, 512)).ToArray());
                if (firstLine.Contains('\n')) { input.AdvanceTo(buffer.Start, buffer.Start); break; }
                if (buffer.Length >= 512 || result.IsCompleted) { input.AdvanceTo(buffer.End); return; }
                input.AdvanceTo(buffer.Start, buffer.End);
            }
            timeout.CancelAfter(Timeout.Infinite);
            if (!firstLine.Split('\n')[0].TrimEnd('\r').EndsWith(" RTSP/1.0", StringComparison.Ordinal))
            {
                await httpHandler(connection);
                return;
            }
            using var upstream = new TcpClient { NoDelay = true };
            await upstream.ConnectAsync(IPAddress.Loopback, 8554, timeout.Token);
            await using var mediaStream = upstream.GetStream();
            var remote = (IPEndPoint)connection.RemoteEndPoint!;
            var local = (IPEndPoint)connection.LocalEndPoint!;
            // Preserve the real phone IP so MediaMTX's loopback-only read permission stays effective.
            var remoteIp = remote.Address.IsIPv4MappedToIPv6 ? remote.Address.MapToIPv4() : remote.Address;
            var localIp = local.Address.IsIPv4MappedToIPv6 ? local.Address.MapToIPv4() : local.Address;
            var family = remoteIp.AddressFamily == AddressFamily.InterNetwork && localIp.AddressFamily == AddressFamily.InterNetwork ? "TCP4" : "TCP6";
            var proxy = $"PROXY {family} {remoteIp} {localIp} {remote.Port} {local.Port}\r\n";
            await mediaStream.WriteAsync(Encoding.ASCII.GetBytes(proxy), timeout.Token);
            await using var clientInput = input.AsStream(leaveOpen: true);
            await using var clientOutput = connection.Transport.Output.AsStream(leaveOpen: true);
            var upload = clientInput.CopyToAsync(mediaStream, 16384, timeout.Token);
            var download = mediaStream.CopyToAsync(clientOutput, 16384, timeout.Token);
            await Task.WhenAny(upload, download);
            timeout.Cancel();
            try { await Task.WhenAll(upload, download); }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
    }

    public async Task PollAsync()
    {
        string currentPath;
        lock (gate)
        {
            RefreshExpiredQr();
            if (media is null || media.HasExited) { Recording.MediaClosed(); Status = "媒体服务未运行，请关闭应用后重新打开"; return; }
            if (!claimed) return;
            currentPath = path;
        }
        try
        {
            using var result = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:9997/v3/paths/get/{currentPath}"));
            var ready = result.RootElement.GetProperty("ready").GetBoolean();
            lock (gate)
                if (currentPath == path)
                {
                    if (!ready && !published && DateTimeOffset.UtcNow >= pairingDeadline) { Reset(Host); return; }
                    if (ready) published = true;
                    Status = ready ? "正在投屏" : "等待手机画面";
                }
            if (!ready && Recording.Active) await Recording.StopAsync();
            else if (ready && Recording.Active) await Recording.UpdateScreenAsync(ScreenSize.Width, ScreenSize.Height);
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) { }
        catch (IOException e) { Log(e.Message); }
    }

    private void RefreshExpiredQr()
    {
        if (claimed || DateTimeOffset.UtcNow < expires) return;
        token = Secret(); expires = DateTimeOffset.UtcNow.AddMinutes(3);
        Status = "等待手机扫码（过期自动更新）";
    }

    private const long MaxLogBytes = 2 * 1024 * 1024;

    internal static void Log(string? line)
    {
        if (line is null) return;
        try
        {
            lock (typeof(ReceiverEngine))
            {
                const string logPath = ".runtime/media.log";
                Directory.CreateDirectory(".runtime");
                if (File.Exists(logPath) && new FileInfo(logPath).Length >= MaxLogBytes)
                    File.Move(logPath, logPath + ".old", true);
                File.AppendAllText(logPath, line + Environment.NewLine);
            }
        }
        catch (IOException) { }
    }

    private void StopMedia()
    {
        if (media is null) return;
        try { Recording.StopAsync().GetAwaiter().GetResult(); }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException) { Log("录屏结束请求失败，保留已写入文件：" + e.Message); }
        if (!media.HasExited) { media.Kill(true); media.WaitForExit(3000); }
        media.Dispose(); media = null;
        Recording.MediaClosed();
    }

    public void Dispose()
    {
        try { discoveryCts?.Cancel(); discoveryTask?.Wait(500); } catch { }
        discoveryCts?.Dispose(); discoveryCts = null; discoveryTask = null;
        lock (gate) StopMedia();
        server?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        server = null;
        http.Dispose();
        Recording.Dispose();
        if (File.Exists(".runtime/mediamtx.yml")) File.Delete(".runtime/mediamtx.yml");
    }

    private sealed record PairRequest(string Token, string? DeviceId = null, string? DeviceName = null);
    private sealed record DirectPairRequest(string DeviceId, string? DeviceName = null, bool Usb = false);
}

public sealed record ControlCommand(string Action, double X = 0, double Y = 0, string Route = "", long TouchId = 0,
    string RequestId = "", string ShareText = "", bool Enabled = false, string Text = "", int Seconds = 0, double Dy = 0, int Bitrate = 0)
{
    public bool IsTouch => Action is "down" or "move" or "up" or "cancel";
    public bool Valid() => Action is "back" or "home" or "recents" or "notifications" or "vol-up" or "vol-down" or "browse" or "browse-pause" or "browse-toggle-pause" or "next" or "dim" ||
        Action == "audio" && (Route is "phone" or "computer") ||
        Action == "text" && Text.Length is > 0 and <= 1000 ||
        Action == "pull-file" && Guid.TryParseExact(RequestId, "N", out _) && Text.Length is > 0 and <= 260 ||
        Action == "browse-config" && Seconds is >= 3 and <= 120 ||
        Action == "bitrate" && Bitrate is >= 500_000 and <= 12_000_000 ||
        Action is "scroll" or "pinch" && double.IsFinite(Dy) && Dy != 0 && double.IsFinite(X) && X is >= 0 and <= 1 && double.IsFinite(Y) && Y is >= 0 and <= 1 ||
        Action is "inspect" or "resolve" && Guid.TryParseExact(RequestId, "N", out _) && (Action == "inspect" || ShareText.Length is > 0 and <= 2000) ||
        Action == "cancel" && TouchId >= 0 || Action is "down" or "move" or "up" && TouchId > 0 &&
        double.IsFinite(X) && X is >= 0 and <= 1 && double.IsFinite(Y) && Y is >= 0 and <= 1;
}

public sealed record PhoneTelemetry(int Battery, bool Charging, double TempC);

public sealed record PlaybackStats(double FramesPerSecond, double JitterBufferMs, double DecodeMs,
    double? ReceiveToDisplayMs, long DroppedFrames, long Freezes, double ViewportWidth = 0, double ViewportHeight = 0,
    double DisplayWidth = 0, double DisplayHeight = 0, int VideoWidth = 0, int VideoHeight = 0, string Fit = "",
    double AudioJitterBufferMs = 0);

public sealed record ContentInspection(string RequestId, string Kind = "unknown", string ShareText = "", string Error = "", DouyinMedia? Media = null, string ParseError = "");
public sealed record BrowseStatus(bool Supported = false, string State = "off", int Remaining = 0, string Kind = "unknown");

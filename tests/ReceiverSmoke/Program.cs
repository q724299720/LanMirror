using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Reflection;
using LanMirror;

Directory.SetCurrentDirectory(args[0]);
using var receiver = new ReceiverEngine();
await receiver.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8787") };
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
void SetDeadline(string name) => typeof(ReceiverEngine).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(receiver, DateTimeOffset.UtcNow.AddSeconds(-1));
await Task.Delay(1500);
var expiredQr = receiver.PairUri;
var originalPlayer = receiver.PlayerUri;
var mediaPid = ((Process)typeof(ReceiverEngine).GetField("media", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(receiver)!).Id;
SetDeadline("expires"); await receiver.PollAsync();
Check(receiver.PairUri != expiredQr && receiver.PlayerUri == originalPlayer, "expired idle QR renews without changing the stream path");
Check(((Process)typeof(ReceiverEngine).GetField("media", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(receiver)!).Id == mediaPid, "idle QR renewal does not restart MediaMTX");
Check((await client.PostAsJsonAsync("/api/pair", new { token = expiredQr.Split("token=")[1] })).StatusCode == HttpStatusCode.Conflict, "expired QR cannot pair after automatic renewal");
var abandonedQr = receiver.PairUri;
using (var abandoned = await client.PostAsJsonAsync("/api/pair", new { token = abandonedQr.Split("token=")[1] }))
    Check(abandoned.IsSuccessStatusCode, "new QR pairs before screen confirmation");
SetDeadline("pairingDeadline"); await receiver.PollAsync();
Check(receiver.PairUri != abandonedQr, "abandoned screen confirmation returns to a fresh QR");
await Task.Delay(1000);
using var malformed = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
Check((await client.PostAsync("/api/pair", malformed)).StatusCode == HttpStatusCode.BadRequest, "malformed pairing rejected");
Check((await client.PostAsJsonAsync("/api/pair", new { token = "wrong" })).StatusCode == HttpStatusCode.Conflict, "wrong token rejected");
var original = receiver.PairUri;
var token = original.Split("token=")[1];
var response = await client.PostAsJsonAsync("/api/pair", new { token });
Check(response.IsSuccessStatusCode, "valid QR token pairs");
using var session = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
var j = session.RootElement;
Check((await client.PostAsJsonAsync("/api/pair", new { token })).StatusCode == HttpStatusCode.Conflict, "QR token is single use");
Check((await client.PostAsJsonAsync("/api/release", new { })).StatusCode == HttpStatusCode.Unauthorized, "unauthorized stop rejected");
Check((await client.GetAsync("/api/control?enabled=true")).StatusCode == HttpStatusCode.Unauthorized, "unauthorized control polling rejected");
Check(!receiver.SendControl(new ControlCommand("home")), "input rejected before streaming and permission");
var uri = new Uri(j.GetProperty("streamUrl").GetString()!);
Check(uri.Port == ReceiverEngine.PairPort, "media uses the reachable pairing port");
var password = j.GetProperty("password").GetString()!;
var publish = $"rtsp://phone:{password}@127.0.0.1:{uri.Port}{uri.AbsolutePath}";
var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "testsrc2=size=580x1280:rate=60,pad=1280:1280:350:0:black", "-f", "lavfi", "-i", "sine=frequency=660:sample_rate=48000", "-c:v", "libx264", "-profile:v", "baseline", "-level:v", "4.2", "-pix_fmt", "yuv420p", "-preset", "ultrafast", "-tune", "zerolatency", "-g", "60", "-bf", "0", "-c:a", "libopus", "-b:a", "96k", "-ac", "2", "-rtsp_transport", "tcp", "-f", "rtsp", publish }) start.ArgumentList.Add(arg);
using var source = Process.Start(start)!;
var errors = source.StandardError.ReadToEndAsync();
try
{
    for (var i = 0; i < 20 && receiver.Status != "正在投屏"; i++) { await Task.Delay(500); await receiver.PollAsync(); }
    Check(receiver.Status == "正在投屏", "H264 publisher reaches MediaMTX");
    var poll = new HttpRequestMessage(HttpMethod.Get, "/api/control?enabled=true&width=2400&height=1088&browseV=1&browseState=running&browseSeconds=15&browseKind=video");
    poll.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
    var polling = client.SendAsync(poll);
    for (var i = 0; i < 20 && !receiver.CanControl; i++) await Task.Delay(50);
    Check(receiver.ScreenSize == (2400, 1088), "paired phone reports landscape capture geometry");
    Check(receiver.Browser.Supported && receiver.Browser.Remaining == 15 && receiver.Browser.Kind == "video", "paired phone reports browser capability and countdown");
    Check(receiver.SendControl(new ControlCommand("down", .2, .3, TouchId: 1)), "paired phone can receive immediate touch down");
    Check(!receiver.SendControl(new ControlCommand("move", 2, .3, TouchId: 1)), "out-of-range coordinates rejected");
    Check(!receiver.SendControl(new ControlCommand("down", .2, .3)), "touch without identity rejected");
    Check(!receiver.SendControl(new ControlCommand("shell")), "unknown input action rejected");
    using var batch = JsonDocument.Parse(await (await polling).Content.ReadAsStringAsync());
    Check(batch.RootElement.GetProperty("commands")[0].GetProperty("action").GetString() == "down", "control delivered through authenticated session");
    async Task<JsonDocument> PollControlsAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/control?enabled=true&width=1088&height=2400");
        request.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
        return JsonDocument.Parse(await (await client.SendAsync(request)).Content.ReadAsStringAsync());
    }
    Check(receiver.SendControl(new ControlCommand("down", .2, .3, TouchId: 2)), "second touch starts");
    var acceptedMoves = 0;
    for (var i = 0; i < 100; i++) if (receiver.SendControl(new ControlCommand("move", i / 100.0, .5, TouchId: 2))) acceptedMoves++;
    Check(acceptedMoves == 100, "100 moves accepted without filling the queue");
    using var moves = await PollControlsAsync();
    Check(receiver.ScreenSize == (1088, 2400), "portrait geometry updates within the same projection session");
    var moveCommands = moves.RootElement.GetProperty("commands");
    Check(moveCommands.GetArrayLength() == 2 && moveCommands[0].GetProperty("action").GetString() == "down" &&
        moveCommands[1].GetProperty("x").GetDouble() == .99, "slow poll retains down and only the latest move");
    for (var i = 0; i < 100; i++) receiver.SendControl(new ControlCommand("move", i / 100.0, .5, TouchId: 2));
    receiver.SendControl(new ControlCommand("up", .8, .4, TouchId: 2));
    using var ending = await PollControlsAsync();
    Check(ending.RootElement.GetProperty("commands").GetArrayLength() == 1 &&
        ending.RootElement.GetProperty("commands")[0].GetProperty("action").GetString() == "up", "up discards stale pending moves");
    receiver.SendControl(new ControlCommand("down", .2, .3, TouchId: 3));
    receiver.SendControl(new ControlCommand("move", .4, .5, TouchId: 3));
    receiver.SendControl(new ControlCommand("home"));
    receiver.SendControl(new ControlCommand("cancel"));
    using var cancelled = await PollControlsAsync();
    var cancelCommands = cancelled.RootElement.GetProperty("commands");
    Check(cancelCommands.GetArrayLength() == 2 && cancelCommands[0].GetProperty("action").GetString() == "home" &&
        cancelCommands[1].GetProperty("action").GetString() == "cancel", "global cancel clears pending touch and preserves navigation");
    for (var i = 0; i < 16; i++) receiver.SendControl(new ControlCommand("home"));
    receiver.SendControl(new ControlCommand("up", .2, .3, TouchId: 3));
    using var overflow = await PollControlsAsync();
    Check(overflow.RootElement.GetProperty("commands")[0].GetProperty("action").GetString() == "cancel", "overflow releases any held pointer");
    Check(receiver.SendControl(new ControlCommand("browse", Enabled: true)) &&
        receiver.SendControl(new ControlCommand("browse-pause", Enabled: true)) &&
        receiver.SendControl(new ControlCommand("next")), "browse start, pause and next require the active authenticated control session");
    using var browsing = await PollControlsAsync();
    var browseCommands = browsing.RootElement.GetProperty("commands");
    Check(browseCommands.GetArrayLength() == 3 && browseCommands[0].GetProperty("enabled").GetBoolean() &&
        browseCommands[1].GetProperty("action").GetString() == "browse-pause" && browseCommands[2].GetProperty("action").GetString() == "next", "browser commands preserve start-pause-next order");
    Check((await client.PostAsJsonAsync("/api/content", new { requestId = "x", kind = "live" })).StatusCode == HttpStatusCode.Unauthorized, "unauthorized content result rejected");
    var inspecting = receiver.InspectContentAsync(CancellationToken.None);
    using var inspectionBatch = await PollControlsAsync();
    var inspectCommand = inspectionBatch.RootElement.GetProperty("commands")[0];
    Check(inspectCommand.GetProperty("action").GetString() == "inspect", "one-shot page inspection reaches paired phone");
    var content = new HttpRequestMessage(HttpMethod.Post, "/api/content") { Content = JsonContent.Create(new { requestId = inspectCommand.GetProperty("requestId").GetString(), kind = "live", shareText = "", error = "" }) };
    content.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
    Check((await client.SendAsync(content)).IsSuccessStatusCode && (await inspecting).Kind == "live", "content classification is correlated to the active request");
    async Task<JsonDocument> PollAudioAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/control?enabled=false&audio=true");
        request.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
        return JsonDocument.Parse(await (await client.SendAsync(request)).Content.ReadAsStringAsync());
    }
    receiver.SetAudioRoute("phone");
    using var phoneRoute = await PollAudioAsync();
    Check(phoneRoute.RootElement.GetProperty("commands")[0].GetProperty("route").GetString() == "phone", "phone audio route delivered");
    Check(receiver.HasAudio && !receiver.CanControl, "audio routing works without accessibility permission");
    receiver.SetAudioRoute("computer");
    using var computerRoute = await PollAudioAsync();
    Check(computerRoute.RootElement.GetProperty("commands")[0].GetProperty("route").GetString() == "computer", "computer audio route delivered");
    var resolving = receiver.ResolveContentAsync("https://www.douyin.com/note/7264581749034814780", CancellationToken.None);
    using var resolveBatch = await PollAudioAsync();
    var resolveCommand = resolveBatch.RootElement.GetProperty("commands")[0];
    Check(resolveCommand.GetProperty("action").GetString() == "resolve", "manual share resolution works without accessibility");
    var gallery = new DouyinMedia("7264581749034814780", "images", "test", Enumerable.Range(0, 53).Select(i => new Uri($"https://p3.douyinpic.com/{i}?signature=" + new string('x', 300))).ToArray());
    var manifestResult = new HttpRequestMessage(HttpMethod.Post, "/api/content") { Content = JsonContent.Create(new ContentInspection(resolveCommand.GetProperty("requestId").GetString()!, Media: gallery)) };
    manifestResult.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
    Check((await client.SendAsync(manifestResult)).IsSuccessStatusCode && (await resolving).Media!.Files.Length == 53, "full 53-image manifest crosses the authenticated API without truncation");
    var read = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
    foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-rtsp_transport", "tcp", "-i", $"rtsp://127.0.0.1:{uri.Port}{uri.AbsolutePath}", "-map", "0:v:0", "-frames:v", "1", "-f", "null", "-" }) read.ArgumentList.Add(arg);
    using var decoder = Process.Start(read)!;
    var decodeErrors = decoder.StandardError.ReadToEndAsync();
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    await decoder.WaitForExitAsync(limit.Token);
    Check(decoder.ExitCode == 0, "received H264 frame decodes");
    var audio = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
    foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-rtsp_transport", "tcp", "-i", $"rtsp://127.0.0.1:{uri.Port}{uri.AbsolutePath}", "-map", "0:a:0", "-t", "1", "-ac", "2", "-ar", "48000", "-f", "s16le", "-y", ".runtime/test-audio.pcm" }) audio.ArgumentList.Add(arg);
    using var audioDecoder = Process.Start(audio)!;
    var audioErrors = audioDecoder.StandardError.ReadToEndAsync();
    using var audioLimit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    await audioDecoder.WaitForExitAsync(audioLimit.Token);
    Check(audioDecoder.ExitCode == 0, "Opus audio track decodes");
    var pcm = File.ReadAllBytes(".runtime/test-audio.pcm");
    var peak = 0;
    for (var i = 0; i + 1 < pcm.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(pcm, i)));
    Check(pcm.Length > 100000 && peak > 500, "decoded audio contains the generated test tone");
    var recordingRoot = Path.GetFullPath(".runtime/recording-smoke-" + Guid.NewGuid().ToString("N")[..6]);
    Directory.CreateDirectory(recordingRoot);
    var existingFile = Path.Combine(recordingRoot, "已有视频.mp4");
    var existingBytes = new byte[] { 11, 22, 33, 44 };
    File.WriteAllBytes(existingFile, existingBytes);
    await receiver.StartRecordingAsync(recordingRoot);
    Check(receiver.Recording.Active, "live recording starts without interrupting mirroring");
    var activeQr = receiver.PairUri;
    SetDeadline("expires"); SetDeadline("pairingDeadline"); await receiver.PollAsync();
    Check(receiver.PairUri == activeQr && receiver.Status == "正在投屏" && receiver.Recording.Active, "QR expiry preserves active mirroring and recording");
    await Task.Delay(3500);
    var saved = await receiver.Recording.StopAsync();
    Check(!receiver.Recording.Active && saved.Length == 1 && new FileInfo(saved[0]).Length > 10000, "stop finalizes an MP4 file");
    Check(receiver.Recording.DirectoryPath == recordingRoot && Path.GetDirectoryName(saved[0]) == recordingRoot, "recording saves directly in the chosen root");
    Check(File.ReadAllBytes(existingFile).SequenceEqual(existingBytes), "finalizing a recording preserves unrelated root videos");
    var firstRecordingHash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(saved[0]));
    Check(!Directory.EnumerateDirectories(receiver.Recording.DirectoryPath).Any(), "recording does not create empty phone session folders");
    var probeStart = new ProcessStartInfo("ffprobe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var arg in new[] { "-v", "error", "-show_entries", "stream=codec_name,codec_type,width,height", "-of", "json", saved[0] }) probeStart.ArgumentList.Add(arg);
    using var probe = Process.Start(probeStart)!;
    var probeOutput = await probe.StandardOutput.ReadToEndAsync(); await probe.WaitForExitAsync();
    using var recorded = JsonDocument.Parse(probeOutput);
    var codecs = recorded.RootElement.GetProperty("streams").EnumerateArray().Select(s => s.GetProperty("codec_name").GetString()).ToArray();
    Check(probe.ExitCode == 0 && codecs.Contains("h264") && codecs.Contains("opus"), "recorded MP4 includes H264 and Opus tracks");
    var frame = recorded.RootElement.GetProperty("streams").EnumerateArray().First(s => s.GetProperty("codec_type").GetString() == "video");
    Check(frame.GetProperty("width").GetInt32() == 580 && frame.GetProperty("height").GetInt32() == 1280, "recording removes square canvas padding and retains the full portrait frame");
    var recordedDecode = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
    foreach (var arg in new[] { "-v", "error", "-i", saved[0], "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-" }) recordedDecode.ArgumentList.Add(arg);
    using var recordedDecoder = Process.Start(recordedDecode)!;
    var recordedErrors = recordedDecoder.StandardError.ReadToEndAsync(); await recordedDecoder.WaitForExitAsync();
    Check(recordedDecoder.ExitCode == 0 && (await recordedErrors) == "", "recorded video and sound decode through the end");
    // A phone credential cannot read over the LAN-facing interface.
    var denied = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
    var lanRead = $"rtsp://phone:{password}@{receiver.Host}:{uri.Port}{uri.AbsolutePath}";
    foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-rtsp_transport", "tcp", "-i", lanRead, "-frames:v", "1", "-f", "null", "-" }) denied.ArgumentList.Add(arg);
    using var unauthorizedReader = Process.Start(denied)!;
    var deniedErrors = unauthorizedReader.StandardError.ReadToEndAsync();
    await unauthorizedReader.WaitForExitAsync(limit.Token);
    Check(unauthorizedReader.ExitCode != 0 && (await deniedErrors).Contains("401"), "publisher credential cannot read");
    var release = new HttpRequestMessage(HttpMethod.Post, "/api/release") { Content = JsonContent.Create(new { }) };
    await receiver.StartRecordingAsync(recordingRoot);
    await Task.Delay(2500);
    var rotated = new HttpRequestMessage(HttpMethod.Get, "/api/control?enabled=true&width=2400&height=1088");
    rotated.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
    using (await client.SendAsync(rotated)) { }
    await receiver.PollAsync();
    await Task.Delay(2500);
    release.Headers.Add("X-Session-Key", j.GetProperty("controlToken").GetString());
    Check((await client.SendAsync(release)).IsSuccessStatusCode, "paired phone can stop");
    Check(!receiver.Recording.Active && receiver.Recording.Files.Length > 0, "ending projection also finalizes the current recording");
    Check(receiver.Recording.Files.Length == 2, "rotating during recording creates a separate part for each phone aspect ratio");
    var recordedSizes = new List<string>();
    foreach (var file in receiver.Recording.Files)
    {
        var sizeStart = new ProcessStartInfo("ffprobe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "json", file }) sizeStart.ArgumentList.Add(arg);
        using var sizeProbe = Process.Start(sizeStart)!;
        using var sizeResult = JsonDocument.Parse(await sizeProbe.StandardOutput.ReadToEndAsync()); await sizeProbe.WaitForExitAsync();
        var size = sizeResult.RootElement.GetProperty("streams")[0];
        recordedSizes.Add($"{size.GetProperty("width").GetInt32()}x{size.GetProperty("height").GetInt32()}");
    }
    Check(recordedSizes.SequenceEqual(new[] { "580x1280", "1280x580" }), "portrait and landscape parts use their own crop geometry");
    Check(!receiver.Recording.Files.Contains(saved[0]) && System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(saved[0])).SequenceEqual(firstRecordingHash), "a second recording preserves the first and reports only its own files");
    Check(File.ReadAllBytes(existingFile).SequenceEqual(existingBytes), "disconnect preserves unrelated root videos");
    Check(!Directory.EnumerateDirectories(receiver.Recording.DirectoryPath).Any(), "ending projection leaves only finalized recordings");
    Check(receiver.PairUri != original, "stopping rotates QR and stream credentials");
    Check(receiver.ScreenSize == (0, 0), "ending projection clears old screen geometry");
    Check(!receiver.Browser.Supported && receiver.Browser.State == "off", "ending projection clears browser state");
    Check(!receiver.SendControl(new ControlCommand("home")), "stopped session cannot control phone");
    Check((await client.PostAsJsonAsync("/api/pair", new { token })).StatusCode == HttpStatusCode.Conflict, "old QR rejected after stop");
}
finally { if (!source.HasExited) source.Kill(true); await source.WaitForExitAsync(); }
Console.WriteLine("Receiver integration checks completed.");

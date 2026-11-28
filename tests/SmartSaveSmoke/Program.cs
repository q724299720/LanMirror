using System.Text.Json;
using LanMirror;

void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
void Reject(Action action, string name) { try { action(); } catch (Exception e) when (e is IOException or InvalidDataException) { Check(true, name); return; } throw new Exception("FAIL: " + name); }
var id = "6961737553342991651";
var videoUrl = "https://v1.douyinvod.com/example.mp4";
var video = new DouyinMedia(id, "video", "test", [new Uri(videoUrl)]);
var images = new DouyinMedia(id, "images", "gallery", [new Uri("https://p3.douyinpic.com/one.webp"), new Uri("https://p3.douyinpic.com/two.webp")]);
Check(DouyinDownload.ValidMedia(images) && images.Files.Length == 2, "gallery manifest retains image order and count");
Check(!DouyinDownload.ValidMedia(video with { Id = "../bad" }), "invalid post identity rejected");
Check(!DouyinDownload.ValidMedia(video with { Files = [] }), "empty manifest rejected");
Check(DouyinDownload.ShareUri("分享文字 https://v.douyin.com/abc/ 复制此链接").Host == "v.douyin.com", "share text extracts the Douyin URL");
Reject(() => DouyinDownload.ShareUri("https://douyin.com.attacker.example/video/123"), "lookalike share host rejected");
foreach (var uri in new[] { "http://www.douyin.com/video/1", "https://127.0.0.1/video", "https://u:p@www.douyin.com/video/1", "https://www.douyin.com:9997/", "https://evil.example/x.mp4" })
    Check(!DouyinDownload.Allowed(new Uri(uri), true), "unsafe URL rejected: " + new Uri(uri).Host);
Check(DouyinDownload.ValidMedia(video), "native video manifest accepted");
Check(!DouyinDownload.ValidMedia(video with { Files = [new Uri("https://evil.example/movie.mp4")] }), "native manifest cannot target an arbitrary host");
Check(DouyinDownload.SanitizeFileNamePart("  hello/world:test*2026?  ") == "helloworldtest2026", "filename sanitizer removes illegal path characters");
Check(new ControlCommand("scroll", 0.5, 0.5, Dy: 1).Valid() && !new ControlCommand("scroll", 0.5, 0.5, Dy: 0).Valid(), "scroll command validation");
Check(new ControlCommand("text", Text: "你好世界").Valid() && !new ControlCommand("text", Text: "").Valid(), "text input command validation");
Check(new ControlCommand("browse-config", Seconds: 30).Valid() && !new ControlCommand("browse-config", Seconds: 2).Valid(), "browse-config seconds bounds");
Check(new ControlCommand("bitrate", Bitrate: 6_500_000).Valid() && !new ControlCommand("bitrate", Bitrate: 100).Valid(), "bitrate command bounds");
Check(new ControlCommand("pinch", 0.5, 0.5, Dy: 1).Valid() && new ControlCommand("recents").Valid() && new ControlCommand("notifications").Valid() && new ControlCommand("vol-up").Valid() && new ControlCommand("vol-down").Valid(), "extended navigation, volume and pinch commands valid");
Check(new ControlCommand("pull-file", RequestId: Guid.NewGuid().ToString("N"), Text: "photo.jpg").Valid() && !new ControlCommand("pull-file", RequestId: "bad", Text: "a").Valid(), "pull-file command validation");
var tempRoot = Path.Combine(Path.GetTempPath(), "lanmirror-smoke-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(tempRoot);
try
{
    var sampleFile = Path.Combine(tempRoot, "demo.mp4");
    File.WriteAllBytes(sampleFile, [1, 2, 3]);
    var histPath = Path.Combine(tempRoot, "history.json");
    var hist = new SaveHistory(histPath);
    hist.Add(new SaveRecord(id, "video", "demo", [sampleFile], DateTimeOffset.UtcNow));
    Check(hist.FindExisting(id) is not null, "save history detects existing saved item");
    File.Delete(sampleFile);
    Check(hist.FindExisting(id) is null, "save history allows redownload if saved file was deleted");
    var trustPath = Path.Combine(tempRoot, "trusted.json");
    var trusted = new TrustedDevices(trustPath);
    trusted.Trust("dev-1", "TestPhone");
    Check(trusted.IsTrusted("dev-1") && new TrustedDevices(trustPath).IsTrusted("dev-1"), "trusted devices persist across reloads");
}
finally { Directory.Delete(tempRoot, true); }
if (args.Length > 0 && args[0] == "--manifest")
{
    var media = JsonSerializer.Deserialize<DouyinMedia>(File.ReadAllText(args[1]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    Check(DouyinDownload.ValidMedia(media), "actual Android parser manifest validated");
    using var downloader = new DouyinDownload();
    var files = await downloader.SaveAsync(media, args[2], null, CancellationToken.None);
    Check(files.Length == media.Files.Length && files.All(f => new FileInfo(f).Length > 32), "all native-resolved media saved on Windows");
    if (media.Kind == "video") Check(files.All(f => Path.GetDirectoryName(f) == Path.GetFullPath(args[2])), "video download saves directly in the chosen root");
    Console.WriteLine("SAVED: " + Path.GetDirectoryName(files[0]));
}

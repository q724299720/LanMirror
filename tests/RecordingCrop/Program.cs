using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using LanMirror;

var release = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
Directory.SetCurrentDirectory(release);
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
async Task<string> Run(string name, params string[] arguments)
{
    var start = new ProcessStartInfo(Path.Combine(release, "media", name + ".exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync(); var errors = await stderr;
    if (process.ExitCode != 0) throw new Exception(errors);
    return await stdout;
}
async Task<string[]> Frames(string file, string? crop) => (await Run("ffmpeg", "-v", "error", "-i", file, "-map", "0:v:0",
    "-vf", crop ?? "null", "-fps_mode", "passthrough", "-f", "framemd5", "-")).Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#')).Select(line => line.Split(',')[^1].Trim()).ToArray();

foreach (var (name, screenW, screenH, width, height, left, top) in new[] {
    ("portrait", 1088, 2400, 580, 1280, 350, 0),
    ("landscape", 2400, 1088, 1280, 580, 0, 350),
    ("square", 1280, 1280, 1280, 1280, 0, 0) })
{
    var original = Path.Combine(output, name + "-original.mp4"); var saved = Path.Combine(output, name + ".mp4");
    await Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate=10,drawbox=x=0:y=0:w=iw:h=120:color=black:t=fill,pad=1280:1280:{left}:{top}:black", "-f", "lavfi", "-i", "sine=sample_rate=48000",
        "-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "libopus", "-y", original);
    File.Copy(original, saved, true);
    await RecordingCrop.ApplyAsync(saved, screenW, screenH);
    using var probe = JsonDocument.Parse(await Run("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "json", saved));
    var frame = probe.RootElement.GetProperty("streams")[0];
    Check(frame.GetProperty("width").GetInt32() == width && frame.GetProperty("height").GetInt32() == height, name + " keeps the phone aspect ratio");
    var expectedFrames = await Frames(original, $"crop={width}:{height}:{left}:{top}");
    var decodedFrames = await Frames(saved, null);
    Check(expectedFrames.SequenceEqual(decodedFrames), name + " decoded pixels match exactly, including genuine black content");
    Check(await Run("ffmpeg", "-v", "error", "-i", original, "-map", "0:a:0", "-c", "copy", "-f", "hash", "-") ==
        await Run("ffmpeg", "-v", "error", "-i", saved, "-map", "0:a:0", "-c", "copy", "-f", "hash", "-"), name + " preserves encoded audio bytes");
    if (name == "square") Check(Hash(original) == Hash(saved), "an already matching frame is left byte-for-byte unchanged");
}
if (args.Length > 2)
{
    var source = Path.GetFullPath(args[2]); var sourceHash = Hash(source);
    var saved = Path.Combine(output, "real-recording.mp4"); File.Copy(source, saved, true);
    await RecordingCrop.ApplyAsync(saved, 1088, 2400);
    var expected = await Frames(source, "crop=580:1280:350:0"); var actual = await Frames(saved, null);
    Check(expected.SequenceEqual(actual), "real recording retains every visible frame pixel without recompression");
    Check(await Run("ffmpeg", "-v", "error", "-i", source, "-map", "0:a:0", "-c", "copy", "-f", "hash", "-") ==
        await Run("ffmpeg", "-v", "error", "-i", saved, "-map", "0:a:0", "-c", "copy", "-f", "hash", "-"), "real recording retains every encoded audio packet");
    Check(Hash(source) == sourceHash, "the existing user recording remains unchanged");
}
var failed = Path.Combine(output, "missing-tool.mp4");
File.Copy(Path.Combine(output, "portrait-original.mp4"), failed, true); var originalHash = Hash(failed);
var empty = Path.Combine(output, "empty-tools"); Directory.CreateDirectory(empty); Directory.SetCurrentDirectory(empty);
try { await RecordingCrop.ApplyAsync(failed, 1088, 2400); throw new Exception("Missing tool accepted"); }
catch (IOException) { Check(Hash(failed) == originalHash, "missing tools preserve the original recording"); }
finally { Directory.SetCurrentDirectory(release); }

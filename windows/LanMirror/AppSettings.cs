using System.Text.Json;

namespace LanMirror;

public sealed class AppSettings
{
    public double Volume { get; set; } = 1.0;
    public int Bitrate { get; set; } = 4_000_000;
    public bool LowLatencyMode { get; set; } = true;
    public bool PreferUdpLan { get; set; }
    public bool AutoBitrate { get; set; } = true;
    public bool WatchClipboardLinks { get; set; }
    public bool SyncPhoneClipboard { get; set; } = true;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool AutoDimOnConnect { get; set; }
    public bool SkipDuplicates { get; set; } = true;
    public bool IncludeTitleInFilename { get; set; }
    public bool SaveCaptionTxt { get; set; }
    public int BrowseSeconds { get; set; } = 15;
    public int NextHotkey { get; set; }
    public int PauseHotkey { get; set; }
    public int BossHotkey { get; set; }
    public bool MinimizeToTray { get; set; }
    public string ArchiveMode { get; set; } = "none";
    public int MaxRecordingMinutes { get; set; }
    public int RecordSegmentMinutes { get; set; } = 30;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                if (loaded is not null)
                {
                    loaded.Volume = Math.Clamp(loaded.Volume, 0.0, 1.0);
                    loaded.Bitrate = Math.Clamp(loaded.Bitrate, 500_000, 16_000_000);
                    loaded.BrowseSeconds = Math.Clamp(loaded.BrowseSeconds, 3, 120);
                    loaded.MaxRecordingMinutes = Math.Clamp(loaded.MaxRecordingMinutes, 0, 360);
                    loaded.RecordSegmentMinutes = Math.Clamp(loaded.RecordSegmentMinutes, 5, 180);
                    if (loaded.ArchiveMode is not ("none" or "date" or "type" or "date-type")) loaded.ArchiveMode = "none";
                    return loaded;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new AppSettings();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public sealed record SaveRecord(string Id, string Kind, string Title, string[] Files, DateTimeOffset SavedAt, string ShareText = "");

public sealed class SaveHistory
{
    private readonly string path;
    private readonly object gate = new();
    private readonly List<SaveRecord> items = [];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public SaveHistory(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<List<SaveRecord>>(File.ReadAllText(path), Json);
                if (loaded is not null) items.AddRange(loaded);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public SaveRecord? FindExisting(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (gate)
        {
            var found = items.FirstOrDefault(r => r.Id == id);
            if (found is null) return null;
            return found.Files.Any(File.Exists) ? found : null;
        }
    }

    public void Add(SaveRecord record)
    {
        lock (gate)
        {
            items.RemoveAll(r => r.Id == record.Id);
            items.Insert(0, record);
            if (items.Count > 500) items.RemoveRange(500, items.Count - 500);
            Persist();
        }
    }

    public void Remove(string id)
    {
        lock (gate)
        {
            if (items.RemoveAll(r => r.Id == id) > 0) Persist();
        }
    }

    public void Clear()
    {
        lock (gate) { items.Clear(); Persist(); }
    }

    public SaveRecord[] Snapshot()
    {
        lock (gate) return items.ToArray();
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(items, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class TrustedDevices
{
    private readonly string path;
    private readonly object gate = new();
    private readonly Dictionary<string, string> devices = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public TrustedDevices(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), Json);
                if (loaded is not null)
                    foreach (var kv in loaded) devices[kv.Key] = kv.Value;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public int Count { get { lock (gate) return devices.Count; } }

    public bool IsTrusted(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (gate) return devices.ContainsKey(deviceId);
    }

    public void Trust(string deviceId, string name)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (gate)
        {
            devices[deviceId] = string.IsNullOrWhiteSpace(name) ? deviceId : name.Trim();
            Persist();
        }
    }

    public void Clear()
    {
        lock (gate) { devices.Clear(); Persist(); }
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(devices, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

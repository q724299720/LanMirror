using LanMirror;

int passed = 0;
int failed = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.Error.WriteLine($"[FAIL] {name}");
    }
}

// 1. AbrController tests
{
    var abr = new AbrController(6_500_000);
    var bad = new PlaybackStats(45, 220, 0.5, 240, 0, 0);
    Assert(abr.Observe(bad) is null, "ABR ignores single congestion tick");
    Assert(abr.Observe(bad) is null, "ABR ignores two congestion ticks");
    var steppedDown = abr.Observe(bad);
    Assert(steppedDown == 5_000_000 && abr.IsSteppedDown, "ABR steps down after 3 congested ticks");

    var good = new PlaybackStats(60, 35, 0.4, 42, 0, 0);
    int? steppedUp = null;
    for (int i = 0; i < 15; i++) steppedUp = abr.Observe(good);
    Assert(steppedUp == 6_500_000 && !abr.IsSteppedDown, "ABR recovers to ceiling after 15 stable ticks");

    abr.SetCeiling(10_000_000);
    Assert(abr.CurrentBitrate == 10_000_000 && abr.CeilingBitrate == 10_000_000, "ABR ceiling update resets bitrate");
}

// 2. UpdateChecker tests
{
    Assert(UpdateChecker.TryParseVersion("v1.2.3", out var v1) && v1 == new Version(1, 2, 3), "UpdateChecker parses vX.Y.Z");
    Assert(UpdateChecker.TryParseVersion("1.0.2-beta", out var v2) && v2 == new Version(1, 0, 2), "UpdateChecker strips prerelease suffix");
    Assert(!UpdateChecker.TryParseVersion("invalid", out _), "UpdateChecker rejects invalid tag");
    Assert(UpdateChecker.IsNewer(new Version(1, 0, 1, 0), new Version(1, 0, 2)), "UpdateChecker detects newer patch");
    Assert(!UpdateChecker.IsNewer(new Version(1, 0, 1, 0), new Version(1, 0, 1)), "UpdateChecker ignores equal version");
}

// 3. DouyinDownload.TryShareUri tests
{
    Assert(DouyinDownload.TryShareUri("复制打开抖音 https://v.douyin.com/iRNBho6u/ 看看", out var u) && u?.Host == "v.douyin.com", "TryShareUri extracts short Douyin link");
    Assert(!DouyinDownload.TryShareUri("https://example.com/video/123", out _), "TryShareUri rejects non-Douyin domain");
    Assert(!DouyinDownload.TryShareUri("just plain text", out _), "TryShareUri returns false for plain text");
}

// 4. ControlCommand validation tests
{
    Assert(new ControlCommand("reorient").Valid(), "ControlCommand accepts reorient");
    Assert(new ControlCommand("capture", RequestId: Guid.NewGuid().ToString("N")).Valid(), "ControlCommand accepts capture");
    Assert(new ControlCommand("bitrate", Bitrate: 10_000_000).Valid(), "ControlCommand accepts 10 Mbps bitrate");
    Assert(new ControlCommand("bitrate", Bitrate: 16_000_000).Valid(), "ControlCommand accepts 16 Mbps bitrate");
    Assert(!new ControlCommand("bitrate", Bitrate: 20_000_000).Valid(), "ControlCommand rejects out-of-range bitrate");
}

// 5. AppSettings round-trip test
{
    var tempPath = Path.Combine(Path.GetTempPath(), $"lanmirror-settings-test-{Guid.NewGuid():N}.json");
    try
    {
        var s = new AppSettings
        {
            Bitrate = 10_000_000,
            LowLatencyMode = true,
            PreferUdpLan = true,
            AutoBitrate = true,
            WatchClipboardLinks = true,
            SyncPhoneClipboard = false,
            CheckUpdatesOnStartup = false
        };
        s.Save(tempPath);
        var loaded = AppSettings.Load(tempPath);
        Assert(loaded.Bitrate == 10_000_000 && loaded.PreferUdpLan && loaded.WatchClipboardLinks && !loaded.SyncPhoneClipboard && !loaded.CheckUpdatesOnStartup,
            "AppSettings persists and reloads all new flags");
    }
    finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
}

// 6. DouyinSaveQueue dedup, retry, and completion test
{
    int resolveCalls = 0;
    var savedRecords = new List<SaveRecord>();
    using var queue = new DouyinSaveQueue(
        resolveAsync: async (share, ct) =>
        {
            await Task.Delay(20, ct);
            var call = Interlocked.Increment(ref resolveCalls);
            if (call == 1) throw new IOException("simulated transient error");
            return new ContentInspection("req1", "video", share, "",
                new DouyinMedia("7123456789012345678", "video", "测试视频", [new Uri("https://v.douyin.com/fake.mp4")]));
        },
        downloadAsync: async (media, share, progress, onPercent, ct) =>
        {
            onPercent(50);
            await Task.Delay(20, ct);
            onPercent(100);
            return ["C:\\fake\\test.mp4"];
        },
        findExisting: _ => null,
        shouldSkipDuplicates: () => true,
        recordSaved: rec => savedRecords.Add(rec),
        maxConcurrency: 2);

    var first = queue.Enqueue("看看 https://v.douyin.com/abc12345/");
    var dup = queue.Enqueue("重复 https://v.douyin.com/abc12345/");
    Assert(first.Enqueued && !dup.Enqueued, "DouyinSaveQueue deduplicates active URL in queue");

    var deadline = DateTime.UtcNow.AddSeconds(8);
    while (DateTime.UtcNow < deadline && queue.Summary().Completed == 0 && queue.Summary().Failed == 0)
        await Task.Delay(50);

    var summary = queue.Summary();
    Assert(summary.Completed == 1 && resolveCalls == 2 && savedRecords.Count == 1,
        $"DouyinSaveQueue auto-retries transient resolve error and completes (completed={summary.Completed}, calls={resolveCalls})");
}

Console.WriteLine($"\nTOTAL: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

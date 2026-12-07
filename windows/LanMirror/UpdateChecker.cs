using System.Text.Json;

namespace LanMirror;

public sealed record ReleaseUpdate(string Tag, Version Version, string HtmlUrl);

public static class UpdateChecker
{
    private const string LatestReleaseApi = "https://api.github.com/repos/q724299720/LanMirror/releases/latest";

    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var clean = tag.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        if (!Version.TryParse(clean, out var parsed) || parsed is null) return false;
        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build));
        return true;
    }

    public static bool IsNewer(Version current, Version candidate)
    {
        var cur = new Version(Math.Max(0, current.Major), Math.Max(0, current.Minor), Math.Max(0, current.Build));
        var next = new Version(Math.Max(0, candidate.Major), Math.Max(0, candidate.Minor), Math.Max(0, candidate.Build));
        return next > cur;
    }

    public static async Task<ReleaseUpdate?> CheckLatestAsync(Version currentVersion, CancellationToken ct)
    {
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LanMirror-UpdateCheck");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await client.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            if (!TryParseVersion(tag, out var latest) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
                return null;
            return IsNewer(currentVersion, latest) ? new ReleaseUpdate(tag, latest, url) : null;
        }
        catch
        {
            return null;
        }
    }
}

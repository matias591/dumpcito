using System.Text.Json;

namespace Dumpcito.Core.Updates;

/// Version compare and release-feed parsing for the self-updater. Twin of Sources/BuddyCore/Updates.swift;
/// both run spec/update-cases.json.
public static class UpdateFeed
{
    public const string Repo = "matias591/dumpcito";
    public const string LatestUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
    const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";

    /// "v1.2.3", "1.2", "1.2.3-beta.1" parse; anything else is null.
    public static int[]? ParseVersion(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var cut = s.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0) s = s[..cut];
        var parts = s.Split('.');
        var nums = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out nums[i])) return null;
        return nums;
    }

    public static int Compare(int[] a, int[] b)
    {
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0; var y = i < b.Length ? b[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return 0;
    }

    /// True when remote parses and is strictly newer than local. An unparseable local (a dev build) counts as 0.
    public static bool IsNewer(string? remote, string? local)
    {
        var r = ParseVersion(remote);
        return r != null && Compare(r, ParseVersion(local) ?? new[] { 0 }) > 0;
    }

    public sealed record Release(string Version, string Tag, Dictionary<string, string> Assets);

    /// Parses GitHub's "latest release" JSON. Drafts, prereleases, bad tags and foreign asset URLs yield null or are dropped.
    public static Release? ParseRelease(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var o = d.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return null;
            if (o.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True) return null;
            if (o.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True) return null;
            if (!o.TryGetProperty("tag_name", out var t) || t.ValueKind != JsonValueKind.String) return null;
            var tag = t.GetString()!;
            var v = ParseVersion(tag);
            if (v == null) return null;
            var assets = new Dictionary<string, string>();
            if (o.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var a in arr.EnumerateArray())
                {
                    if (!a.TryGetProperty("name", out var n) || !a.TryGetProperty("browser_download_url", out var u)) continue;
                    var name = n.GetString(); var url = u.GetString();
                    if (name != null && url != null && url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) assets[name] = url;
                }
            return new Release(string.Join('.', v), tag, assets);
        }
        catch (JsonException) { return null; }
    }

    /// The first 64-hex-digit token in a `sha256sum` line, lowercased.
    public static string? ParseSha256(string? text)
    {
        foreach (var tok in (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = tok.ToLowerInvariant();
            if (t.Length == 64 && t.All(Uri.IsHexDigit)) return t;
        }
        return null;
    }
}

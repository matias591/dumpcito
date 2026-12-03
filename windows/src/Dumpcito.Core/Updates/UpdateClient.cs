using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;

namespace Dumpcito.Core.Updates;

/// Checks the latest GitHub release and stages a verified download. Platform code decides how to install it.
/// Nothing is sent but the GitHub request itself.
public sealed class UpdateClient
{
    public sealed record Staged(string Version, string File);

    static readonly HttpClient Http = Make();
    static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Dumpcito/" + CurrentVersion);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// The running app's version (stamped from the release tag at build time).
    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
            var plus = v.IndexOf('+');
            return plus >= 0 ? v[..plus] : v;
        }
    }

    /// Returns the newer release, or null when up to date. Throws on network or feed errors.
    public async Task<UpdateFeed.Release?> CheckAsync(CancellationToken ct = default)
    {
        var json = await Http.GetStringAsync(UpdateFeed.LatestUrl, ct);
        var rel = UpdateFeed.ParseRelease(json);
        return rel != null && UpdateFeed.IsNewer(rel.Version, CurrentVersion) ? rel : null;
    }

    /// Downloads `assetName`, verifies it against `<assetName>.sha256` from the same release, and saves it under `dir`.
    public async Task<string> DownloadVerifiedAsync(UpdateFeed.Release rel, string assetName, string dir, CancellationToken ct = default)
    {
        if (!rel.Assets.TryGetValue(assetName, out var url) || !rel.Assets.TryGetValue(assetName + ".sha256", out var shaUrl))
            throw new InvalidOperationException("Release " + rel.Tag + " has no " + assetName);
        var expected = UpdateFeed.ParseSha256(await Http.GetStringAsync(shaUrl, ct)) ?? throw new InvalidOperationException("Bad checksum file");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, assetName);
        await using (var src = await Http.GetStreamAsync(url, ct))
        await using (var dst = File.Create(file)) await src.CopyToAsync(dst, ct);
        await using var read = File.OpenRead(file);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(read, ct)).ToLowerInvariant();
        if (actual != expected) { try { File.Delete(file); } catch { } throw new InvalidOperationException("Download did not match its checksum"); }
        return file;
    }

    /// Extracts one file from a downloaded zip.
    public static string ExtractFile(string zip, string entryName, string destDir)
    {
        using var z = ZipFile.OpenRead(zip);
        var e = z.GetEntry(entryName) ?? throw new InvalidOperationException(entryName + " is not in the download");
        Directory.CreateDirectory(destDir);
        var path = Path.Combine(destDir, entryName);
        e.ExtractToFile(path, overwrite: true);
        return path;
    }
}

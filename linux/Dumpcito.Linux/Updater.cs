using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dumpcito.Core.Updates;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

/// Checks the latest GitHub release, downloads the checksum-verified .deb, and installs it through pkexec (a normal password prompt).
/// If pkexec is missing it opens the release page instead.
public sealed class Updater
{
    const string DebAsset = "Dumpcito-Linux.deb";
    readonly UpdateClient client = new();
    bool busy;
    string? deb;
    public string? ReadyVersion { get; private set; }
    public static string ReleasesPage => "https://github.com/" + UpdateFeed.Repo + "/releases/latest";

    static string StageDir => Path.Combine(WorkStore.DefaultDataDir, "update");
    static bool IsInstalledCopy => (Environment.ProcessPath ?? "").StartsWith("/opt/dumpcito/", StringComparison.Ordinal);

    /// Null when a newer version is now ready, otherwise a one-line note for the menu.
    public async Task<string?> CheckAsync()
    {
        if (ReadyVersion != null) return null;
        if (!IsInstalledCopy) return "Run the installed copy to update";
        if (busy) return "Already checking";
        busy = true;
        try
        {
            var rel = await client.CheckAsync();
            if (rel == null) return "You are on the latest version (" + UpdateClient.CurrentVersion + ")";
            try { if (Directory.Exists(StageDir)) Directory.Delete(StageDir, true); } catch { }
            var file = await client.DownloadVerifiedAsync(rel, DebAsset, StageDir);
            using (var f = File.OpenRead(file))
            {
                var magic = new byte[8];
                if (f.Read(magic, 0, 8) != 8 || System.Text.Encoding.ASCII.GetString(magic) != "!<arch>\n") throw new InvalidOperationException("The download is not a .deb package");
            }
            deb = file; ReadyVersion = rel.Version;
            return null;
        }
        catch (Exception e) { return "Could not check: " + e.Message; }
        finally { busy = false; }
    }

    static bool HasPkexec() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Any(d => File.Exists(Path.Combine(d, "pkexec")));

    /// Returns an error message, or null when the new version was installed and started (the caller then quits).
    public async Task<string?> InstallAsync()
    {
        if (deb == null || !File.Exists(deb)) return "No update is ready";
        if (!HasPkexec()) { Ui.OpenUrl(ReleasesPage); return "Opened the release page: install the .deb from there"; }
        try
        {
            var psi = new ProcessStartInfo("pkexec") { UseShellExecute = false, RedirectStandardError = true };
            foreach (var a in new[] { "apt-get", "install", "-y", deb }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("pkexec did not start");
            var err = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode == 126 || p.ExitCode == 127) return "The password prompt was cancelled";
            if (p.ExitCode != 0) return "Install failed (" + p.ExitCode + "): " + err.Trim().Split('\n').LastOrDefault();
            var psi2 = new ProcessStartInfo("/opt/dumpcito/Dumpcito", "--after-update") { UseShellExecute = false };
            Process.Start(psi2);
            return null;
        }
        catch (Exception e) { return "Could not install the update: " + e.Message; }
    }
}

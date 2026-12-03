using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Dumpcito.Core.Updates;

namespace Dumpcito.App;

/// Checks the latest GitHub release, stages a checksum-verified Dumpcito.exe, and swaps it in on request.
/// A running exe cannot be overwritten but can be renamed, so the install is: rename the running exe to .old, move the new one in, start it.
public sealed class Updater
{
    readonly UpdateClient client = new();
    bool busy;
    string? staged;
    public string? ReadyVersion { get; private set; }

    static string StageDir => Path.Combine(Path.GetDirectoryName(AgentConnector.InstalledExe)!, "update");

    /// Leftover from the previous update, deleted at startup.
    public static void CleanOld()
    {
        try { var old = AgentConnector.InstalledExe + ".old"; if (File.Exists(old)) File.Delete(old); } catch { }
        try { if (Directory.Exists(StageDir) && !Directory.EnumerateFileSystemEntries(StageDir).GetEnumerator().MoveNext()) Directory.Delete(StageDir); } catch { }
    }

    /// Returns a one-line note for the menu: null when a newer version is now ready, otherwise why not.
    public async Task<string?> CheckAsync()
    {
        if (ReadyVersion != null) return null;
        if (!SelfInstaller.IsInstalled()) return "Run the installed copy to update";
        if (busy) return "Already checking";
        busy = true;
        try
        {
            var rel = await client.CheckAsync();
            if (rel == null) return "You are on the latest version (" + UpdateClient.CurrentVersion + ")";
            try { if (Directory.Exists(StageDir)) Directory.Delete(StageDir, true); } catch { }
            var zip = await client.DownloadVerifiedAsync(rel, "Dumpcito-windows-x64.zip", StageDir);
            var exe = UpdateClient.ExtractFile(zip, "Dumpcito.exe", StageDir);
            try { File.Delete(zip); } catch { }
            using (var f = File.OpenRead(exe))
                if (f.Length < 1_000_000 || f.ReadByte() != 'M' || f.ReadByte() != 'Z') throw new InvalidOperationException("The download is not a Windows program");
            staged = exe; ReadyVersion = rel.Version;
            return null;
        }
        catch (Exception e) { return "Could not check: " + e.Message; }
        finally { busy = false; }
    }

    /// Swaps the files and starts the new copy. Returns an error message, or null when the new copy was started (the caller then quits).
    public string? Install()
    {
        if (staged == null || !File.Exists(staged)) return "No update is ready";
        var cur = AgentConnector.InstalledExe; var old = cur + ".old";
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(cur, old);
            File.Move(staged, cur);
        }
        catch (Exception e)
        {
            try { if (!File.Exists(cur) && File.Exists(old)) File.Move(old, cur); } catch { }
            return "Could not install the update: " + e.Message;
        }
        try
        {
            // The new copy waits for this one to release the single-instance mutex.
            Process.Start(new ProcessStartInfo(cur, "--after-update") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(cur)! });
            return null;
        }
        catch (Exception e) { return "Updated, but could not restart: " + e.Message; }
    }
}

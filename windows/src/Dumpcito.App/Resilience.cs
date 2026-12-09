using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Dumpcito.App;

/// Keeps Dumpcito always on: logs every unexpected error to crash.log, survives UI-thread errors, and a small
/// watchdog process restarts the app if it ever dies abnormally. Quit (and updates) exit with code 0 and are respected.
public static class Resilience
{
    static string Dir => Path.GetDirectoryName(AgentConnector.InstalledExe)!;
    public static string LogPath => Path.Combine(Dir, "crash.log");

    public static void Log(string where, Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 200_000) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:u} [{where}] v{Dumpcito.Core.Updates.UpdateClient.CurrentVersion} {e}\n\n");
        }
        catch { }
    }

    public static void Install(System.Windows.Application app)
    {
        // A bad timer tick or event handler on the UI thread must not take the app down.
        app.DispatcherUnhandledException += (_, a) => { Log("ui", a.Exception); a.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log("task", a.Exception); a.SetObserved(); };
        // Truly fatal errors cannot be stopped; the watchdog restarts the app.
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log("fatal", a.ExceptionObject as Exception);
    }

    /// Starts the watchdog for this process (not when already supervised, not for `dotnet Dumpcito.dll`).
    public static void StartWatchdog(string[] args)
    {
        try
        {
            if (Array.IndexOf(args, "--supervised") >= 0 || Environment.GetEnvironmentVariable("DUMPCITO_NO_WATCHDOG") != null) return;
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;
            Process.Start(new ProcessStartInfo(exe, $"--watchdog {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        }
        catch (Exception e) { Log("watchdog-start", e); }
    }

    /// `Dumpcito.exe --watchdog <pid>`: waits for the app; on an abnormal exit starts it again (at most 5 times in 10 minutes).
    public static int Watch(string[] args)
    {
        try
        {
            var i = Array.IndexOf(args, "--watchdog");
            if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return 0;
            var exe = Environment.ProcessPath!;
            int code;
            using (var p = Process.GetProcessById(pid)) { p.WaitForExit(); code = p.ExitCode; }
            var starts = new System.Collections.Generic.Queue<DateTime>();
            while (code != 0)
            {
                var now = DateTime.UtcNow;
                while (starts.Count > 0 && now - starts.Peek() > TimeSpan.FromMinutes(10)) starts.Dequeue();
                if (starts.Count >= 5) { Log("watchdog", new Exception("Giving up: Dumpcito stopped 5 times in 10 minutes (last exit code " + code + ")")); return 1; }
                starts.Enqueue(now);
                Log("watchdog", new Exception("Dumpcito exited with code " + code + "; restarting"));
                System.Threading.Thread.Sleep(2000);
                using var child = Process.Start(new ProcessStartInfo(exe, "--supervised") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
                if (child == null) return 1;
                child.WaitForExit();
                code = child.ExitCode;
            }
        }
        catch (ArgumentException) { /* the app was already gone */ }
        catch (Exception e) { Log("watchdog", e); }
        return 0;
    }

    // ---- the logo ----

    /// The Dumpcito logo (embedded dumpcito.ico) at the requested size, for the tray.
    public static System.Drawing.Icon TrayIcon()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("dumpcito.ico");
            if (s != null) return new System.Drawing.Icon(s, System.Windows.Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception e) { Log("icon", e); }
        return System.Drawing.SystemIcons.Application;
    }

    /// The logo as a WPF window icon (title bar and taskbar).
    public static BitmapFrame? WindowIcon()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("dumpcito.ico");
            if (s == null) return null;
            var dec = new IconBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var best = dec.Frames[0];
            foreach (var f in dec.Frames) if (f.PixelWidth >= 48 && (best.PixelWidth < 48 || f.PixelWidth < best.PixelWidth)) best = f;
            best.Freeze();
            return best;
        }
        catch { return null; }
    }
}

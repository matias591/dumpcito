using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

public static class Program
{
    public static bool Smoke { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Claude Code's PreToolUse guard: before any Avalonia init, one JSON line out, always exit 0.
        if (args.Contains("--tool-guard"))
        {
            var line = WorkCliRunner.ToolGuardLine(args);
            using var stdout = Console.OpenStandardOutput();
            var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
            stdout.Write(bytes, 0, bytes.Length);
            stdout.Flush();
            return 0;
        }

        if (args.Contains("--work-run"))
            return WorkCliRunner.WorkRun(args, Environment.ProcessPath ?? "/opt/dumpcito/Dumpcito", Console.WriteLine);

        Smoke = args.Contains("--no-setup-smoke");

        // Single instance: an exclusive lock file under ~/.local/share/Dumpcito (released by the OS if we die).
        FileStream? lockFile = null;
        try
        {
            var dir = WorkStore.DefaultDataDir;
            Directory.CreateDirectory(dir);
            var name = Smoke ? "instance-smoke.lock" : "instance.lock";
            var path = Path.Combine(dir, name);
            // Started by the updater while the old copy is still shutting down: keep trying for a few seconds.
            var until = DateTime.UtcNow.AddSeconds(args.Contains("--after-update") ? 15 : 0);
            while (true)
            {
                try { lockFile = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); break; }
                catch (IOException) when (DateTime.UtcNow < until) { System.Threading.Thread.Sleep(300); }
            }
        }
        catch (IOException)
        {
            Console.Error.WriteLine("Dumpcito is already running (lock held in " + WorkStore.DefaultDataDir + "). Quit it first: pkill -x Dumpcito");
            return 0;
        }
        catch { /* cannot lock (read-only home?): run anyway */ }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // No window exists yet, so a startup failure would otherwise be invisible. Print it and keep a copy on disk.
            Console.Error.WriteLine("Dumpcito failed to start: " + ex);
            try { File.WriteAllText(Path.Combine(WorkStore.DefaultDataDir, "startup-error.log"), DateTime.Now.ToString("o") + "\n" + ex + "\n"); } catch { }
            return 1;
        }
        finally { lockFile?.Dispose(); }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

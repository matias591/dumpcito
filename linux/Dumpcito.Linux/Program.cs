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
            lockFile = new FileStream(Path.Combine(dir, name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) { return 0; } // already running
        catch { /* cannot lock (read-only home?): run anyway */ }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally { lockFile?.Dispose(); }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

using System;
using System.Linq;
using System.Threading;
using Dumpcito.Core;

namespace Dumpcito.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Claude Code's PreToolUse guard: handled before anything WPF/WinForms, one JSON line out, always exit 0.
        if (args.Contains("--tool-guard")) return WorkCli.ToolGuard(args);

        // `Dumpcito.exe --hook --tool <tool>`: the command the AI tools run. Never shows a window, always exits 0.
        if (args.Contains("--hook"))
        {
            var i = Array.IndexOf(args, "--tool");
            var tool = i >= 0 && i + 1 < args.Length ? args[i + 1] : "claude";
            AttentionHook.RunFromStdin(tool);
            return 0;
        }

        if (args.Contains("--work-run")) return WorkCli.WorkRun(args);
        if (args.Contains("--watchdog")) return Resilience.Watch(args);

        // Run from anywhere else: install to %LOCALAPPDATA%\Dumpcito and start that copy.
        if (!args.Contains("--no-install") && Environment.GetEnvironmentVariable("DUMPCITO_NO_INSTALL") == null
            && !SelfInstaller.IsInstalled() && SelfInstaller.InstallAndRelaunch()) return 0;

        using var single = new Mutex(true, @"Local\Dumpcito.SingleInstance", out var first);
        if (!first && args.Contains("--after-update"))
        {
            // Started by the updater while the old copy is still shutting down: wait for it to let go.
            try { first = single.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first) return 0;
        Updater.CleanOld();
        Resilience.StartWatchdog(args);

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        Resilience.Install(app);
        using var tray = new TrayController(app);
        try { tray.Start(); } catch (Exception e) { Resilience.Log("start", e); throw; }
        return app.Run();
    }
}

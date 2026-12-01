using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dumpcito.Core.Work;

namespace Dumpcito.App;

/// `--tool-guard <mode>` and `--work-run <check|scan|ask>`: no WPF, no WinForms.
public static class WorkCli
{
    public static int ToolGuard(string[] args)
    {
        var i = Array.IndexOf(args, "--tool-guard");
        var mode = i >= 0 && i + 1 < args.Length && args[i + 1] == "draft" ? "draft" : "read";
        string? input = null;
        try
        {
            var read = Task.Run(() =>
            {
                using var s = Console.OpenStandardInput();
                using var r = new System.IO.StreamReader(s, new UTF8Encoding(false));
                return r.ReadToEnd();
            });
            if (read.Wait(5000)) input = read.Result;
        }
        catch { }
        ConsoleOut.WriteLine(Dumpcito.Core.Work.ToolGuard.Handle(input, mode), allowConsole: false);
        return 0;
    }

    static string? Arg(string[] a, string name) { var i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    public static int WorkRun(string[] args)
    {
        var kind = Arg(args, "--work-run") ?? "check";
        var engine = new WorkEngine(new WorkStore(), Environment.ProcessPath ?? AgentConnector.InstalledExe);
        if (Arg(args, "--team") is { } team) engine.Settings.Team = team;
        engine.Initialize();
        void Out(string s) => ConsoleOut.WriteLine(s, allowConsole: true);
        try
        {
            if (engine.ClaudePath == null && engine.LocateClaude(true) == null) { Out("claude not found"); return 2; }
            var auth = engine.RefreshAuthAsync().GetAwaiter().GetResult();
            Out(auth.SignedIn ? $"signed in as {auth.Email} ({auth.OrgName}, {auth.Subscription})" : "not signed in");
            if (!auth.SignedIn) return 3;
            switch (kind)
            {
                case "check":
                {
                    var r = engine.CheckAsync().GetAwaiter().GetResult();
                    Out(r.Ok ? "ok: " + r.Text : "error: " + r.Error);
                    foreach (var s in Enum.GetValues<WorkSource>()) Out($"{ConnectorStatus.Label(s)}: {ConnectorStatus.Describe(engine.StatusOf(s))}");
                    return r.Ok ? 0 : 1;
                }
                case "scan":
                {
                    engine.Alert += a => Out($"alert {a.Kind} {a.Item?.Title ?? a.Meeting?.Title ?? a.Count.ToString()}");
                    var r = engine.ScanAsync(true).GetAwaiter().GetResult();
                    if (r == null) { Out("scan did not run"); return 1; }
                    Out(r.Ok ? "ok" : "error: " + r.Error);
                    Out(JsonSerializer.Serialize(engine.Snapshot(), WorkJson.Options));
                    return r.Ok ? 0 : 1;
                }
                case "ask":
                {
                    var q = Arg(args, "--question") ?? "What is on my calendar today?";
                    var r = engine.AskAsync(q, null, p => Out(p)).GetAwaiter().GetResult();
                    Out(r.Ok ? r.Text : "error: " + r.Error);
                    return r.Ok ? 0 : 1;
                }
                default: Out("usage: --work-run <check|scan|ask> [--team <id>] [--question <text>]"); return 2;
            }
        }
        catch (Exception e) { Out("error: " + e.Message); return 1; }
    }
}

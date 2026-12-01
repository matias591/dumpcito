using System.Text;
using System.Text.Json;

namespace Dumpcito.Core.Work;

/// Shared bodies of `--tool-guard` and `--work-run`. The apps only supply where stdout goes and their own exe path.
public static class WorkCliRunner
{
    public static string? Arg(string[] a, string name) { var i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    /// Reads stdin (5 s cap) and returns the one guard output line.
    public static string ToolGuardLine(string[] args)
    {
        var i = Array.IndexOf(args, "--tool-guard");
        var mode = i >= 0 && i + 1 < args.Length && args[i + 1] == "draft" ? "draft" : "read";
        string? input = null;
        try
        {
            var read = Task.Run(() =>
            {
                using var s = Console.OpenStandardInput();
                using var r = new StreamReader(s, new UTF8Encoding(false));
                return r.ReadToEnd();
            });
            if (read.Wait(5000)) input = read.Result;
        }
        catch { }
        return ToolGuard.Handle(input, mode);
    }

    public static int WorkRun(string[] args, string exePath, Action<string> Out)
    {
        var kind = Arg(args, "--work-run") ?? "check";
        var engine = new WorkEngine(new WorkStore(), exePath);
        if (Arg(args, "--team") is { } team) engine.Settings.Team = team;
        engine.Initialize();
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

/// `notify-send` argument lists (Linux desktop notifications).
public static class LinuxNotify
{
    /// With actions, `--wait` keeps notify-send alive and it prints the chosen action id on stdout.
    public static List<string> Args(string title, string body, bool high, IReadOnlyList<(string Id, string Label)> actions)
    {
        var a = new List<string> { "--app-name=Dumpcito", "--urgency=" + (high ? "critical" : "normal") };
        foreach (var (id, label) in actions) a.Add($"--action={id}={label}");
        if (actions.Count > 0) a.Add("--wait");
        a.Add("--"); a.Add(title); a.Add(body);
        return a;
    }
}

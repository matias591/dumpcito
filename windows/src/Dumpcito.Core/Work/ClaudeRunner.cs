using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dumpcito.Core.Work;

public sealed record McpServer(string Name, string Status);

public sealed record RunRequest(string ClaudePath, string Model, string GuardFile, string WorkDir, string Prompt, TimeSpan Timeout,
    string? SchemaJson = null, string? ResumeSession = null);

public sealed class RunResult
{
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public string Text { get; set; } = "";
    public JsonElement? Structured { get; set; }
    public string? SessionId { get; set; }
    public int Denials { get; set; }
    public long DurationMs { get; set; }
    public int ExitCode { get; set; }
    public bool TimedOut { get; set; }
    public List<McpServer> Servers { get; set; } = new();
}

/// Reads claude's stream-json output, one line at a time.
public sealed class StreamParser
{
    public List<McpServer> Servers { get; } = new();
    public JsonElement? Result { get; private set; }
    public event Action<string>? Progress;

    public void Feed(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("type", out var tp)) return;
            switch (tp.GetString())
            {
                case "system":
                    if (r.TryGetProperty("subtype", out var st) && st.GetString() == "init" && r.TryGetProperty("mcp_servers", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        Servers.Clear();
                        foreach (var s in arr.EnumerateArray())
                            Servers.Add(new McpServer(Str(s, "name"), Str(s, "status")));
                    }
                    break;
                case "assistant":
                    if (r.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                        foreach (var c in content.EnumerateArray())
                            if (Str(c, "type") == "tool_use" && ProgressText(Str(c, "name")) is { } p) Progress?.Invoke(p);
                    break;
                case "result":
                    Result = r.Clone();
                    break;
            }
        }
        catch (JsonException) { }
    }

    static string Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// "mcp__claude_ai_Slack__slack_search_users" -> "Looking in Slack…"
    public static string? ProgressText(string toolName)
    {
        if (!toolName.StartsWith("mcp__", StringComparison.Ordinal)) return null;
        var rest = toolName[5..];
        var i = rest.IndexOf("__", StringComparison.Ordinal);
        if (i <= 0) return null;
        var server = rest[..i];
        if (server.StartsWith("claude_ai_", StringComparison.OrdinalIgnoreCase)) server = server[10..];
        server = server.Replace('_', ' ').Trim();
        return server.Length == 0 ? null : "Looking in " + server + "…";
    }

    public RunResult ToResult(int exitCode, bool timedOut, bool expectSchema)
    {
        var res = new RunResult { ExitCode = exitCode, TimedOut = timedOut, Servers = Servers.ToList() };
        if (timedOut) { res.Error = "Timed out"; return res; }
        if (Result is not { } r) { res.Error = exitCode != 0 ? $"claude exited with code {exitCode}" : "No result received"; return res; }
        res.Text = Str(r, "result");
        res.SessionId = Str(r, "session_id") is { Length: > 0 } sid ? sid : null;
        if (r.TryGetProperty("duration_ms", out var d) && d.TryGetInt64(out var ms)) res.DurationMs = ms;
        if (r.TryGetProperty("permission_denials", out var pd) && pd.ValueKind == JsonValueKind.Array) res.Denials = pd.GetArrayLength();
        var isError = r.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
        if (exitCode != 0 || isError) { res.Error = isError && res.Text.Length > 0 ? res.Text : $"claude exited with code {exitCode}"; return res; }
        if (expectSchema)
        {
            if (r.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.Object) res.Structured = so.Clone();
            else if (TryParseJsonText(res.Text) is { } parsed) res.Structured = parsed;
            else { res.Error = "No structured output"; return res; }
        }
        res.Ok = true;
        return res;
    }

    static JsonElement? TryParseJsonText(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("```"))
        {
            var nl = t.IndexOf('\n');
            if (nl >= 0) t = t[(nl + 1)..];
            if (t.EndsWith("```")) t = t[..^3];
            t = t.Trim();
        }
        try { using var d = JsonDocument.Parse(t); return d.RootElement.ValueKind == JsonValueKind.Object ? d.RootElement.Clone() : null; }
        catch { return null; }
    }
}

public static class ClaudeRunner
{
    public static readonly string[] ScrubbedVars =
    {
        "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN",
        "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY",
    };

    public static List<string> BuildArgs(RunRequest r)
    {
        var a = new List<string> { "-p", "--model", r.Model, "--setting-sources", "project", "--settings", r.GuardFile,
            "--permission-prompts", "none", "--output-format", "stream-json", "--verbose" };
        if (!string.IsNullOrEmpty(r.SchemaJson)) { a.Add("--json-schema"); a.Add(JsonNode.Parse(r.SchemaJson)!.ToJsonString()); }
        if (!string.IsNullOrEmpty(r.ResumeSession)) { a.Add("--resume"); a.Add(r.ResumeSession); }
        return a;
    }

    public static void ScrubEnv(IDictionary<string, string?> env)
    {
        foreach (var k in env.Keys.ToList())
            if (ScrubbedVars.Any(s => string.Equals(s, k, StringComparison.OrdinalIgnoreCase))) env.Remove(k);
    }

    static ProcessStartInfo NewStart(string path, string workDir)
    {
        var psi = new ProcessStartInfo(path)
        {
            WorkingDirectory = workDir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
        };
        ScrubEnv(psi.Environment);
        return psi;
    }

    /// One real run. Never a shell; the prompt goes to stdin.
    public static async Task<RunResult> RunAsync(RunRequest req, Action<string>? progress = null, CancellationToken ct = default)
    {
        var parser = new StreamParser();
        if (progress != null) parser.Progress += progress;
        var psi = NewStart(req.ClaudePath, req.WorkDir);
        foreach (var a in BuildArgs(req)) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (Exception e) { return new RunResult { Error = "Could not start claude: " + e.Message }; }

        try { await p.StandardInput.WriteAsync(req.Prompt); p.StandardInput.Close(); } catch (IOException) { }

        var outTask = Task.Run(async () => { string? l; while ((l = await p.StandardOutput.ReadLineAsync()) != null) parser.Feed(l); });
        var errTask = p.StandardError.ReadToEndAsync();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(req.Timeout);
        var timedOut = false;
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            timedOut = true;
            try { p.Kill(entireProcessTree: true); } catch { }
            try { await p.WaitForExitAsync(); } catch { }
        }
        await Task.WhenAny(outTask, Task.Delay(5000));
        var result = parser.ToResult(timedOut ? -1 : p.ExitCode, timedOut, req.SchemaJson != null);
        if (!result.Ok && result.Error.StartsWith("claude exited", StringComparison.Ordinal) && errTask.IsCompletedSuccessfully)
        {
            var err = errTask.Result.Trim();
            if (err.Length > 0) result.Error += ": " + (err.Length > 200 ? err[..200] : err);
        }
        return result;
    }

    /// Runs `claude <args>` and returns exit code and stdout (used for `auth status --json`).
    public static async Task<(int Exit, string Out)> CaptureAsync(string claudePath, IEnumerable<string> args, TimeSpan timeout)
    {
        var psi = NewStart(claudePath, Path.GetTempPath());
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        try { p.Start(); p.StandardInput.Close(); } catch { return (-1, ""); }
        var o = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, ""); }
        return (p.ExitCode, await o);
    }
}

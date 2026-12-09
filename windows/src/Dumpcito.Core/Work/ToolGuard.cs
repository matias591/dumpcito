using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dumpcito.Core.Work;

/// Spec: WORK-SPEC.md "Tool guard". Runs as `Dumpcito.exe --tool-guard <read|draft>` from Claude Code's PreToolUse hook.
public static class ToolGuard
{
    public const string AllowReason = "Dumpcito work mode: read-only";
    public const string DenyReason = "Dumpcito work mode is read-only. Drafts are allowed only when the user asks.";

    static readonly HashSet<string> Write = new(("create update delete remove send post insert upsert edit write modify move copy share trash archive publish " +
        "transition assign invite cancel approve reject submit mark unmark apply upload respond reply forward merge trigger execute import restore rename grant " +
        "revoke pay transfer refund untrash").Split(' '));

    static readonly string[] ReadPrefixes = ("get list search read find query fetch describe lookup download soql sosl suggest whoami discover count view").Split(' ');

    /// The org's custom claude.ai connector "Pipeline Buddy". `propose_update` only queues a change behind a Slack Save/Cancel tap.
    static readonly string[] PipelineBuddyServer = { "claude", "ai", "pipeline", "buddy" };

    /// The org's custom claude.ai connector "Ops Portal". Its read tools pass the normal rules; `production_overview` is the one
    /// read-only tool whose name the verb list does not cover, so it gets an exact exception on this exact server.
    static readonly string[] OpsPortalServer = { "claude", "ai", "ops", "portal" };

    public static List<string> Tokens(string s)
    {
        var result = new List<string>();
        var cur = new StringBuilder();
        void Flush() { if (cur.Length > 0) { result.Add(cur.ToString().ToLowerInvariant()); cur.Clear(); } }
        foreach (var c in s)
        {
            var upper = c is >= 'A' and <= 'Z';
            var lower = c is >= 'a' and <= 'z';
            var digit = c is >= '0' and <= '9';
            if (!upper && !lower && !digit) { Flush(); continue; }
            if (upper && cur.Length > 0)
            {
                var p = cur[^1];
                if (p is (>= 'a' and <= 'z') or (>= '0' and <= '9')) Flush();
            }
            cur.Append(c);
        }
        Flush();
        return result;
    }

    public static bool Classify(string? name, string mode)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name is "ToolSearch" or "StructuredOutput") return true;
        if (!name.StartsWith("mcp__", StringComparison.Ordinal)) return false;
        var rest = name[5..];
        var i = rest.IndexOf("__", StringComparison.Ordinal);
        if (i <= 0 || i + 2 >= rest.Length) return false;
        var server = rest[..i];
        var tool = rest[(i + 2)..];
        var t = Tokens(tool);
        var s = new HashSet<string>(Tokens(server));
        if (t.Count == 0) return false;
        if (Tokens(server).SequenceEqual(PipelineBuddyServer))
        {
            if (t.SequenceEqual(new[] { "find", "my", "opportunities" })) return true;
            if (t.SequenceEqual(new[] { "propose", "update" })) return mode == "draft";
        }
        if (Tokens(server).SequenceEqual(OpsPortalServer) && t.SequenceEqual(new[] { "production", "overview" })) return true;
        if (t.Count > 1 && s.Contains(t[0])) t.RemoveAt(0);

        if (mode == "draft" && (t.Contains("draft") || t.Contains("drafts")))
        {
            if (t.Any(x => x is "delete" or "remove" or "trash" or "discard")) return false;
            if (t.Contains("send") && !(t.Count >= 2 && t[^1] == "draft" && t[^2] == "message")) return false;
            return true;
        }
        if (t.Count == 2 && t[0] == "execute" && t[1] == "read") return true;
        if (t.Any(Write.Contains)) return false;
        return ReadPrefixes.Any(p => t[0].StartsWith(p, StringComparison.Ordinal));
    }

    public static string Decision(bool allow) =>
        "{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"" + (allow ? "allow" : "deny") +
        "\",\"permissionDecisionReason\":\"" + (allow ? AllowReason : DenyReason) + "\"}}";

    /// stdin text in, the one output line out. Anything unreadable is a deny.
    public static string Handle(string? stdin, string mode)
    {
        try
        {
            using var doc = JsonDocument.Parse(stdin ?? "");
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("tool_name", out var n) && n.ValueKind == JsonValueKind.String)
                return Decision(Classify(n.GetString(), mode));
        }
        catch { }
        return Decision(false);
    }

    /// Guard settings file content for `claude --settings`.
    public static string SettingsJson(string exePath, string mode)
    {
        var node = new JsonObject
        {
            ["hooks"] = new JsonObject
            {
                ["PreToolUse"] = new JsonArray(new JsonObject
                {
                    ["matcher"] = "*",
                    ["hooks"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "command",
                        ["command"] = exePath,
                        ["args"] = new JsonArray("--tool-guard", mode),
                        ["timeout"] = 10,
                        ["onFailure"] = "block",
                    }),
                }),
            },
        };
        return node.ToJsonString();
    }
}

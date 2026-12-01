using System.Text.Json;

namespace Dumpcito.Core.Work;

public sealed class LocatorEnv
{
    public bool IsWindows { get; init; } = OperatingSystem.IsWindows();
    public bool IsLinux { get; init; } = OperatingSystem.IsLinux();
    public Func<string, string?> GetVar { get; init; } = Environment.GetEnvironmentVariable;
    public Func<string, bool> FileExists { get; init; } = File.Exists;
    /// Last resort: `where.exe claude` / `zsh -lc 'command -v claude'`. Null when not found.
    public Func<string?>? Lookup { get; init; }
    public string Home { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}

public static class ClaudeLocator
{
    public static List<string> Candidates(LocatorEnv env)
    {
        if (env.IsWindows)
        {
            var profile = env.GetVar("USERPROFILE") ?? env.Home;
            var local = env.GetVar("LOCALAPPDATA") ?? profile + @"\AppData\Local";
            return new()
            {
                profile + @"\.local\bin\claude.exe",
                local + @"\Microsoft\WinGet\Links\claude.exe",
                local + @"\Programs\claude\claude.exe",
            };
        }
        if (env.IsLinux)
            return new() { env.Home + "/.local/bin/claude", "/usr/local/bin/claude", "/usr/bin/claude" };
        return new()
        {
            env.Home + "/.local/bin/claude",
            "/opt/homebrew/bin/claude",
            "/usr/local/bin/claude",
            env.Home + "/.claude/local/claude",
        };
    }

    public static string? Find(LocatorEnv env)
    {
        foreach (var c in Candidates(env)) if (env.FileExists(c)) return c;
        var found = env.Lookup?.Invoke();
        return !string.IsNullOrWhiteSpace(found) && env.FileExists(found) ? found : null;
    }

    public static string? FindDefault(bool allowLookup)
    {
        var env = new LocatorEnv { Lookup = allowLookup ? ShellLookup : null };
        return Find(env);
    }

    static string? ShellLookup()
    {
        try
        {
            var psi = OperatingSystem.IsWindows()
                ? new System.Diagnostics.ProcessStartInfo("where.exe") { ArgumentList = { "claude" } }
                : OperatingSystem.IsLinux()
                    ? new System.Diagnostics.ProcessStartInfo("sh") { ArgumentList = { "-lc", "command -v claude" } }
                    : new System.Diagnostics.ProcessStartInfo("/bin/zsh") { ArgumentList = { "-lc", "command -v claude" } };
            psi.RedirectStandardOutput = true; psi.UseShellExecute = false; psi.CreateNoWindow = true;
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return null;
            var line = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            if (!p.WaitForExit(10_000)) { try { p.Kill(true); } catch { } return null; }
            return line;
        }
        catch { return null; }
    }
}

public sealed class AuthStatus
{
    public bool SignedIn { get; init; }
    public string Email { get; init; } = "";
    public string OrgName { get; init; } = "";
    public string Subscription { get; init; } = "";
    /// Warn (never block) when the plan is not team or enterprise.
    public bool PlanWarning => SignedIn && Subscription.Length > 0 && !(Subscription.Equals("team", StringComparison.OrdinalIgnoreCase) || Subscription.Equals("enterprise", StringComparison.OrdinalIgnoreCase));

    public static AuthStatus NotSignedIn { get; } = new();

    public static AuthStatus Parse(int exitCode, string stdout)
    {
        if (exitCode != 0) return NotSignedIn;
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var r = doc.RootElement;
            string Str(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var loggedIn = r.TryGetProperty("loggedIn", out var l) && l.ValueKind == JsonValueKind.True;
            if (!loggedIn || Str("authMethod") != "claude.ai") return NotSignedIn;
            return new AuthStatus { SignedIn = true, Email = Str("email"), OrgName = Str("orgName"), Subscription = Str("subscriptionType") };
        }
        catch { return NotSignedIn; }
    }
}

/// Install / sign-in open a visible terminal so the user sees what runs.
public static class TerminalLauncher
{
    public const string InstallCommand = "irm https://claude.ai/install.ps1 | iex";

    public static string SignInCommand(string claudePath) => "& '" + claudePath.Replace("'", "''") + "' auth login --claudeai";

    /// Arguments string for powershell.exe (used with UseShellExecute = true).
    public static string PowerShellArguments(string command) =>
        "-NoExit -NoProfile -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"";

    public const string LinuxInstallCommand = "curl -fsSL https://claude.ai/install.sh | bash";

    /// `"<claude>" auth login --claudeai`, the path single-quoted for the shell.
    public static string LinuxSignInCommand(string claudePath) => "'" + claudePath.Replace("'", "'\\''") + "' auth login --claudeai";

    /// Terminal emulators to try in order, each as (program, arguments). The command runs, then waits for Enter so the user can read it.
    public static List<(string Program, string[] Args)> LinuxTerminals(string command)
    {
        var script = command + "; echo; read -p \"Press Enter to close\"";
        return new()
        {
            ("gnome-terminal", new[] { "--", "bash", "-c", script }),
            ("x-terminal-emulator", new[] { "-e", "bash", "-c", script }),
            ("xterm", new[] { "-e", "bash", "-c", script }),
        };
    }

    /// True when a terminal was started.
    public static bool OpenLinux(string command)
    {
        foreach (var (program, args) in LinuxTerminals(command))
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = false };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(psi);
                if (p != null) return true;
            }
            catch { /* not installed: try the next one */ }
        }
        return false;
    }

    public static void Open(string command)
    {
        if (OperatingSystem.IsLinux()) { OpenLinux(command); return; }
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe") { Arguments = PowerShellArguments(command), UseShellExecute = true };
        System.Diagnostics.Process.Start(psi);
    }
}

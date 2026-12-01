using Dumpcito.Core.Work;
using Xunit;

namespace Dumpcito.Core.Tests;

public class LinuxTests
{
    [Fact]
    public void LinuxCandidatesOrder()
    {
        var env = new LocatorEnv { IsWindows = false, IsLinux = true, Home = "/home/a" };
        Assert.Equal(new[] { "/home/a/.local/bin/claude", "/usr/local/bin/claude", "/usr/bin/claude" }, ClaudeLocator.Candidates(env));
    }

    [Fact]
    public void LinuxFallsBackToLookup()
    {
        var env = new LocatorEnv { IsWindows = false, IsLinux = true, Home = "/h", FileExists = f => f == "/opt/x/claude", Lookup = () => "/opt/x/claude" };
        Assert.Equal("/opt/x/claude", ClaudeLocator.Find(env));
    }

    [Fact]
    public void MacCandidatesUnchanged()
    {
        var env = new LocatorEnv { IsWindows = false, IsLinux = false, Home = "/h" };
        Assert.Contains("/opt/homebrew/bin/claude", ClaudeLocator.Candidates(env));
    }

    [Fact]
    public void TerminalOrderAndScript()
    {
        var t = TerminalLauncher.LinuxTerminals(TerminalLauncher.LinuxInstallCommand);
        Assert.Equal(new[] { "gnome-terminal", "x-terminal-emulator", "xterm" }, t.Select(x => x.Program).ToArray());
        Assert.Equal(new[] { "--", "bash", "-c", "curl -fsSL https://claude.ai/install.sh | bash; echo; read -p \"Press Enter to close\"" }, t[0].Args);
        Assert.Equal("-e", t[1].Args[0]);
        Assert.Equal("-e", t[2].Args[0]);
    }

    [Fact]
    public void SignInCommandQuotesPath() =>
        Assert.Equal("'/home/a b/.local/bin/claude' auth login --claudeai", TerminalLauncher.LinuxSignInCommand("/home/a b/.local/bin/claude"));

    [Fact]
    public void NotifyArgs()
    {
        var hi = LinuxNotify.Args("T", "B", true, new[] { ("open", "Open") });
        Assert.Equal(new[] { "--app-name=Dumpcito", "--urgency=critical", "--action=open=Open", "--wait", "--", "T", "B" }, hi.ToArray());
        var lo = LinuxNotify.Args("T", "B", false, Array.Empty<(string, string)>());
        Assert.Equal(new[] { "--app-name=Dumpcito", "--urgency=normal", "--", "T", "B" }, lo.ToArray());
    }

    [Fact]
    public void StoreIsOwnerOnlyOnUnix()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "dumpcito-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkStore(dir);
            store.SaveSettings(new WorkSettings());
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(store.WorkDir));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.SettingsPath));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

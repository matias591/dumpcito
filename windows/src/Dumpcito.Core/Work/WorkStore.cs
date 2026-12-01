using System.Text.Json;

namespace Dumpcito.Core.Work;

/// Files under <data>/work (spec: Paths).
public sealed class WorkStore
{
    public static string DefaultDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dumpcito");

    readonly object gate = new();
    public string WorkDir { get; }
    public string RunDir => Path.Combine(WorkDir, "run");
    public string SettingsPath => Path.Combine(WorkDir, "settings.json");
    public string StatePath => Path.Combine(WorkDir, "state.json");
    public string LogPath => Path.Combine(WorkDir, "work.log");
    public string ProfilesPath => Path.Combine(WorkDir, "profiles.json");
    public string GuardPath(string mode) => Path.Combine(WorkDir, $"guard-{mode}.json");

    public WorkStore(string? dataDir = null)
    {
        WorkDir = Path.Combine(dataDir ?? DefaultDataDir, "work");
        MakeDir(RunDir);
    }

    /// Owner-only directories on Unix (0700); a no-op on Windows.
    static void MakeDir(string dir)
    {
        if (OperatingSystem.IsWindows()) { Directory.CreateDirectory(dir); return; }
        // .NET applies the mode to the last directory only: create missing parents first.
        var parent = Path.GetDirectoryName(dir);
        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) MakeDir(parent);
        Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public WorkSettings LoadSettings()
    {
        lock (gate)
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var s = JsonSerializer.Deserialize<WorkSettings>(File.ReadAllText(SettingsPath), WorkJson.Options) ?? new WorkSettings();
                    s.Normalize();
                    return s;
                }
            }
            catch { }
            return new WorkSettings();
        }
    }

    public void SaveSettings(WorkSettings s) { lock (gate) AtomicWrite(SettingsPath, JsonSerializer.Serialize(s, WorkJson.Options)); }

    public WorkState LoadState()
    {
        lock (gate)
        {
            try { if (File.Exists(StatePath)) return JsonSerializer.Deserialize<WorkState>(File.ReadAllText(StatePath), WorkJson.Options) ?? new WorkState(); }
            catch { }
            return new WorkState();
        }
    }

    public void SaveState(WorkState s) { lock (gate) AtomicWrite(StatePath, JsonSerializer.Serialize(s, WorkJson.Options)); }

    /// Load, mutate and save under one lock.
    public T Update<T>(Func<WorkState, T> change)
    {
        lock (gate)
        {
            var s = LoadState();
            var r = change(s);
            SaveState(s);
            return r;
        }
    }

    /// One line per run, last 300 lines. Never prompt or answer content.
    public void AppendLog(string kind, string model, long durationMs, bool ok, string? error, int denials)
    {
        lock (gate)
        {
            try
            {
                var line = $"{WorkProfiles.Iso(DateTimeOffset.Now)} {kind} {model} {durationMs}ms {(ok ? "ok" : "error" + (string.IsNullOrEmpty(error) ? "" : ": " + error.Replace('\n', ' ')))} denials={denials}";
                var lines = File.Exists(LogPath) ? File.ReadAllLines(LogPath).ToList() : new List<string>();
                lines.Add(line);
                if (lines.Count > 300) lines = lines.Skip(lines.Count - 300).ToList();
                File.WriteAllLines(LogPath, lines);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(LogPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch { }
        }
    }

    public void WriteGuardFiles(string exePath)
    {
        lock (gate)
            foreach (var mode in new[] { "read", "draft" })
                AtomicWrite(GuardPath(mode), ToolGuard.SettingsJson(exePath, mode));
    }

    public void ClearData()
    {
        lock (gate)
        {
            foreach (var f in new[] { StatePath, LogPath }) try { File.Delete(f); } catch { }
        }
    }

    static void AtomicWrite(string path, string text)
    {
        MakeDir(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, text);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmp, path, overwrite: true); }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }
}

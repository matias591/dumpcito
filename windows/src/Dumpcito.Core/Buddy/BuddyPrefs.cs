using System.Text.Json;
using Dumpcito.Core.Work;

namespace Dumpcito.Core.Buddy;

/// What the floating character remembers between runs: the skin and whether it is shown. Stored as JSON next to the work data.
public sealed class BuddyPrefs
{
    public string Skin { get; set; } = BuddySkins.Default.ToString();
    public bool Visible { get; set; } = true;
    public bool Sounds { get; set; } = true;
    /// The user switched Launch at login off on purpose; otherwise Dumpcito keeps it on.
    public bool LoginOff { get; set; }

    public BuddySkin SkinValue { get => BuddySkins.Parse(Skin); set => Skin = value.ToString(); }

    public static string DefaultPath => Path.Combine(WorkStore.DefaultDataDir, "buddy.json");

    public static BuddyPrefs Load(string? path = null)
    {
        try
        {
            var p = path ?? DefaultPath;
            if (File.Exists(p)) return JsonSerializer.Deserialize<BuddyPrefs>(File.ReadAllText(p)) ?? new BuddyPrefs();
        }
        catch { }
        return new BuddyPrefs();
    }

    public void Save(string? path = null)
    {
        try
        {
            var p = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* a failed save must never disturb the app */ }
    }
}

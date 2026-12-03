namespace Dumpcito.Core.Buddy;

/// What the character is doing. One value drives the whole look. Mirrors MoodKind in the Mac app.
public enum MoodKind { Idle, Meeting, Listening, Choosing, Finished, NeedsYou, Sent, Error, Work, WorkHigh, AskThinking, AskAnswer }

/// The selectable looks. The name is what gets saved.
public enum BuddySkin { Jelly, Pixel, Pocket, Dumpling, Orca }

public static class BuddySkins
{
    public static string DisplayName(BuddySkin s) => s.ToString();

    public static string Tagline(BuddySkin s) => s switch
    {
        BuddySkin.Jelly => "A glossy aurora blob that squishes and glows.",
        BuddySkin.Pixel => "An 8-bit mascot with an antenna LED.",
        BuddySkin.Pocket => "A pocket handheld with an LCD face.",
        BuddySkin.Dumpling => "A pan-fried gyoza that steams when needed.",
        _ => "A plush orca that sprays and waves.",
    };

    public static BuddySkin Parse(string? name) => Enum.TryParse<BuddySkin>(name, true, out var s) ? s : BuddySkin.Jelly;
}

/// Holds the current mood. A mood set with a duration returns to Idle by itself; the UI reads Current every frame.
public sealed class MoodTracker
{
    MoodKind kind = MoodKind.Idle;
    DateTimeOffset until = DateTimeOffset.MaxValue;
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    public MoodKind Current
    {
        get
        {
            if (kind != MoodKind.Idle && Clock() >= until) kind = MoodKind.Idle;
            return kind;
        }
    }

    /// seconds <= 0 keeps the mood until Clear or another Set.
    public void Set(MoodKind k, double seconds = 8)
    {
        kind = k;
        until = seconds > 0 ? Clock().AddSeconds(seconds) : DateTimeOffset.MaxValue;
    }

    public void Clear() { kind = MoodKind.Idle; until = DateTimeOffset.MaxValue; }
}

namespace Dumpcito.Core.Buddy;

/// What the character is doing. One value drives the whole look. Mirrors MoodKind in the Mac app.
public enum MoodKind { Idle, Meeting, Listening, Choosing, Finished, NeedsYou, Sent, Error, Work, WorkHigh, AskThinking, AskAnswer }

/// The selectable looks. The name is what gets saved.
public enum BuddySkin { Jelly, Pixel, Pocket, Dumpling, Orca, Dog, Seapod, Orcu, BizzApps }

public static class BuddySkins
{
    /// The look a fresh install starts with (nothing saved yet). Existing users keep what they saved.
    public const BuddySkin Default = BuddySkin.Orcu;

    /// Where Orcu's intro lives.
    public const string OrcuIntroUrl = "https://knowledge.bizzdev.app/";

    public static string DisplayName(BuddySkin s) => s.ToString();

    public static string Tagline(BuddySkin s) => s switch
    {
        BuddySkin.Jelly => "A glossy aurora blob that squishes and glows.",
        BuddySkin.Pixel => "An 8-bit mascot with an antenna LED.",
        BuddySkin.Pocket => "A pocket handheld with an LCD face.",
        BuddySkin.Dumpling => "A pan-fried gyoza that steams when needed.",
        BuddySkin.Orca => "A plush orca that sprays and waves.",
        BuddySkin.Dog => "A happy pup that wags, pants and fetches your attention.",
        BuddySkin.Seapod => "The Seapod device, with a blinking status light.",
        BuddySkin.Orcu => "Orcu, our mascot: the orca from the onboarding film.",
        BuddySkin.BizzApps => "The BizzApps cube, building itself tier by tier.",
        _ => "A pocket handheld with an LCD face.",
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

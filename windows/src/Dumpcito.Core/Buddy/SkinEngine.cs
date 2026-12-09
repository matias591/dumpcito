namespace Dumpcito.Core.Buddy;

/// One drawable character. A fresh engine is made per window; the host calls Advance then Draw on every frame.
/// Engines are time-driven (springs, not frame counts), so a slow schedule never changes how they move.
public interface ISkinEngine
{
    /// False while the window is hidden or covered: the schedule slows right down.
    bool Visible { get; set; }
    /// Pointer position relative to the centre of the character, in screen pixels (y down). Null when unknown: the eyes then only glance on their own.
    (double X, double Y)? Pointer { get; set; }
    /// Seconds until the next frame is needed: 1/30 while moving, short bursts when calm so idle CPU stays near zero.
    double NextInterval(DateTimeOffset now);
    /// Click on the character: wakes it from sleep and plays a reaction.
    void Poke();
    void Advance(DateTimeOffset now, MoodKind kind, bool allowMotion);
    /// Draws into a canvas whose origin is the centre of the square and whose unit is one design point (the character is 58 of them wide).
    void Draw(ICanvas canvas);
}

public static class SkinFactory
{
    public static ISkinEngine Make(BuddySkin skin) => skin switch
    {
        BuddySkin.Dumpling => new CompanionEngine(new DumplingPainter()),
        BuddySkin.Orca => new CompanionEngine(new OrcaPainter()),
        BuddySkin.Dog => new CompanionEngine(new DogPainter()),
        BuddySkin.Seapod => new CompanionEngine(new SeapodPainter()),
        BuddySkin.Orcu => new CompanionEngine(new OrcuPainter()),
        BuddySkin.BizzApps => new CompanionEngine(new BizzAppsPainter()),
        BuddySkin.Jelly => new JellyEngine(),
        BuddySkin.Pixel => new PixelEngine(),
        _ => new PocketEngine(),
    };
}

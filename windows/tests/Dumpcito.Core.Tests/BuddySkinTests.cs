using Dumpcito.Core.Buddy;
using Xunit;

namespace Dumpcito.Core.Tests;

public class BuddySkinTests
{
    static readonly MoodKind[] Moods = Enum.GetValues<MoodKind>();

    /// Every skin must run every mood for a while without throwing, drawing NaN, or drawing nothing.
    [Theory]
    [InlineData(BuddySkin.Jelly)] [InlineData(BuddySkin.Pixel)] [InlineData(BuddySkin.Pocket)] [InlineData(BuddySkin.Dumpling)] [InlineData(BuddySkin.Orca)]
    [InlineData(BuddySkin.Dog)] [InlineData(BuddySkin.Seapod)] [InlineData(BuddySkin.Orcu)] [InlineData(BuddySkin.BizzApps)]
    public void EverySkinRunsEveryMood(BuddySkin skin)
    {
        var eng = SkinFactory.Make(skin);
        var t = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        foreach (var mood in Moods)
            foreach (var motion in new[] { true, false })
            {
                for (var i = 0; i < 120; i++)
                {
                    t = t.AddSeconds(1.0 / 30);
                    eng.Advance(t, mood, motion);
                    var iv = eng.NextInterval(t);
                    Assert.InRange(iv, 0.0, 5.01);
                }
                var svg = new SvgCanvas();
                eng.Draw(svg); // throws on a non-finite number
                Assert.True(svg.Draws > 0, $"{skin} drew nothing in {mood}");
            }
        eng.Poke();
        eng.Pointer = (120, -40);
        eng.Advance(t.AddSeconds(0.1), MoodKind.Idle, true);
        eng.Draw(new SvgCanvas());
    }

    [Fact]
    public void LongIdleFallsAsleepAndPokeWakes()
    {
        var eng = SkinFactory.Make(BuddySkin.Orca);
        var t = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 700; i++) { t = t.AddSeconds(0.5); eng.Advance(t, MoodKind.Idle, true); }
        var asleep = new SvgCanvas(); eng.Draw(asleep);
        eng.Poke();
        for (var i = 0; i < 30; i++) { t = t.AddSeconds(1.0 / 30); eng.Advance(t, MoodKind.Idle, true); }
        var woke = new SvgCanvas(); eng.Draw(woke);
        Assert.NotEqual(asleep.Fragment(), woke.Fragment());
    }

    [Fact]
    public void CalmIdleSlowsTheFrameRate()
    {
        var eng = SkinFactory.Make(BuddySkin.Dumpling);
        var t = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        var maxInterval = 0.0;
        for (var i = 0; i < 400; i++) { t = t.AddSeconds(0.1); eng.Advance(t, MoodKind.Idle, true); maxInterval = Math.Max(maxInterval, eng.NextInterval(t)); }
        Assert.True(maxInterval > 1.0, "a calm idle character should wait between bursts");
    }

    [Fact]
    public void MoodTrackerExpires()
    {
        var now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        var m = new MoodTracker { Clock = () => now };
        m.Set(MoodKind.NeedsYou, 5);
        Assert.Equal(MoodKind.NeedsYou, m.Current);
        now = now.AddSeconds(6);
        Assert.Equal(MoodKind.Idle, m.Current);
        m.Set(MoodKind.Error, 0);
        now = now.AddHours(1);
        Assert.Equal(MoodKind.Error, m.Current);
    }

    [Fact]
    public void SkinParseFallsBackToJelly() => Assert.Equal(BuddySkin.Jelly, BuddySkins.Parse("nope"));

    /// Writes a contact sheet of every skin and mood when DUMPCITO_RENDER_DIR is set (for looking at them; not run on CI).
    [Fact]
    public void RenderSheet()
    {
        var dir = Environment.GetEnvironmentVariable("DUMPCITO_RENDER_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var only = Environment.GetEnvironmentVariable("DUMPCITO_RENDER_SKINS")?.Split(',') ?? Enum.GetNames<BuddySkin>();
        (string Name, MoodKind Kind, double Secs)[] cols =
        {
            ("idle", MoodKind.Idle, 1.0), ("meeting", MoodKind.Meeting, 0.9), ("listening", MoodKind.Listening, 2.0), ("sent", MoodKind.Sent, 0.7),
            ("finished", MoodKind.Finished, 0.5), ("needs", MoodKind.NeedsYou, 1.0), ("error", MoodKind.Error, 0.5),
        };
        const int cell = 200;
        var sb = new System.Text.StringBuilder();
        var skins = Enum.GetValues<BuddySkin>().Where(s => only.Contains(s.ToString(), StringComparer.OrdinalIgnoreCase)).ToArray();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{cell * cols.Length}\" height=\"{cell * skins.Length}\"><rect width=\"100%\" height=\"100%\" fill=\"#ededed\"/>");
        for (var r = 0; r < skins.Length; r++)
            for (var c = 0; c < cols.Length; c++)
            {
                var eng = SkinFactory.Make(skins[r]);
                var t = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
                eng.Advance(t, MoodKind.Idle, true);
                for (var i = 0; i < (int)(cols[c].Secs * 30); i++) { t = t.AddSeconds(1.0 / 30); eng.Advance(t, cols[c].Kind, true); }
                var svg = new SvgCanvas();
                svg.Translate(cell / 2.0, cell / 2.0); svg.Scale(2.7, 2.7);
                eng.Draw(svg);
                sb.Append($"<g transform=\"translate({c * cell} {r * cell})\">{svg.Fragment()}</g>");
            }
        sb.Append("</svg>");
        File.WriteAllText(Path.Combine(dir, "sheet.svg"), sb.ToString());
    }
}

public class DefaultSkinTests
{
    [Fact]
    public void FreshInstallStartsWithOrcu()
    {
        Assert.Equal(BuddySkin.Orcu, BuddySkins.Default);
        Assert.Equal(BuddySkin.Orcu, new BuddyPrefs().SkinValue);
        var dir = Path.Combine(Path.GetTempPath(), "dp-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Both the Windows and the Linux app start from BuddyPrefs.Load(), so a missing file means Orcu on both.
            Assert.Equal(BuddySkin.Orcu, BuddyPrefs.Load(Path.Combine(dir, "buddy.json")).SkinValue);
            Assert.Equal("https://knowledge.bizzdev.app/", BuddySkins.OrcuIntroUrl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SavedSkinIsKept()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dp-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(dir, "buddy.json");
        try
        {
            var p = new BuddyPrefs { SkinValue = BuddySkin.Jelly }; p.Save(file);
            Assert.Equal(BuddySkin.Jelly, BuddyPrefs.Load(file).SkinValue);
            File.WriteAllText(file, "{\"Skin\":\"Dog\",\"Visible\":false}");
            var q = BuddyPrefs.Load(file);
            Assert.Equal(BuddySkin.Dog, q.SkinValue); Assert.False(q.Visible);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

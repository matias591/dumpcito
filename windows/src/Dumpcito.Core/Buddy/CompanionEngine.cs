namespace Dumpcito.Core.Buddy;

public enum CompanionState { Idle, Meeting, Listening, Sent, Finished, Needs, Error, Sleep, Wake }

/// Everything a painter needs for one frame. Units are design points at 58 pt; the ground is y = 0 and the body grows upward (negative y).
public sealed class CompanionFrame
{
    public CompanionState State;
    public double T, E, PuffAge, GazeX, GazeY, Blink, Level;
    public bool Motion;
}

public interface ICompanionPainter
{
    double ShadowWidth { get; }
    void Render(ICanvas c, CompanionFrame f);
}

/// Shared brain for the skins drawn by an ICompanionPainter (Dumpling, Orca). Port of Companion.swift.
public sealed class CompanionEngine : ISkinEngine
{
    readonly ICompanionPainter painter;
    public CompanionEngine(ICompanionPainter painter) { this.painter = painter; }

    public bool Visible { get; set; } = true;
    public (double X, double Y)? Pointer { get; set; }

    CompanionState state = CompanionState.Idle;
    MoodKind kind = MoodKind.Idle;
    bool allowMotion = true;
    double t, t0;
    DateTimeOffset? last;
    Spring hopS = new(0, 0.4, 0.5), shakeS = new(0, 0.2, 0.3), tiltS = new(0, 0.38, 0.32), squashS = new(0, 0.35, 0.35);
    Spring gx = new(0, 0.18, 0.9), gy = new(0, 0.18, 0.9);
    double blink = -9, nextBlink = 2, nextAmbient = 6, puff = -99, nudge, level, prevHop;
    bool dbl;
    (double X, double Y, double Until)? glance;
    readonly HashSet<string> fired = new();
    readonly Random rng = new();
    DateTimeOffset? calmAnchor;

    double Te => t - t0;

    bool IsCalm =>
        (state == CompanionState.Idle || state == CompanionState.Sleep) && glance == null && Te > 0.8 && level < 0.01 && t - blink > 0.7 && t - puff > 2.6
        && Math.Abs(hopS.V) < 1 && Math.Abs(hopS.X) < 0.5 && Math.Abs(shakeS.V) < 1 && Math.Abs(tiltS.V) < 0.05 && Math.Abs(tiltS.X) < 0.02
        && Math.Abs(squashS.V) < 0.5 && Math.Abs(squashS.X) < 0.03 && Math.Abs(gx.V) < 0.05 && Math.Abs(gx.X - gx.T) < 0.03 && Math.Abs(gy.X - gy.T) < 0.03;

    public double NextInterval(DateTimeOffset now)
    {
        if (!Visible) return 1;
        if (!IsCalm) { calmAnchor = null; return 1.0 / 30; }
        var anchor = calmAnchor ?? now; calmAnchor = anchor;
        var phase = (now - anchor).TotalSeconds % 5;
        return phase < 0.9 ? 1.0 / 30 : 5 - phase;
    }

    public void Poke() { if (state == CompanionState.Sleep) SetState(CompanionState.Wake); }

    void Hop(double v) { if (allowMotion) { hopS.Kick(v); squashS.Kick(v * 0.04); } }
    void Tilt(double v) { if (allowMotion) tiltS.Kick(v); }
    bool At(string key, double time)
    {
        if (Te >= time && !fired.Contains(key)) { fired.Add(key); return true; }
        return false;
    }

    void SetState(CompanionState s)
    {
        state = s; t0 = t; fired.Clear(); nudge = t;
        switch (s)
        {
            case CompanionState.Meeting: Hop(-45); Tilt(1.2); puff = t; break;
            case CompanionState.Listening: Hop(-30); break;
            case CompanionState.Sent: Hop(-70); break;
            case CompanionState.Finished: Hop(-150); Tilt(-1.6); puff = t; break;
            case CompanionState.Needs: Hop(-90); Tilt(-1.4); puff = t; break;
            case CompanionState.Error: if (allowMotion) shakeS.Kick(170); break;
            case CompanionState.Wake: Tilt(2); squashS.Kick(-6); break;
        }
    }

    void Ambient()
    {
        var k = rng.NextDouble();
        if (k < 0.35) glance = (rng.Next(2) == 0 ? -1 : 1, (rng.Next(3) - 1) * 0.6, t + 1 + rng.NextDouble() * 0.6);
        else if (k < 0.55) { blink = t; dbl = true; }
        else if (k < 0.75) Tilt((rng.Next(2) == 0 ? -1 : 1) * 1.3);
        else if (k < 0.9) puff = t;
        else Hop(-45);
    }

    static CompanionState StateFor(MoodKind kind, CompanionState current) => kind switch
    {
        MoodKind.Idle or MoodKind.Choosing => current is CompanionState.Sleep or CompanionState.Wake ? current : CompanionState.Idle,
        MoodKind.Meeting => CompanionState.Meeting,
        MoodKind.Listening => CompanionState.Listening,
        MoodKind.Finished => CompanionState.Finished,
        MoodKind.NeedsYou => CompanionState.Needs,
        MoodKind.Sent => CompanionState.Sent,
        MoodKind.Error => CompanionState.Error,
        MoodKind.Work => CompanionState.Meeting,
        MoodKind.WorkHigh => CompanionState.Needs,
        MoodKind.AskThinking => CompanionState.Idle,
        MoodKind.AskAnswer => CompanionState.Finished,
        _ => CompanionState.Idle,
    };

    public void Advance(DateTimeOffset now, MoodKind newKind, bool motion)
    {
        allowMotion = motion;
        var dt = Math.Min(0.05, Math.Max(0, last is { } l ? (now - l).TotalSeconds : 0)); last = now; t += dt;
        if (newKind != kind)
        {
            kind = newKind;
            var next = StateFor(newKind, state);
            if (next != state) SetState(next);
        }
        if (state == CompanionState.Idle && Te > 300) SetState(CompanionState.Sleep);
        if (state == CompanionState.Wake && Te > 2.6) SetState(CompanionState.Idle);
        if (t > nextAmbient && state == CompanionState.Idle) { Ambient(); nextAmbient = t + 5 + rng.NextDouble() * 3; }
        UpdateVoice(dt);
        if (state is not (CompanionState.Sleep or CompanionState.Error or CompanionState.Wake) && t > nextBlink)
        {
            blink = t; dbl = rng.NextDouble() < 0.2; nextBlink = t + 2.6 + rng.NextDouble() * 3.6;
        }
        var (tx, ty) = Pointer is { } p ? (Kit.Clamp(p.X / 230, -1, 1), Kit.Clamp(p.Y / 230, -1, 1)) : (0.0, 0.0);
        if (glance is { } g && t < g.Until) { tx = g.X; ty = g.Y; } else glance = null;
        if (state == CompanionState.Listening) { tx *= 0.3; ty = 0; }
        if (state is CompanionState.Sleep or CompanionState.Wake) { tx = 0; ty = 0; }
        gx.T = tx; gy.T = ty;
        if (state == CompanionState.Finished && At("h2", 0.62)) Hop(-85);
        if (state == CompanionState.Error && At("k2", 0.3) && allowMotion) shakeS.Kick(-130);
        if (state == CompanionState.Needs && t - nudge > 3.2) { nudge = t; Hop(-60); Tilt(1.3); puff = t; }
        hopS.Step(dt); shakeS.Step(dt); tiltS.Step(dt); gx.Step(dt); gy.Step(dt);
        if (prevHop < -0.5 && hopS.X >= 0 && allowMotion) squashS.Kick(Math.Min(14, Math.Abs(hopS.V) * 0.07));
        prevHop = hopS.X;
        squashS.Step(dt);
    }

    /// The real mic level is not plumbed in, so listening uses simulated speech.
    void UpdateVoice(double dt)
    {
        if (state != CompanionState.Listening) { level += (0 - level) * (1 - Math.Exp(-dt * 9)); return; }
        var syl = Math.Pow(Math.Max(0, Math.Sin(t * 2 * Math.PI * 2.6 + Math.Sin(t * 1.3) * 2.6)), 1.4);
        var phrase = Kit.Clamp((Math.Sin(t * 0.55 + 3) * 0.5 + 0.35) * 1.6);
        var target = Kit.Clamp(syl * (0.25 + 0.75 * phrase) + 0.05);
        level += (target - level) * (1 - Math.Exp(-dt * (target > level ? 32 : 9)));
    }

    double BlinkAmount()
    {
        switch (state)
        {
            case CompanionState.Sleep: return 1;
            case CompanionState.Wake: return Te < 0.9 ? 1 : Te < 1.2 ? 0.6 : 0;
            default:
                static double One(double d) => d >= 0 && d < 0.13 ? Math.Sin(Math.PI * d / 0.13) : 0;
                return Math.Max(One(t - blink), dbl ? One(t - blink - 0.24) : 0);
        }
    }

    public void Draw(ICanvas c)
    {
        var f = new CompanionFrame
        {
            State = state, T = t, E = Te, PuffAge = t - puff, Motion = allowMotion, GazeX = gx.X, GazeY = gy.X, Blink = BlinkAmount(), Level = level,
        };
        var buzz = state == CompanionState.Needs && allowMotion && Te % 3.2 < 0.5 ? 0.03 * Math.Sin(t * 70) : 0;
        var ang = tiltS.X * 0.1 + buzz;

        // Ground shadow stays flat on the floor and shrinks as the body lifts.
        var lift = Math.Max(0, -hopS.X);
        var w = painter.ShadowWidth;
        c.Fill(PathData.Ellipse(0, 24, w / 2, 2.5), Rgba.Black(0.3 * Kit.Clamp(1 - lift * 0.012)));

        c.Save();
        c.Translate(shakeS.X, 24 + hopS.X);
        c.Rotate(ang);
        var sq = Kit.Clamp(squashS.X, -3, 3) * 0.05;
        c.Scale(1 + sq, 1 - sq);
        painter.Render(c, f);
        c.Restore();
    }
}

using StardewValley;

namespace FloatingLyrics;

internal readonly record struct LyricAppearance(LyricCue Cue, long Id);

internal sealed class LyricTransition
{
    private const int AppearMs = 255;
    private const int CinematicDissolveLeadMs = 400;
    public const float DissolveMs = 3_200;
    private const int MaxTails = 9;
    private readonly List<Dissolve> dissolving = new(MaxTails);
    private readonly Func<Season?> getParticleSeason;
    private float timeVisible = AppearMs;
    private long nextId;

    public LyricTransition(Func<Season?> getParticleSeason)
    {
        this.getParticleSeason = getParticleSeason;
    }

    public LyricAppearance? Active { get; private set; }
    public Dissolve? CinematicDissolve { get; private set; }
    public IReadOnlyList<Dissolve> Dissolving => dissolving;
    public float Opacity => Ease(timeVisible / AppearMs);
    public float SungFraction { get; private set; } = 1;

    public void SetLine(LyricCue? cue, bool instant, float sungFraction = 1)
    {
        SungFraction = sungFraction;
        if (instant)
        {
            if (cue != Active?.Cue)
                Active = Appear(cue);
            timeVisible = AppearMs;
            ClearDissolves();
            return;
        }

        if (cue == Active?.Cue)
            return;

        if (Active is { } outgoing && Opacity > 0 && (CinematicDissolve ?? CreateDissolve(outgoing)) is { } tail)
        {
            if (dissolving.Count == MaxTails)
                dissolving.RemoveAt(0);
            dissolving.Add(tail);
        }

        CancelCinematicDissolve();
        Active = Appear(cue);
        timeVisible = 0;
    }

    private LyricAppearance? Appear(LyricCue? cue) =>
        cue is { } value ? new LyricAppearance(value, nextId++) : null;

    private Dissolve? CreateDissolve(LyricAppearance appearance) =>
        getParticleSeason() is { } season ? new Dissolve(appearance, Opacity, season) : null;

    public void UpdateCinematicDissolve(long positionMs, long endMs)
    {
        if (Active is not { } appearance || Opacity <= 0)
            return;

        long visibleMs = endMs - Math.Max(0, appearance.Cue.StartMs);
        // Give short lines time to appear before their fade begins.
        long leadMs = Math.Min(CinematicDissolveLeadMs, Math.Min(visibleMs / 3, visibleMs - AppearMs));
        long remainingMs = endMs - positionMs;
        if (leadMs <= 0 || remainingMs > leadMs || remainingMs <= 0)
        {
            CancelCinematicDissolve();
            return;
        }

        CinematicDissolve ??= CreateDissolve(appearance);
        if (CinematicDissolve is { } dissolve)
            dissolve.AgeMs = leadMs - remainingMs;
    }

    public void ClearDissolves()
    {
        dissolving.Clear();
        CancelCinematicDissolve();
    }

    public void CancelCinematicDissolve() => CinematicDissolve = null;

    public void Advance(double elapsedMs)
    {
        float elapsed = (float)Math.Max(0, elapsedMs);
        timeVisible = Math.Min(AppearMs, timeVisible + elapsed);
        if (CinematicDissolve is { } earlyDissolve)
            earlyDissolve.AgeMs += elapsed;
        for (int i = dissolving.Count - 1; i >= 0; i--)
        {
            Dissolve tail = dissolving[i];
            tail.AgeMs += elapsed;
            if (tail.AgeMs >= DissolveMs)
                dissolving.RemoveAt(i);
        }
    }

    public static float Ease(float progress)
    {
        float t = Math.Clamp(progress, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public sealed class Dissolve
    {
        public LyricAppearance Appearance { get; }
        public float Opacity { get; }
        public Season ParticleSeason { get; }
        public float AgeMs { get; set; }

        public Dissolve(LyricAppearance appearance, float opacity, Season particleSeason)
        {
            Appearance = appearance;
            Opacity = opacity;
            ParticleSeason = particleSeason;
        }
    }
}

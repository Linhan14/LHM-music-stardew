using StardewValley;

namespace FloatingLyrics;

internal readonly record struct LyricAppearance(LyricCue Cue, long Id);

internal sealed class LyricTransition
{
    private const float AppearMs = 255;
    public const float DissolveMs = 3_200;
    private const int MaxTails = 9;
    private readonly List<Dissolve> dissolving = new(MaxTails);
    private readonly Func<Season> getParticleSeason;
    private float timeVisible = AppearMs;
    private long nextId;

    public LyricTransition(Func<Season> getParticleSeason)
    {
        this.getParticleSeason = getParticleSeason;
    }

    public LyricAppearance? Active { get; private set; }
    public IReadOnlyList<Dissolve> Dissolving => dissolving;
    public float Opacity => Ease(timeVisible / AppearMs);

    public void SetLine(LyricCue? cue, bool instant)
    {
        if (instant)
        {
            if (cue != Active?.Cue)
                Active = Appear(cue);
            timeVisible = AppearMs;
            dissolving.Clear();
            return;
        }

        if (cue == Active?.Cue)
            return;

        if (Active is { } outgoing && Opacity > 0)
        {
            if (dissolving.Count == MaxTails)
                dissolving.RemoveAt(0);
            dissolving.Add(new Dissolve(outgoing, Opacity, getParticleSeason()));
        }

        Active = Appear(cue);
        timeVisible = 0;
    }

    private LyricAppearance? Appear(LyricCue? cue) =>
        cue is { } value ? new LyricAppearance(value, nextId++) : null;

    public void Advance(double elapsedMs)
    {
        float elapsed = (float)Math.Max(0, elapsedMs);
        timeVisible = Math.Min(AppearMs, timeVisible + elapsed);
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

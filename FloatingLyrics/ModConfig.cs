using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

internal enum LyricParticleStyle { Default, Spring, Summer, Fall, Winter }

internal sealed class ModConfig
{
    public const int MaxGlow = 8;
    private int lyricGlow = 4;

    public SButton OpenMenuKey { get; set; } = SButton.F8;
    public SButton CinematicModeKey { get; set; } = SButton.F9;
    public bool AnimateCinematicEntry { get; set; } = true;
    public bool AnimateLyrics { get; set; } = true;
    public string MusicPlatform
    {
        get => Provider == MusicProvider.None ? string.Empty : Provider.ToString();
        set => Provider = Enum.TryParse(value, true, out MusicProvider provider) && Enum.IsDefined(provider)
            ? provider
            : MusicProvider.None;
    }

    public int LyricGlow
    {
        get => lyricGlow;
        set => lyricGlow = Math.Clamp(value, 0, MaxGlow);
    }

    public string LyricParticleEffect
    {
        get => ParticleStyle.ToString();
        set => ParticleStyle = Enum.TryParse(value, true, out LyricParticleStyle style) && Enum.IsDefined(style)
            ? style
            : LyricParticleStyle.Default;
    }

    internal LyricParticleStyle ParticleStyle { get; set; }
    internal MusicProvider Provider { get; set; }
    internal bool HasCinematicShortcut => CinematicModeKey is not (SButton.None or SButton.F4) && CinematicModeKey != OpenMenuKey;

    internal Season ResolveParticleSeason(Season currentSeason) => ParticleStyle switch
    {
        LyricParticleStyle.Spring => Season.Spring,
        LyricParticleStyle.Summer => Season.Summer,
        LyricParticleStyle.Fall => Season.Fall,
        LyricParticleStyle.Winter => Season.Winter,
        _ => currentSeason
    };
}

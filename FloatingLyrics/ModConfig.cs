using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

internal enum LyricParticleStyle { Default, Spring, Summer, Fall, Winter }

internal sealed class ModConfig
{
    public const int MaxGlow = 8;
    public const SButton DefaultOpenMenuKey = SButton.F8;
    public const SButton DefaultCinematicModeKey = SButton.F9;
    private int lyricGlow = 4;
    private int musicVolume = 100;

    public SButton OpenMenuKey { get; set; } = DefaultOpenMenuKey;
    public SButton CinematicModeKey { get; set; } = DefaultCinematicModeKey;
    public bool AnimateCinematicEntry { get; set; } = true;
    public bool HideLyricsDuringCutscenes { get; set; }
    public bool AnimateLyrics { get; set; } = true;
    public int MusicVolume
    {
        get => musicVolume;
        set => musicVolume = Math.Clamp(value, 0, 100);
    }

    public bool MusicMuted { get; set; }
    internal int PlaybackVolume => MusicMuted ? 0 : MusicVolume;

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

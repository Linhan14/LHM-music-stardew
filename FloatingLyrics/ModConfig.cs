using StardewModdingAPI;

namespace FloatingLyrics;

internal sealed class ModConfig
{
    public const int MaxGlow = 8;
    private int lyricGlow = 4;

    public SButton OpenMenuKey { get; set; } = SButton.F8;
    public bool AnimateLyrics { get; set; } = true;
    public int LyricGlow
    {
        get => lyricGlow;
        set => lyricGlow = Math.Clamp(value, 0, MaxGlow);
    }
}

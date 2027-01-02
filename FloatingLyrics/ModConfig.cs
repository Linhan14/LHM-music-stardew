using System.Globalization;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

internal enum LyricParticleStyle { Default, Spring, Summer, Fall, Winter, None }

internal readonly record struct IdleSettings(bool Enabled, int DelaySeconds, bool PlayerOnRight, bool PauseTime = false)
{
    public const int MaxDelay = 3600;
    public static readonly IdleSettings Default = new(true, 90, true);
}

internal readonly record struct LyricStyle(int FontSize, Color TextColor, int Glow, Color GlowColor,
    int OutlineWidth, Color OutlineColor, bool KeepFloatingLyricsLevel = false, bool PinLyricsToBottom = false)
{
    public const int MinFontSize = 14;
    public const int MaxFontSize = 72;
    public const int MaxOutlineWidth = 4;
    public static readonly LyricStyle Default = new(23, new Color(255, 246, 222), 4, new Color(255, 148, 45),
        1, new Color(28, 22, 35));

    public static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public static Color ParseColor(string? value, Color fallback)
    {
        ReadOnlySpan<char> hex = value.AsSpan().Trim();
        if (hex.StartsWith("#"))
            hex = hex[1..];
        return hex.Length == 6 && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
            ? new Color(rgb >> 16, (rgb >> 8) & 255, rgb & 255)
            : fallback;
    }
}

internal sealed class ModConfig
{
    public const int MaxGlow = 8;
    public const SButton DefaultOpenMenuKey = SButton.F8;
    public const SButton DefaultCinematicModeKey = SButton.F9;
    private int musicVolume = 100;

    public SButton OpenMenuKey { get; set; } = DefaultOpenMenuKey;
    public SButton CinematicModeKey { get; set; } = DefaultCinematicModeKey;
    public bool AnimateCinematicEntry { get; set; } = true;
    public bool ShowLyricsInGameMenu { get; set; }
    public bool HideLyricsDuringCutscenes { get; set; }
    public bool PauseMusicDuringCutscenes { get; set; }
    public bool AnimateLyrics { get; set; } = true;
    internal IdleSettings Idle { get; set; } = IdleSettings.Default;
    public bool EnableIdleMode
    {
        get => Idle.Enabled;
        set => Idle = Idle with { Enabled = value };
    }

    public bool PauseGameTimeWhenIdle
    {
        get => Idle.PauseTime;
        set => Idle = Idle with { PauseTime = value };
    }

    public int IdleDelaySeconds
    {
        get => Idle.DelaySeconds;
        set => Idle = Idle with { DelaySeconds = Math.Clamp(value, 1, IdleSettings.MaxDelay) };
    }

    public bool IdlePlayerOnRight
    {
        get => Idle.PlayerOnRight;
        set => Idle = Idle with { PlayerOnRight = value };
    }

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
        set => Provider = string.Equals(value, "KuGou", StringComparison.OrdinalIgnoreCase) ? MusicProvider.KuGouLite :
            Enum.TryParse(value, true, out MusicProvider provider) && Enum.IsDefined(provider)
            ? provider
            : MusicProvider.None;
    }

    internal LyricStyle Style { get; set; } = LyricStyle.Default;

    public bool KeepFloatingLyricsLevel
    {
        get => Style.KeepFloatingLyricsLevel;
        set => Style = Style with { KeepFloatingLyricsLevel = value };
    }

    public bool PinLyricsToBottom
    {
        get => Style.PinLyricsToBottom;
        set => Style = Style with { PinLyricsToBottom = value };
    }

    public int LyricFontSize
    {
        get => Style.FontSize;
        set => Style = Style with { FontSize = Math.Clamp(value, LyricStyle.MinFontSize, LyricStyle.MaxFontSize) };
    }

    public string LyricFontColor
    {
        get => LyricStyle.Hex(Style.TextColor);
        set => Style = Style with { TextColor = LyricStyle.ParseColor(value, LyricStyle.Default.TextColor) };
    }

    public int LyricGlow
    {
        get => Style.Glow;
        set => Style = Style with { Glow = Math.Clamp(value, 0, MaxGlow) };
    }

    public string LyricGlowColor
    {
        get => LyricStyle.Hex(Style.GlowColor);
        set => Style = Style with { GlowColor = LyricStyle.ParseColor(value, LyricStyle.Default.GlowColor) };
    }

    public int LyricOutlineWidth
    {
        get => Style.OutlineWidth;
        set => Style = Style with { OutlineWidth = Math.Clamp(value, 0, LyricStyle.MaxOutlineWidth) };
    }

    public string LyricOutlineColor
    {
        get => LyricStyle.Hex(Style.OutlineColor);
        set => Style = Style with { OutlineColor = LyricStyle.ParseColor(value, LyricStyle.Default.OutlineColor) };
    }

    public string LyricParticleEffect
    {
        get => ParticleStyle.ToString();
        set => ParticleStyle = Enum.TryParse(value, true, out LyricParticleStyle style) && Enum.IsDefined(style)
            ? style
            : LyricParticleStyle.Default;
    }

    internal LyricParticleStyle ParticleStyle { get; set; }
    internal bool DissolveLyrics => AnimateLyrics && ParticleStyle != LyricParticleStyle.None;
    internal MusicProvider Provider { get; set; }
    internal bool HasCinematicShortcut => CinematicModeKey is not (SButton.None or SButton.F4) && CinematicModeKey != OpenMenuKey;

    internal Season? ResolveParticleSeason(Season currentSeason) => !DissolveLyrics ? null : ParticleStyle switch
    {
        LyricParticleStyle.Spring => Season.Spring,
        LyricParticleStyle.Summer => Season.Summer,
        LyricParticleStyle.Fall => Season.Fall,
        LyricParticleStyle.Winter => Season.Winter,
        _ => currentSeason
    };
}

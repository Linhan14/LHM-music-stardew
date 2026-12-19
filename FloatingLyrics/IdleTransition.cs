using Microsoft.Xna.Framework;

namespace FloatingLyrics;

/// <summary>Timing for the two lyric layers and the camera, independent of the audio clock.</summary>
internal sealed class IdleTransition
{
    private const float HideCaptionMs = 360;
    private const float PullBackMs = 2200;
    private const float RevealMs = 540;
    private const float ReturnMs = 1650;
    private double quietMs;
    private float entryMs;
    private float returnDuration;
    private float returnFrom;
    private float captionFrom;

    public bool Active { get; private set; }
    public bool Leaving { get; private set; }
    public float ExitMs { get; private set; }
    public float Camera { get; private set; }
    public float PanelOpacity { get; private set; }
    public float CaptionOpacity { get; private set; } = 1;

    public void Reset()
    {
        quietMs = entryMs = Camera = PanelOpacity = ExitMs = 0;
        CaptionOpacity = 1;
        Active = Leaving = false;
    }

    public void Update(double elapsedMs, int delaySeconds, bool hasInput, bool hasLyrics, bool loading)
    {
        // A new playlist track can be buffering while the farmer is still idle.
        if (hasInput || (!hasLyrics && !loading))
        {
            quietMs = 0;
            if (Active && !Leaving)
            {
                Leaving = true;
                returnFrom = Camera;
                captionFrom = CaptionOpacity;
                returnDuration = Math.Max(HideCaptionMs, ReturnMs * MathF.Sqrt(Camera));
            }
        }
        else if (!Active && hasLyrics)
        {
            quietMs += elapsedMs;
            if (quietMs >= delaySeconds * 1000)
                Active = true;
        }

        if (!Active)
            return;

        if (Leaving)
        {
            ExitMs += (float)elapsedMs;
            float elapsed = Math.Max(0, ExitMs - PanelOpacity * 180);
            Camera = returnFrom * (1 - LyricTransition.Ease(elapsed / returnDuration));
            CaptionOpacity = MathHelper.Lerp(captionFrom, 1,
                LyricTransition.Ease(1 - (returnDuration - elapsed) / HideCaptionMs));
            if (elapsed >= returnDuration)
                Reset();
            return;
        }

        entryMs = Math.Min(HideCaptionMs + PullBackMs + RevealMs, entryMs + (float)elapsedMs);
        CaptionOpacity = 1 - LyricTransition.Ease(entryMs / HideCaptionMs);
        Camera = LyricTransition.Ease((entryMs - HideCaptionMs) / PullBackMs);
        PanelOpacity = LyricTransition.Ease((entryMs - HideCaptionMs - PullBackMs) / RevealMs);
    }
}

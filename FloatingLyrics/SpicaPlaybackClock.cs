// Adapted from Spica-Kg Playback/PlaybackClock.cs, revision 2da7929.
// Copyright (c) 2026 to_mo_to. MIT license, see licenses/Spica-Kg-LICENSE.txt.
namespace FloatingLyrics;

// The game loop owns the clock. NAudio acknowledges a seek by stopping the old
// output run, so we can use that event instead of polling a floating-point target.
internal sealed class SpicaPlaybackClock
{
    private enum Phase { Idle, Preparing, Seeking, Live }
    private Phase phase;
    private long duration;
    private long anchor;

    public bool WantsPlaying { get; private set; }
    public bool Seeking => phase == Phase.Seeking;
    public bool Preparing => phase == Phase.Preparing;
    public long PositionMs { get; private set; }

    public void Begin(long durationHint)
    {
        duration = Math.Max(0, durationHint);
        PositionMs = anchor = 0;
        WantsPlaying = true;
        phase = Phase.Preparing;
    }

    public void Stop()
    {
        phase = Phase.Idle;
        WantsPlaying = false;
        duration = PositionMs = anchor = 0;
    }

    public void SetPlaying(bool play) => WantsPlaying = play;

    public void Seek(long milliseconds)
    {
        if (phase == Phase.Idle)
            return;
        PositionMs = anchor = Clamp(milliseconds);
        if (!Preparing)
            phase = Phase.Seeking;
    }

    public long Attach(long durationMs, long? positionMs = null)
    {
        duration = durationMs;
        PositionMs = anchor = Clamp(positionMs ?? anchor);
        phase = Phase.Live;
        return anchor;
    }

    public void Tick(long devicePositionMs)
    {
        if (phase == Phase.Live && WantsPlaying)
            PositionMs = Math.Clamp(devicePositionMs, 0, duration);
    }

    private long Clamp(long position) => Math.Clamp(position, 0, Math.Max(0, duration - 1));
}

namespace FloatingLyrics;

internal sealed partial class MusicPlayback
{
    // The listener mirrors the leader's *actual* order, including shuffle and
    // radio recommendations. Never run a second shuffle or recommendation feed.
    private List<MusicSong>? sharedQueue;
    private int sharedIndex;
    private PlaybackMode sharedMode;
    private long sharedPosition;
    private long sharedAt;
    private bool sharedPlaying;

    public bool IsListening => sharedQueue is not null;
    public bool IsLeading { get; set; }
    public int TrackRevision { get; private set; }
    public int SeekRevision { get; private set; }
    public int QueueRevision { get; private set; }
    public MusicProvider CatalogProvider => catalog?.Provider ?? MusicProvider.None;
    public bool IsShortPreview => Song is { DurationMs: > 0 } song && DurationMs > 0 &&
        DurationMs + Math.Max(5000, song.DurationMs / 10) < song.DurationMs;

    public void BeginListening()
    {
        Stop();
        sharedQueue = new List<MusicSong>();
        sharedIndex = -1;
        sharedMode = PlaybackMode.ListLoop;
    }

    public void EndListening()
    {
        if (!IsListening)
            return;
        bool expired = NoticeKey == "online.login";
        Stop();
        // Let PlayerMenu follow its usual expired-login path, including when
        // the account expired while the menu was closed.
        if (expired)
            NoticeKey = "online.login";
    }

    public void AppendSharedTracks(IEnumerable<MusicSong> songs) => sharedQueue?.AddRange(songs);

    // Extrapolate from receipt, not the other PC's wall clock. Re-evaluate
    // when the decoder attaches, so loading time doesn't become a permanent lag.
    private long ListenerPosition => sharedPosition + (sharedPlaying ? Environment.TickCount64 - sharedAt : 0);

    public void FollowLeader(TogetherState state, MusicSong song, bool newTrack, bool newQueue, bool seek)
    {
        if (sharedQueue is null)
            return;
        if (newQueue)
            sharedQueue.Clear();
        sharedIndex = state.Index;
        sharedMode = state.Mode;
        sharedAt = Environment.TickCount64;
        sharedPosition = state.Position + (state.Playing ? state.Delay : 0);
        bool force = seek || sharedPlaying != state.Playing;
        sharedPlaying = state.Playing;

        if (newTrack || (Status == PlaybackStatus.Ended && (seek || sharedPosition + 1500 < DurationMs)))
            StartSong(song);
        if (Status is PlaybackStatus.Error or PlaybackStatus.Ended)
            return;

        try
        {
            bool changed = clock.WantsPlaying != sharedPlaying;
            clock.SetPlaying(sharedPlaying);
            if (!sharedPlaying && changed)
                PauseLyrics();
            AlignListener(force);
            if (changed)
                ApplyPlayState();
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    private void AlignListener(bool force)
    {
        if (pausedForCutscene || Status is PlaybackStatus.Error or PlaybackStatus.Ended)
            return;
        long target = ListenerPosition;
        // Ignore ordinary decoder/network jitter. Always honor explicit seeks
        // and pause commands, including while a previous seek is stopping.
        if (clock.Preparing || Math.Abs(target - PositionMs) > (force || !sharedPlaying ? 40 : 700))
            SeekCore(target);
    }

    public bool SkipUnavailableTogether()
    {
        if (heart is null && !CanStep(1))
            return false;
        MusicSong? next = heart is null ? queue.Step(1) : heart.Next();
        if (next is null)
        {
            // A recommendation may still be in flight. Silence the old track
            // until UpdateHeart picks up the next batch or reports the error.
            Reset();
            Status = PlaybackStatus.Opening;
            return true;
        }
        bool paused = Status is PlaybackStatus.Paused or PlaybackStatus.Playing && !clock.WantsPlaying;
        StartSong(next);
        if (paused)
            clock.SetPlaying(false);
        return true;
    }
}

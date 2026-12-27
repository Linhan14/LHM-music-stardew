namespace FloatingLyrics;

internal enum PlaybackStatus { Idle, Opening, Playing, Paused, Ended, Error }

internal sealed class MusicPlayback : IDisposable
{
    private IPlayableMusicCatalog? catalog;
    private readonly MusicAudioDownload download = new();
    private readonly bool animateLyrics;
    private readonly Action<string> warn;
    private CancellationTokenSource? lifetime;
    private Task<OpenResult>? opening;
    private Task<LrcTimeline>? lyricsRequest;
    private LrcTimeline? sourceLyrics;
    private Task<LrcTimeline>? layoutRequest;
    private LyricLayout? requestedLayout;
    private MusicAudioTrack? audio;
    private readonly SpicaPlaybackClock clock = new();
    private LrcTimeline timeline = LrcTimeline.Empty;
    private readonly PlaybackQueue queue = new();
    private int failedOpenings;
    private int volume = 100;

    public MusicPlayback(IMusicCatalog? catalog, bool animateLyrics, LyricTransition lyrics, Action<string> warn)
    {
        this.catalog = catalog as IPlayableMusicCatalog;
        this.animateLyrics = animateLyrics;
        Lyrics = lyrics;
        this.warn = warn;
    }

    public MusicSong? Song { get; private set; }
    public PlaybackStatus Status { get; private set; }
    public long PositionMs => Status == PlaybackStatus.Ended ? DurationMs : clock.PositionMs;
    public long DurationMs { get; private set; }
    public bool CanSeek => DurationMs > 0 && Status is PlaybackStatus.Opening or PlaybackStatus.Playing or PlaybackStatus.Paused;
    public bool WantsPlaying => clock.WantsPlaying;
    public string? NoticeKey { get; private set; }
    public int QueueCount => queue.Count;
    public int QueueIndex => queue.Index;
    public PlaybackMode Mode => queue.Mode;
    public bool CanChangeTrack => queue.Count > 1;
    public MusicSong QueuedSong(int index) => queue[index];
    public LyricTransition Lyrics { get; }
    public LrcTimeline Timeline => timeline;
    public bool LoadingLyrics => Status == PlaybackStatus.Opening || lyricsRequest is not null || layoutRequest is not null;

    public int Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0, 100);
            audio?.SetVolume(volume);
        }
    }

    public void SelectCatalog(IMusicCatalog? selected)
    {
        Stop();
        catalog = selected as IPlayableMusicCatalog;
    }

    public void Play(MusicSong song)
    {
        queue.Clear();
        failedOpenings = 0;
        StartSong(song);
    }

    public bool PlayPlaylist(IEnumerable<MusicSong> songs, MusicSong? startAt = null)
    {
        if (catalog is null)
            return false;
        MusicSong[] playable = songs.Where(song => song.CanPlay).ToArray();
        if (playable.Length == 0)
            return false;

        queue.Load(playable, startAt is null ? -1 : Array.IndexOf(playable, startAt));
        failedOpenings = 0;
        StartSong(queue[QueueIndex]);
        return true;
    }

    public void CycleMode() => queue.CycleMode();

    public void ChangeTrack(int direction)
    {
        if (!CanChangeTrack)
            return;
        failedOpenings = 0;
        StartSong(queue.Step(direction));
    }

    public void PlayQueued(int index)
    {
        if (index < 0 || index >= queue.Count)
            return;
        failedOpenings = 0;
        StartSong(queue.Select(index));
    }

    public void TogglePause()
    {
        if (Song is not { } song)
            return;

        try
        {
            if (Status is PlaybackStatus.Ended or PlaybackStatus.Error)
            {
                failedOpenings = 0;
                StartSong(song);
                return;
            }
            // Keep the most recent command while opening a track or waiting for the old run to stop.
            if (!clock.Seeking && audio?.Completion is { IsCompleted: true })
                return;
            clock.SetPlaying(!clock.WantsPlaying);
            if (clock.Preparing)
                return;
            if (!clock.Seeking && audio is not null)
            {
                if (clock.WantsPlaying)
                    audio.Play();
                else
                    audio.Pause();
            }
            Status = clock.WantsPlaying ? PlaybackStatus.Playing : PlaybackStatus.Paused;
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    public void Seek(long positionMs)
    {
        if (!CanSeek)
            return;

        try
        {
            bool stopping = clock.Seeking;
            clock.Seek(positionMs);
            if (!stopping && audio?.Completion is { IsCompleted: false })
                audio.RequestStop();
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    public void Update(double elapsedMs, LyricLayout layout, bool cinematicMode)
    {
        if (!cinematicMode)
            Lyrics.CancelCinematicDissolve();
        Lyrics.Advance(elapsedMs);
        try
        {
            if (opening is { IsCompletedSuccessfully: true } ready)
            {
                opening = null;
                if (ready.Result.Audio is not { } track)
                {
                    string error = ready.Result.Error ?? "online.audio";
                    if (!SkipFailedTrack(error))
                        Fail(error);
                    return;
                }

                audio = track;
                DurationMs = track.DurationMs;
                audio.SetVolume(Volume);
                long start = clock.Attach(DurationMs);
                if (start > 0)
                    audio.Reposition(start);
                if (clock.WantsPlaying)
                    audio.Play();
                Status = clock.WantsPlaying ? PlaybackStatus.Playing : PlaybackStatus.Paused;
                failedOpenings = 0;
                lyricsRequest = FetchLyricsAsync(Song!, lifetime!.Token);
            }

            if (audio is null)
                return;

            if (lyricsRequest is { IsCompletedSuccessfully: true } loaded)
            {
                sourceLyrics = loaded.Result;
                lyricsRequest = null;
            }

            var run = audio.Completion;
            bool snap = clock.Seeking && (run is null || run.IsCompleted);
            if (snap)
            {
                audio.Reposition(clock.Attach(DurationMs));
                if (clock.WantsPlaying)
                    audio.Play();
            }
            else if (clock.Seeking)
                return;
            else if (run is { IsCompletedSuccessfully: true })
            {
                if (run.Result.Exception is { } error)
                    AudioFailed(error);
                else
                    EndSong();
                return;
            }

            clock.Tick(audio.PositionMs);
            bool reflowed = UpdateLyricLayout(layout);
            LyricCue? cue = timeline.At(PositionMs, out long? nextChangeMs);
            float fraction = cue is { } line ? SpicaLyricTiming.Progress(line, PositionMs, nextChangeMs ?? DurationMs) : 1;
            Lyrics.SetLine(cue, instant: snap || reflowed || !animateLyrics, sungFraction: fraction);
            if (cinematicMode && animateLyrics)
                Lyrics.UpdateCinematicDissolve(PositionMs, Math.Min(nextChangeMs ?? DurationMs, DurationMs));
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    public void Stop()
    {
        Reset();
        queue.Clear();
        failedOpenings = 0;
        Song = null;
        Status = PlaybackStatus.Idle;
    }

    public void Dispose()
    {
        Stop();
        download.Dispose();
    }

    private void StartSong(MusicSong song, bool preserveDissolve = false)
    {
        Reset(preserveDissolve);
        Song = song;
        if (!song.CanPlay || catalog is null)
        {
            Fail("online.unavailable");
            return;
        }

        lifetime = new CancellationTokenSource();
        CancellationToken token = lifetime.Token;
        Status = PlaybackStatus.Opening;
        DurationMs = Math.Max(0, song.DurationMs);
        clock.Begin(DurationMs);
        IPlayableMusicCatalog source = catalog;
        opening = Task.Run(() => PrepareAsync(source, song, token));
    }

    private async Task<OpenResult> PrepareAsync(IPlayableMusicCatalog source, MusicSong song, CancellationToken token)
    {
        Stream? content = null;
        try
        {
            content = await source.OpenAudioAsync(song, download, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var track = new MusicAudioTrack(content, warn);
            content = null;
            return new OpenResult(track, null);
        }
        catch (MusicServiceException error)
        {
            if (error.MessageKey == "online.media-download")
                warn($"Could not load {source.Provider} audio from the CDN (HTTP {error.Code}).");
            return new OpenResult(null, error.MessageKey);
        }
        catch (OperationCanceledException) { return new OpenResult(null, null); }
        catch (Exception error)
        {
            warn($"Could not open {source.Provider} audio ({error.GetType().Name}).");
            return new OpenResult(null, "online.audio");
        }
        finally
        {
            content?.Dispose();
        }
    }

    private async Task<LrcTimeline> FetchLyricsAsync(MusicSong song, CancellationToken token)
    {
        try
        {
            return catalog is { } source ? await source.GetLyricsAsync(song, token).ConfigureAwait(false) : LrcTimeline.Empty;
        }
        catch (OperationCanceledException) { return LrcTimeline.Empty; }
        catch (Exception error)
        {
            warn($"Could not load music lyrics ({error.GetType().Name}).");
            return LrcTimeline.Empty;
        }
    }

    // Keep the original cues. While resizing, only run one measurement pass at a time
    // and discard its result if the requested layout has already changed.
    private bool UpdateLyricLayout(LyricLayout layout)
    {
        if (sourceLyrics is not { } source || layoutRequest is { IsCompleted: false })
            return false;

        if (layoutRequest is { } ready)
        {
            layoutRequest = null;
            if (requestedLayout == layout)
            {
                bool replacing = timeline != LrcTimeline.Empty;
                timeline = ready.Result;
                return replacing;
            }
        }
        if (requestedLayout == layout)
            return false;

        requestedLayout = layout;
        long duration = DurationMs;
        CancellationToken token = lifetime!.Token;
        layoutRequest = Task.Run(() =>
        {
            try { return source.WithSingleLines(layout, duration, token); }
            catch (OperationCanceledException) { return LrcTimeline.Empty; }
            catch (Exception error)
            {
                warn($"Could not lay out music lyrics ({error.GetType().Name}).");
                return LrcTimeline.Empty;
            }
        });
        return false;
    }

    private void EndSong()
    {
        Lyrics.SetLine(null, instant: !animateLyrics);
        if (Mode == PlaybackMode.RepeatOne || queue.Count == 1)
        {
            clock.Begin(DurationMs);
            audio!.Reposition(clock.Attach(DurationMs));
            audio.Play();
            return;
        }

        if (queue.Count > 1)
        {
            StartSong(queue.Step(1), preserveDissolve: true);
            return;
        }

        ReleaseTrack();
        Status = PlaybackStatus.Ended;
    }

    private bool SkipFailedTrack(string error)
    {
        if (Mode == PlaybackMode.RepeatOne ||
            error is not ("online.unavailable" or "online.preview-only" or "online.media-download") ||
            ++failedOpenings >= queue.Count)
            return false;

        StartSong(queue.Step(1), preserveDissolve: true);
        return true;
    }

    private void AudioFailed(Exception error)
    {
        warn($"Music playback failed ({error.GetType().Name}).");
        Fail("online.audio");
    }

    private void Fail(string key)
    {
        Reset();
        Status = PlaybackStatus.Error;
        NoticeKey = key;
    }

    private void Reset(bool preserveDissolve = false)
    {
        ReleaseTrack();
        DurationMs = 0;
        NoticeKey = null;
        if (!preserveDissolve)
            Lyrics.SetLine(null, instant: true);
    }

    private void ReleaseTrack()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        if (opening is { } waiting)
            _ = ReleaseUnusedAsync(waiting);
        opening = null;
        audio?.Dispose();
        audio = null;
        clock.Stop();
        lyricsRequest = null;
        sourceLyrics = null;
        layoutRequest = null;
        requestedLayout = null;
        timeline = LrcTimeline.Empty;
    }

    private static async Task ReleaseUnusedAsync(Task<OpenResult> waiting) =>
        (await waiting.ConfigureAwait(false)).Audio?.Dispose();

    private sealed record OpenResult(MusicAudioTrack? Audio, string? Error);
}

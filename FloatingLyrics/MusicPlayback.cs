namespace FloatingLyrics;

internal enum PlaybackStatus { Idle, Opening, Playing, Paused, Ended, Error }

internal sealed class MusicPlayback : IDisposable
{
    private IMusicCatalog catalog;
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
    private long? seekTarget;
    private LrcTimeline timeline = LrcTimeline.Empty;
    private readonly PlaybackQueue queue = new();
    private int failedOpenings;
    private int volume = 100;

    public MusicPlayback(IMusicCatalog catalog, bool animateLyrics, LyricTransition lyrics, Action<string> warn)
    {
        this.catalog = catalog;
        this.animateLyrics = animateLyrics;
        Lyrics = lyrics;
        this.warn = warn;
    }

    public MusicSong? Song { get; private set; }
    public PlaybackStatus Status { get; private set; }
    public long PositionMs { get; private set; }
    public long DurationMs { get; private set; }
    public bool CanSeek => audio is not null && seekTarget is null && Status is PlaybackStatus.Playing or PlaybackStatus.Paused;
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

    public void SelectCatalog(IMusicCatalog selected)
    {
        Stop();
        catalog = selected;
    }

    public void Play(MusicSong song)
    {
        queue.Clear();
        failedOpenings = 0;
        StartSong(song);
    }

    public bool PlayPlaylist(IEnumerable<MusicSong> songs, MusicSong? startAt = null)
    {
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
        if (Song is not { } song || seekTarget is not null || audio?.Completion is { IsCompleted: true })
            return;

        try
        {
            switch (Status)
            {
                case PlaybackStatus.Playing:
                    audio!.Pause();
                    Status = PlaybackStatus.Paused;
                    break;
                case PlaybackStatus.Paused:
                    audio!.Play();
                    Status = PlaybackStatus.Playing;
                    break;
                case PlaybackStatus.Ended or PlaybackStatus.Error:
                    failedOpenings = 0;
                    StartSong(song);
                    break;
            }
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
            seekTarget = Math.Clamp(positionMs, 0, DurationMs - 1);
            if (audio!.Completion is { IsCompleted: false })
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
                audio.Play();
                Status = PlaybackStatus.Playing;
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
            bool snap = seekTarget is { } && (run is null || run.IsCompleted);
            if (snap)
            {
                audio.Reposition(seekTarget!.Value);
                seekTarget = null;
                if (Status == PlaybackStatus.Playing)
                    audio.Play();
            }
            else if (seekTarget is not null)
                return;
            else if (run is { IsCompletedSuccessfully: true })
            {
                if (run.Result.Exception is { } error)
                    AudioFailed(error);
                else
                    EndSong();
                return;
            }

            PositionMs = audio.PositionMs;
            bool reflowed = UpdateLyricLayout(layout);
            LyricCue? cue = timeline.At(PositionMs, out long? nextChangeMs);
            Lyrics.SetLine(cue, instant: snap || reflowed || !animateLyrics);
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
        if (!song.CanPlay)
        {
            Fail("online.unavailable");
            return;
        }

        lifetime = new CancellationTokenSource();
        CancellationToken token = lifetime.Token;
        Status = PlaybackStatus.Opening;
        IMusicCatalog source = catalog;
        opening = Task.Run(() => PrepareAsync(source, song, token));
    }

    private async Task<OpenResult> PrepareAsync(IMusicCatalog source, MusicSong song, CancellationToken token)
    {
        MemoryStream? content = null;
        try
        {
            Uri address = await source.GetStreamAddressAsync(song, token).ConfigureAwait(false);
            content = await download.DownloadAsync(address, source.Provider, token).ConfigureAwait(false);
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
            return await catalog.GetLyricsAsync(song, token).ConfigureAwait(false);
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
            audio!.Reposition(0);
            audio.Play();
            PositionMs = 0;
            return;
        }

        if (queue.Count > 1)
        {
            StartSong(queue.Step(1), preserveDissolve: true);
            return;
        }

        ReleaseTrack();
        PositionMs = DurationMs;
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
        PositionMs = DurationMs = 0;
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
        seekTarget = null;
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

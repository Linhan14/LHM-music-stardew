namespace FloatingLyrics;

internal enum PlaybackStatus { Idle, Opening, Playing, Paused, Ended, Error }

internal sealed partial class MusicPlayback : IDisposable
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
    private bool pausedForCutscene;
    private bool resumeLyrics;
    private LrcTimeline timeline = LrcTimeline.Empty;
    private readonly PlaybackQueue queue = new();
    private HeartQueue? heart;
    private long sourcePlaylistId;
    private double heartMessageMs;
    private string? heartMessage;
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
    public long PositionMs => follow is not null ? followPositionMs :
        Status == PlaybackStatus.Ended ? DurationMs : clock.PositionMs;
    public long DurationMs { get; private set; }
    public bool CanSeek => !IsListening && follow is null && DurationMs > 0 && Status is PlaybackStatus.Opening or PlaybackStatus.Playing or PlaybackStatus.Paused;
    public bool WantsPlaying => follow is not null ? Status == PlaybackStatus.Playing : clock.WantsPlaying && !pausedForCutscene;
    public string? NoticeKey { get; private set; }
    public int QueueCount => sharedQueue?.Count ?? heart?.Count ?? queue.Count;
    public int QueueIndex => IsListening ? (sharedIndex < QueueCount ? sharedIndex : -1) :
        heart?.Index ?? (InOriginalQueue ? queue.Index : -1);
    private bool InOriginalQueue => queue.Index >= 0 && queue[queue.Index].Id == Song?.Id && queue[queue.Index].Mid == Song.Mid;
    public PlaybackMode Mode => IsListening ? sharedMode : queue.Mode;
    public string? HeartNotice => heartMessageMs > 0 ? heartMessage :
        heart is { Loading: true } ? "playback.heart-loading" : null;
    public bool CanStep(int direction) => !IsListening && (heart is not null
        ? direction > 0 ? !heart.WaitingForNext : heart.Index > 0
        : queue.Count > 1 || (queue.Count == 1 && !InOriginalQueue));
    public MusicSong QueuedSong(int index) => sharedQueue?[index] ?? (heart is null ? queue[index] : heart[index]);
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
        if (follow is not null || IsListening)
            return;
        queue.Clear();
        sourcePlaylistId = 0;
        ResetHeart(song);
        failedOpenings = 0;
        StartSong(song);
    }

    public bool PlayPlaylist(IEnumerable<MusicSong> songs, MusicSong? startAt = null, long playlistId = 0)
    {
        if (catalog is null || IsListening)
            return false;
        MusicSong[] playable = songs.Where(song => song.CanPlay).ToArray();
        if (playable.Length == 0)
            return false;

        queue.Load(playable, startAt is null ? -1 : Array.IndexOf(playable, startAt));
        sourcePlaylistId = playlistId;
        ResetHeart(queue[queue.Index]);
        failedOpenings = 0;
        StartSong(queue[queue.Index]);
        return true;
    }

    public void CycleMode()
    {
        if (follow is not null || IsListening)
            return;
        if (Mode == PlaybackMode.Heart)
        {
            queue.ResumeAt(Song);
            // A failed open may be waiting on a recommendation instead of an audio task.
            if (heart is { WaitingForNext: true } && Status == PlaybackStatus.Opening && opening is null)
                Fail(NoticeKey ?? "online.unavailable");
        }
        queue.CycleMode(catalog is IHeartCatalog);
        ResetHeart(Song);
    }

    private void ResetHeart(MusicSong? current)
    {
        QueueRevision++;
        heart?.Dispose();
        heart = null;
        heartMessageMs = 0;
        if (Mode == PlaybackMode.Heart && current is not null && catalog is IHeartCatalog stream)
            heart = new HeartQueue(stream, sourcePlaylistId, current);
    }

    private void UpdateHeart(double elapsedMs)
    {
        if (heartMessageMs > 0)
            heartMessageMs -= elapsedMs;
        if (heart is null)
            return;
        if (heart.Update() is { } message)
        {
            bool advance = heart.WaitingForNext;
            CycleMode();
            heartMessage = message;
            heartMessageMs = 5500;
            if (advance && CanStep(1))
                ChangeTrack(1);
        }
        else if (heart.WaitingForNext && heart.Index + 1 < heart.Count)
            StartSong(heart.Select(heart.Index + 1), preserveDissolve: true);
    }

    public void ChangeTrack(int direction)
    {
        if (!CanStep(direction))
            return;
        failedOpenings = 0;
        if (heart is null)
            StartSong(queue.Step(direction));
        else if (direction < 0)
            StartSong(heart.Select(heart.Index - 1));
        else if (heart.Next() is { } next)
            StartSong(next);
    }

    public void PlayQueued(int index)
    {
        if (IsListening || index < 0 || index >= QueueCount)
            return;
        failedOpenings = 0;
        StartSong(heart is null ? queue.Select(index) : heart.Select(index));
    }

    public void TogglePause()
    {
        if (follow is not null || IsListening || Song is not { } song)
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
            if (!clock.WantsPlaying)
                PauseLyrics();
            ApplyPlayState();
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    private void PauseLyrics()
    {
        // Keep the timeline and the playback position, including pending seeks.
        Lyrics.SetLine(null, instant: true);
        resumeLyrics = true;
    }

    private void ApplyPlayState()
    {
        if (audio is null)
            return;
        if (!clock.Seeking && audio.Completion is not { IsCompleted: true })
        {
            if (WantsPlaying)
                audio.Play();
            else
                audio.Pause();
        }
        Status = WantsPlaying ? PlaybackStatus.Playing : PlaybackStatus.Paused;
    }

    public void Seek(long positionMs)
    {
        if (!CanSeek)
            return;

        SeekRevision++;
        SeekCore(positionMs);
    }

    private void SeekCore(long positionMs)
    {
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

    public void Update(double elapsedMs, LyricLayout layout, bool cinematicMode, bool pauseForCutscene = false)
    {
        if (!cinematicMode)
            Lyrics.CancelCinematicDissolve();
        Lyrics.Advance(elapsedMs);
        try
        {
            if (follow is not null)
            {
                UpdateFollow(follow, layout, cinematicMode, pauseForCutscene);
                return;
            }
            // Leave the user's play/pause choice on the clock. Hold completed loads,
            // seeks and queue advances until the game releases the cutscene.
            if (pausedForCutscene != pauseForCutscene)
            {
                pausedForCutscene = pauseForCutscene;
                if (pausedForCutscene)
                    PauseLyrics();
                else if (IsListening)
                    AlignListener(force: true);
                if (clock.WantsPlaying)
                    ApplyPlayState();
            }
            if (pausedForCutscene)
                return;

            UpdateHeart(elapsedMs);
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
                if ((IsListening || IsLeading) && IsShortPreview)
                {
                    Fail("online.preview-only");
                    return;
                }
                audio.SetVolume(Volume);
                long start = clock.Attach(DurationMs, IsListening ? ListenerPosition : null);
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
            SyncLyrics(layout, cinematicMode, snap);
        }
        catch (Exception error)
        {
            AudioFailed(error);
        }
    }

    private void SyncLyrics(LyricLayout layout, bool cinematicMode, bool snap)
    {
        if (lyricsRequest is { IsCompletedSuccessfully: true } loaded)
        {
            sourceLyrics = loaded.Result;
            lyricsRequest = null;
        }
        bool reflowed = UpdateLyricLayout(layout);
        // A late download, layout change or seek can finish while paused.
        // Only display a cue once playback actually resumes.
        if (!WantsPlaying)
            return;
        LyricCue? cue = timeline.At(PositionMs, out long? nextChangeMs);
        float fraction = cue is { } line ? SpicaLyricTiming.Progress(line, PositionMs, nextChangeMs ?? DurationMs) : 1;
        Lyrics.SetLine(cue, instant: snap || resumeLyrics || reflowed || !animateLyrics, sungFraction: fraction);
        resumeLyrics = false;
        if (cinematicMode && animateLyrics)
            Lyrics.UpdateCinematicDissolve(PositionMs, Math.Min(nextChangeMs ?? DurationMs, DurationMs));
    }

    public void Stop()
    {
        IsLeading = false;
        sharedQueue = null;
        pausedForCutscene = false;
        Reset();
        follow?.Dispose();
        follow = null;
        followPositionMs = 0;
        if (Mode == PlaybackMode.Heart)
            queue.CycleMode();
        ResetHeart(null);
        sourcePlaylistId = 0;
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
        TrackRevision++;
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
            if (source.Provider == MusicProvider.Local)
                return new OpenResult(null, "local.audio-error");
            if (error.MessageKey == "online.media-download")
                warn($"Could not load {source.Provider} audio from the CDN (HTTP {error.Code}).");
            return new OpenResult(null, error.MessageKey);
        }
        catch (OperationCanceledException) { return new OpenResult(null, null); }
        catch (Exception error)
        {
            warn($"Could not open {source.Provider} audio ({error.GetType().Name}).");
            return new OpenResult(null, source.Provider == MusicProvider.Local ? "local.audio-error" : "online.audio");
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
        if (IsListening)
        {
            // Wait for the leader's next track, even if our decoder finished first.
            ReleaseTrack();
            Status = PlaybackStatus.Ended;
            return;
        }
        if (heart is not null)
        {
            if (heart.Next() is { } next)
                StartSong(next, preserveDissolve: true);
            return;
        }
        if (Mode == PlaybackMode.RepeatOne || (queue.Count == 1 && InOriginalQueue))
        {
            TrackRevision++;
            clock.Begin(DurationMs);
            audio!.Reposition(clock.Attach(DurationMs));
            audio.Play();
            return;
        }

        if (queue.Count > 0)
        {
            StartSong(queue.Step(1), preserveDissolve: true);
            return;
        }

        ReleaseTrack();
        Status = PlaybackStatus.Ended;
    }

    private bool SkipFailedTrack(string error)
    {
        // A shared queue has a single skip budget across both accounts.
        if (IsLeading || IsListening || Mode == PlaybackMode.RepeatOne ||
            error is not ("online.unavailable" or "online.preview-only" or "online.media-download" or "local.audio-error") ||
            ++failedOpenings >= (heart is null ? queue.Count : 6))
            return false;

        MusicSong? next = heart is null ? queue.Step(1) : heart.Next();
        if (next is not null)
            StartSong(next, preserveDissolve: true);
        else
            NoticeKey = error;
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
        resumeLyrics = false;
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

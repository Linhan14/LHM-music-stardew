namespace FloatingLyrics;

internal sealed partial class MusicPlayback
{
    private FollowSession? follow;
    private long followPositionMs;
    internal bool HasFollowTimeline => DurationMs > 0 && follow is { Current: { } track } session &&
        (track.HasTimeline || session.EstimateMs.HasValue);
    internal bool AutoSyncFollow => follow?.Current?.HasTimeline == true && HasFollowLyrics && DurationMs > 0;
    internal bool CanAlignFollow => follow?.Current is { HasTimeline: false } && DurationMs > 0;
    internal bool HasFollowLyrics => sourceLyrics?.Verses.Count > 0;
    internal bool MatchingLyrics => follow is { MatchPending: true } or { Request: not null } || LoadingLyrics;
    internal long[] FollowVersions => follow?.Versions ?? Array.Empty<long>();

    public void SelectFollow(IMediaReader? reader = null, IFollowLyrics? lyrics = null)
    {
        Stop();
        catalog = null;
        follow = new FollowSession(reader ?? new WindowsMediaReader(), lyrics ?? new FollowLyrics());
    }

    internal void RetryFollow(long? selectedDuration = null)
    {
        if (follow is not { Current: { } track } session)
        {
            if (follow is not null)
                SelectFollow();
            return;
        }
        if (selectedDuration is long ms && !FollowVersions.Contains(ms))
            return;

        // Keep the observed start (or the user's alignment) while resolving a version.
        Reset();
        session.Request = null;
        session.Versions = null;
        session.MatchPending = FollowLyrics.CanMatch(track);
        DurationMs = selectedDuration ?? track.DurationMs;
        Song = new MusicSong(0, track.Title, track.Artist, false, DurationMs: DurationMs);
        followPositionMs = Math.Min(DurationMs, session.PositionAt(Environment.TickCount64));
    }

    // Only move our lyric clock. No seek or other command goes to the media app.
    internal void AlignFollow(long positionMs)
    {
        if (!CanAlignFollow || follow is null)
            return;
        followPositionMs = Math.Clamp(positionMs, 0, DurationMs);
        follow.EstimateMs = followPositionMs;
        follow.AnchorMs = Environment.TickCount64;
        follow.Snap = true;
    }

    private void UpdateFollow(FollowSession session, LyricLayout layout, bool cinematicMode, bool cutscene)
    {
        long now = Environment.TickCount64;
        bool confirmed = false;
        bool snap = session.Snap || pausedForCutscene != cutscene;
        session.Snap = false;
        pausedForCutscene = cutscene;
        if (session.Poll(now) is { } result)
        {
            var previous = session.Current;
            long previousPosition = session.PositionAt(now);
            session.Observe(result);
            if (session.Current is not { } incoming)
            {
                if (previous is not null)
                    Reset();
                NoticeKey = result.Error;
                Status = PlaybackStatus.Idle;
                Song = null;
                followPositionMs = 0;
                session.MatchPending = false;
                session.Request = null;
                session.Versions = null;
                return;
            }
            bool newDuration = incoming.DurationMs > 0 &&
                (DurationMs == 0 || Math.Abs(DurationMs - incoming.DurationMs) > 1000);
            if (previous is null || !previous.SameRecording(incoming) || newDuration)
            {
                // Cancel the old lookup and detach any layout work before the next
                // recording becomes visible, even when only the player changed.
                RetryFollow();
                snap = true;
            }
            else
            {
                // Some apps publish the new title before its artist and duration.
                // Wait for a second consistent sample before sending a query.
                confirmed = true;
                snap |= incoming.Playing != previous.Playing || incoming.HasTimeline != previous.HasTimeline ||
                    Math.Abs(previousPosition - session.PositionAt(now)) > 350;
                if (incoming.DurationMs > 0 && incoming.DurationMs != DurationMs)
                {
                    DurationMs = incoming.DurationMs;
                    Song = Song! with { DurationMs = DurationMs };
                }
            }
            Status = incoming.Playing ? PlaybackStatus.Playing : PlaybackStatus.Paused;
        }
        if (session.Current is not { } track)
            return;
        if (confirmed && session.MatchPending && track.Playing)
        {
            session.MatchPending = false;
            lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            var query = track with { DurationMs = DurationMs };
            session.Request = Task.Run(async () =>
            {
                try { return await session.Lookup.FindAsync(query, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                        warn($"Could not match lyrics ({ex.GetType().Name}).");
                }
                return new FollowResult(query.DurationMs, LrcTimeline.Empty);
            });
        }
        if (session.Request is { IsCompletedSuccessfully: true } ready)
        {
            session.Request = null;
            session.Versions = ready.Result.Versions;
            sourceLyrics = ready.Result.Lyrics;
            if (DurationMs == 0)
                DurationMs = ready.Result.DurationMs;
            Song = Song! with { DurationMs = DurationMs };
        }
        followPositionMs = Math.Min(DurationMs, session.PositionAt(now));
        if (!track.Playing || cutscene || !HasFollowTimeline || PositionMs >= DurationMs)
        {
            Lyrics.SetLine(null, instant: true);
            return;
        }
        SyncLyrics(layout, cinematicMode, snap);
    }

    private sealed record MediaRead(MediaSnapshot? Media, string? Error = null);

    private sealed class FollowSession : IDisposable
    {
        private readonly IMediaReader reader;
        private readonly CancellationTokenSource stop = new();
        private Task<MediaRead>? pending;
        private long nextPoll;
        private long nextChangeRead;
        public IFollowLyrics Lookup { get; }
        public MediaSnapshot? Current { get; private set; }
        public bool MatchPending { get; set; }
        public Task<FollowResult>? Request { get; set; }
        public long[]? Versions { get; set; }
        public long? EstimateMs { get; set; }
        public long AnchorMs { get; set; }
        public bool Snap { get; set; }
        private bool waitingForStart;

        public FollowSession(IMediaReader reader, IFollowLyrics lookup) => (this.reader, Lookup) = (reader, lookup);

        public long PositionAt(long now)
        {
            if (Current is not { } track)
                return 0;
            if (track.HasTimeline)
                return track.PositionAt(now);
            if (EstimateMs is not long position)
                return 0;
            return track.Playing ? position + (long)(Math.Max(0, now - AnchorMs) * track.Rate) : position;
        }

        public void Observe(MediaRead sample)
        {
            var next = sample.Media?.ContinueFrom(Current);
            if (next is null || next.HasTimeline)
                EstimateMs = null;
            else if (Current is { } previous && previous.App == next.App && previous.Title == next.Title &&
                (previous.Artist == next.Artist || previous.Artist.Length == 0 || next.Artist.Length == 0))
            {
                // Anchor only when playback changes, so a steady clock doesn't
                // accumulate rounding errors on each poll. Keep a newer manual edit.
                if (previous.HasTimeline || previous.Playing != next.Playing || previous.Rate != next.Rate)
                {
                    if (previous.HasTimeline || EstimateMs.HasValue)
                        EstimateMs = PositionAt(next.CapturedMs);
                    AnchorMs = Math.Max(AnchorMs, next.CapturedMs);
                }
            }
            else
            {
                // A first observation may be anywhere in a song. Only start a
                // clock for an observed transition, never for a mid-song attach.
                EstimateMs = Current?.App == next.App || (waitingForStart && next.Playing) ? 0 : null;
                AnchorMs = next.CapturedMs;
            }
            waitingForStart = next is null && sample.Error is null;
            Current = next;
        }

        public MediaRead? Poll(long now)
        {
            if (pending is { IsCompletedSuccessfully: true } ready)
            {
                pending = null;
                nextPoll = now + (ready.Result.Error is not null ? 5000 : ready.Result.Media is null ? 1000 : 400);
                nextChangeRead = ready.Result.Error is null ? now + 50 : nextPoll;
                return ready.Result;
            }
            if (pending is null && (now >= nextPoll || (now >= nextChangeRead && reader.Changed)))
            {
                var token = stop.Token;
                pending = Task.Run(async () =>
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(4));
                    try { return new MediaRead(await reader.ReadAsync(deadline.Token).ConfigureAwait(false)); }
                    catch (PlatformNotSupportedException) { return new MediaRead(null, "follow.unsupported"); }
                    catch (UnauthorizedAccessException) { return new MediaRead(null, "follow.denied"); }
                    catch (Exception) { return new MediaRead(null, "follow.unavailable"); }
                });
            }
            return null;
        }

        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
            if (reader is IDisposable disposable)
            {
                // Unsubscribe off the game thread after any in-flight read has
                // finished selecting its media session.
                var lastRead = pending;
                _ = Task.Run(async () =>
                {
                    if (lastRead is not null)
                        await lastRead.ConfigureAwait(false);
                    disposable.Dispose();
                });
            }
            Lookup.Dispose();
        }
    }
}

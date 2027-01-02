using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using MediaStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace FloatingLyrics;

// Position is relative to the start of the recording and anchored to the monotonic
// clock at capture. The system's LastUpdatedTime is a UTC timestamp, not a game tick.
internal sealed record MediaSnapshot(string App, string Title, string Artist, long DurationMs,
    long PositionMs, long CapturedMs, double Rate, bool Playing, bool HasTimeline)
{
    // Keep the original pair separate from the interpolated display position.
    internal (long Position, DateTimeOffset Updated)? Report { get; init; }

    public long PositionAt(long now)
    {
        long elapsed = Playing && HasTimeline ? (long)(Math.Max(0, now - CapturedMs) * Rate) : 0;
        return DurationMs > 0 ? Math.Min(DurationMs, PositionMs + elapsed) : PositionMs + elapsed;
    }

    public bool SameRecording(MediaSnapshot other) => App == other.App && Title == other.Title &&
        Artist == other.Artist && (DurationMs == 0 || other.DurationMs == 0 || Math.Abs(DurationMs - other.DurationMs) <= 1000);

    public MediaSnapshot ContinueFrom(MediaSnapshot? previous)
    {
        if (!HasTimeline || Report is null || previous is not { HasTimeline: true } ||
            previous.Report != Report || !SameRecording(previous))
            return this;

        // A player can report a pause or rate change without republishing its
        // position. Apply the new state from now on, never over the entire song.
        return Playing == previous.Playing && Rate == previous.Rate
            ? this with { PositionMs = previous.PositionMs, CapturedMs = previous.CapturedMs }
            : this with { PositionMs = previous.PositionAt(CapturedMs) };
    }
}

internal interface IMediaReader
{
    bool Changed => false;
    Task<MediaSnapshot?> ReadAsync(CancellationToken token);
}

// Read-only GSMTC client. All WinRT calls run off the game's update thread.
internal sealed class WindowsMediaReader : IMediaReader, IDisposable
{
    private SessionManager? manager;
    private Session? watched;
    private volatile bool changed;
    public bool Changed => changed;

    // Events only wake up the reader. The game thread consumes complete snapshots.
    private void OnChanged(Session sender, object args) => changed = true;

    private void Watch(Session? session)
    {
        if (ReferenceEquals(session, watched))
            return;
        if (watched is { } old)
        {
            watched = null;
            try
            {
                old.TimelinePropertiesChanged -= OnChanged;
                old.PlaybackInfoChanged -= OnChanged;
                old.MediaPropertiesChanged -= OnChanged;
            }
            catch (Exception ex) when (ex is COMException or NotSupportedException) { }
        }
        if (session is null)
            return;
        watched = session;
        try
        {
            session.TimelinePropertiesChanged += OnChanged;
            session.PlaybackInfoChanged += OnChanged;
            session.MediaPropertiesChanged += OnChanged;
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException)
        {
            // Polling still works on players without change notifications.
        }
    }

    public void Dispose() => Watch(null);

    public async Task<MediaSnapshot?> ReadAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            throw new PlatformNotSupportedException();
        try
        {
            changed = false;
            manager ??= await SessionManager.RequestAsync().AsTask(token).WaitAsync(token).ConfigureAwait(false);
            var current = manager.GetCurrentSession();
            var session = Choose(current, manager);
            Watch(session);
            if (session is null)
                return null;

            var properties = await session.TryGetMediaPropertiesAsync().AsTask(token).WaitAsync(token).ConfigureAwait(false);
            string title = Clean(properties?.Title);
            if (title.Length == 0)
                return null;
            string artist = Clean(properties?.Artist);
            if (artist.Length == 0)
                artist = Clean(properties?.AlbumArtist);
            var state = session.GetPlaybackInfo();
            if (state.PlaybackStatus is not (MediaStatus.Playing or MediaStatus.Paused))
                return null;

            var time = Timeline(session);
            return Snapshot(session.SourceAppUserModelId, title, artist, state.PlaybackStatus == MediaStatus.Playing,
                state.PlaybackRate, time?.StartTime ?? default, time?.EndTime ?? default, time?.Position ?? default,
                time?.LastUpdatedTime ?? default, DateTimeOffset.UtcNow, Environment.TickCount64);
        }
        catch
        {
            // The manager can be disconnected when the shell or the media service restarts.
            Watch(null);
            manager = null;
            throw;
        }
    }

    private static GlobalSystemMediaTransportControlsSessionTimelineProperties? Timeline(Session session)
    {
        try { return session.GetTimelineProperties(); }
        catch (Exception ex) when (ex is NotSupportedException or COMException) { return null; }
    }

    private static Session? Choose(Session? current, SessionManager manager)
    {
        Session? best = null;
        int bestScore = 0;
        void Consider(Session? session)
        {
            if (session is null)
                return;
            GlobalSystemMediaTransportControlsSessionPlaybackInfo info;
            try { info = session.GetPlaybackInfo(); }
            catch (COMException) { return; } // One disappearing player shouldn't mask the others.
            int score = info.PlaybackStatus switch { MediaStatus.Playing => 5, MediaStatus.Paused => 1, _ => 0 };
            if (score == 0)
                return;
            if (info.PlaybackType == MediaPlaybackType.Music)
                score += 2;
            if (score < bestScore)
                return;
            // Among equally active players, prefer one with timing data.
            if (Timeline(session) is { } time && (time.Position > time.StartTime ||
                time.EndTime > time.StartTime && time.LastUpdatedTime > DateTimeOffset.UnixEpoch))
                score++;
            if (score > bestScore)
                (best, bestScore) = (session, score);
        }

        // Prefer the system's active session on ties, but a paused browser shouldn't
        // mask a playing music app. No app names or platform whitelist are needed.
        Consider(current);
        if (bestScore < 8)
            foreach (var session in manager.GetSessions())
                Consider(session);
        return best;
    }

    private static string Clean(string? text) =>
        string.IsNullOrWhiteSpace(text) || text.Length > 512 ? "" : text.ReplaceLineEndings(" ").Trim();

    internal static MediaSnapshot Snapshot(string app, string title, string artist, bool playing, double? rate,
        TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated, DateTimeOffset now, long tick)
    {
        double speed = rate is > 0 and <= 16 ? rate.Value : 1;
        long duration = Math.Max(0, (long)(end.TotalMilliseconds - start.TotalMilliseconds));
        long value = Math.Max(0, (long)(position.TotalMilliseconds - start.TotalMilliseconds));
        double age = (now - updated).TotalMilliseconds;
        bool dated = age >= -1000 && age <= (duration > 0 ? duration + 5000 : 86_400_000);
        // Some players publish a real position before the end time. The lyric
        // matcher can supply the length, but all-zero metadata isn't a clock.
        bool pausedAtStart = !playing && value == 0 && updated > DateTimeOffset.UnixEpoch && age >= -1000;
        bool timed = duration > 0 ? value <= duration && (dated || value > 0 || pausedAtStart) : value is > 0 and < 86_400_000;
        long reported = value;
        if (timed && playing && dated)
            value += (long)(Math.Max(0, age) * speed);
        return new MediaSnapshot(app, title, artist, duration, duration > 0 ? Math.Min(duration, value) : value,
            tick, speed, playing, timed) { Report = timed ? (reported, updated) : null };
    }
}

namespace FloatingLyrics;

/// <summary>A temporary stream of platform recommendations, independent of the user's playlist.</summary>
internal sealed class HeartQueue : IDisposable
{
    private const int PrefetchAt = 2;
    private const int HistoryLimit = 64;
    private readonly IHeartCatalog source;
    private readonly long playlistId;
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<MusicSong> tracks = new();
    private Task<(HeartBatch? Batch, string? Error)>? pending;
    private int page;
    private string cursor = "";
    private string? finished;

    public HeartQueue(IHeartCatalog source, long playlistId, MusicSong current)
    {
        this.source = source;
        this.playlistId = playlistId;
        tracks.Add(current);
        Prefetch();
    }

    public int Index { get; private set; }
    public int Count => tracks.Count;
    public MusicSong this[int index] => tracks[index];
    public bool WaitingForNext { get; private set; }
    public bool Loading => pending is not null && Remaining == 0;
    private int Remaining => Count - Index - 1;

    public MusicSong Select(int index)
    {
        WaitingForNext = false;
        Index = index;
        if (Index > HistoryLimit)
        {
            tracks.RemoveRange(0, Index - HistoryLimit);
            Index = HistoryLimit;
        }
        Prefetch();
        return tracks[Index];
    }

    // Never wrap at the end. A slow request can satisfy one outstanding skip.
    public MusicSong? Next()
    {
        if (Remaining > 0)
            return Select(Index + 1);
        WaitingForNext = true;
        return null;
    }

    public string? Update()
    {
        if (pending is { IsCompletedSuccessfully: true } ready)
        {
            pending = null;
            var (batch, error) = ready.Result;
            if (batch is null)
                finished = error;
            else
            {
                cursor = batch.Cursor;
                int before = Count;
                foreach (MusicSong song in batch.Songs)
                {
                    if (!song.CanPlay || tracks.Any(track => SameRecording(track, song)))
                        continue;
                    tracks.Add(song);
                }
                if (Count == before)
                    finished = "playback.heart-empty";
                else if (!batch.HasMore)
                    finished = "playback.heart-ended";
            }
        }
        // Finish playing the already buffered songs even if the next batch failed.
        return Remaining == 0 && (WaitingForNext || Count == 1) ? finished : null;
    }

    private static bool SameRecording(MusicSong left, MusicSong right) =>
        (left.Id > 0 && left.Id == right.Id) || (left.Mid.Length > 0 && left.Mid == right.Mid);

    private void Prefetch()
    {
        if (pending is not null || finished is not null || Remaining > PrefetchAt)
            return;
        var request = new HeartRequest(tracks[Index], playlistId, ++page, Remaining, cursor);
        pending = FetchAsync(request, lifetime.Token);
    }

    private async Task<(HeartBatch?, string?)> FetchAsync(HeartRequest request, CancellationToken token)
    {
        try
        {
            return (await source.GetHeartAsync(request, token).ConfigureAwait(false), null);
        }
        catch (MusicServiceException e)
        {
            return (null, e.MessageKey switch
            {
                "online.login" => "playback.heart-login",
                "playback.heart-no-list" => e.MessageKey,
                _ => "playback.heart-error"
            });
        }
        catch (Exception) { return (null, "playback.heart-error"); }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        pending = null;
    }
}

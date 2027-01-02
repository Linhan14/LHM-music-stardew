namespace FloatingLyrics;

internal enum TogetherRole { Idle, Inviting, Invited, Leading, Listening }
internal enum TogetherKind { None, Invite, Accept, Decline, Busy, Leave, State, Queue, Ack, Unavailable, Exhausted, Failed, Probe, Supported }
internal sealed record TogetherPeer(long Id, string Name);

// Wire types are deliberately independent of the account, stream, lyrics and
// MusicSong models. Never serialize a catalog object, local path or media URL.
internal sealed class TogetherMessage
{
    public const string Channel = "Together.v1";
    public const int BatchSize = 32;
    public const int MaxQueue = 50_000;

    public Guid Session { get; set; }
    public MusicProvider Provider { get; set; }
    public TogetherKind Kind { get; set; }
    public int Sequence { get; set; }
    public int Track { get; set; }
    public int Queue { get; set; }
    public int Offset { get; set; }
    public TogetherSong[]? Songs { get; set; }
    public TogetherState? State { get; set; }
    public bool Ready { get; set; }

    public static bool Supports(MusicProvider provider) =>
        provider is MusicProvider.NetEase or MusicProvider.QqMusic or MusicProvider.KuGouLite or MusicProvider.KuGouMusic;
}

internal sealed class TogetherState
{
    public TogetherSong? Song { get; set; }
    public int Seek { get; set; }
    public int Count { get; set; }
    public int Index { get; set; }
    public PlaybackMode Mode { get; set; }
    public bool Playing { get; set; }
    public long Position { get; set; }
    public int Delay { get; set; }

    public bool IsValid => Count is >= 0 and <= TogetherMessage.MaxQueue && Index >= -1 && Index < Count &&
        Mode is >= PlaybackMode.ListLoop and <= PlaybackMode.Heart && Position is >= 0 and <= 86_400_000 &&
        Delay is >= 0 and <= 1000 && Seek >= 0;
}

internal sealed class TogetherSong
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Mid { get; set; } = "";
    public string MediaMid { get; set; } = "";
    public long AlbumId { get; set; }
    public long Duration { get; set; }

    public static TogetherSong From(MusicSong song) => new()
    {
        Id = song.Id, Title = Label(song.Title), Artist = Label(song.Artist), Mid = song.Mid,
        MediaMid = QqMusicCatalog.IsMid(song.MediaMid) ? song.MediaMid : "",
        AlbumId = Math.Max(0, song.AlbumId), Duration = song.DurationMs
    };

    private static string Label(string value)
    {
        string label = new(value.Where(c => !char.IsControl(c)).Take(120).ToArray());
        return label.Length > 0 && char.IsHighSurrogate(label[^1]) ? label[..^1] : label;
    }

    public MusicSong? Read(MusicProvider provider)
    {
        if (Duration is < 0 or > 86_400_000 || AlbumId < 0 || Title is not { Length: > 0 and <= 120 } ||
            Artist is not { Length: <= 120 } || Title.Any(char.IsControl) || Artist.Any(char.IsControl) ||
            Mid is null || MediaMid is null)
            return null;

        bool valid = provider switch
        {
            MusicProvider.NetEase => Id > 0 && Mid == "" && MediaMid == "",
            MusicProvider.QqMusic => Id > 0 && QqMusicCatalog.IsMid(Mid) && (MediaMid == "" || QqMusicCatalog.IsMid(MediaMid)),
            MusicProvider.KuGouLite or MusicProvider.KuGouMusic => KuGouCatalog.ValidHash(Mid) && MediaMid == "",
            _ => false
        };
        return valid ? new MusicSong(Id, Title, Artist, true, Mid, MediaMid, Duration, AlbumId) : null;
    }
}

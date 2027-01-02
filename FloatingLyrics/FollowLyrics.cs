using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

internal interface IFollowLyrics : IDisposable
{
    Task<FollowResult> FindAsync(MediaSnapshot track, CancellationToken token);
}

internal sealed record FollowResult(long DurationMs, LrcTimeline Lyrics, long[]? Versions = null);

// No account, session files or audio URLs are used by the follower. These clients
// are separate from the ones owned by the user's signed-in music services.
internal sealed class FollowLyrics : IFollowLyrics
{
    private readonly NeteaseWeb netEase = new();
    private readonly QqMusicWeb qq = new();
    private readonly KuGouClient kuGou = new(MusicProvider.KuGouMusic);
    private readonly string device = Guid.NewGuid().ToString("N").ToUpperInvariant();
    private static readonly Regex Separators = new(@"\s+(?:feat\.?|ft\.?|and)\s+|[/、,，;；&＆]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool CanMatch(MediaSnapshot track) => track.DurationMs is >= 0 and < 86_400_000
        && ValidText(track.Title) && ValidText(track.Artist);

    private static bool ValidText(string value) => value.Length is > 0 and <= 180 &&
        !value.Contains("://", StringComparison.Ordinal) && !value.Contains('\\') &&
        !value.Any(char.IsControl) && Normalize(value).Length > 0;

    // Keep edition words such as Live, remix, cover and instrumental. Do not use
    // a substring hit or a release by another artist as a fallback.
    private static string Normalize(string value) =>
        new(value.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static string Artists(string value) => string.Join("/", Separators.Split(value)
        .Select(Normalize).Where(s => s.Length != 0).Distinct().OrderBy(s => s, StringComparer.Ordinal));

    private static IEnumerable<MusicSong> Candidates(MediaSnapshot track, IEnumerable<MusicSong> songs)
    {
        if (!CanMatch(track))
            yield break;
        string title = Normalize(track.Title), artist = Artists(track.Artist);
        if (artist.Length == 0)
            yield break;
        foreach (var song in songs)
            if (song.DurationMs is > 0 and < 86_400_000 && Normalize(song.Title) == title && Artists(song.Artist) == artist)
                yield return song;
    }

    // Multiple releases of the same recording often differ only in rounding.
    // Never silently select between distinct versions without a reported duration.
    internal static long[] Versions(MediaSnapshot track, IEnumerable<MusicSong> songs)
    {
        var versions = new List<long>();
        foreach (long duration in Candidates(track, songs).Select(song => song.DurationMs).OrderBy(ms => ms))
            if (versions.Count == 0 || duration - versions[^1] > 1000)
                versions.Add(duration);
        return versions.ToArray();
    }

    internal static MusicSong? Match(MediaSnapshot track, IEnumerable<MusicSong> candidates)
    {
        if (track.DurationMs <= 0)
            return null;
        long tolerance = track.HasTimeline ? Math.Clamp(track.DurationMs / 100, 1000, 2500) : 1000;
        return Candidates(track, candidates).Where(song => Math.Abs(track.DurationMs - song.DurationMs) <= tolerance)
            .OrderBy(song => Math.Abs(track.DurationMs - song.DurationMs)).FirstOrDefault();
    }

    public async Task<FollowResult> FindAsync(MediaSnapshot track, CancellationToken token)
    {
        if (!CanMatch(track))
            return new(track.DurationMs, LrcTimeline.Empty);
        string query = track.Title + " " + track.Artist;
        // Try the source with word timing first. Fall back to timed lines without
        // logging or passing the track name to a service once we have a match.
        foreach (var provider in new[] { MusicProvider.NetEase, MusicProvider.QqMusic, MusicProvider.KuGouMusic })
        {
            token.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var ct = deadline.Token;
            try
            {
                var songs = provider switch
                {
                    MusicProvider.NetEase => await NeteaseCatalog.SearchAsync(netEase, query, null, ct).ConfigureAwait(false),
                    MusicProvider.QqMusic => await QqMusicCatalog.SearchAsync(qq, query, ct).ConfigureAwait(false),
                    _ => await KuGouCatalog.SearchAsync(kuGou, device, query, ct).ConfigureAwait(false)
                };
                if (track.DurationMs == 0)
                {
                    var versions = Versions(track, songs);
                    if (versions.Length == 0)
                        continue;
                    if (versions.Length > 1)
                        return new(0, LrcTimeline.Empty, versions);
                    track = track with { DurationMs = versions[0] };
                }
                if (Match(track, songs) is not { } match)
                    continue;
                ct.ThrowIfCancellationRequested();
                var lyrics = provider switch
                {
                    MusicProvider.NetEase => await NetEaseLyricsAsync(match.Id, ct).ConfigureAwait(false),
                    MusicProvider.QqMusic => QqMusicCatalog.ReadLyrics(await qq.ReadLyricAsync(match.Mid, null, ct).ConfigureAwait(false)),
                    _ when match.CanPlay => await KuGouCatalog.ReadLyricsAsync(kuGou, match, ct).ConfigureAwait(false),
                    _ => LrcTimeline.Empty
                };
                if (lyrics.Verses.Count > 0 && lyrics.Verses[^1].StartMs < track.DurationMs + 2500)
                    return new(track.DurationMs, lyrics);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (Exception error) when (error is MusicServiceException or HttpRequestException or IOException or JsonException or ArgumentException) { }
        }
        return new(track.DurationMs, LrcTimeline.Empty);
    }

    private async Task<LrcTimeline> NetEaseLyricsAsync(long id, CancellationToken token)
    {
        string path = FormattableString.Invariant($"/api/song/lyric/v1?id={id}&lv=-1&kv=-1&tv=-1&yv=-1&rv=-1");
        try
        {
            var result = await netEase.GetAsync(path, null, token).ConfigureAwait(false);
            var timeline = ReadNetEaseLyrics(result.RequireSuccess());
            if (timeline.Verses.Count > 0)
                return timeline;
        }
        catch (MusicServiceException ex) when (ex.MessageKey is "online.response" or "online.request-error") { }
        path = FormattableString.Invariant($"/api/song/lyric?id={id}&lv=-1&kv=-1&tv=-1");
        return ReadNetEaseLyrics((await netEase.GetAsync(path, null, token).ConfigureAwait(false)).RequireSuccess());
    }

    internal static LrcTimeline ReadNetEaseLyrics(JsonElement root)
    {
        var words = LrcTimeline.ParseYrc(MusicJson.Text(MusicJson.Field(root, "yrc"), "lyric"));
        return words.Verses.Count > 0 ? words : LrcTimeline.Parse(MusicJson.Text(MusicJson.Field(root, "lrc"), "lyric"));
    }

    public void Dispose()
    {
        netEase.Dispose();
        qq.Dispose();
        kuGou.Dispose();
    }
}

using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics;

internal enum MusicProvider { None, NetEase, QqMusic, KuGouLite, Local, KuGouMusic, Follow }

internal sealed record MusicSong(long Id, string Title, string Artist, bool CanPlay, string Mid = "", string MediaMid = "",
    long DurationMs = 0, long AlbumId = 0, string? LocalPath = null)
{
    public string Label => Artist.Length == 0 ? Title : $"{Title} - {Artist}";
    // KuGou's radio feedback ID differs from the MixSongID used in the library.
    public long RadioSongId { get; init; }
}

internal sealed record MusicPlaylist(long Id, string Name, int TrackCount, int DirectoryId = 0, string? CollectionId = null);
internal sealed record MusicProfile(string Id, string Nickname);
internal sealed record MusicLogin(MusicProfile Profile, string Session);

internal sealed record LoginPrompt(string MessageKey, string? QrAddress = null, byte[]? QrImage = null)
{
    public bool HasQr => QrAddress is not null || QrImage is not null;

    public static byte[]? DecodeQrPng(string raw)
    {
        int delimiter = raw.IndexOf(',');
        string encoded = delimiter >= 0 ? raw[(delimiter + 1)..] : raw;
        if (encoded.Length is < 32 or > 88_000)
            return null;
        byte[] image;
        try { image = Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }
        if (image.Length < 24 || !image.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(16, 4)) is 0 or > 512 ||
            BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(20, 4)) is 0 or > 512)
            return null;
        return image;
    }
}

internal interface IMusicAccount
{
    bool HasSession { get; }
    MusicProfile? Profile { get; }
    Task<MusicProfile> CheckAsync(CancellationToken token);
    Task<MusicLogin> SignInAsync(Action<LoginPrompt> report, CancellationToken token);
    void SetProfile(MusicProfile profile);
    bool Accept(MusicLogin login);
    bool SignOut();
    void Expire();
}

internal interface IMusicCatalog
{
    MusicProvider Provider { get; }
    Task<MusicSong[]> SearchAsync(string query, CancellationToken token);
    Task<MusicPlaylist[]> GetAccountPlaylistsAsync(CancellationToken token);
    Task<MusicSong[]> GetPlaylistSongsAsync(MusicPlaylist playlist, CancellationToken token);
}

internal interface IPlayableMusicCatalog : IMusicCatalog
{
    Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token);
    Task<Stream> OpenAudioAsync(MusicSong song, MusicAudioDownload download, CancellationToken token);
}

// A recommendation contains track metadata only. Playback and lyric access
// always go through the same account and catalog as a manually selected song.
internal sealed record HeartRequest(MusicSong Song, long PlaylistId, int Page, int Remaining, string Cursor);
internal sealed record HeartBatch(MusicSong[] Songs, bool HasMore = true, string Cursor = "");

internal interface IHeartCatalog : IPlayableMusicCatalog
{
    Task<HeartBatch> GetHeartAsync(HeartRequest request, CancellationToken token);
}

internal interface IStreamingMusicCatalog : IPlayableMusicCatalog
{
    Task<Uri> GetStreamAddressAsync(MusicSong song, CancellationToken token);

    async Task<Stream> IPlayableMusicCatalog.OpenAudioAsync(MusicSong song, MusicAudioDownload download, CancellationToken token)
    {
        Uri address = await GetStreamAddressAsync(song, token).ConfigureAwait(false);
        return await download.DownloadAsync(address, Provider, token).ConfigureAwait(false);
    }
}

internal sealed record MusicService(IMusicAccount? Account, IMusicCatalog Catalog);

internal sealed class MusicServiceException : Exception
{
    public MusicServiceException(string messageKey, long? code = null) : base(messageKey)
    {
        MessageKey = messageKey;
        Code = code;
    }

    public string MessageKey { get; }
    public long? Code { get; }
    public bool CanRetry => MessageKey == "online.timeout" || Code is 500 or 502 or 503 ||
        (Code is null && MessageKey == "online.request-error");
}

internal static class MusicJson
{
    public static JsonElement Field(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) ? value : default;

    public static string Text(JsonElement item, string name)
    {
        JsonElement field = Field(item, name);
        return field.ValueKind == JsonValueKind.String ? field.GetString() ?? string.Empty : string.Empty;
    }

    public static long Number(JsonElement item, string name)
    {
        JsonElement field = Field(item, name);
        if (field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out long number))
            return number;
        return long.TryParse(Text(item, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ? number : 0;
    }

    public static IEnumerable<JsonElement> Array(JsonElement item, string name)
    {
        JsonElement field = Field(item, name);
        return field.ValueKind == JsonValueKind.Array ? field.EnumerateArray() : System.Array.Empty<JsonElement>();
    }
}

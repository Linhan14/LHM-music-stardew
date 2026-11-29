using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics;

internal enum MusicProvider { None, NetEase, QqMusic }

internal sealed record MusicSong(long Id, string Title, string Artist, bool CanPlay, string Mid = "", string MediaMid = "", long DurationMs = 0)
{
    public string Label => Artist.Length == 0 ? Title : $"{Title} - {Artist}";
}

internal sealed record MusicPlaylist(long Id, string Name, int TrackCount, int DirectoryId = 0);
internal sealed record MusicProfile(string Id, string Nickname);
internal sealed record MusicLogin(MusicProfile Profile, string Session);

internal sealed record LoginPrompt(string MessageKey, string? QrAddress = null, byte[]? QrImage = null)
{
    public bool HasQr => QrAddress is not null || QrImage is not null;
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
    Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token);
    Task<Uri> GetStreamAddressAsync(MusicSong song, CancellationToken token);
}

internal sealed record MusicService(IMusicAccount Account, IMusicCatalog Catalog);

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

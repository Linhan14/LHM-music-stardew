using System.Text.Json;

namespace FloatingLyrics;

internal sealed class NeteaseCatalog : IStreamingMusicCatalog, IHeartCatalog
{
    private const int PageSize = 100;
    private readonly NeteaseWeb web;
    private readonly NeteaseAccount account;

    public NeteaseCatalog(NeteaseWeb web, NeteaseAccount account)
    {
        this.web = web;
        this.account = account;
    }

    public MusicProvider Provider => MusicProvider.NetEase;

    public async Task<HeartBatch> GetHeartAsync(HeartRequest request, CancellationToken token)
    {
        string cookie = account.RequireCookie();
        // The cursor belongs to this heart queue. Refill from the playlist that
        // actually worked, while playback keeps the original queue for exit.
        long playlist = long.TryParse(request.Cursor, out long previous) && previous > 0 ? previous : request.PlaylistId;
        if (playlist <= 0)
            playlist = await GetLikedPlaylistIdAsync(cookie, token).ConfigureAwait(false);

        try
        {
            return await RequestHeartAsync(request.Song.Id, playlist, cookie, token).ConfigureAwait(false);
        }
        catch (MusicServiceException error) when (error.Code == 400 && playlist == request.PlaylistId)
        {
            // NetEase rejects some playlist types even when their tracks are playable.
            // Retry once with the account's liked list and the same seed song.
            token.ThrowIfCancellationRequested();
            long liked = await GetLikedPlaylistIdAsync(cookie, token).ConfigureAwait(false);
            if (liked == playlist)
                throw;
            return await RequestHeartAsync(request.Song.Id, liked, cookie, token).ConfigureAwait(false);
        }
    }

    private async Task<long> GetLikedPlaylistIdAsync(string cookie, CancellationToken token)
    {
        MusicProfile profile = account.Profile ?? throw new MusicServiceException("online.login");
        JsonElement library = await ReadAsync($"/api/user/playlist/?uid={profile.Id}&limit=30&offset=0", cookie, token)
            .ConfigureAwait(false);
        JsonElement liked = MusicJson.Array(library, "playlist").FirstOrDefault(item => MusicJson.Number(item, "specialType") == 5);
        long id = MusicJson.Number(liked, "id");
        return id > 0 ? id : throw new MusicServiceException("playback.heart-no-list");
    }

    private async Task<HeartBatch> RequestHeartAsync(long seed, long playlist, string cookie, CancellationToken token)
    {
        string songId = seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string listId = playlist.ToString(System.Globalization.CultureInfo.InvariantCulture);
        NeteaseResponse response = await web.PostAsync("/api/playmode/intelligence/list", cookie, token,
            ("songId", songId), ("playlistId", listId), ("startMusicId", songId), ("type", "fromPlayAll"), ("count", "10"))
            .ConfigureAwait(false);
        return new HeartBatch(ReadHeartSongs(response.RequireSuccess()), Cursor: listId);
    }

    internal static MusicSong[] ReadHeartSongs(JsonElement root)
    {
        if (MusicJson.Field(root, "data").ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("online.response");
        return ReadSongs(root, "data", ReadPrivileges(root), heart: true).ToArray();
    }

    public Task<MusicSong[]> SearchAsync(string query, CancellationToken token) =>
        SearchAsync(web, query, account.RequireCookie(), token);

    internal static async Task<MusicSong[]> SearchAsync(NeteaseWeb web, string query, string? cookie, CancellationToken token)
    {
        string path = "/api/cloudsearch/pc?type=1&offset=0&limit=50&s=" + Uri.EscapeDataString(query);
        JsonElement root = (await web.GetAsync(path, cookie, token).ConfigureAwait(false)).RequireSuccess();
        JsonElement result = MusicJson.Field(root, "result");
        if (result.ValueKind != JsonValueKind.Object)
            throw new MusicServiceException("online.response");
        return ReadSongs(result, "songs", new Dictionary<long, JsonElement>()).DistinctBy(song => song.Id).ToArray();
    }

    public async Task<MusicPlaylist[]> GetAccountPlaylistsAsync(CancellationToken token)
    {
        string cookie = account.RequireCookie();
        MusicProfile profile = account.Profile ?? throw new MusicServiceException("online.login");
        var playlists = new List<MusicPlaylist>();
        var seen = new HashSet<long>();
        for (int offset = 0; ; offset += PageSize)
        {
            string path = FormattableString.Invariant($"/api/user/playlist/?uid={profile.Id}&limit={PageSize}&offset={offset}");
            JsonElement root = await ReadAsync(path, cookie, token).ConfigureAwait(false);
            if (MusicJson.Field(root, "playlist") is not { ValueKind: JsonValueKind.Array } page)
                throw new MusicServiceException("online.response");

            int countBeforePage = playlists.Count;
            foreach (JsonElement item in page.EnumerateArray())
            {
                long id = MusicJson.Number(item, "id");
                string name = MusicJson.Text(item, "name");
                if (id > 0 && name.Length > 0 && seen.Add(id))
                {
                    int trackCount = (int)Math.Clamp(MusicJson.Number(item, "trackCount"), 0, int.MaxValue);
                    playlists.Add(new MusicPlaylist(id, name, trackCount));
                }
            }

            if (MusicJson.Field(root, "more").ValueKind != JsonValueKind.True || countBeforePage == playlists.Count)
                return playlists.ToArray();
        }
    }

    public async Task<MusicSong[]> GetPlaylistSongsAsync(MusicPlaylist playlist, CancellationToken token)
    {
        string cookie = account.RequireCookie();
        string path = FormattableString.Invariant($"/api/v6/playlist/detail?id={playlist.Id}&n={PageSize}&s=0");
        JsonElement root = await ReadAsync(path, cookie, token).ConfigureAwait(false);
        JsonElement detail = MusicJson.Field(root, "playlist");
        if (detail.ValueKind != JsonValueKind.Object)
            throw new MusicServiceException("online.response");

        var byId = new Dictionary<long, MusicSong>();
        foreach (MusicSong song in ReadSongs(detail, "tracks", ReadPrivileges(root)))
            byId.TryAdd(song.Id, song);

        if (MusicJson.Field(detail, "trackIds").ValueKind != JsonValueKind.Array)
            return byId.Values.ToArray();

        long[] order = MusicJson.Array(detail, "trackIds").Select(item => MusicJson.Number(item, "id"))
            .Where(id => id > 0).ToArray();
        foreach (long[] batch in order.Where(id => !byId.ContainsKey(id)).Distinct().Chunk(PageSize))
        {
            string tracks = JsonSerializer.Serialize(batch.Select(id => new { id }));
            NeteaseResponse response = await web.PostAsync("/api/v3/song/detail", cookie, token, ("c", tracks)).ConfigureAwait(false);
            JsonElement more = response.RequireSuccess();
            foreach (MusicSong song in ReadSongs(more, "songs", ReadPrivileges(more)))
                byId.TryAdd(song.Id, song);
        }

        return order.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
    }

    public async Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token)
    {
        string path = FormattableString.Invariant($"/api/song/lyric?id={song.Id}&lv=-1&kv=-1&tv=-1");
        JsonElement root = await ReadAsync(path, account.RequireCookie(), token).ConfigureAwait(false);
        return LrcTimeline.Parse(MusicJson.Text(MusicJson.Field(root, "lrc"), "lyric"));
    }

    public async Task<Uri> GetStreamAddressAsync(MusicSong song, CancellationToken token)
    {
        string ids = FormattableString.Invariant($"[{song.Id}]");
        NeteaseResponse response = await web.PostAsync("/api/song/enhance/player/url/v1", account.RequireCookie(), token,
            ("ids", ids), ("level", "standard"), ("encodeType", "mp3")).ConfigureAwait(false);
        JsonElement root = response.RequireSuccess();
        if (MusicJson.Field(root, "data") is not { ValueKind: JsonValueKind.Array } sources)
            throw new MusicServiceException("online.response");
        JsonElement audio = sources.EnumerateArray().FirstOrDefault(item => MusicJson.Number(item, "id") == song.Id);
        if (audio.ValueKind != JsonValueKind.Object)
            throw new MusicServiceException("online.unavailable");

        long code = MusicJson.Number(audio, "code");
        if (code is 301 or 401 or 429 or >= 500 and < 600)
            throw NeteaseWeb.Error(code);
        string address = MusicJson.Text(audio, "url");
        if (code != 200 || address.Length == 0)
            throw new MusicServiceException("online.unavailable");
        if (MusicJson.Field(audio, "freeTrialInfo").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            throw new MusicServiceException("online.preview-only");

        return MusicAudioDownload.SecureAddress(address, Provider);
    }

    private async Task<JsonElement> ReadAsync(string path, string cookie, CancellationToken token)
    {
        NeteaseResponse response = await web.GetAsync(path, cookie, token).ConfigureAwait(false);
        return response.RequireSuccess();
    }

    private static Dictionary<long, JsonElement> ReadPrivileges(JsonElement root)
    {
        var privileges = new Dictionary<long, JsonElement>();
        foreach (JsonElement privilege in MusicJson.Array(root, "privileges"))
            privileges.TryAdd(MusicJson.Number(privilege, "id"), privilege);
        return privileges;
    }

    private static IEnumerable<MusicSong> ReadSongs(JsonElement root, string field, Dictionary<long, JsonElement> privileges,
        bool heart = false)
    {
        foreach (JsonElement entry in MusicJson.Array(root, field))
        {
            JsonElement item = heart && MusicJson.Field(entry, "songInfo") is { ValueKind: JsonValueKind.Object } info
                ? info : entry;
            long id = MusicJson.Number(item, "id");
            string title = MusicJson.Text(item, "name");
            if (id <= 0 || title.Length == 0)
                continue;

            IEnumerable<JsonElement> artists = MusicJson.Field(item, "ar").ValueKind == JsonValueKind.Array
                ? MusicJson.Array(item, "ar") : MusicJson.Array(item, "artists");
            string artist = string.Join(" / ", artists.Select(entry => MusicJson.Text(entry, "name")).Where(name => name.Length > 0));
            JsonElement privilege = privileges.GetValueOrDefault(id, MusicJson.Field(item, "privilege"));
            if (heart && privilege.ValueKind != JsonValueKind.Object)
                privilege = MusicJson.Field(entry, "privilege");
            bool available = MusicJson.Number(privilege, "st") >= 0 &&
                (MusicJson.Field(privilege, "pl").ValueKind != JsonValueKind.Number || MusicJson.Number(privilege, "pl") > 0);
            long duration = MusicJson.Number(item, "dt");
            if (duration <= 0)
                duration = MusicJson.Number(item, "duration");
            yield return new MusicSong(id, title, artist, available, DurationMs: Math.Max(0, duration));
        }
    }
}

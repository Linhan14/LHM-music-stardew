using System.Text.Json;

namespace FloatingLyrics;

internal sealed record NeteaseSong(long Id, string Title, string Artist, bool CanPlay)
{
    public string Label => Artist.Length == 0 ? Title : $"{Title} - {Artist}";
}

internal sealed record NeteasePlaylist(long Id, string Name, int TrackCount);

internal sealed class NeteaseCatalog
{
    private const int PageSize = 100;
    private readonly NeteaseWeb web;
    private readonly NeteaseAccount account;

    public NeteaseCatalog(NeteaseWeb web, NeteaseAccount account)
    {
        this.web = web;
        this.account = account;
    }

    public async Task<NeteaseSong[]> SearchAsync(string query, CancellationToken token)
    {
        string path = "/api/cloudsearch/pc?type=1&offset=0&limit=50&s=" + Uri.EscapeDataString(query);
        JsonElement root = await ReadAsync(path, account.RequireCookie(), token).ConfigureAwait(false);
        JsonElement result = NeteaseJson.Field(root, "result");
        if (result.ValueKind != JsonValueKind.Object)
            throw new NeteaseException("online.response");
        return ReadSongs(result, "songs", new Dictionary<long, JsonElement>()).DistinctBy(song => song.Id).ToArray();
    }

    public async Task<NeteasePlaylist[]> GetAccountPlaylistsAsync(CancellationToken token)
    {
        string cookie = account.RequireCookie();
        NeteaseProfile profile = account.Profile ?? throw new NeteaseException("online.login");
        var playlists = new List<NeteasePlaylist>();
        var seen = new HashSet<long>();
        for (int offset = 0; ; offset += PageSize)
        {
            string path = FormattableString.Invariant($"/api/user/playlist/?uid={profile.Id}&limit={PageSize}&offset={offset}");
            JsonElement root = await ReadAsync(path, cookie, token).ConfigureAwait(false);
            if (NeteaseJson.Field(root, "playlist") is not { ValueKind: JsonValueKind.Array } page)
                throw new NeteaseException("online.response");

            int countBeforePage = playlists.Count;
            foreach (JsonElement item in page.EnumerateArray())
            {
                long id = NeteaseJson.Number(item, "id");
                string name = NeteaseJson.Text(item, "name");
                if (id > 0 && name.Length > 0 && seen.Add(id))
                {
                    int trackCount = (int)Math.Clamp(NeteaseJson.Number(item, "trackCount"), 0, int.MaxValue);
                    playlists.Add(new NeteasePlaylist(id, name, trackCount));
                }
            }

            if (NeteaseJson.Field(root, "more").ValueKind != JsonValueKind.True || countBeforePage == playlists.Count)
                return playlists.ToArray();
        }
    }

    public async Task<NeteaseSong[]> GetPlaylistSongsAsync(NeteasePlaylist playlist, CancellationToken token)
    {
        string cookie = account.RequireCookie();
        string path = FormattableString.Invariant($"/api/v6/playlist/detail?id={playlist.Id}&n={PageSize}&s=0");
        JsonElement root = await ReadAsync(path, cookie, token).ConfigureAwait(false);
        JsonElement detail = NeteaseJson.Field(root, "playlist");
        if (detail.ValueKind != JsonValueKind.Object)
            throw new NeteaseException("online.response");

        var byId = new Dictionary<long, NeteaseSong>();
        foreach (NeteaseSong song in ReadSongs(detail, "tracks", ReadPrivileges(root)))
            byId.TryAdd(song.Id, song);

        if (NeteaseJson.Field(detail, "trackIds").ValueKind != JsonValueKind.Array)
            return byId.Values.ToArray();

        long[] order = NeteaseJson.Array(detail, "trackIds").Select(item => NeteaseJson.Number(item, "id"))
            .Where(id => id > 0).ToArray();
        foreach (long[] batch in order.Where(id => !byId.ContainsKey(id)).Distinct().Chunk(PageSize))
        {
            string tracks = JsonSerializer.Serialize(batch.Select(id => new { id }));
            NeteaseResponse response = await web.PostAsync("/api/v3/song/detail", cookie, token, ("c", tracks)).ConfigureAwait(false);
            JsonElement more = response.RequireSuccess();
            foreach (NeteaseSong song in ReadSongs(more, "songs", ReadPrivileges(more)))
                byId.TryAdd(song.Id, song);
        }

        return order.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
    }

    public async Task<LrcTimeline> GetLyricsAsync(NeteaseSong song, CancellationToken token)
    {
        string path = FormattableString.Invariant($"/api/song/lyric?id={song.Id}&lv=-1&kv=-1&tv=-1");
        JsonElement root = await ReadAsync(path, account.RequireCookie(), token).ConfigureAwait(false);
        return LrcTimeline.Parse(NeteaseJson.Text(NeteaseJson.Field(root, "lrc"), "lyric"));
    }

    public async Task<Uri> GetStreamAddressAsync(NeteaseSong song, CancellationToken token)
    {
        string ids = FormattableString.Invariant($"[{song.Id}]");
        NeteaseResponse response = await web.PostAsync("/api/song/enhance/player/url/v1", account.RequireCookie(), token,
            ("ids", ids), ("level", "standard"), ("encodeType", "mp3")).ConfigureAwait(false);
        JsonElement root = response.RequireSuccess();
        if (NeteaseJson.Field(root, "data") is not { ValueKind: JsonValueKind.Array } sources)
            throw new NeteaseException("online.response");
        JsonElement audio = sources.EnumerateArray().FirstOrDefault(item => NeteaseJson.Number(item, "id") == song.Id);
        if (audio.ValueKind != JsonValueKind.Object)
            throw new NeteaseException("online.unavailable");

        long code = NeteaseJson.Number(audio, "code");
        if (code is 301 or 401 or 429 or >= 500 and < 600)
            throw NeteaseWeb.Error(code);
        string address = NeteaseJson.Text(audio, "url");
        if (code != 200 || address.Length == 0)
            throw new NeteaseException("online.unavailable");
        if (NeteaseJson.Field(audio, "freeTrialInfo").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            throw new NeteaseException("online.preview-only");

        return NeteaseAudioDownload.SecureAddress(address);
    }

    private async Task<JsonElement> ReadAsync(string path, string cookie, CancellationToken token)
    {
        NeteaseResponse response = await web.GetAsync(path, cookie, token).ConfigureAwait(false);
        return response.RequireSuccess();
    }

    private static Dictionary<long, JsonElement> ReadPrivileges(JsonElement root)
    {
        var privileges = new Dictionary<long, JsonElement>();
        foreach (JsonElement privilege in NeteaseJson.Array(root, "privileges"))
            privileges.TryAdd(NeteaseJson.Number(privilege, "id"), privilege);
        return privileges;
    }

    private static IEnumerable<NeteaseSong> ReadSongs(JsonElement root, string field, Dictionary<long, JsonElement> privileges)
    {
        foreach (JsonElement item in NeteaseJson.Array(root, field))
        {
            long id = NeteaseJson.Number(item, "id");
            string title = NeteaseJson.Text(item, "name");
            if (id <= 0 || title.Length == 0)
                continue;

            IEnumerable<JsonElement> artists = NeteaseJson.Field(item, "ar").ValueKind == JsonValueKind.Array
                ? NeteaseJson.Array(item, "ar") : NeteaseJson.Array(item, "artists");
            string artist = string.Join(" / ", artists.Select(entry => NeteaseJson.Text(entry, "name")).Where(name => name.Length > 0));
            JsonElement privilege = privileges.GetValueOrDefault(id, NeteaseJson.Field(item, "privilege"));
            bool available = NeteaseJson.Number(privilege, "st") >= 0 &&
                (NeteaseJson.Field(privilege, "pl").ValueKind != JsonValueKind.Number || NeteaseJson.Number(privilege, "pl") > 0);
            yield return new NeteaseSong(id, title, artist, available);
        }
    }
}

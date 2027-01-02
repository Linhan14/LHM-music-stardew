using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

internal sealed class QqMusicCatalog : IStreamingMusicCatalog, IHeartCatalog
{
    private const int PageSize = 100;
    private const int MaxPages = 50;
    private readonly QqMusicWeb web;
    private readonly QqMusicAccount account;
    private readonly Action<string> warn;

    public QqMusicCatalog(QqMusicWeb web, QqMusicAccount account, Action<string> warn)
    {
        this.web = web;
        this.account = account;
        this.warn = warn;
    }

    public MusicProvider Provider => MusicProvider.QqMusic;

    public async Task<HeartBatch> GetHeartAsync(HeartRequest request, CancellationToken token)
    {
        JsonElement data = await web.CallAsync("music.recommend.TrackRelationServer", "GetRadarSong",
            new { Page = request.Page, ReqType = 0, FavSongs = Array.Empty<long>(), EntranceSongs = Array.Empty<long>() },
            token, account.RequireSession()).ConfigureAwait(false);
        return ReadRadar(data);
    }

    internal static HeartBatch ReadRadar(JsonElement data)
    {
        if (MusicJson.Field(data, "VecSongs").ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("online.response");
        MusicSong[] songs = MusicJson.Array(data, "VecSongs").Select(entry => ReadSong(MusicJson.Field(entry, "Track")))
            .OfType<MusicSong>().ToArray();
        JsonElement more = MusicJson.Field(data, "HasMore");
        return new HeartBatch(songs, more.ValueKind == JsonValueKind.True || MusicJson.Number(data, "HasMore") > 0);
    }

    public Task<MusicSong[]> SearchAsync(string query, CancellationToken token)
    {
        account.RequireSession();
        return SearchAsync(web, query, token);
    }

    internal static async Task<MusicSong[]> SearchAsync(QqMusicWeb web, string query, CancellationToken token)
    {
        string searchId = Random.Shared.NextInt64(100_000_000_000_000_000L, 999_999_999_999_999_999L)
            .ToString(CultureInfo.InvariantCulture);
        var parameters = new
        {
            search_id = searchId, query, search_type = 7, page_num = 1, num_per_page = 20,
            remoteplace = "search.android.keyboard", highlight = 0, nqc_flag = 0, page_id = 1, grp = 1
        };
        JsonElement data = await web.CallAsync("music.search.SearchCgiService", "DoSearchForQQMusicLite",
            parameters, token, requestContext: new
            {
                ct = 11, cv = "1003006", v = "1003006", tmeAppID = "qqmusiclight",
                nettype = "NETWORK_WIFI", udid = "0", uid = "0", tmeLoginType = -1
            }).ConfigureAwait(false);
        JsonElement body = MusicJson.Field(data, "body");
        JsonElement tracks = MusicJson.Field(body, "item_song");
        if (tracks.ValueKind == JsonValueKind.Undefined)
            tracks = MusicJson.Field(MusicJson.Field(body, "song"), "list");
        if (tracks.ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("online.response");
        return tracks.EnumerateArray().Select(ReadSong).OfType<MusicSong>().DistinctBy(song => song.Mid).ToArray();
    }

    public async Task<MusicPlaylist[]> GetAccountPlaylistsAsync(CancellationToken token)
    {
        QqMusicSession session = account.RequireSession();
        JsonElement created = await web.CallAsync("music.musicasset.PlaylistBaseRead", "GetPlaylistByUin",
            new { uin = session.Id }, token, session).ConfigureAwait(false);
        var playlists = new Dictionary<long, MusicPlaylist>();
        AddPlaylists(MusicJson.Array(created, "v_playlist"), owned: true, playlists);
        if (session.EncryptedId.Length == 0)
            return playlists.Values.ToArray();

        try
        {
            for (int offset = 0; offset < MaxPages * PageSize;)
            {
                JsonElement page = await web.CallAsync("music.musicasset.PlaylistFavRead", "CgiGetPlaylistFavInfo",
                    new { uin = session.EncryptedId, offset, size = PageSize }, token, session).ConfigureAwait(false);
                JsonElement[] favorites = MusicJson.Array(page, "v_list").ToArray();
                int before = playlists.Count;
                AddPlaylists(favorites, owned: false, playlists);
                offset += favorites.Length;
                if (before == playlists.Count || !HasMore(page, offset, favorites.Length))
                    break;
            }
        }
        catch (MusicServiceException error) when (error.MessageKey != "online.login" && playlists.Count > 0)
        {
            warn($"QQ Music could not read saved playlists ({error.MessageKey}).");
        }
        return playlists.Values.ToArray();
    }

    public async Task<MusicSong[]> GetPlaylistSongsAsync(MusicPlaylist playlist, CancellationToken token)
    {
        QqMusicSession session = account.RequireSession();
        bool owned = playlist.DirectoryId > 0 && session.EncryptedId.Length > 0;
        var songs = new List<MusicSong>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int offset = 0; offset < MaxPages * PageSize;)
        {
            JsonElement page = owned
                ? await web.CallAsync("music.srfDissInfo.DissInfo", "CgiGetDiss", new
                    {
                        disstid = playlist.Id, dirid = playlist.DirectoryId, song_begin = offset, song_num = PageSize,
                        tag = true, userinfo = true, orderlist = true, enc_host_uin = session.EncryptedId
                    }, token, session).ConfigureAwait(false)
                : await web.CallAsync("music.srfDissInfo.aiDissInfo", "uniform_get_Dissinfo", new
                    {
                        disstid = playlist.Id, tag = 1, song_begin = offset, song_num = PageSize,
                        userinfo = 1, orderlist = 1, onlysonglist = 0, enc_host_uin = ""
                    }, token, session).ConfigureAwait(false);
            JsonElement data = MusicJson.Field(page, "songlist");
            if (data.ValueKind != JsonValueKind.Array)
                data = MusicJson.Field(page, "songList");
            if (data.ValueKind != JsonValueKind.Array)
                throw new MusicServiceException("online.response");
            int count = data.GetArrayLength();
            MusicSong[] batch = data.EnumerateArray().Select(ReadSong).OfType<MusicSong>().ToArray();
            if (batch.Length == 0 || batch.All(song => seen.Contains(song.Mid)))
                break;
            foreach (MusicSong song in batch)
                seen.Add(song.Mid);
            songs.AddRange(batch);
            offset += count;
            if (!HasMore(page, offset, count, playlist.TrackCount))
                break;
        }
        return songs.ToArray();
    }

    public async Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token)
    {
        JsonElement payload = await web.ReadLyricAsync(song.Mid, account.RequireSession(), token).ConfigureAwait(false);
        return ReadLyrics(payload);
    }

    internal static LrcTimeline ReadLyrics(JsonElement payload)
    {
        if (MusicJson.Number(payload, "code") != 0 || MusicJson.Number(payload, "retcode") != 0)
            return LrcTimeline.Empty;
        string text = MusicJson.Text(payload, "lyric");
        if (text.Length == 0)
            return LrcTimeline.Empty;
        if (!text.TrimStart().StartsWith("[", StringComparison.Ordinal))
        {
            try { text = Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
            catch (FormatException) { return LrcTimeline.Empty; }
        }
        return LrcTimeline.Parse(text);
    }

    public async Task<Uri> GetStreamAddressAsync(MusicSong song, CancellationToken token)
    {
        QqMusicSession session = account.RequireSession();
        if (!IsMid(song.Mid))
            throw new MusicServiceException("online.response");
        string mediaMid = IsMid(song.MediaMid) ? song.MediaMid : song.Mid;
        string file = $"M500{song.Mid}{mediaMid}.mp3";
        JsonElement payload = await web.CallAsync("music.vkey.GetVkey", "UrlGetVkey", new
        {
            filename = new[] { file }, guid = Random.Shared.NextInt64(1_000_000_000, 10_000_000_000)
                .ToString(CultureInfo.InvariantCulture),
            songmid = new[] { song.Mid }, songtype = new[] { 0 }, uin = session.Id, loginflag = 1, platform = "20"
        }, token, session).ConfigureAwait(false);
        JsonElement track = MusicJson.Array(payload, "midurlinfo").FirstOrDefault(item =>
        {
            string mid = MusicJson.Text(item, "songmid");
            return mid.Length == 0 || mid == song.Mid;
        });
        string path = MusicJson.Text(track, "purl");
        if (path.Length == 0)
            throw new MusicServiceException("online.unavailable");

        IEnumerable<string> origins = MusicJson.Array(payload, "sip")
            .Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString() ?? "");
        foreach (string origin in origins.Append("https://dl.stream.qqmusic.qq.com/"))
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? baseAddress) ||
                !MusicAudioDownload.IsStreamHost(baseAddress.IdnHost, Provider) ||
                !Uri.TryCreate(baseAddress, path, out Uri? media))
                continue;
            string name = Path.GetFileName(media.AbsolutePath);
            if (name.StartsWith("RS02", StringComparison.OrdinalIgnoreCase))
                throw new MusicServiceException("online.preview-only");
            if (!name.StartsWith("M500", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                throw new MusicServiceException("online.unavailable");
            return MusicAudioDownload.SecureAddress(media.AbsoluteUri, Provider);
        }
        throw new MusicServiceException("online.response");
    }

    private static void AddPlaylists(IEnumerable<JsonElement> entries, bool owned, Dictionary<long, MusicPlaylist> playlists)
    {
        foreach (JsonElement entry in entries)
        {
            long id = MusicJson.Number(entry, "tid");
            if (id <= 0)
                id = MusicJson.Number(entry, "dissid");
            string name = FirstText(entry, "dirName", "dirname", "title", "dissname", "name");
            if (id <= 0 || name.Length == 0)
                continue;
            long count = MusicJson.Number(entry, "songNum");
            if (count == 0)
                count = MusicJson.Number(entry, "songnum");
            int directoryId = owned ? (int)Math.Clamp(Math.Max(MusicJson.Number(entry, "dirId"),
                MusicJson.Number(entry, "dirid")), 0, int.MaxValue) : 0;
            playlists.TryAdd(id, new MusicPlaylist(id, name, (int)Math.Clamp(count, 0, int.MaxValue), directoryId));
        }
    }

    private static bool HasMore(JsonElement page, int offset, int count, int knownCount = 0)
    {
        long total = Math.Max(MusicJson.Number(page, "total_song_num"), MusicJson.Number(page, "total"));
        if (total == 0)
            total = knownCount;
        if (total > 0)
            return offset < total && count > 0;
        JsonElement more = MusicJson.Field(page, "hasmore");
        return more.ValueKind == JsonValueKind.True || MusicJson.Number(page, "hasmore") > 0 ||
            (more.ValueKind == JsonValueKind.Undefined && count == PageSize);
    }

    private static MusicSong? ReadSong(JsonElement item)
    {
        if (MusicJson.Field(item, "songInfo") is { ValueKind: JsonValueKind.Object } info)
            item = info;
        if (MusicJson.Field(item, "musicData") is { ValueKind: JsonValueKind.Object } music)
            item = music;
        long id = Math.Max(MusicJson.Number(item, "id"), MusicJson.Number(item, "songid"));
        if (id == 0)
            id = MusicJson.Number(item, "songId");
        string mid = FirstText(item, "mid", "songmid", "songMid");
        string title = FirstText(item, "title", "name", "songname");
        if (id <= 0 || !IsMid(mid) || title.Length == 0)
            return null;
        string mediaMid = FirstText(MusicJson.Field(item, "file"), "media_mid", "mediaMid");
        string artist = string.Join(" / ", MusicJson.Array(item, "singer")
            .Select(singer => FirstText(singer, "name", "title")).Where(value => value.Length > 0));
        long seconds = MusicJson.Number(item, "interval");
        long duration = seconds is > 0 and <= long.MaxValue / 1000 ? seconds * 1000 : 0;
        return new MusicSong(id, title, artist, true, mid, mediaMid, duration);
    }

    private static string FirstText(JsonElement item, params string[] fields)
    {
        foreach (string field in fields)
        {
            string value = MusicJson.Text(item, field);
            if (value.Length > 0)
                return WebUtility.HtmlDecode(value);
        }
        return string.Empty;
    }

    internal static bool IsMid(string value) => value.Length is > 0 and <= 40 &&
        value.All(character => character is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z');
}

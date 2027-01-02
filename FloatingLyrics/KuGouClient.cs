using System.Globalization;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

// QR and read-only catalogue protocol adapted from NLick47/Spica-Kg (2da7929).
// Copyright (c) 2026 to_mo_to. See licenses/Spica-Kg-LICENSE.txt.
internal sealed class KuGouClient : IDisposable
{
    // The QR destination, library and tracker must all refer to the selected app.
    private sealed record Edition(string AppId, string LoginVersion, string CatalogVersion,
        string CatalogSalt, string StreamKeySalt, string Pid, string PageId, string ParentPageIds);

    private readonly Edition edition;
    public MusicProvider Provider { get; }
    private string QrHome => "https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=" + edition.AppId + "&";
    private const string Login = "https://login-user.kugou.com";
    private const string Catalog = "https://gateway.kugou.com";
    private const string Lyrics = "https://lyrics.kugou.com";
    private const string WebSalt = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt";
    internal const int ListsPerPage = 100;
    internal const int TracksPerPage = 300;
    private readonly HttpClient http;

    public KuGouClient(MusicProvider provider, HttpMessageHandler? handler = null)
    {
        Provider = provider;
        edition = provider switch
        {
            MusicProvider.KuGouLite => new(AppId: "3116", LoginVersion: "11440", CatalogVersion: "11640",
                CatalogSalt: "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA", StreamKeySalt: "185672dd44712f60bb1736df5a377e82",
                Pid: "411", PageId: "967177915", ParentPageIds: "356753938,823673182,967485191"),
            MusicProvider.KuGouMusic => new(AppId: "1005", LoginVersion: "20489", CatalogVersion: "20489",
                CatalogSalt: "OIlwieks28dk2k092lksi2UIkp", StreamKeySalt: "57ae12eb6890223e355ccfcb74edf70d",
                Pid: "2", PageId: "151369488", ParentPageIds: "463467626,350369493,788954147"),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = 12 * 1024 * 1024
        };
    }

    // Each QR attempt owns its cookies, including while a replacement request is in flight.
    internal sealed record LoginCode(string Key, string Address, byte[]? Image, CookieContainer Cookies);

    public async Task<LoginCode> RequestCodeAsync(string device, CancellationToken token)
    {
        var cookies = new CookieContainer();
        JsonElement data = await ReadAsync("/v2/qrcode", device, new()
        {
            ["appid"] = "1001", ["type"] = "1",
            ["plat"] = "4", ["srcappid"] = "2919", ["qrcode_txt"] = QrHome
        }, token, cookies: cookies).ConfigureAwait(false);
        string key = MusicJson.Text(data, "qrcode");
        if (key.Length is 0 or > 512 || key.Any(char.IsControl))
            throw new MusicServiceException("kugou.qr-error");
        string address = QrHome + "qrcode=" + Uri.EscapeDataString(key);
        byte[]? image = LoginPrompt.DecodeQrPng(MusicJson.Text(data, "qrcode_img"));
        return new LoginCode(key, address, image, cookies);
    }

    public Task<JsonElement> PollAsync(string device, LoginCode code, CancellationToken token) =>
        ReadAsync("/v2/get_userinfo_qrcode", device, new()
        {
            ["plat"] = "4", ["srcappid"] = "2919", ["qrcode"] = code.Key, ["dev"] = device[..10].ToUpperInvariant()
        }, token, cookies: code.Cookies);

    // The public search service does not need the user's session.
    public Task<JsonElement> SearchAsync(string device, string keyword, CancellationToken token) =>
        ReadAsync("/v3/search/song", device, new()
        {
            ["keyword"] = keyword, ["page"] = "1", ["pagesize"] = "30",
            ["platform"] = "AndroidFilter", ["iscorrection"] = "1"
        }, token, router: "complexsearch.kugou.com");

    public Task<JsonElement> ListsAsync(KuGouSession session, int page, CancellationToken token) =>
        ReadAsync("/v7/get_all_list", session.Device, new() { ["plat"] = "1" }, token,
            session, "cloudlist.service.kugou.com", JsonSerializer.Serialize(new
            {
                userid = session.Id, token = session.Token, total_ver = 979, type = 2, page, pagesize = ListsPerPage
            }));

    public Task<JsonElement> TracksAsync(KuGouSession session, string collection, int offset, CancellationToken token) =>
        ReadAsync("/pubsongs/v2/get_other_list_file_nofilt", session.Device, new()
        {
            ["area_code"] = "1", ["begin_idx"] = offset.ToString(CultureInfo.InvariantCulture),
            ["plat"] = "1", ["type"] = "1", ["mode"] = "1", ["personal_switch"] = "1",
            ["pagesize"] = TracksPerPage.ToString(CultureInfo.InvariantCulture), ["global_collection_id"] = collection
        }, token, session);

    public Task<JsonElement> HeartRadioAsync(KuGouSession session, HeartRequest request, CancellationToken token)
    {
        // Only the currently playing recording is used to request a refill.
        var body = new Dictionary<string, object>
        {
            ["action"] = request.Page == 1 ? "login" : "play",
            ["mode"] = "normal", ["userid"] = long.Parse(session.Id, CultureInfo.InvariantCulture), ["song_pool_id"] = 0,
            ["remain_songcnt"] = request.Remaining, ["m_type"] = 0, ["playlist_ver"] = 2,
            ["appid"] = edition.AppId, ["clientver"] = edition.CatalogVersion, ["platform"] = "android",
            ["mid"] = ClientMid(session.Device),
            ["callerid"] = 0, ["recommend_source_locked"] = 0,
            ["area_code"] = "1", ["clienttime"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
        };
        if (session.Token.Length > 0)
            body["token"] = session.Token;
        if (request.Page > 1)
        {
            body["hash"] = request.Song.Mid;
            if (request.Song.RadioSongId > 0)
                body["songid"] = request.Song.RadioSongId;
            if (long.TryParse(request.Cursor, NumberStyles.Integer, CultureInfo.InvariantCulture, out long mark))
                body["cur_mark"] = mark;
            else if (request.Cursor.Length > 0)
                body["cur_mark"] = request.Cursor;
        }
        return ReadAsync("/persnfm.service/v2/personal_recommend", session.Device, new(), token, session,
            body: JsonSerializer.Serialize(body));
    }

    // Request a full standard-quality stream for the signed-in account. The tracker grants or denies playback.
    public Task<JsonElement> PlaybackAsync(KuGouSession session, MusicSong song, CancellationToken token) =>
        ReadAsync("/v5/url", session.Device, new()
        {
            ["hash"] = song.Mid.ToLowerInvariant(), ["quality"] = "128", ["behavior"] = "play",
            ["album_id"] = Math.Max(0, song.AlbumId).ToString(CultureInfo.InvariantCulture),
            ["album_audio_id"] = "0", ["IsFreePart"] = "0", ["area_code"] = "1", ["cdnBackup"] = "1",
            ["version"] = "11430", ["clientver"] = "11430", ["module"] = "", ["ssa_flag"] = "is_fromtrack",
            ["pid"] = edition.Pid, ["cmd"] = "26", ["pidversion"] = "3001", ["page_id"] = edition.PageId,
            ["ppage_id"] = edition.ParentPageIds
        }, token, session, router: "trackercdn.kugou.com");

    // Only the recording hash and the service-issued lyric key go to the lyrics service.
    public Task<JsonElement> LyricCandidatesAsync(MusicSong song, CancellationToken token) =>
        ReadLyricsAsync("/search?ver=1&man=yes&client=pc&hash=" + Uri.EscapeDataString(song.Mid) +
            "&duration=" + song.DurationMs.ToString(CultureInfo.InvariantCulture), token);

    public Task<JsonElement> LyricContentAsync(string id, string key, CancellationToken token) =>
        ReadLyricsAsync("/download?ver=1&client=pc&fmt=lrc&charset=utf8&id=" + Uri.EscapeDataString(id) +
            "&accesskey=" + Uri.EscapeDataString(key), token);

    private async Task<JsonElement> ReadLyricsAsync(string path, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Lyrics + path);
        request.Headers.Referrer = new Uri("https://www.kugou.com/");
        return await SendAsync(request, token).ConfigureAwait(false);
    }

    private static byte[] Digest(string text) => MD5.HashData(Encoding.UTF8.GetBytes(text));

    private static string ClientMid(string device) =>
        new BigInteger(Digest(device), isUnsigned: true, isBigEndian: true).ToString(CultureInfo.InvariantCulture);

    private async Task<JsonElement> ReadAsync(string path, string device, Dictionary<string, string> parameters,
        CancellationToken token, KuGouSession? session = null, string? router = null, string? body = null,
        CookieContainer? cookies = null)
    {
        token.ThrowIfCancellationRequested();
        if (session is not null && session.Provider != Provider)
            throw new MusicServiceException("online.login");
        bool login = cookies is not null;
        bool playback = path == "/v5/url";
        string mid = ClientMid(device);
        string time = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        parameters.TryAdd("appid", edition.AppId);
        parameters.TryAdd("clientver", login ? edition.LoginVersion : edition.CatalogVersion);
        parameters.Add("dfid", playback ? device[..24] : "-");
        parameters.Add("mid", mid);
        parameters.Add("uuid", login || playback ? "-" : device);
        if (!login)
            parameters.Add("userid", session?.Id ?? "0");
        parameters.Add("clienttime", time);
        if (session is not null)
            parameters.Add("token", session.Token);
        if (playback)
        {
            string identity = parameters["hash"] + edition.StreamKeySalt + edition.AppId + mid + parameters["userid"];
            parameters.Add("key", Convert.ToHexString(Digest(identity)).ToLowerInvariant());
        }

        string salt = login ? WebSalt : edition.CatalogSalt;
        string plain = string.Concat(parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        string signature = Convert.ToHexString(Digest(salt + plain + body + salt)).ToLowerInvariant();
        string query = string.Join("&", parameters.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post,
            (login ? Login : Catalog) + path + "?" + query + "&signature=" + signature);
        if (router is not null)
            request.Headers.Add("x-router", router);
        request.Headers.Add("User-Agent", "LHM-Music/" + typeof(KuGouClient).Assembly.GetName().Version);
        request.Headers.Add("dfid", parameters["dfid"]);
        request.Headers.Add("mid", mid);
        request.Headers.Add("uuid", parameters["uuid"]);
        request.Headers.Add("clienttime", time);
        if (cookies is not null)
        {
            request.Headers.Referrer = new Uri("https://www.kugou.com/");
            string cookie = cookies.GetCookieHeader(request.RequestUri!);
            if (cookie.Length > 0)
                request.Headers.Add("Cookie", cookie);
        }
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        JsonElement root = await SendAsync(request, token, session is not null, cookies).ConfigureAwait(false);
        long code = MusicJson.Number(root, "error_code");
        if (code == 0)
            code = MusicJson.Number(root, "errcode");
        if (MusicJson.Number(root, "status") != 1 || (playback && code != 0))
        {
            string message = MusicJson.Text(root, "error_msg");
            if (session is not null && (code == 20017 || message.Contains("重新登录", StringComparison.Ordinal) ||
                message.Contains("登录失效", StringComparison.Ordinal) || message.Contains("登录过期", StringComparison.Ordinal)))
                throw new MusicServiceException("online.login", code);
            if (code == 20028)
                throw new MusicServiceException("kugou.verify-required", code);
            if (playback)
                throw new MusicServiceException("online.unavailable", code);
            throw new MusicServiceException(login ? "kugou.qr-error" :
                session is not null ? "kugou.collection-error" : "online.response", code);
        }
        // The tracker returns the stream at the top level, unlike the library endpoints.
        if (playback)
            return root;
        JsonElement data = MusicJson.Field(root, "data");
        if (data.ValueKind != JsonValueKind.Object)
            throw new MusicServiceException(login ? "kugou.qr-error" : "online.response");
        return data;
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken token,
        bool authenticated = false, CookieContainer? cookies = null)
    {
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new MusicServiceException("online.rate-limit");
            if (authenticated && response.StatusCode == HttpStatusCode.Unauthorized)
                throw new MusicServiceException("online.login");
            if (!response.IsSuccessStatusCode)
                throw new MusicServiceException("online.request-error", (int)response.StatusCode);
            if (cookies is not null && response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (string value in values)
                    cookies.SetCookies(request.RequestUri!, value);
            }
            using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            return doc.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MusicServiceException("online.timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new MusicServiceException("online.request-error");
        }
        catch (JsonException)
        {
            throw new MusicServiceException("online.response");
        }
        catch (CookieException)
        {
            throw new MusicServiceException("kugou.qr-error");
        }
    }

    public void Dispose() => http.Dispose();
}

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

internal sealed class QqMusicWeb : IDisposable
{
    private const string Origin = "https://y.qq.com";
    private const string MusicApi = "https://u.y.qq.com/cgi-bin/musicu.fcg";
    private const long MaxResponseBytes = 8 * 1024 * 1024;
    private readonly HttpClient http;

    public QqMusicWeb(HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        }) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxResponseBytes };
        http.DefaultRequestHeaders.Referrer = new Uri(Origin + "/");
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    }

    public async Task<JsonElement> CallAsync(string module, string method, object parameters, CancellationToken token,
        QqMusicSession? session = null, object? requestContext = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, MusicApi);
        request.Headers.TryAddWithoutValidation("Origin", Origin);
        string body = JsonSerializer.Serialize(new
        {
            comm = requestContext ?? WebContext(session),
            req_0 = new { module, method, param = parameters }
        });
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        JsonElement root = await ReadAsync(request, session, token).ConfigureAwait(false);
        RequireSuccess(root);
        JsonElement reply = MusicJson.Field(root, "req_0");
        RequireSuccess(reply);
        JsonElement data = MusicJson.Field(reply, "data");
        return data.ValueKind == JsonValueKind.Object ? data : throw new MusicServiceException("online.response");
    }

    public async Task<JsonElement> ReadLyricAsync(string mid, QqMusicSession? session, CancellationToken token)
    {
        string query = Uri.EscapeDataString(mid);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?format=json&outCharset=utf-8&songmid={query}");
        request.Headers.Referrer = new Uri(Origin + "/portal/player.html");
        return await ReadAsync(request, session, token).ConfigureAwait(false);
    }

    private async Task<JsonElement> ReadAsync(HttpRequestMessage request, QqMusicSession? session, CancellationToken token)
    {
        if (session is not null)
        {
            string cookie = $"uin={session.Id}; qqmusic_uin={session.Id}; qm_keyst={session.Key}; qqmusic_key={session.Key}";
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(24));
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw Error((int)response.StatusCode);
            using Stream stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using JsonDocument json = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token).ConfigureAwait(false);
            return json.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MusicServiceException("online.timeout");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new MusicServiceException("online.request-error");
        }
        catch (JsonException)
        {
            throw new MusicServiceException("online.response");
        }
    }

    private static object WebContext(QqMusicSession? session)
    {
        var context = new Dictionary<string, object>
        {
            ["ct"] = 24,
            ["cv"] = 4747474,
            ["platform"] = "yqq.json",
            ["format"] = "json",
            ["uin"] = session?.Id ?? "0",
            ["needNewCode"] = 1
        };
        if (session is not null)
        {
            int gtk = 5381;
            foreach (char character in session.Key)
                gtk = unchecked(gtk * 33 + character);
            context["g_tk"] = context["g_tk_new_20200303"] = gtk & int.MaxValue;
            context["authst"] = session.Key;
            context["tmeLoginType"] = session.LoginType;
            context["qq"] = session.Id;
        }
        return context;
    }

    internal static void RequireSuccess(JsonElement reply)
    {
        JsonElement code = MusicJson.Field(reply, "code");
        if (code.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
            !long.TryParse(code.ValueKind == JsonValueKind.String ? code.GetString() : code.GetRawText(),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out long result))
            throw new MusicServiceException("online.response");
        if (result != 0)
            throw Error(result);
    }

    private static MusicServiceException Error(long code) => new(code switch
    {
        401 or 1000 or 104400 or 104401 => "online.login",
        429 or 2002 => "online.rate-limit",
        408 or 504 => "online.timeout",
        104003 or 80120 => "online.unavailable",
        _ => "online.request-error"
    }, code);

    public void Dispose() => http.Dispose();
}

internal sealed record QqMusicSession(string Id, string Key, int LoginType, string EncryptedId, string Nickname)
{
    public bool IsValid() => ulong.TryParse(Id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number) &&
        number != 0 && ValidSecret(Key) && LoginType is > 0 and <= 30;

    public static bool ValidSecret(string? value) => value is { Length: > 0 and <= 8192 } &&
        value.All(character => character is >= '!' and <= '~' && character is not ('"' or ',' or ';' or '\\'));
}

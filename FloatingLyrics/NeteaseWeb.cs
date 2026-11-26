using System.Globalization;
using System.Net;
using System.Text.Json;

namespace FloatingLyrics;

internal sealed class NeteaseWeb : IDisposable
{
    private static readonly Uri Origin = new("https://music.163.com/");
    private readonly HttpClient http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        BaseAddress = Origin,
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 12 * 1024 * 1024
    };

    public Task<NeteaseResponse> GetAsync(string path, string cookie, CancellationToken token) =>
        SendAsync(HttpMethod.Get, path, cookie, token);

    public Task<NeteaseResponse> PostAsync(string path, string? cookie, CancellationToken token,
        params (string Key, string Value)[] fields) => SendAsync(HttpMethod.Post, path, cookie, token, fields);

    public Task<NeteaseResponse> PostWebAsync(string path, string? cookie, CancellationToken token, Dictionary<string, object> form)
    {
        form["csrf_token"] = cookie?.Split("; ").FirstOrDefault(pair => pair.StartsWith("__csrf=", StringComparison.Ordinal))?[7..] ?? "";
        return PostAsync(path, cookie, token, NeteaseWebForm.Encode(form));
    }

    private async Task<NeteaseResponse> SendAsync(HttpMethod method, string path, string? cookie,
        CancellationToken token, (string Key, string Value)[]? fields = null)
    {
        var address = new Uri(Origin, path);
        if (address.GetLeftPart(UriPartial.Authority) != Origin.GetLeftPart(UriPartial.Authority))
            throw new NeteaseException("online.response");

        using var request = new HttpRequestMessage(method, address);
        request.Headers.Referrer = Origin;
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0");
        request.Headers.CacheControl = new() { NoStore = true };
        if (method == HttpMethod.Post)
            request.Headers.Add("Origin", Origin.GetLeftPart(UriPartial.Authority));
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        if (fields is not null)
            request.Content = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Key, field.Value)));

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, token).ConfigureAwait(false);
            using JsonDocument document = await ReadJsonAsync(response, token).ConfigureAwait(false);
            JsonElement body = document.RootElement.Clone();
            if (body.ValueKind != JsonValueKind.Object)
                throw new NeteaseException("online.response");

            long code = NeteaseJson.Number(body, "code");
            if (!response.IsSuccessStatusCode)
                throw Error(code == 8821 ? code : (int)response.StatusCode);

            string? session = null;
            if (path == "/weapi/login/qrcode/client/login" && code == 803 &&
                response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies))
                session = NeteaseAccount.SelectCookie(cookies);
            return new NeteaseResponse(body, session);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new NeteaseException("online.timeout");
        }
        catch (HttpRequestException)
        {
            throw new NeteaseException("online.request-error");
        }
        catch (JsonException)
        {
            throw new NeteaseException("online.response");
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken token)
    {
        using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        try
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        }
        catch (JsonException) when (!response.IsSuccessStatusCode)
        {
            throw Error((int)response.StatusCode);
        }
    }

    public static NeteaseException Error(long code) => new(code switch
    {
        301 or 401 => "online.login",
        429 => "online.rate-limit",
        408 or 504 => "online.timeout",
        8821 => "account.security-check",
        0 or 200 or 803 => "online.response",
        _ => "online.request-error"
    }, code);

    public void Dispose() => http.Dispose();
}

internal sealed class NeteaseResponse
{
    public NeteaseResponse(JsonElement body, string? sessionCookie)
    {
        Body = body;
        SessionCookie = sessionCookie;
    }

    public JsonElement Body { get; }
    public string? SessionCookie { get; }

    public JsonElement RequireSuccess()
    {
        long code = NeteaseJson.Number(Body, "code");
        return code == 200 ? Body : throw NeteaseWeb.Error(code);
    }
}

internal sealed class NeteaseException : Exception
{
    public NeteaseException(string messageKey, long? code = null) : base(messageKey)
    {
        MessageKey = messageKey;
        Code = code;
    }

    public string MessageKey { get; }
    public long? Code { get; }
    public bool CanRetry => MessageKey == "online.timeout" || Code is 500 or 502 or 503 ||
        (Code is null && MessageKey == "online.request-error");
}

internal static class NeteaseJson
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

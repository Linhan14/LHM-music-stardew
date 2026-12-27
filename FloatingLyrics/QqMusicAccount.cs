using System.Globalization;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Client;
using MQTTnet.Formatter;

namespace FloatingLyrics;

internal sealed class QqMusicAccount : IMusicAccount
{
    private const string LoginService = "music.login.LoginServer";
    private const int AppVersion = 20090008;
    private readonly QqMusicWeb web;
    private readonly MusicSessionFile sessionFile;
    private readonly Action<string> warn;
    private volatile QqMusicSession? session;

    public QqMusicAccount(QqMusicWeb web, string sessionPath, Action<string> warn)
    {
        this.web = web;
        this.warn = warn;
        sessionFile = new MusicSessionFile(sessionPath, "QQ Music", warn);
        session = ParseSession(sessionFile.Read());
    }

    public bool HasSession => session is not null;
    public MusicProfile? Profile { get; private set; }
    public QqMusicSession RequireSession() => session ?? throw new MusicServiceException("online.login");
    public void SetProfile(MusicProfile profile) => Profile = profile;
    public Task<MusicProfile> CheckAsync(CancellationToken token) => VerifyAsync(RequireSession(), token);

    public async Task<MusicLogin> SignInAsync(Action<LoginPrompt> report, CancellationToken token)
    {
        string stage = "qq.qr-error";
        try
        {
            JsonElement data = await web.CallAsync(LoginService, "CreateQRCode",
                new { tmeAppID = "qqmusic", ct = 11, cv = AppVersion }, token,
                requestContext: new { ct = 23, cv = 0, tmeAppID = "qqmusic" }).ConfigureAwait(false);
            string id = MusicJson.Text(data, "qrcodeID");
            if (id.Length is < 1 or > 256 || id.Any(character => !IsIdCharacter(character)))
                throw new MusicServiceException(stage);
            byte[] png = LoginPrompt.DecodeQrPng(MusicJson.Text(data, "qrcode"))
                ?? throw new MusicServiceException(stage);
            long expires = MusicJson.Number(data, "expiresIn");

            stage = "qq.connection-error";
            byte[] confirmation = await WaitForScanAsync(id, png, expires, report, token).ConfigureAwait(false);
            stage = "qq.confirm-error";
            report(new LoginPrompt("account.checking"));
            QqMusicSession accepted = await ExchangeAsync(id, confirmation, token).ConfigureAwait(false);
            MusicProfile profile = await VerifyAsync(accepted, token).ConfigureAwait(false);
            return new MusicLogin(profile, JsonSerializer.Serialize(accepted with { Nickname = profile.Nickname }));
        }
        catch (MusicServiceException error)
        {
            warn($"QQ Music sign-in {stage} ({error.MessageKey}, code {error.Code?.ToString() ?? "none"}).");
            if (error.MessageKey.StartsWith("qq.", StringComparison.Ordinal) ||
                error.MessageKey is "account.expired" or "online.rate-limit")
                throw;
            throw new MusicServiceException(stage, error.Code);
        }
        catch (FormatException)
        {
            throw new MusicServiceException(stage);
        }
        catch (JsonException)
        {
            throw new MusicServiceException(stage);
        }
    }

    private static async Task<byte[]> WaitForScanAsync(string id, byte[] png, long expires, Action<LoginPrompt> report,
        CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(expires > 0 ? Math.Min(expires, 900) : 180));
        const int maxAttempts = 5;
        var factory = new MqttFactory();
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                deadline.Token.ThrowIfCancellationRequested();
                try
                {
                    return await ListenForScanAsync(factory, id, png, report, deadline.Token).ConfigureAwait(false);
                }
                catch (MusicServiceException error) when (attempt < maxAttempts && CanReconnect(error))
                {
                    // A different broker can accept the same QR. Keep its original expiry across attempts.
                    report(new LoginPrompt("qq.reconnecting"));
                    await Task.Delay(250 * attempt, deadline.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MusicServiceException("account.expired");
        }
    }

    private static bool CanReconnect(MusicServiceException error) =>
        error.MessageKey == "qq.connection-error" && error.Code is
            (int)MqttClientConnectResultCode.ServerMoved or (int)MqttClientConnectResultCode.UseAnotherServer or
            (int)MqttClientConnectResultCode.ServerBusy or (int)MqttClientConnectResultCode.ServerUnavailable;

    private static async Task<byte[]> ListenForScanAsync(MqttFactory factory, string id, byte[] png,
        Action<LoginPrompt> report, CancellationToken token)
    {
        // A failed connection also raises DisconnectedAsync. Each attempt needs its own completion.
        using IMqttClient client = factory.CreateMqttClient();
        var completion = new TaskCompletionSource<ScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.DisconnectedAsync += _ =>
        {
            completion.TrySetResult(new ScanResult("qq.connection-error"));
            return Task.CompletedTask;
        };
        client.ApplicationMessageReceivedAsync += args =>
        {
            var message = args.ApplicationMessage;
            string? type = message.UserProperties?.FirstOrDefault(property => property.Name == "type")?.Value;
            switch (type)
            {
                case "scanned":
                    report(new LoginPrompt("account.scanned", QrImage: png));
                    break;
                case "cookies" when message.PayloadSegment.Count is > 0 and <= 65_536:
                    completion.TrySetResult(new ScanResult("accepted", message.PayloadSegment.ToArray()));
                    break;
                case "timeout":
                    completion.TrySetResult(new ScanResult("account.expired"));
                    break;
                case "canceled":
                    completion.TrySetResult(new ScanResult("qq.scan-cancelled"));
                    break;
                case "cookies" or "loginFailed":
                    completion.TrySetResult(new ScanResult("qq.confirm-error"));
                    break;
            }
            return Task.CompletedTask;
        };

        MqttClientOptions options = new MqttClientOptionsBuilder()
            .WithWebSocketServer(socket => socket.WithUri("wss://mu.y.qq.com/ws/handshake")
                .WithRequestHeaders(new Dictionary<string, string> { ["Origin"] = "https://y.qq.com" }))
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithAuthentication("pass", null)
            .WithClientId(Guid.NewGuid().ToString("N"))
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(45))
            .WithTimeout(TimeSpan.FromSeconds(14))
            .WithCleanSession()
            .WithUserProperty("tmeAppID", "qqmusic")
            .WithUserProperty("business", "management")
            .WithUserProperty("hashTag", id)
            .WithUserProperty("clientTag", "management.user")
            .WithUserProperty("userID", id)
            .Build();
        try
        {
            MqttClientConnectResult connected = await client.ConnectAsync(options, token).ConfigureAwait(false);
            if (connected.ResultCode != MqttClientConnectResultCode.Success)
                throw new MusicServiceException("qq.connection-error", (int)connected.ResultCode);
            MqttClientSubscribeOptions subscribe = factory.CreateSubscribeOptionsBuilder()
                .WithTopicFilter("management.qrcode_login/" + id)
                .WithUserProperty("authorization", "tmelogin")
                .WithUserProperty("pubsub", "unicast")
                .Build();
            MqttClientSubscribeResult subscribed = await client.SubscribeAsync(subscribe, token).ConfigureAwait(false);
            if (subscribed.Items.Count != 1 || (int)subscribed.Items.First().ResultCode >= 0x80)
                throw new MusicServiceException("qq.connection-error");

            // The QR can be scanned only after the broker acknowledges this subscription.
            report(new LoginPrompt("account.waiting", QrImage: png));
            ScanResult result = await completion.Task.WaitAsync(token).ConfigureAwait(false);
            return result.Payload ?? throw new MusicServiceException(result.MessageKey);
        }
        catch (MqttConnectingFailedException error)
        {
            throw new MusicServiceException("qq.connection-error", (int)error.ResultCode);
        }
        catch (Exception error) when (error is not (OperationCanceledException or MusicServiceException))
        {
            throw new MusicServiceException("qq.connection-error");
        }
    }

    private async Task<QqMusicSession> ExchangeAsync(string qrId, byte[] confirmation, CancellationToken token)
    {
        using JsonDocument report = JsonDocument.Parse(confirmation);
        JsonElement cookies = MusicJson.Field(report.RootElement, "cookies");
        string id = CookieValue(cookies, "qqmusic_uin").TrimStart('o', 'O', '0');
        string key = CookieValue(cookies, "qqmusic_key");
        if (!ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number) || number == 0 ||
            !QqMusicSession.ValidSecret(key))
            throw new MusicServiceException("qq.confirm-error");
        JsonElement data = await web.CallAsync(LoginService, "Login", new { musicid = number, qrCodeID = qrId, token = key },
            token, requestContext: new { ct = 11, cv = AppVersion, tmeAppID = "qqmusic", tmeLoginType = 6 }).ConfigureAwait(false);
        string returnedId = MusicJson.Text(data, "str_musicid");
        if (!ulong.TryParse(returnedId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong returned) || returned == 0)
            returnedId = id;
        string sessionKey = MusicJson.Text(data, "musickey");
        long loginType = MusicJson.Number(data, "loginType");
        if (loginType == 0)
            loginType = CookieValue(cookies, "tmeLoginType") == "1" ? 1 : 2;
        string encryptedId = MusicJson.Text(data, "encryptUin");
        if (encryptedId.Length == 0)
            encryptedId = CookieValue(cookies, "euin");
        var result = new QqMusicSession(returnedId, sessionKey, (int)Math.Clamp(loginType, 0, 31), encryptedId,
            MusicJson.Text(data, "nick"));
        return result.IsValid() ? result : throw new MusicServiceException("qq.confirm-error");
    }

    private async Task<MusicProfile> VerifyAsync(QqMusicSession candidate, CancellationToken token)
    {
        JsonElement data = await web.CallAsync("music.UserInfo.userInfoServer", "GetLoginUserInfo",
            new { }, token, candidate).ConfigureAwait(false);
        JsonElement info = MusicJson.Field(data, "info");
        string nickname = MusicJson.Text(info, "nick");
        if (nickname.Length == 0)
            nickname = MusicJson.Text(MusicJson.Field(info, "base"), "nick");
        if (nickname.Length == 0)
            nickname = candidate.Nickname;
        return new MusicProfile(candidate.Id, nickname);
    }

    public bool Accept(MusicLogin login)
    {
        QqMusicSession? accepted = ParseSession(login.Session);
        if (accepted is null)
            return false;
        session = accepted;
        Profile = login.Profile;
        return sessionFile.Write(login.Session);
    }

    public bool SignOut()
    {
        if (!sessionFile.Delete())
            return false;
        Profile = null;
        session = null;
        return true;
    }

    public void Expire()
    {
        SignOut();
        Profile = null;
        session = null;
    }

    private static QqMusicSession? ParseSession(string? raw)
    {
        if (raw is null)
            return null;
        try
        {
            QqMusicSession? parsed = JsonSerializer.Deserialize<QqMusicSession>(raw);
            return parsed?.IsValid() == true ? parsed : null;
        }
        catch (JsonException) { return null; }
    }

    private static string CookieValue(JsonElement cookies, string name) =>
        MusicJson.Text(MusicJson.Field(cookies, name), "value");

    private static bool IsIdCharacter(char value) =>
        value is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-' or '_' or '.';

    private sealed record ScanResult(string MessageKey, byte[]? Payload = null);
}

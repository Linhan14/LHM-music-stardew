using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics;

internal sealed record KuGouLiteSession(string Id, string Nickname, string Token, string Device)
{
    public MusicProfile ToProfile() => new(Id, Nickname);

    public bool Valid() =>
        long.TryParse(Id, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0 &&
        Nickname is { Length: <= 96 } && !Nickname.Any(char.IsControl) &&
        Token is { Length: > 0 and <= 4096 } && Token.All(c => c is >= '!' and <= '~') &&
        Guid.TryParseExact(Device, "N", out _);

    public static KuGouLiteSession? Parse(string? serialized)
    {
        if (string.IsNullOrEmpty(serialized))
            return null;
        try
        {
            var result = JsonSerializer.Deserialize<KuGouLiteSession>(serialized);
            return result?.Valid() == true ? result : null;
        }
        catch (JsonException) { return null; }
    }
}

internal sealed class KuGouLiteAccount : IMusicAccount, IDisposable
{
    private readonly MusicSessionFile storage;
    private readonly string device;
    private KuGouLiteSession? session;
    internal KuGouLiteClient Client { get; }

    public KuGouLiteAccount(string path, Action<string> warn, HttpMessageHandler? handler = null)
    {
        Client = new KuGouLiteClient(handler);
        storage = new MusicSessionFile(path, "KuGouLite", warn);
        session = KuGouLiteSession.Parse(storage.Read());
        device = session?.Device ?? Guid.NewGuid().ToString("N").ToUpperInvariant();
    }

    public bool HasSession => session is not null;
    public MusicProfile? Profile { get; private set; }
    public void SetProfile(MusicProfile profile) => Profile = profile;
    internal KuGouLiteSession Current => session ?? throw new MusicServiceException("online.login");

    public async Task<MusicProfile> CheckAsync(CancellationToken token)
    {
        KuGouLiteSession saved = Current;
        // Verify against the user's private library. Never treat a public search as proof of login.
        JsonElement page = await Client.ListsAsync(saved, 1, token).ConfigureAwait(false);
        if (MusicJson.Field(page, "info").ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("kugou.collection-error");
        return saved.ToProfile();
    }

    public async Task<MusicLogin> SignInAsync(Action<LoginPrompt> report, CancellationToken token)
    {
        var code = await Client.RequestCodeAsync(device, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var prompt = new LoginPrompt("account.waiting", code.Address, code.Image);
        report(prompt);
        var clock = Stopwatch.StartNew();
        int failures = 0;
        while (clock.Elapsed < TimeSpan.FromMinutes(3))
        {
            await Task.Delay(2000, token).ConfigureAwait(false);
            JsonElement data;
            try
            {
                data = await Client.PollAsync(device, code, token).ConfigureAwait(false);
                failures = 0;
            }
            catch (MusicServiceException error) when (error.CanRetry && ++failures <= 2)
            {
                continue;
            }
            token.ThrowIfCancellationRequested();
            if (!int.TryParse(MusicJson.Field(data, "status").ToString(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int status))
                throw new MusicServiceException("kugou.qr-error");
            switch (status)
            {
                case 1:
                case 2:
                    string message = status == 1 ? "account.waiting" : "account.scanned";
                    if (prompt.MessageKey != message)
                    {
                        prompt = prompt with { MessageKey = message };
                        report(prompt);
                    }
                    continue;
                case 4:
                    KuGouLiteSession candidate = ReadConfirmation(data);
                    return new MusicLogin(candidate.ToProfile(), JsonSerializer.Serialize(candidate));
                case 0:
                case 3:
                    throw new MusicServiceException("account.expired");
                default:
                    throw new MusicServiceException("kugou.qr-error");
            }
        }
        throw new MusicServiceException("account.expired");
    }

    private KuGouLiteSession ReadConfirmation(JsonElement data)
    {
        // Lite may return the profile inside userinfo or user_info and the token alongside it.
        JsonElement info = MusicJson.Field(data, "userinfo");
        if (info.ValueKind != JsonValueKind.Object)
            info = MusicJson.Field(data, "user_info");
        string Text(string name)
        {
            string value = MusicJson.Text(info, name);
            return value.Length == 0 ? MusicJson.Text(data, name) : value;
        }

        string id = MusicJson.Field(info, "userid").ToString();
        if (id.Length == 0)
            id = MusicJson.Field(data, "userid").ToString();
        var candidate = new KuGouLiteSession(id, Text("nickname").Trim(), Text("token"), device);
        if (!candidate.Valid())
            throw new MusicServiceException("kugou.verify-failed");
        return candidate;
    }

    public bool Accept(MusicLogin login)
    {
        KuGouLiteSession? accepted = KuGouLiteSession.Parse(login.Session);
        if (accepted is null || accepted.ToProfile() != login.Profile)
            return false;
        session = accepted;
        Profile = login.Profile;
        return storage.Write(login.Session);
    }

    public bool SignOut()
    {
        if (!storage.Delete())
            return false;
        session = null;
        Profile = null;
        return true;
    }

    public void Expire()
    {
        session = null;
        Profile = null;
        storage.Delete();
    }

    public void Dispose() => Client.Dispose();
}

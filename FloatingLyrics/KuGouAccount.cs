using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics;

internal sealed record KuGouSession(string Id, string Nickname, string Token, string Device)
{
    // Sessions written before the regular app was added always belong to Lite.
    public MusicProvider Provider { get; init; } = MusicProvider.KuGouLite;
    public MusicProfile ToProfile() => new(Id, Nickname);

    public bool Valid() =>
        long.TryParse(Id, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0 &&
        Nickname is { Length: <= 96 } && !Nickname.Any(char.IsControl) &&
        Token is { Length: > 0 and <= 4096 } && Token.All(c => c is >= '!' and <= '~') &&
        Guid.TryParseExact(Device, "N", out _);

    public static KuGouSession? Parse(string? serialized, MusicProvider provider)
    {
        if (string.IsNullOrEmpty(serialized))
            return null;
        try
        {
            var result = JsonSerializer.Deserialize<KuGouSession>(serialized);
            return result?.Provider == provider && result.Valid() ? result : null;
        }
        catch (JsonException) { return null; }
    }
}

internal sealed class KuGouAccount : IMusicAccount, IDisposable
{
    private readonly MusicSessionFile storage;
    private readonly string device;
    private KuGouSession? session;
    internal KuGouClient Client { get; }

    public KuGouAccount(MusicProvider provider, string appData, Action<string> warn, HttpMessageHandler? handler = null)
    {
        Client = new KuGouClient(provider, handler);
        string name = provider.ToString();
        storage = new MusicSessionFile(Path.Combine(appData, name, "session.dat"), name, warn);
        session = KuGouSession.Parse(storage.Read(), provider);
        device = session?.Device ?? Guid.NewGuid().ToString("N").ToUpperInvariant();
    }

    public bool HasSession => session is not null;
    public MusicProfile? Profile { get; private set; }
    public void SetProfile(MusicProfile profile) => Profile = profile;
    internal KuGouSession Current => session ?? throw new MusicServiceException("online.login");

    public async Task<MusicProfile> CheckAsync(CancellationToken token)
    {
        KuGouSession saved = Current;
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
                    KuGouSession candidate = ReadConfirmation(data);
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

    private KuGouSession ReadConfirmation(JsonElement data)
    {
        // KuGou may return the profile inside userinfo or user_info and the token alongside it.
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
        var candidate = new KuGouSession(id, Text("nickname").Trim(), Text("token"), device) { Provider = Client.Provider };
        if (!candidate.Valid())
            throw new MusicServiceException("kugou.verify-failed");
        return candidate;
    }

    public bool Accept(MusicLogin login)
    {
        KuGouSession? accepted = KuGouSession.Parse(login.Session, Client.Provider);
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

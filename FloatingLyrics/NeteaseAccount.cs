using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

internal sealed class NeteaseAccount : IMusicAccount
{
    // Use the same desktop client metadata for QR creation and polling only.
    private const string QrClientCookie = "os=pc; appver=2.10.13";
    private static readonly Regex FoldedCookies = new(@",\s*(?=(?:MUSIC_U|__csrf)=)", RegexOptions.CultureInvariant);
    private readonly NeteaseWeb web;
    private readonly MusicSessionFile sessionFile;
    private readonly Action<string> warn;
    private readonly MusicBrowserLogin browser;
    private static readonly LoginSite Site = new(new Uri("https://music.163.com/"),
        host => host == "music.163.com" || host.EndsWith(".music.163.com", StringComparison.Ordinal) ||
            host is "reg.163.com" or "id.163.com" or "passport.163.com" or "qa-yyy.igame.163.com",
        cookies => SelectCookie(cookies.Where(cookie => cookie.Name is "MUSIC_U" or "__csrf")
            .Select(cookie => $"{cookie.Name}={cookie.Value}")));
    private volatile string? cookie;

    public NeteaseAccount(NeteaseWeb web, string sessionPath, string loaderDirectory, Action<string> warn)
    {
        this.web = web;
        sessionFile = new MusicSessionFile(sessionPath, "NetEase", warn);
        this.warn = warn;
        browser = new MusicBrowserLogin(loaderDirectory, Path.Combine(Path.GetDirectoryName(sessionPath)!, "WebSignIn"), Site);
        if (sessionFile.Read() is { } session)
            cookie = SelectCookie(session.Split(';'));
    }

    public bool HasSession => cookie is not null;
    public MusicProfile? Profile { get; private set; }

    public string RequireCookie() => cookie ?? throw new MusicServiceException("online.login");

    public Task<MusicProfile> CheckAsync(CancellationToken token) => GetProfileAsync(RequireCookie(), token);

    public void SetProfile(MusicProfile profile) => Profile = profile;

    public Task<MusicLogin> SignInOnWebsiteAsync(string title, CancellationToken token) =>
        browser.OpenAsync(title, VerifyWebsiteSessionAsync, token);

    private async Task<MusicLogin?> VerifyWebsiteSessionAsync(string session, CancellationToken token)
    {
        try
        {
            MusicProfile profile = await GetProfileAsync(session, token).ConfigureAwait(false);
            return new MusicLogin(profile, session);
        }
        catch (MusicServiceException error) when (error.MessageKey == "online.login" || error.CanRetry)
        {
            return null;
        }
    }

    public async Task<MusicLogin> SignInAsync(Action<LoginPrompt> report, CancellationToken token)
    {
        string stage = "account.generate-failed";
        try
        {
            NeteaseResponse generated = await web.PostWebAsync("/weapi/login/qrcode/unikey", QrClientCookie, token,
                new() { ["type"] = 1 }).ConfigureAwait(false);
            string key = MusicJson.Text(generated.RequireSuccess(), "unikey");
            if (key.Length is < 1 or > 128 || key.Any(c => c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_')))
                throw new MusicServiceException("online.response");

            stage = "account.poll-failed";
            string address = "https://music.163.com/login?codekey=" + Uri.EscapeDataString(key);
            report(new LoginPrompt("account.waiting", address));
            long expiresAt = Environment.TickCount64 + 180_000;
            int failures = 0;
            while (Environment.TickCount64 < expiresAt)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                NeteaseResponse result;
                long code;
                try
                {
                    result = await web.PostWebAsync("/weapi/login/qrcode/client/login", QrClientCookie, token,
                        new() { ["key"] = key, ["type"] = 1 }).ConfigureAwait(false);
                    code = MusicJson.Number(result.Body, "code");
                    if (code is < 800 or > 803)
                        throw NeteaseWeb.Error(code);
                    failures = 0;
                }
                catch (MusicServiceException error) when (error.CanRetry && ++failures < 3)
                {
                    report(new LoginPrompt("account.reconnecting", address));
                    continue;
                }

                if (code == 800)
                    break;
                if (code == 803)
                {
                    stage = "account.verify-failed";
                    report(new LoginPrompt("account.checking"));
                    string session = result.SessionCookie ?? throw new MusicServiceException("account.session-missing", code);
                    MusicProfile profile;
                    try
                    {
                        profile = await GetProfileAsync(session, token).ConfigureAwait(false);
                    }
                    catch (MusicServiceException error) when (error.CanRetry)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                        profile = await GetProfileAsync(session, token).ConfigureAwait(false);
                    }
                    return new MusicLogin(profile, session);
                }
                report(new LoginPrompt(code == 802 ? "account.scanned" : "account.waiting", address));
            }
        }
        catch (MusicServiceException error)
        {
            warn($"NetEase {stage} ({error.MessageKey}, code {error.Code?.ToString() ?? "none"}).");
            if (error.MessageKey is "online.login" or "online.response" or "online.request-error")
                throw new MusicServiceException(stage, error.Code);
            throw;
        }

        throw new MusicServiceException("account.expired");
    }

    public bool Accept(MusicLogin login)
    {
        cookie = login.Session;
        Profile = login.Profile;
        return sessionFile.Write(login.Session);
    }

    public bool SignOut()
    {
        if (!sessionFile.Delete())
            return false;
        Profile = null;
        cookie = null;
        return true;
    }

    public void Expire()
    {
        SignOut();
        Profile = null;
        cookie = null;
    }

    private async Task<MusicProfile> GetProfileAsync(string session, CancellationToken token)
    {
        NeteaseResponse response = await web.PostWebAsync("/weapi/w/nuser/account/get", session, token, new()).ConfigureAwait(false);
        JsonElement root = response.RequireSuccess();
        JsonElement profile = MusicJson.Field(root, "profile");
        long id = MusicJson.Number(profile, "userId");
        if (id <= 0)
            id = MusicJson.Number(MusicJson.Field(root, "account"), "id");
        if (id <= 0)
            throw new MusicServiceException("online.login");
        return new MusicProfile(id.ToString(CultureInfo.InvariantCulture), MusicJson.Text(profile, "nickname"));
    }

    internal static string? SelectCookie(IEnumerable<string> headers)
    {
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string header in headers.SelectMany(line => FoldedCookies.Split(line)))
        {
            int separator = header.IndexOf(';');
            string pair = (separator >= 0 ? header[..separator] : header).Trim();
            int equals = pair.IndexOf('=');
            if (equals <= 0 || equals == pair.Length - 1)
                continue;
            string name = pair[..equals];
            string value = pair[(equals + 1)..];
            if (name is "MUSIC_U" or "__csrf" && value.Length <= 8192 &&
                value.All(c => c is >= '!' and <= '~' && c is not '"' and not ',' and not '\\'))
                parts[name] = value;
        }
        return parts.ContainsKey("MUSIC_U") ? string.Join("; ", parts.Select(pair => $"{pair.Key}={pair.Value}")) : null;
    }

}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

internal sealed class NeteaseAccount
{
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("LHM music NetEase session v1");
    private static readonly Regex FoldedCookies = new(@",\s*(?=(?:MUSIC_U|__csrf)=)", RegexOptions.CultureInvariant);
    private readonly NeteaseWeb web;
    private readonly string sessionPath;
    private readonly Action<string> warn;
    private readonly NeteaseBrowserLogin browser;
    private volatile string? cookie;

    public NeteaseAccount(NeteaseWeb web, string sessionPath, string loaderDirectory, Action<string> warn)
    {
        this.web = web;
        this.sessionPath = sessionPath;
        this.warn = warn;
        browser = new NeteaseBrowserLogin(loaderDirectory, Path.Combine(Path.GetDirectoryName(sessionPath)!, "WebSignIn"));
        cookie = LoadCookie();
    }

    public bool HasSession => cookie is not null;
    public bool PreferWebsite { get; set; }
    public NeteaseProfile? Profile { get; private set; }

    public string RequireCookie() => cookie ?? throw new NeteaseException("online.login");

    public Task<NeteaseProfile> CheckAsync(CancellationToken token) => GetProfileAsync(RequireCookie(), token);

    public void SetProfile(NeteaseProfile profile) => Profile = profile;

    public Task<NeteaseLogin> SignInOnWebsiteAsync(string title, CancellationToken token) =>
        browser.OpenAsync(title, VerifyWebsiteSessionAsync, token);

    private async Task<NeteaseLogin?> VerifyWebsiteSessionAsync(string session, CancellationToken token)
    {
        try
        {
            NeteaseProfile profile = await GetProfileAsync(session, token).ConfigureAwait(false);
            return new NeteaseLogin(profile, session);
        }
        catch (NeteaseException error) when (error.MessageKey == "online.login" || error.CanRetry)
        {
            return null;
        }
    }

    public async Task<NeteaseLogin> SignInAsync(Action<LoginPrompt> report, CancellationToken token)
    {
        string stage = "account.generate-failed";
        try
        {
            NeteaseResponse generated = await web.PostWebAsync("/weapi/login/qrcode/unikey", null, token,
                new() { ["type"] = 1 }).ConfigureAwait(false);
            string key = NeteaseJson.Text(generated.RequireSuccess(), "unikey");
            if (key.Length is < 1 or > 128 || key.Any(c => c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_')))
                throw new NeteaseException("online.response");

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
                    result = await web.PostWebAsync("/weapi/login/qrcode/client/login", null, token,
                        new() { ["key"] = key, ["type"] = 1 }).ConfigureAwait(false);
                    code = NeteaseJson.Number(result.Body, "code");
                    if (code is < 800 or > 803)
                        throw NeteaseWeb.Error(code);
                    failures = 0;
                }
                catch (NeteaseException error) when (error.CanRetry && ++failures < 3)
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
                    string session = result.SessionCookie ?? throw new NeteaseException("account.session-missing", code);
                    NeteaseProfile profile;
                    try
                    {
                        profile = await GetProfileAsync(session, token).ConfigureAwait(false);
                    }
                    catch (NeteaseException error) when (error.CanRetry)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                        profile = await GetProfileAsync(session, token).ConfigureAwait(false);
                    }
                    return new NeteaseLogin(profile, session);
                }
                report(new LoginPrompt(code == 802 ? "account.scanned" : "account.waiting", address));
            }
        }
        catch (NeteaseException error)
        {
            warn($"NetEase {stage} ({error.MessageKey}, code {error.Code?.ToString() ?? "none"}).");
            if (error.MessageKey is "online.login" or "online.response" or "online.request-error")
                throw new NeteaseException(stage, error.Code);
            throw;
        }

        throw new NeteaseException("account.expired");
    }

    public bool Accept(NeteaseLogin login)
    {
        cookie = login.Cookie;
        Profile = login.Profile;
        byte[] bytes = Encoding.UTF8.GetBytes(login.Cookie);
        try
        {
            byte[] encrypted = ProtectedData.Protect(bytes, Purpose, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(sessionPath)!);
            string staging = sessionPath + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(staging, encrypted);
                File.Move(staging, sessionPath, overwrite: true);
            }
            finally
            {
                File.Delete(staging);
            }
            return true;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not save NetEase sign-in ({error.GetType().Name}).");
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public bool SignOut()
    {
        try
        {
            File.Delete(sessionPath);
        }
        catch (DirectoryNotFoundException)
        {
            // This account was never saved to disk.
        }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not clear NetEase sign-in ({error.GetType().Name}).");
            return false;
        }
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

    private string? LoadCookie()
    {
        try
        {
            var file = new FileInfo(sessionPath);
            if (!file.Exists || file.Length > 32_768)
                return null;
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(sessionPath), Purpose, DataProtectionScope.CurrentUser);
            try
            {
                return SelectCookie(Encoding.UTF8.GetString(bytes).Split(';'));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not restore NetEase sign-in ({error.GetType().Name}).");
            return null;
        }
    }

    private async Task<NeteaseProfile> GetProfileAsync(string session, CancellationToken token)
    {
        NeteaseResponse response = await web.PostWebAsync("/weapi/w/nuser/account/get", session, token, new()).ConfigureAwait(false);
        JsonElement root = response.RequireSuccess();
        JsonElement profile = NeteaseJson.Field(root, "profile");
        long id = NeteaseJson.Number(profile, "userId");
        if (id <= 0)
            id = NeteaseJson.Number(NeteaseJson.Field(root, "account"), "id");
        if (id <= 0)
            throw new NeteaseException("online.login");
        return new NeteaseProfile(id, NeteaseJson.Text(profile, "nickname"));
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

    private static bool IsStorageError(Exception error) => error is IOException or UnauthorizedAccessException or CryptographicException;
}

internal sealed record NeteaseProfile(long Id, string Nickname);
internal sealed record LoginPrompt(string MessageKey, string? QrAddress = null);

internal sealed class NeteaseLogin
{
    public NeteaseLogin(NeteaseProfile profile, string cookie)
    {
        Profile = profile;
        Cookie = cookie;
    }

    public NeteaseProfile Profile { get; }
    public string Cookie { get; }
}

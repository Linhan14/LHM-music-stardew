using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Net.Codecrete.QrCodeGenerator;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly NeteaseAccount account;
    private bool accountOpen;
    private AccountRequest? accountRequest;
    private string? accountError;
    private string? sessionNotice;
    private Rectangle accountToggle;
    private Rectangle accountTitle;
    private Rectangle accountHint;
    private Rectangle accountQr;
    private Rectangle accountStatus;
    private Rectangle accountAction;
    private Rectangle websiteAction;
    private Texture2D? qrTexture;
    private string? qrAddress;

    private void ToggleAccountPanel()
    {
        if (accountOpen)
            CloseAccountPanel();
        else
            OpenAccountPanel();
    }

    private void OpenAccountPanel()
    {
        ReleaseSearchFocus();
        dragPosition = null;
        glowOpen = false;
        accountOpen = true;
        accountError = null;
        if (account.Profile is null && (account.HasSession || !account.PreferWebsite))
            StartAccountRequest(account.HasSession ? AccountMethod.Restore : AccountMethod.Qr);
    }

    private void CloseAccountPanel()
    {
        accountOpen = false;
        CancelAccountRequest();
        ReleaseQr();
    }

    private bool WebsitePending => accountRequest?.Method == AccountMethod.Website;
    private bool ShowWebsiteAction => account.Profile is null && !account.PreferWebsite && !WebsitePending &&
        accountRequest?.Method != AccountMethod.Restore;
    private bool CanUseAccountAction => WebsitePending || accountRequest is null || accountRequest.Prompt.QrAddress is not null;

    private void ClickAccount(int x, int y)
    {
        LayoutAccountActions();
        if (accountAction.Contains(x, y))
            UseAccountAction();
        else if (ShowWebsiteAction && websiteAction.Contains(x, y))
            StartWebsiteRequest();
    }

    private void UseAccountAction()
    {
        if (!CanUseAccountAction)
            return;

        if (WebsitePending)
        {
            CancelAccountRequest();
            accountError = "account.web-cancelled";
            return;
        }

        if (account.Profile is not null)
        {
            if (!account.SignOut())
            {
                accountError = "account.clear-failed";
                return;
            }
            ClearAccountLibrary();
            accountError = null;
            if (account.PreferWebsite)
                return;
        }

        if (account.PreferWebsite)
            StartWebsiteRequest();
        else
            StartAccountRequest(account.HasSession ? AccountMethod.Restore : AccountMethod.Qr);
    }

    private void StartWebsiteRequest()
    {
        account.PreferWebsite = true;
        StartAccountRequest(AccountMethod.Website);
    }

    private void StartAccountRequest(AccountMethod method)
    {
        CancelAccountRequest();
        ReleaseQr();
        accountError = null;
        var lookup = new AccountRequest(method);
        accountRequest = lookup;
        lookup.Task = ReadAccountAsync(lookup, lookup.Cancellation.Token);
    }

    private async Task<AccountResult> ReadAccountAsync(AccountRequest lookup, CancellationToken token)
    {
        try
        {
            if (lookup.Method == AccountMethod.Restore)
                return new AccountResult(await account.CheckAsync(token).ConfigureAwait(false));

            NeteaseLogin login = lookup.Method == AccountMethod.Website
                ? await account.SignInOnWebsiteAsync(T("account.web-window-title"), token).ConfigureAwait(false)
                : await account.SignInAsync(prompt => lookup.Prompt = prompt, token).ConfigureAwait(false);
            return new AccountResult(login.Profile, login);
        }
        catch (NeteaseException error) { return new AccountResult(null, Error: error.MessageKey); }
        catch (OperationCanceledException) { return new AccountResult(null); }
        catch (Exception error)
        {
            warn($"Could not sign in to NetEase ({error.GetType().Name}, HRESULT 0x{error.HResult:X8}).");
            return new AccountResult(null, Error: lookup.Method == AccountMethod.Website ? "account.web-failed" : "online.request-error");
        }
    }

    private void UpdateAccount()
    {
        if (accountRequest is not { Task.IsCompletedSuccessfully: true } lookup)
            return;

        AccountResult result = lookup.Task!.Result;
        CancelAccountRequest();
        ReleaseQr();
        if (result.Error == "account.security-check")
            account.PreferWebsite = true;
        if (lookup.Method == AccountMethod.Restore && result.Error is "online.login" or "account.security-check")
        {
            RequireNewSignIn();
            return;
        }
        if (result.Profile is not { } profile)
        {
            accountError = result.Error ?? "online.request-error";
            return;
        }

        if (result.Login is { } login)
            sessionNotice = account.Accept(login) ? null : "account.save-failed";
        else
            account.SetProfile(profile);
        CloseAccountPanel();
        ShowAccountPlaylists();
    }

    private void RequireNewSignIn()
    {
        account.Expire();
        ClearAccountLibrary();
        OpenAccountPanel();
        sessionNotice = "online.login";
    }

    private void ClearAccountLibrary()
    {
        playback.Stop();
        queueOpen = false;
        CancelRequest();
        searchResult = null;
        importedPlaylists = null;
        openedPlaylist = null;
        sessionNotice = null;
        searchBox.Text = string.Empty;
        view = LibraryView.Search;
        SetEntries(Array.Empty<LibraryEntry>(), null);
        Layout();
    }

    private void CancelAccountRequest()
    {
        if (accountRequest is not { } lookup)
            return;
        accountRequest = null;
        lookup.Cancellation.Cancel();
        lookup.Cancellation.Dispose();
    }

    private void LayoutAccount(int x, int y, int innerWidth)
    {
        accountTitle = new Rectangle(x, y + 70, innerWidth, 34);
        accountHint = new Rectangle(x, accountTitle.Bottom + 2, innerWidth, 26);
        int qrSize = Math.Clamp(height - 270, 132, 232);
        qrSize = Math.Min(qrSize, Math.Max(1, innerWidth));
        int center = x + innerWidth / 2;
        accountQr = new Rectangle(center - qrSize / 2, accountHint.Bottom + 8, qrSize, qrSize);
        LayoutAccountActions();
    }

    private void LayoutAccountActions()
    {
        int statusTop = accountRequest?.Prompt.QrAddress is not null ? accountQr.Bottom + 8 : accountHint.Bottom + 16;
        accountStatus = new Rectangle(accountHint.X, statusTop, accountHint.Width, 30);
        int actionWidth = Math.Min(188, ShowWebsiteAction ? (accountHint.Width - 8) / 2 : accountHint.Width);
        int left = accountHint.Center.X - (ShowWebsiteAction ? actionWidth + 4 : actionWidth / 2);
        accountAction = new Rectangle(left, accountStatus.Bottom + 6, actionWidth, 44);
        websiteAction = new Rectangle(accountAction.Right + 8, accountAction.Top, actionWidth, 44);
    }

    private void DrawAccount(SpriteBatch b)
    {
        LayoutAccountActions();
        Fill(b, new Rectangle(accountTitle.X, accountTitle.Top - 7, accountTitle.Width, 1), Line);
        DrawLabel(b, T("account.title"), accountTitle, Ink, 1.10f, centered: true);
        if (account.Profile is { } profile)
        {
            string label = profile.Nickname.Length == 0 ? T("account.signed-in") :
                translations.Get("account.signed-in-as", new { name = profile.Nickname }).ToString();
            DrawLabel(b, label, accountHint, Ink, centered: true);
            DrawLabel(b, T(accountError ?? sessionNotice ?? "account.saved"), accountStatus,
                accountError is null ? MutedInk : AccentHover, 0.93f, centered: true);
            DrawButton(b, accountAction, T("account.sign-out"), true);
            return;
        }

        LoginPrompt prompt = accountRequest?.Prompt ?? new LoginPrompt(account.PreferWebsite ? "account.web-ready" : "account.generating");
        DrawLabel(b, T(account.PreferWebsite ? "account.web-instructions" : "account.instructions"), accountHint, MutedInk, 0.93f, centered: true);
        DrawQr(b, prompt.QrAddress);
        DrawLabel(b, T(accountError ?? (prompt.MessageKey == "account.generating" ? sessionNotice : null) ?? prompt.MessageKey),
            accountStatus, accountError is null ? MutedInk : AccentHover, 0.93f, centered: true);
        string action = WebsitePending ? "account.web-cancel" : account.PreferWebsite ? "account.web-open" :
            prompt.QrAddress is null ? "account.retry" : "account.refresh";
        DrawButton(b, accountAction, T(action), CanUseAccountAction, primary: account.PreferWebsite && !WebsitePending);
        if (ShowWebsiteAction)
            DrawButton(b, websiteAction, T("account.web-alternative"), true);
    }

    private void DrawQr(SpriteBatch b, string? address)
    {
        if (address != qrAddress)
        {
            ReleaseQr();
            if (address is not null)
            {
                QrCode qr = QrCode.EncodeText(address, QrCode.Ecc.Medium);
                const int quietZone = 4;
                int size = qr.Size + 2 * quietZone;
                var pixels = new Color[size * size];
                Array.Fill(pixels, Color.White);
                for (int y = 0; y < qr.Size; y++)
                {
                    for (int x = 0; x < qr.Size; x++)
                    {
                        if (qr.GetModule(x, y))
                            pixels[(y + quietZone) * size + x + quietZone] = Color.Black;
                    }
                }
                qrTexture = new Texture2D(b.GraphicsDevice, size, size);
                qrTexture.SetData(pixels);
                qrAddress = address;
            }
        }

        if (qrTexture is not { } texture)
            return;
        FillRounded(b, accountQr, Color.White, 8);
        int dimension = Math.Max(1, (accountQr.Width - 8) / texture.Width) * texture.Width;
        var area = new Rectangle(accountQr.Center.X - dimension / 2, accountQr.Center.Y - dimension / 2, dimension, dimension);
        b.Draw(texture, area, Color.White);
    }

    private void ReleaseQr()
    {
        qrTexture?.Dispose();
        qrTexture = null;
        qrAddress = null;
    }

    private sealed class AccountRequest
    {
        private volatile LoginPrompt prompt;

        public AccountRequest(AccountMethod method)
        {
            Method = method;
            prompt = new LoginPrompt(method switch
            {
                AccountMethod.Restore => "account.checking",
                AccountMethod.Website => "account.web-waiting",
                _ => "account.generating"
            });
        }

        public AccountMethod Method { get; }
        public CancellationTokenSource Cancellation { get; } = new();
        public Task<AccountResult>? Task { get; set; }
        public LoginPrompt Prompt { get => prompt; set => prompt = value; }
    }

    private enum AccountMethod { Restore, Qr, Website }

    private sealed record AccountResult(NeteaseProfile? Profile, NeteaseLogin? Login = null, string? Error = null);
}

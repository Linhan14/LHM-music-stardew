using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Net.Codecrete.QrCodeGenerator;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private bool accountOpen;
    private AccountRequest? accountRequest;
    private string? accountError;
    private string? sessionNotice;
    private Rectangle signInBrand;
    private Rectangle signInSwitch;
    private Rectangle accountTitle;
    private Rectangle accountHint;
    private Rectangle accountQr;
    private Rectangle accountStatus;
    private Rectangle accountAction;
    private Rectangle websiteAction;
    private Texture2D? qrTexture;
    private string? qrAddress;
    private byte[]? qrImage;
    private NeteaseAccount? ActiveNetEase => account as NeteaseAccount;
    private bool PreferWebsite => ActiveNetEase?.PreferWebsite == true;

    private void ToggleAccountPanel()
    {
        if (accountOpen)
            CloseAccountPanel();
        else
            OpenAccountPanel();
    }

    private void OpenAccountPanel()
    {
        if (config.Provider == MusicProvider.None)
        {
            OpenProviderPicker();
            return;
        }

        ReleaseSearchFocus();
        dragPosition = null;
        queueOpen = false;
        EndParticlePreview();
        accountOpen = true;
        accountError = null;
        if (account.Profile is null && (account.HasSession || !PreferWebsite))
            StartAccountRequest(account.HasSession ? AccountMethod.Restore : AccountMethod.Qr);
        Layout();
    }

    private void CloseAccountPanel()
    {
        accountOpen = false;
        CancelAccountRequest();
        ReleaseQr();
    }

    private bool WebsitePending => accountRequest?.Method == AccountMethod.Website;
    private bool ShowWebsiteAction => ActiveNetEase is not null && account.Profile is null && !PreferWebsite && !WebsitePending &&
        accountRequest?.Method != AccountMethod.Restore;
    private bool CanUseAccountAction => WebsitePending || accountRequest is null || accountRequest.Prompt.HasQr;

    private void ClickAccount(int x, int y)
    {
        if (!SignedIn)
        {
            LayoutSignInActions(accountRequest?.Prompt.HasQr == true);
            if (signInSwitch.Contains(x, y))
            {
                OpenProviderPicker();
                return;
            }
        }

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
            Layout();
            if (PreferWebsite)
                return;
        }

        if (PreferWebsite)
            StartWebsiteRequest();
        else
            StartAccountRequest(account.HasSession ? AccountMethod.Restore : AccountMethod.Qr);
    }

    private void StartWebsiteRequest()
    {
        if (ActiveNetEase is not { } netease)
            return;
        netease.PreferWebsite = true;
        StartAccountRequest(AccountMethod.Website);
    }

    private void StartAccountRequest(AccountMethod method)
    {
        CancelAccountRequest();
        ReleaseQr();
        accountError = null;
        var lookup = new AccountRequest(method);
        accountRequest = lookup;
        lookup.Task = ReadAccountAsync(lookup, account, lookup.Cancellation.Token);
    }

    private async Task<AccountResult> ReadAccountAsync(AccountRequest lookup, IMusicAccount source, CancellationToken token)
    {
        try
        {
            if (lookup.Method == AccountMethod.Restore)
                return new AccountResult(await source.CheckAsync(token).ConfigureAwait(false));

            MusicLogin login = lookup.Method == AccountMethod.Website && source is NeteaseAccount netease
                ? await netease.SignInOnWebsiteAsync(T("account.web-window-title"), token).ConfigureAwait(false)
                : await source.SignInAsync(prompt => lookup.Prompt = prompt, token).ConfigureAwait(false);
            return new AccountResult(login.Profile, login);
        }
        catch (MusicServiceException error) { return new AccountResult(null, Error: error.MessageKey); }
        catch (OperationCanceledException) { return new AccountResult(null); }
        catch (Exception error)
        {
            warn($"Could not sign in to the music service ({error.GetType().Name}, HRESULT 0x{error.HResult:X8}).");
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
        if (result.Error == "account.security-check" && ActiveNetEase is { } netease)
            netease.PreferWebsite = true;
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
        SelectPage(PlayerPage.Home);
        Layout();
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
        playback.SelectCatalog(catalog);
        queueOpen = false;
        CancelRequest();
        searchResult = null;
        importedPlaylists = null;
        openedPlaylist = null;
        sessionNotice = null;
        searchBox.Text = string.Empty;
        page = browsePage = PlayerPage.Home;
        view = LibraryView.Search;
        EndParticlePreview();
        SetEntries(Array.Empty<LibraryEntry>(), null);
    }

    private void CancelAccountRequest()
    {
        if (accountRequest is not { } lookup)
            return;
        accountRequest = null;
        lookup.Cancellation.Cancel();
        lookup.Cancellation.Dispose();
    }

    private void LayoutAccount()
    {
        if (SignedIn)
        {
            accountTitle = pageTitle;
            accountHint = new Rectangle(pageBody.X, pageBody.Y, pageBody.Width, 34);
            accountStatus = new Rectangle(pageBody.X, accountHint.Bottom + 3, pageBody.Width, 28);
            accountAction = new Rectangle(pageBody.X, accountStatus.Bottom + 14, Math.Min(170, pageBody.Width), 40);
            return;
        }

        int inset = panel.Width >= 580 ? 24 : 12;
        int switchWidth = Math.Min(128, panel.Width / 3);
        signInSwitch = new Rectangle(close.X - switchWidth - 6, close.Y, switchWidth, close.Height);
        signInBrand = new Rectangle(panel.X + inset, close.Y, signInSwitch.X - panel.X - inset - 6, close.Height);
        int contentWidth = panel.Width - inset * 2;
        accountTitle = new Rectangle(panel.X + inset, panel.Y + 54, contentWidth, 36);
        accountHint = new Rectangle(accountTitle.X, accountTitle.Bottom + 2, contentWidth, 26);
        int qrSize = Math.Min(Math.Clamp(panel.Height - 216, 42, 236), Math.Max(1, contentWidth));
        accountQr = new Rectangle(panel.Center.X - qrSize / 2, accountHint.Bottom + 6, qrSize, qrSize);
        LayoutSignInActions(accountRequest?.Prompt.HasQr == true);
    }

    private void LayoutSignInActions(bool hasQr)
    {
        int statusTop = hasQr ? accountQr.Bottom + 6 : accountHint.Bottom + 16;
        accountStatus = new Rectangle(accountHint.X, statusTop, accountHint.Width, 30);
        int actionWidth = Math.Min(188, ShowWebsiteAction ? (accountHint.Width - 8) / 2 : accountHint.Width);
        int left = accountHint.Center.X - (ShowWebsiteAction ? actionWidth + 4 : actionWidth / 2);
        accountAction = new Rectangle(left, accountStatus.Bottom + 6, actionWidth, 40);
        websiteAction = new Rectangle(accountAction.Right + 8, accountAction.Top, actionWidth, 40);
    }

    private void DrawAccount(SpriteBatch b)
    {
        bool signedIn = SignedIn;
        DrawLabel(b, T(config.Provider == MusicProvider.QqMusic ? "qq.title" : "account.title"),
            accountTitle, Ink, 1.18f, centered: !signedIn);
        if (signedIn && account.Profile is { } profile)
        {
            string label = profile.Nickname.Length == 0 ? T("account.signed-in") :
                translations.Get("account.signed-in-as", new { name = profile.Nickname }).ToString();
            DrawLabel(b, label, accountHint, Ink);
            DrawLabel(b, T(accountError ?? sessionNotice ?? "account.saved"), accountStatus,
                accountError is null ? MutedInk : ErrorInk, 0.93f);
            DrawButton(b, accountAction, T("account.sign-out"), true);
            return;
        }

        LoginPrompt prompt = accountRequest?.Prompt ?? new LoginPrompt(PreferWebsite ? "account.web-ready" : "account.generating");
        LayoutSignInActions(prompt.HasQr);
        DrawBrand(b, signInBrand, T(ProviderLabel(config.Provider)), ProviderIcon(config.Provider));
        DrawButton(b, signInSwitch, T("provider.switch"), true);
        string instructions = config.Provider == MusicProvider.QqMusic ? "qq.instructions" :
            PreferWebsite ? "account.web-instructions" : "account.instructions";
        DrawLabel(b, T(instructions), accountHint, MutedInk, 0.93f, centered: true);
        DrawQr(b, prompt);
        DrawLabel(b, T(accountError ?? (prompt.MessageKey == "account.generating" ? sessionNotice : null) ?? prompt.MessageKey),
            accountStatus, accountError is null ? MutedInk : ErrorInk, 0.93f, centered: true);
        string action = WebsitePending ? "account.web-cancel" : PreferWebsite ? "account.web-open" :
            prompt.HasQr ? "account.refresh" : "account.retry";
        DrawButton(b, accountAction, T(action), CanUseAccountAction, primary: PreferWebsite && !WebsitePending);
        if (ShowWebsiteAction)
            DrawButton(b, websiteAction, T("account.web-alternative"), true);
    }

    private void DrawQr(SpriteBatch b, LoginPrompt prompt)
    {
        string? address = prompt.QrAddress;
        if (address != qrAddress || !ReferenceEquals(prompt.QrImage, qrImage))
        {
            ReleaseQr();
            if (prompt.QrImage is { } bytes)
            {
                try
                {
                    using var image = new MemoryStream(bytes, writable: false);
                    qrTexture = Texture2D.FromStream(b.GraphicsDevice, image);
                    qrImage = bytes;
                }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException)
                {
                    warn($"Could not render QQ Music QR ({error.GetType().Name}).");
                    CancelAccountRequest();
                    accountError = "qq.qr-error";
                }
            }
            else if (address is not null)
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
        int available = Math.Max(1, accountQr.Width - 8);
        int dimension = texture.Width > available ? available : available / texture.Width * texture.Width;
        var area = new Rectangle(accountQr.Center.X - dimension / 2, accountQr.Center.Y - dimension / 2, dimension, dimension);
        b.Draw(texture, area, Color.White);
    }

    private void ReleaseQr()
    {
        qrTexture?.Dispose();
        qrTexture = null;
        qrAddress = null;
        qrImage = null;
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

    private sealed record AccountResult(MusicProfile? Profile, MusicLogin? Login = null, string? Error = null);
}

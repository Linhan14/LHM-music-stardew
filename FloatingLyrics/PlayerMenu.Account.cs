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
    private Rectangle signInSwitch;
    private Rectangle accountTitle;
    private Rectangle accountHint;
    private Rectangle accountQr;
    private Rectangle accountStatus;
    private Rectangle accountAction;
    private Rectangle alternateAction;
    private Texture2D? qrTexture;
    private string? qrAddress;
    private byte[]? qrImage;
    private bool IsKuGou => config.Provider is MusicProvider.KuGouLite or MusicProvider.KuGouMusic;

    private void ToggleAccountPanel()
    {
        if (accountOpen)
            CloseAccountPanel();
        else
            OpenAccountPanel();
    }

    private void OpenAccountPanel(bool fromMaple = false)
    {
        if (config.Provider == MusicProvider.None)
        {
            OpenProviderPicker();
            return;
        }

        ReleaseSearchFocus();
        dragPosition = null;
        queueOpen = false;
        CloseSettings();
        // If restoring a saved session falls back to QR, keep the current flight.
        if (!ShowingScan)
            scanTime = fromMaple ? 0 : ScanSeconds;
        accountOpen = true;
        accountError = null;
        if (IsLocal)
        {
            localFromPlayer = !fromMaple && LocalLibrary.HasPlaylists;
            localFocus = 0;
        }
        else if (account.Profile is null)
            StartAccountRequest(account.HasSession ? AccountMethod.Restore : AccountMethod.Qr);
        Layout();
    }

    private void CloseAccountPanel()
    {
        accountOpen = false;
        CancelLocalImport();
        CancelAccountRequest();
        ReleaseQr();
    }

    private bool WebsitePending => accountRequest?.Method == AccountMethod.Website;
    private bool ShowAlternateAction => IsLocal || !SignedIn && !WebsitePending && accountRequest?.Method != AccountMethod.Restore &&
        (config.Provider == MusicProvider.NetEase || (IsKuGou && account.HasSession && accountError is not null));
    private bool CanUseAccountAction => IsLocal ? localImport is null : WebsitePending || accountRequest is null || accountRequest.Prompt.HasQr;

    private void ClickAccount(int x, int y)
    {
        if (!ShowSidebar)
        {
            LayoutScanActions();
            if (signInSwitch.Contains(x, y))
            {
                if (IsLocal)
                    BackFromLocal();
                else
                    OpenProviderPicker();
                return;
            }
        }

        if (IsLocal)
        {
            if (accountAction.Contains(x, y))
                PickLocalFiles(folder: true);
            else if (alternateAction.Contains(x, y))
                PickLocalFiles(folder: false);
            else if (CanContinueLocal && LocalContinue.Contains(x, y))
                FinishLocalImport();
            return;
        }
        if (accountAction.Contains(x, y))
            UseAccountAction();
        else if (ShowAlternateAction && alternateAction.Contains(x, y))
            StartAccountRequest(IsKuGou ? AccountMethod.Qr : AccountMethod.Website);
    }

    private void UseAccountAction()
    {
        if (IsLocal || !CanUseAccountAction)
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
            scanTime = ScanSeconds;
            Layout();
        }

        // NetEase can ask for verification while restoring a saved login. The retry action starts a fresh scan.
        StartAccountRequest(config.Provider != MusicProvider.NetEase && account.HasSession && accountRequest is null
            ? AccountMethod.Restore : AccountMethod.Qr);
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
        if (IsLocal)
        {
            UpdateLocalImport();
            return;
        }
        if (accountRequest is not { Task.IsCompletedSuccessfully: true } lookup)
            return;

        AccountResult result = lookup.Task!.Result;
        CancelAccountRequest();
        ReleaseQr();
        if (lookup.Method == AccountMethod.Restore && result.Error == "online.login")
        {
            RequireNewSignIn();
            return;
        }
        if (result.Profile is not { } profile)
        {
            accountError = result.Error ?? "online.request-error";
            return;
        }

        // Only an explicit scan hands its wooden frame to the player. Restoring
        // a saved account, or completing a login in Settings, stays immediate.
        bool fromScan = ShowingScan && lookup.Method == AccountMethod.Qr && maple is not null && !artUnavailable;
        if (result.Login is { } login)
            sessionNotice = account.Accept(login) ? null : "account.save-failed";
        else
            account.SetProfile(profile);
        EnterPlayer(fromScan);
    }

    private void EnterPlayer(bool fromScan)
    {
        if (page == PlayerPage.Settings)
        {
            browsePage = PlayerPage.Home;
            CloseAccountPanel();
        }
        else
            SelectPage(PlayerPage.Home);
        Layout();
        if (fromScan && gardenMode)
        {
            hover = new Point(-1, -1);
            gardenEntryTime = 0;
        }
        else
            ReleaseProviderScene();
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
        playback.SelectCatalog(ActiveService.Catalog);
        ResetLibrary();
    }

    private void ResetLibrary()
    {
        queueOpen = false;
        CancelRequest();
        searchResult = null;
        importedPlaylists = null;
        openedPlaylist = null;
        accountError = null;
        sessionNotice = null;
        searchBox.Text = string.Empty;
        CloseSettings();
        page = PlayerPage.Home;
        view = LibraryView.Search;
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
        if (!ShowSidebar)
            return;
        accountTitle = pageTitle;
        bool compact = pageBody.Height < 120;
        accountHint = new Rectangle(pageBody.X, pageBody.Y, pageBody.Width, compact ? 23 : 34);
        accountStatus = new Rectangle(pageBody.X, accountHint.Bottom + 3, pageBody.Width, compact ? 22 : 28);
        accountAction = new Rectangle(pageBody.X, accountStatus.Bottom + (compact ? 4 : 14), Math.Min(170, pageBody.Width), compact ? 30 : 40);
    }

    private void DrawAccount(SpriteBatch b)
    {
        if (account.Profile is not { } profile)
            return;
        string title = config.Provider switch
        {
            MusicProvider.QqMusic => "qq.title",
            MusicProvider.KuGouLite => "kugou.title",
            MusicProvider.KuGouMusic => "kugou-music.title",
            _ => "account.title"
        };
        DrawLabel(b, T(title), accountTitle, Ink, 1.18f);
        string label = profile.Nickname.Length == 0 ? T("account.signed-in") :
            translations.Get("account.signed-in-as", new { name = profile.Nickname }).ToString();
        DrawLabel(b, label, accountHint, Ink, shrinkToFit: true);
        DrawLabel(b, T(accountError ?? sessionNotice ?? "account.saved"), accountStatus,
            accountError is null ? MutedInk : ErrorInk, 0.93f, shrinkToFit: true);
        DrawButton(b, accountAction, T("account.sign-out"), true);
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
                }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException)
                {
                    warn($"Could not render {config.Provider} QR ({error.GetType().Name}).");
                    if (address is null)
                    {
                        CancelAccountRequest();
                        accountError = IsKuGou ? "kugou.qr-error" : "qq.qr-error";
                        return;
                    }
                }
            }
            if (qrTexture is null && address is not null)
            {
                QrCode qr = QrCode.EncodeText(address, QrCode.Ecc.Medium);
                const int quietZone = 4;
                // The generated image already includes its own white border.
                int modules = qr.Size + 2 * quietZone;
                int scale = Math.Max(1, accountQr.Width / modules);
                int size = modules * scale;
                var pixels = new Color[size * size];
                Array.Fill(pixels, Color.White);
                for (int y = 0; y < qr.Size; y++)
                {
                    for (int x = 0; x < qr.Size; x++)
                    {
                        if (!qr.GetModule(x, y))
                            continue;
                        int start = ((y + quietZone) * size + x + quietZone) * scale;
                        for (int row = 0; row < scale; row++)
                            Array.Fill(pixels, Color.Black, start + row * size, scale);
                    }
                }
                qrTexture = new Texture2D(b.GraphicsDevice, size, size);
                qrTexture.SetData(pixels);
            }
            qrAddress = address;
            qrImage = prompt.QrImage;
        }

        if (qrTexture is not { } texture)
            return;
        FillRounded(b, accountQr, Color.White, 8);
        int available = Math.Max(1, accountQr.Width - (qrImage is null ? 0 : 8));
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

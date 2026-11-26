using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu : IClickableMenu
{
    private const int RowHeight = 48;
    private const long SkipMs = 5_000;
    private static readonly Color Ink = new(39, 30, 37);
    private static readonly Color MutedInk = new(101, 81, 91);
    private static readonly Color Accent = new(193, 38, 62);
    private static readonly Color AccentHover = new(165, 25, 50);
    private static readonly Color Surface = new(255, 252, 253);
    private static readonly Color TrackBackground = new(246, 239, 242);
    private static readonly Color Line = new(232, 220, 226);
    private static readonly Color PlayingBackground = new(253, 227, 233);
    private static readonly Color HoverBackground = new(250, 236, 241);

    private readonly NeteasePlayback playback;
    private readonly GameText text;
    private readonly ITranslationHelper translations;
    private readonly NeteaseCatalog catalog;
    private readonly ModConfig config;
    private readonly Action<int> saveGlow;
    private readonly Action<string> warn;
    private readonly TextBox searchBox;
    private readonly Rectangle[] glowChoices = new Rectangle[ModConfig.MaxGlow + 1];

    private LibraryView view;
    private LibraryEntry[] entries = Array.Empty<LibraryEntry>();
    private LibraryResult? searchResult;
    private LibraryEntry[]? importedPlaylists;
    private NeteasePlaylist? openedPlaylist;
    private string? notice;
    private Task<LibraryResult>? request;
    private CancellationTokenSource? requestCancellation;
    private Point hover = new(-1, -1);
    private int firstRow;
    private int selectedRow = -1;
    private int visibleRows;
    private double? dragPosition;
    private bool hasPlayableTracks;
    private bool glowOpen;
    private LyricInk? glowPreview;

    private Rectangle title;
    private Rectangle close;
    private Rectangle navRule;
    private Rectangle glowToggle;
    private Rectangle glowPanel;
    private Rectangle glowExample;
    private Rectangle glowDone;
    private Rectangle searchTab;
    private Rectangle playlistTab;
    private Rectangle refresh;
    private Rectangle libraryHeading;
    private Rectangle libraryAction;
    private Rectangle playAll;
    private Rectangle libraryStatus;
    private Rectangle list;
    private Rectangle previousPage;
    private Rectangle nextPage;

    public PlayerMenu(NeteasePlayback playback, GameText text, ITranslationHelper translations, NeteaseCatalog catalog,
        NeteaseAccount account, ModConfig config, Action<int> saveGlow, Action<string> warn)
    {
        this.playback = playback;
        this.text = text;
        this.translations = translations;
        this.catalog = catalog;
        this.account = account;
        this.config = config;
        this.saveGlow = saveGlow;
        this.warn = warn;

        searchBox = new TextBox(Game1.content.Load<Texture2D>("LooseSprites/textBox"), null, Game1.smallFont, Ink)
            { textLimit = 96, limitWidth = false };
        searchBox.OnEnterPressed += _ => Search();
        Layout();
        if (account.Profile is null)
            OpenAccountPanel();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Layout();

    public override void performHoverAction(int x, int y) => hover = new Point(x, y);

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (close.Contains(x, y))
        {
            exitThisMenu(playSound);
            return;
        }
        if (glowToggle.Contains(x, y))
        {
            ToggleGlow();
            return;
        }
        if (glowOpen)
        {
            if (glowDone.Contains(x, y) || !glowPanel.Contains(x, y))
                glowOpen = false;
            for (int i = 0; i < glowChoices.Length; i++)
            {
                if (glowChoices[i].Contains(x, y))
                {
                    saveGlow(i);
                    break;
                }
            }
            return;
        }
        if (accountToggle.Contains(x, y))
        {
            ToggleAccountPanel();
            return;
        }
        if (accountOpen)
        {
            ClickAccount(x, y);
            return;
        }
        if (account.Profile is null)
        {
            OpenAccountPanel();
            return;
        }
        if (!queueOpen && view == LibraryView.Search && libraryHeading.Contains(x, y))
        {
            searchBox.SelectMe();
            return;
        }

        ReleaseSearchFocus();
        if (ClickPlayback(x, y))
            return;
        if (searchTab.Contains(x, y))
        {
            queueOpen = false;
            ShowSearch();
        }
        else if (playlistTab.Contains(x, y))
        {
            queueOpen = false;
            ShowAccountPlaylists();
        }
        else if (queueOpen)
            ClickQueue(x, y);
        else if (view != LibraryView.Search && refresh.Contains(x, y))
            RefreshLibrary();
        else if (view == LibraryView.PlaylistTracks && playAll.Contains(x, y))
            PlayAll();
        else if (libraryAction.Contains(x, y))
            UseLibraryAction();
        else if (entries.Length > visibleRows && previousPage.Contains(x, y))
            Scroll(-visibleRows);
        else if (entries.Length > visibleRows && nextPage.Contains(x, y))
            Scroll(visibleRows);
        else if (list.Contains(x, y))
        {
            int index = firstRow + (y - list.Y) / RowHeight;
            if (index < entries.Length && GetRow(index - firstRow).Contains(x, y))
            {
                selectedRow = index;
                UseSelected();
            }
        }
    }

    public override void leftClickHeld(int x, int y)
    {
        if (dragPosition.HasValue)
            dragPosition = FractionAt(x);
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (!dragPosition.HasValue)
            return;

        dragPosition = null;
        playback.Seek((long)(FractionAt(x) * playback.DurationMs));
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (!glowOpen && !accountOpen)
        {
            int amount = direction > 0 ? -1 : 1;
            if (queueOpen)
                ScrollQueue(amount);
            else
                Scroll(amount);
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (glowOpen)
        {
            switch (key)
            {
                case Keys.Escape or Keys.Enter or Keys.G: glowOpen = false; break;
                case Keys.Left: saveGlow(Math.Max(0, config.LyricGlow - 1)); break;
                case Keys.Right: saveGlow(Math.Min(ModConfig.MaxGlow, config.LyricGlow + 1)); break;
                case Keys.Home: saveGlow(0); break;
                case Keys.End: saveGlow(ModConfig.MaxGlow); break;
            }
            return;
        }
        if (searchBox.Selected)
        {
            if (key == Keys.Escape)
                ReleaseSearchFocus();
            return;
        }
        if (key == Keys.L)
        {
            ToggleAccountPanel();
            return;
        }
        if (accountOpen)
        {
            if (key == Keys.Enter || (key == Keys.F5 && account.Profile is null && !WebsitePending))
                UseAccountAction();
            else if (key == Keys.Escape)
                CloseAccountPanel();
            else if (key == Keys.G)
                ToggleGlow();
            return;
        }
        if (account.Profile is null && key is not (Keys.Escape or Keys.G))
        {
            if (key is Keys.Enter or Keys.Tab)
                OpenAccountPanel();
            return;
        }

        switch (key)
        {
            case Keys.Escape or Keys.Back when queueOpen: queueOpen = false; break;
            case Keys.Escape: exitThisMenu(); break;
            case Keys.Space: Toggle(); break;
            case Keys.Left: playback.Seek(playback.PositionMs - SkipMs); break;
            case Keys.Right: playback.Seek(playback.PositionMs + SkipMs); break;
            case Keys.M: CyclePlaybackMode(); break;
            case Keys.Q: ToggleQueue(); break;
            case Keys.PageUp: ChangeTrack(-1); break;
            case Keys.PageDown: ChangeTrack(1); break;
            case Keys.Up when queueOpen: MoveQueueSelection(-1); break;
            case Keys.Down when queueOpen: MoveQueueSelection(1); break;
            case Keys.Enter when queueOpen: SelectQueuedSong(queueSelection); break;
            case Keys.Up: MoveSelection(-1); break;
            case Keys.Down: MoveSelection(1); break;
            case Keys.Enter: UseSelected(); break;
            case Keys.F5: RefreshLibrary(); break;
            case Keys.G: ToggleGlow(); break;
            case Keys.Back when view == LibraryView.PlaylistTracks: ShowAccountPlaylists(); break;
            case Keys.Tab when view == LibraryView.Search && !queueOpen: searchBox.SelectMe(); break;
            default: base.receiveKeyPress(key); break;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        UpdateAccount();
        if (playback.NoticeKey == "online.login")
        {
            RequireNewSignIn();
            return;
        }
        if (request is not { IsCompletedSuccessfully: true } finished)
            return;

        LibraryResult result = finished.Result;
        CancelRequest();
        if (result.Error == "online.login")
        {
            RequireNewSignIn();
            return;
        }
        if (view == LibraryView.Search)
            searchResult = result;
        else if (view == LibraryView.AccountPlaylists && result.Error is null)
            importedPlaylists = result.Entries;
        ShowResult(result);
    }

    protected override void cleanupBeforeExit()
    {
        ReleaseSearchFocus();
        CancelRequest();
        CloseAccountPanel();
        glowPreview?.Dispose();
        glowPreview = null;
        base.cleanupBeforeExit();
    }

    public override void draw(SpriteBatch b)
    {
        Fill(b, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.55f);
        var panel = new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height);
        var shadow = new Rectangle(panel.X, panel.Y + 7, panel.Width, panel.Height);
        FillRounded(b, shadow, Color.Black * 0.30f, 18);
        FillRounded(b, panel, Surface, 18);
        FillRounded(b, new Rectangle(title.X - 10, title.Center.Y - 12, 4, 24), Accent, 2);
        DrawLabel(b, T("menu.title"), title, Ink, 1.20f);
        DrawButton(b, close, T("menu.close"), true);
        DrawButton(b, glowToggle, translations.Get("glow.button", new { level = config.LyricGlow }).ToString(), true, primary: glowOpen);
        DrawButton(b, accountToggle, T(account.Profile is null ? "account.sign-in" : "account.button"), true, primary: accountOpen);
        if (accountOpen)
            DrawAccount(b);
        else
        {
            Fill(b, navRule, Line);
            if (queueOpen)
                DrawQueue(b);
            else
                DrawLibrary(b);
            DrawPlayback(b);
        }
        if (glowOpen)
            DrawGlow(b);
        drawMouse(b);
    }

    private void DrawLibrary(SpriteBatch b)
    {
        DrawTab(b, playlistTab, T("playlists.account-tab"), view != LibraryView.Search);
        DrawTab(b, searchTab, T("playlists.search-tab"), view == LibraryView.Search);
        switch (view)
        {
            case LibraryView.Search:
                DrawSearch(b);
                DrawButton(b, libraryAction, T("online.search"), true, primary: true);
                break;
            case LibraryView.AccountPlaylists:
                if (entries.Length > 0)
                    DrawLabel(b, translations.Get("playlists.imported", new { count = entries.Length }).ToString(), libraryHeading, Ink);
                DrawButton(b, refresh, T("menu.refresh"), request is null);
                break;
            case LibraryView.PlaylistTracks:
                DrawLabel(b, openedPlaylist!.Name, libraryHeading, Ink, 1.04f);
                DrawButton(b, refresh, T("menu.refresh"), request is null);
                DrawButton(b, libraryAction, T("playlists.back"), true);
                DrawButton(b, playAll, T("playlists.play-all"), request is null && hasPlayableTracks, primary: true);
                break;
        }

        if ((notice ?? playback.NoticeKey ?? sessionNotice) is { } status)
            DrawLabel(b, T(status), libraryStatus, MutedInk, 0.85f);

        int last = Math.Min(firstRow + visibleRows, entries.Length);
        for (int index = firstRow; index < last; index++)
            DrawEntry(b, entries[index], GetRow(index - firstRow), index == selectedRow);

        DrawPagination(b, firstRow, last, entries.Length);
    }

    private void DrawEntry(SpriteBatch b, LibraryEntry entry, Rectangle row, bool selected)
    {
        bool active = entry.Song is { } song && song.Id == playback.Song?.Id;
        FillRounded(b, row, active ? PlayingBackground : selected || row.Contains(hover) ? HoverBackground : TrackBackground, 7);
        if (selected || active)
            FillRounded(b, new Rectangle(row.X + 2, row.Y + 7, 3, row.Height - 14), Accent, 2);

        bool unavailable = entry.Song is { CanPlay: false };
        string? detail = entry.Playlist is { } playlist
            ? translations.Get("playlists.track-count", new { count = playlist.TrackCount }).ToString()
            : unavailable ? T("online.unavailable-short") : null;
        int reserved = detail is not null ? 102 : active ? 17 : 0;
        if (active)
            FillRounded(b, new Rectangle(row.Right - 16, row.Center.Y - 4, 8, 8), Accent, 4);
        if (detail is not null)
            DrawLabel(b, detail, new Rectangle(row.Right - 106, row.Y, 96, row.Height), MutedInk, 0.8f, centered: true);
        int labelWidth = row.Width - 24 - reserved;
        Color labelColor = unavailable ? MutedInk : Ink;
        if (entry.Song is { Artist.Length: > 0 } track)
        {
            DrawLabel(b, track.Title, new Rectangle(row.X + 12, row.Y + 1, labelWidth, 24), labelColor, 0.93f);
            DrawLabel(b, track.Artist, new Rectangle(row.X + 12, row.Y + 24, labelWidth, 17), MutedInk, 0.71f);
        }
        else
            DrawLabel(b, entry.Label, new Rectangle(row.X + 12, row.Y, labelWidth, row.Height), labelColor, 0.96f);
    }

    private void DrawSearch(SpriteBatch b)
    {
        FillRounded(b, libraryHeading, searchBox.Selected ? Accent : Line, 8);
        Rectangle interior = libraryHeading;
        interior.Inflate(-2, -2);
        FillRounded(b, interior, Surface, 6);
        bool empty = string.IsNullOrEmpty(searchBox.Text);
        string query = empty ? T("online.placeholder") : searchBox.Text;
        DrawLabel(b, query, new Rectangle(libraryHeading.X + 10, libraryHeading.Y, libraryHeading.Width - 20, libraryHeading.Height),
            empty ? MutedInk : Ink, 0.95f);
    }

    private void DrawGlow(SpriteBatch b)
    {
        var shadow = new Rectangle(glowPanel.X - 2, glowPanel.Y + 4, glowPanel.Width + 4, glowPanel.Height);
        FillRounded(b, shadow, Ink * 0.24f, 14);
        FillRounded(b, glowPanel, Surface, 12);
        DrawLabel(b, T("glow.title"), new Rectangle(glowPanel.X + 16, glowDone.Y, glowDone.X - glowPanel.X - 22, glowDone.Height),
            Ink, 1.03f);
        DrawButton(b, glowDone, T("glow.done"), true);
        FillRounded(b, glowExample, new Color(45, 32, 40), 8);
        if (glowPreview is null)
        {
            TextMask mask = TextRasterizer.Render(T("glow.example"), Math.Max(1, glowExample.Width - 22), TextRasterizer.LyricPixelSize);
            glowPreview = LyricInk.Create(b.GraphicsDevice, mask);
        }
        glowPreview.Draw(b, new Vector2(glowExample.Center.X, glowExample.Center.Y), 0, 1, config.LyricGlow);
        for (int i = 0; i < glowChoices.Length; i++)
            DrawButton(b, glowChoices[i], i.ToString(), true, primary: config.LyricGlow == i);
    }

    private void Layout()
    {
        int viewWidth = Game1.uiViewport.Width;
        int viewHeight = Game1.uiViewport.Height;
        width = Math.Min(824, Math.Max(1, viewWidth - 24));
        const int listTop = 192;
        const int pagerHeight = 50;
        int playerHeight = viewHeight < 540 ? 150 : 168;
        const int bottom = 16;
        visibleRows = Math.Clamp((viewHeight - listTop - pagerHeight - playerHeight - bottom - 22) / RowHeight, 1, 7);
        height = listTop + RowHeight * visibleRows + pagerHeight + playerHeight + bottom;
        xPositionOnScreen = (viewWidth - width) / 2;
        yPositionOnScreen = Math.Max(0, (viewHeight - height) / 2);

        int inset = width >= 580 ? 24 : 15;
        int x = xPositionOnScreen + inset;
        int y = yPositionOnScreen;
        int innerWidth = width - 2 * inset;
        int right = x + innerWidth;
        int smallButtonWidth = Math.Min(84, innerWidth / 5);
        int tabWidth = Math.Min(130, (innerWidth - smallButtonWidth - 14) / 2);

        close = new Rectangle(right - smallButtonWidth, y + 14, smallButtonWidth, 44);
        int glowWidth = Math.Min(118, innerWidth / 4);
        glowToggle = new Rectangle(close.X - glowWidth - 8, close.Y, glowWidth, close.Height);
        int accountWidth = Math.Min(106, innerWidth / 5);
        accountToggle = new Rectangle(glowToggle.X - accountWidth - 8, close.Y, accountWidth, close.Height);
        title = new Rectangle(x + 11, close.Y, accountToggle.X - x - 21, close.Height);
        playlistTab = new Rectangle(x, y + 66, tabWidth, 44);
        searchTab = new Rectangle(playlistTab.Right + 6, playlistTab.Y, tabWidth, 44);
        refresh = new Rectangle(right - smallButtonWidth, playlistTab.Y, smallButtonWidth, 44);
        navRule = new Rectangle(x, playlistTab.Bottom + 4, innerWidth, 1);
        int toolbarY = y + 122;
        libraryAction = new Rectangle(right - smallButtonWidth, toolbarY, smallButtonWidth, 44);
        libraryHeading = new Rectangle(x, toolbarY, innerWidth - smallButtonWidth - 10, 44);
        int playWidth = Math.Min(128, innerWidth / 3);
        playAll = new Rectangle(right - playWidth, toolbarY, playWidth, 44);
        if (view == LibraryView.PlaylistTracks)
        {
            libraryAction.X = x;
            libraryHeading.X = libraryAction.Right + 10;
            libraryHeading.Width = playAll.X - libraryHeading.X - 10;
        }
        libraryStatus = new Rectangle(x + 2, y + 170, innerWidth - 4, 20);
        searchBox.X = libraryHeading.X;
        searchBox.Y = libraryHeading.Y;
        searchBox.Width = libraryHeading.Width;
        list = new Rectangle(x, y + listTop, innerWidth, RowHeight * visibleRows);
        previousPage = new Rectangle(x, list.Bottom + 1, smallButtonWidth, 44);
        nextPage = new Rectangle(right - smallButtonWidth, list.Bottom + 1, smallButtonWidth, 44);
        LayoutPlayback(new Rectangle(x, list.Bottom + pagerHeight, innerWidth, playerHeight));
        LayoutGlow(x, right);
        LayoutAccount(x, y, innerWidth);
        dragPosition = null;
        Scroll(0);
        KeepSelectionVisible();
        ScrollQueue(0);
    }

    private void LayoutGlow(int x, int right)
    {
        int panelWidth = Math.Min(472, right - x);
        int left = Math.Clamp(glowToggle.Right - panelWidth, x, right - panelWidth);
        glowPanel = new Rectangle(left, glowToggle.Bottom + 8, panelWidth, 186);
        glowDone = new Rectangle(glowPanel.Right - 83, glowPanel.Y + 9, 68, 44);
        glowExample = new Rectangle(left + 16, glowPanel.Y + 58, panelWidth - 32, 54);
        for (int i = 0; i < glowChoices.Length; i++)
        {
            int start = glowExample.X + i * glowExample.Width / glowChoices.Length;
            int end = glowExample.X + (i + 1) * glowExample.Width / glowChoices.Length;
            glowChoices[i] = new Rectangle(start, glowPanel.Y + 125, end - start - 3, 44);
        }
    }

    private void RefreshLibrary()
    {
        switch (view)
        {
            case LibraryView.Search: Search(); break;
            case LibraryView.AccountPlaylists when request is null: ImportPlaylists(); break;
            case LibraryView.PlaylistTracks when request is null: OpenPlaylist(openedPlaylist!); break;
        }
    }

    private void UseLibraryAction()
    {
        if (view == LibraryView.Search)
            Search();
        else if (view == LibraryView.PlaylistTracks)
            ShowAccountPlaylists();
    }

    private void Scroll(int amount) => firstRow = Math.Clamp(firstRow + amount, 0, Math.Max(0, entries.Length - visibleRows));

    private void MoveSelection(int amount)
    {
        if (entries.Length == 0)
            return;

        selectedRow = Math.Clamp(selectedRow + amount, 0, entries.Length - 1);
        KeepSelectionVisible();
    }

    private void KeepSelectionVisible()
    {
        if (selectedRow < firstRow)
            Scroll(selectedRow - firstRow);
        else if (selectedRow >= firstRow + visibleRows)
            Scroll(selectedRow - firstRow - visibleRows + 1);
    }

    private void Toggle()
    {
        if (playback.Song is not null)
            playback.TogglePause();
        else if (SelectedEntry?.Song is { CanPlay: true } song)
            PlaySong(song);
    }

    private void ToggleGlow()
    {
        ReleaseSearchFocus();
        dragPosition = null;
        glowOpen = !glowOpen;
    }

    private LibraryEntry? SelectedEntry => selectedRow >= 0 ? entries[selectedRow] : null;

    private void UseSelected()
    {
        LibraryEntry? entry = SelectedEntry;
        if (entry?.Song is { } song)
            PlaySong(song);
        else if (entry?.Playlist is { } playlist)
            OpenPlaylist(playlist);
    }

    private void PlaySong(NeteaseSong song)
    {
        if (song.CanPlay)
        {
            dragPosition = null;
            notice = null;
            if (view == LibraryView.PlaylistTracks)
                playback.PlayPlaylist(PlaylistSongs(), song);
            else
                playback.Play(song);
        }
        else
            notice = "online.unavailable";
    }

    private void PlayAll()
    {
        if (request is not null || !hasPlayableTracks)
            return;

        dragPosition = null;
        notice = null;
        playback.PlayPlaylist(PlaylistSongs());
    }

    private IEnumerable<NeteaseSong> PlaylistSongs() => entries.Select(entry => entry.Song).OfType<NeteaseSong>();

    private void ShowSearch()
    {
        if (view == LibraryView.Search)
            return;

        CancelRequest();
        view = LibraryView.Search;
        Layout();
        openedPlaylist = null;
        if (searchResult is { } result)
            ShowResult(result);
        else
            SetEntries(Array.Empty<LibraryEntry>(), null);
    }

    private void ShowAccountPlaylists()
    {
        if (view == LibraryView.AccountPlaylists)
            return;

        CancelRequest();
        view = LibraryView.AccountPlaylists;
        Layout();
        NeteasePlaylist? previous = openedPlaylist;
        openedPlaylist = null;
        if (importedPlaylists is null)
            ImportPlaylists();
        else
        {
            ShowResult(new LibraryResult(importedPlaylists));
            if (previous is not null)
            {
                selectedRow = Array.FindIndex(entries, entry => entry.Playlist == previous);
                KeepSelectionVisible();
            }
        }
    }

    private void ImportPlaylists()
    {
        importedPlaylists = null;
        StartRequest(async token =>
        {
            NeteasePlaylist[] playlists = await catalog.GetAccountPlaylistsAsync(token).ConfigureAwait(false);
            return playlists.Select(playlist => new LibraryEntry(playlist.Name, Playlist: playlist)).ToArray();
        }, "playlists.importing");
    }

    private void OpenPlaylist(NeteasePlaylist playlist)
    {
        view = LibraryView.PlaylistTracks;
        openedPlaylist = playlist;
        Layout();
        StartRequest(async token =>
        {
            NeteaseSong[] songs = await catalog.GetPlaylistSongsAsync(playlist, token).ConfigureAwait(false);
            return SongEntries(songs);
        }, "playlists.loading-tracks");
    }

    private void Search()
    {
        string query = searchBox.Text.Trim();
        if (query.Length == 0)
        {
            searchBox.SelectMe();
            return;
        }

        ReleaseSearchFocus();
        searchResult = null;
        StartRequest(async token =>
        {
            NeteaseSong[] songs = await catalog.SearchAsync(query, token).ConfigureAwait(false);
            return SongEntries(songs);
        }, "online.searching");
    }

    private static LibraryEntry[] SongEntries(NeteaseSong[] songs) =>
        songs.Select(song => new LibraryEntry(song.Label, Song: song)).ToArray();

    private void ShowResult(LibraryResult result)
    {
        string? status = result.Error;
        if (status is null && result.Entries.Length == 0)
        {
            status = view switch
            {
                LibraryView.Search => "online.no-results",
                LibraryView.AccountPlaylists => "playlists.empty",
                _ => "playlists.empty-tracks"
            };
        }
        SetEntries(result.Entries, status);
    }

    private void SetEntries(LibraryEntry[] newEntries, string? status)
    {
        entries = newEntries;
        hasPlayableTracks = entries.Any(entry => entry.Song is { CanPlay: true });
        selectedRow = entries.Length > 0 ? 0 : -1;
        firstRow = 0;
        notice = status;
    }

    private void StartRequest(Func<CancellationToken, Task<LibraryEntry[]>> load, string pendingNotice)
    {
        CancelRequest();
        SetEntries(Array.Empty<LibraryEntry>(), pendingNotice);
        requestCancellation = new CancellationTokenSource();
        request = LoadAsync(load, requestCancellation.Token);
    }

    private async Task<LibraryResult> LoadAsync(Func<CancellationToken, Task<LibraryEntry[]>> load, CancellationToken cancellationToken)
    {
        try
        {
            return new LibraryResult(await load(cancellationToken).ConfigureAwait(false));
        }
        catch (NeteaseException error)
        {
            return new LibraryResult(Array.Empty<LibraryEntry>(), error.MessageKey);
        }
        catch (OperationCanceledException)
        {
            return new LibraryResult(Array.Empty<LibraryEntry>());
        }
        catch (Exception error)
        {
            warn($"Could not read NetEase library results ({error.GetType().Name}).");
            return new LibraryResult(Array.Empty<LibraryEntry>(), "online.request-error");
        }
    }

    private void CancelRequest()
    {
        requestCancellation?.Cancel();
        requestCancellation?.Dispose();
        requestCancellation = null;
        request = null;
    }

    private void ReleaseSearchFocus()
    {
        searchBox.Selected = false;
        if (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, searchBox))
            Game1.keyboardDispatcher.Subscriber = null;
    }

    private Rectangle GetRow(int index) => new(list.X, list.Y + index * RowHeight, list.Width, RowHeight - 4);

    private double FractionAt(int x) => Math.Clamp((double)(x - progress.X - 8) / Math.Max(1, progress.Width - 16), 0, 1);

    private void DrawButton(SpriteBatch b, Rectangle rect, string label, bool enabled, bool primary = false)
    {
        bool highlighted = enabled && rect.Contains(hover);
        Color fill = !enabled ? TrackBackground : primary ? (highlighted ? AccentHover : Accent) : highlighted ? HoverBackground : TrackBackground;
        FillRounded(b, rect, fill, 8);
        DrawLabel(b, label, new Rectangle(rect.X + 4, rect.Y, rect.Width - 8, rect.Height),
            primary && enabled ? Color.White : enabled ? Ink : MutedInk, 0.90f, centered: true);
    }

    private void DrawTab(SpriteBatch b, Rectangle rect, string label, bool active)
    {
        if (active || rect.Contains(hover))
            FillRounded(b, rect, active ? PlayingBackground : HoverBackground, 8);
        DrawLabel(b, label, rect, active ? AccentHover : Ink, 0.95f, centered: true);
    }

    private void DrawLabel(SpriteBatch b, string source, Rectangle rect, Color color, float scale = 1, bool centered = false)
        => text.DrawLabel(b, source, rect, color, scale, centered);

    private static void FillRounded(SpriteBatch b, Rectangle rect, Color color, int radius)
    {
        int r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        Fill(b, new Rectangle(rect.X, rect.Y + r, rect.Width, rect.Height - 2 * r), color);
        for (int y = 0; y < r; y++)
        {
            float dy = r - y - 0.5f;
            int inset = (int)MathF.Round(r - MathF.Sqrt(r * r - dy * dy));
            Fill(b, new Rectangle(rect.X + inset, rect.Y + y, rect.Width - 2 * inset, 1), color);
            Fill(b, new Rectangle(rect.X + inset, rect.Bottom - 1 - y, rect.Width - 2 * inset, 1), color);
        }
    }

    private static void Fill(SpriteBatch b, Rectangle area, Color color)
    {
        if (area.Width > 0 && area.Height > 0)
            b.Draw(Game1.staminaRect, area, color);
    }

    private static string FormatTime(long milliseconds)
    {
        long seconds = milliseconds / 1000;
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private string T(string key) => translations.Get(key).ToString();

    private enum LibraryView { Search, AccountPlaylists, PlaylistTracks }
    private sealed record LibraryEntry(string Label, NeteaseSong? Song = null, NeteasePlaylist? Playlist = null);
    private sealed record LibraryResult(LibraryEntry[] Entries, string? Error = null);
}

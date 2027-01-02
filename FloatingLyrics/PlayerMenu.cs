using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu : IClickableMenu
{
    private const long SkipMs = 5_000;

    private readonly MusicPlayback playback;
    private readonly GameText text;
    private readonly ITranslationHelper translations;
    private readonly ModConfig config;
    private readonly Action<LyricStyle> saveStyle;
    private readonly Action<int> saveVolume;
    private readonly bool cinematicActive;
    private readonly Action toggleCinematicMode;
    private readonly Action<bool> saveCinematicEntry;
    private readonly Action<bool> saveShowLyricsInGameMenu;
    private readonly Action<bool> saveHideLyricsDuringCutscenes;
    private readonly Action<bool> savePauseMusicDuringCutscenes;
    private readonly Action<string> warn;
    private readonly TextBox searchBox;

    private PlayerPage page;
    private PlayerPage browsePage;
    private LibraryView view;
    private LibraryEntry[] entries = Array.Empty<LibraryEntry>();
    private LibraryResult? searchResult;
    private LibraryEntry[]? importedPlaylists;
    private MusicPlaylist? openedPlaylist;
    private string? notice;
    private Task<LibraryResult>? request;
    private CancellationTokenSource? requestCancellation;
    private Point hover = new(-1, -1);
    private int firstRow;
    private int selectedRow = -1;
    private double? dragPosition;
    private bool hasPlayableTracks;
    private CinematicControl cinematicFocus;

    private Rectangle searchField;
    private Rectangle searchAction;
    private Rectangle refresh;
    private Rectangle libraryBack;
    private Rectangle playAll;
    private Rectangle libraryStatus;
    private TrackTable libraryTable;

    private bool IsLibraryPage => page is PlayerPage.Search or PlayerPage.Playlists;
    public bool CanUseCinematicShortcut => page == PlayerPage.Settings && delayInput is null && !queueOpen && !togetherOpen && editingShortcut is null &&
        editingColor is null && !scrollGrab.HasValue;

    public PlayerMenu(MusicPlayback playback, LyricRenderer renderer, GameText text, ITranslationHelper translations,
        IReadOnlyDictionary<MusicProvider, MusicService> services, ModConfig config, Action<MusicProvider> saveProvider, Action<LyricStyle> saveStyle,
        Action<LyricParticleStyle> saveParticleStyle, Action<int> saveVolume, bool cinematicActive, Action toggleCinematicMode,
        Action<bool> saveCinematicEntry, Action<bool> saveShowLyricsInGameMenu,
        Action<bool> saveHideLyricsDuringCutscenes, Action<bool> savePauseMusicDuringCutscenes,
        Func<SButton, SButton, bool> saveShortcuts, Action<IdleSettings> saveIdle, Action<string> warn,
        TogetherSession? together = null)
    {
        this.playback = playback;
        this.together = together;
        togetherOpen = together?.Role == TogetherRole.Invited;
        this.renderer = renderer;
        this.text = text;
        this.translations = translations;
        this.services = services;
        this.config = config;
        this.saveProvider = saveProvider;
        this.saveStyle = saveStyle;
        this.saveVolume = saveVolume;
        this.saveParticleStyle = saveParticleStyle;
        this.cinematicActive = cinematicActive;
        this.toggleCinematicMode = toggleCinematicMode;
        this.saveCinematicEntry = saveCinematicEntry;
        this.saveShowLyricsInGameMenu = saveShowLyricsInGameMenu;
        this.saveHideLyricsDuringCutscenes = saveHideLyricsDuringCutscenes;
        this.savePauseMusicDuringCutscenes = savePauseMusicDuringCutscenes;
        this.saveShortcuts = saveShortcuts;
        this.saveIdle = saveIdle;
        this.warn = warn;

        searchBox = new TextBox(Game1.content.Load<Texture2D>("LooseSprites/textBox"), null, Game1.smallFont, Ink)
            { textLimit = 96, limitWidth = false };
        searchBox.OnEnterPressed += _ => Search();
        page = PlayerPage.Home;
        if (config.Provider == MusicProvider.None || (!SignedIn && (IsLocal || !account.HasSession)))
            OpenProviderPicker();
        else if (!SignedIn)
            OpenAccountPanel();
        else
            Layout();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Layout();

    public override void performHoverAction(int x, int y)
    {
        if (EnteringGarden)
            return;
        var next = new Point(x, y);
        if (IsLocal && next != hover)
            localFocus = 0;
        if (choosingProvider && next != hover && ProviderAt(next) is not null)
            showProviderFocus = false;
        hover = next;
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (EnteringGarden)
        {
            ReleaseProviderScene();
            return;
        }
        if (ShowingMaple)
        {
            ClickProvider(x, y);
            return;
        }
        if (AssemblingScan)
        {
            scanTime = ScanSeconds;
            return;
        }
        if (TogetherVisible && togetherOpen)
        {
            ClickTogether(x, y);
            return;
        }
        if (delayInput is not null && (!settingsView.Contains(x, y) || !delayValue.Contains(x, y)))
            FinishDelay();
        if (EditingColorValue && (!settingsView.Contains(x, y) || !styleArea.Contains(x, y)))
            FinishColorInput();
        if (editingShortcut.HasValue && (!settingsView.Contains(x, y) ||
            (!playerShortcutRow.Contains(x, y) && !cinematicShortcutRow.Contains(x, y))))
            CancelShortcutEdit();
        if (close.Contains(x, y))
        {
            exitThisMenu(playSound);
            return;
        }
        if (!ShowSidebar)
        {
            if (settingsButton.Contains(x, y))
            {
                if (page == PlayerPage.Settings)
                    CloseSettings();
                else
                    OpenSettings();
            }
            else if (page == PlayerPage.Settings)
                ClickSettings(x, y);
            else
                ClickAccount(x, y);
            return;
        }
        if (TogetherVisible && togetherButton.Contains(x, y))
        {
            OpenTogether();
            return;
        }
        if (switchPlatform.Contains(x, y))
        {
            OpenProviderPicker();
            return;
        }
        if (IsFollowing)
        {
            ClickFollow(x, y);
            return;
        }
        if (brand.Contains(x, y))
        {
            ToggleAccountPanel();
            return;
        }
        if (searchTab.Contains(x, y))
        {
            SelectPage(PlayerPage.Search);
            return;
        }
        if (playlistTab.Contains(x, y))
        {
            SelectPage(PlayerPage.Playlists);
            return;
        }
        if (settingsTab.Contains(x, y))
        {
            OpenSettings();
            return;
        }
        if (GardenLanding && (homeField.Contains(x, y) || homeAction.Contains(x, y)) &&
            (!queueOpen || !queuePanel.Contains(x, y)))
        {
            if (page == PlayerPage.Home)
                SelectPage(PlayerPage.Search);
            queueOpen = false;
            if (homeAction.Contains(x, y))
                Search();
            else
                FocusSearch();
            return;
        }
        if (!GardenLanding && !accountOpen && page == PlayerPage.Search && searchField.Contains(x, y) && (!queueOpen || !queuePanel.Contains(x, y)))
        {
            queueOpen = false;
            FocusSearch();
            return;
        }

        ReleaseSearchFocus();
        if (CanStream && ClickPlayback(x, y))
            return;
        if (queueOpen && queuePanel.Contains(x, y))
        {
            ClickQueue(x, y);
            return;
        }
        queueOpen = false;
        if (accountOpen)
            ClickAccount(x, y);
        else if (page == PlayerPage.Settings)
            ClickSettings(x, y);
        else if (IsLibraryPage && !GardenLanding)
            ClickLibrary(x, y);
    }

    private void ClickLibrary(int x, int y)
    {
        if (view == LibraryView.Search && searchAction.Contains(x, y))
            Search();
        else if (IsLocal && view == LibraryView.AccountPlaylists && playAll.Contains(x, y))
            OpenAccountPanel();
        else if (view != LibraryView.Search && refresh.Contains(x, y))
            RefreshLibrary();
        else if (CanStream && view == LibraryView.PlaylistTracks && playAll.Contains(x, y))
            PlayAll();
        else if (view == LibraryView.PlaylistTracks && libraryBack.Contains(x, y))
            ShowAccountPlaylists();
        else if (entries.Length > libraryTable.Capacity && libraryTable.Previous.Contains(x, y))
            Scroll(-libraryTable.Capacity);
        else if (entries.Length > libraryTable.Capacity && libraryTable.Next.Contains(x, y))
            Scroll(libraryTable.Capacity);
        else if (libraryTable.HitRow(x, y) is int row && firstRow + row < entries.Length)
        {
            selectedRow = firstRow + row;
            UseSelected();
        }
    }

    public override void leftClickHeld(int x, int y)
    {
        if (scrollGrab.HasValue)
            DragSettingsScroll(y);
        else if (draggingColor)
            PreviewColorAt(x);
        else if (draggingVolume)
            SetVolumeAt(x);
        else if (dragPosition.HasValue)
            dragPosition = FractionAt(progress, x);
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (scrollGrab.HasValue)
        {
            DragSettingsScroll(y);
            scrollGrab = null;
            return;
        }
        if (draggingColor)
        {
            PreviewColorAt(x);
            FinishColorDrag();
            return;
        }
        if (draggingVolume)
        {
            SetVolumeAt(x);
            FinishVolumeDrag();
            return;
        }
        if (!dragPosition.HasValue)
            return;

        dragPosition = null;
        playback.Seek((long)(FractionAt(progress, x) * playback.DurationMs));
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (EnteringGarden || TogetherVisible && togetherOpen)
            return;
        if (page == PlayerPage.Settings && !queueOpen && (!ShowSidebar || !accountOpen) &&
            !draggingVolume && !dragPosition.HasValue && !draggingColor && !scrollGrab.HasValue &&
            settingsScrollRegion.Contains(hover))
        {
            // Normal wheel movement always scrolls, even if a numeric control passes under the cursor.
            bool adjust = Game1.oldKBState.IsKeyDown(Keys.LeftShift) || Game1.oldKBState.IsKeyDown(Keys.RightShift);
            if (adjust)
                settingsTarget = settingsScroll;
            if (adjust && settingsView.Contains(hover) && idleDelayRow.Contains(hover))
            {
                FocusSettingsGroup(SettingsGroup.Idle);
                AdjustIdleDelay(Math.Sign(direction));
            }
            else if (adjust && settingsView.Contains(hover) && styleArea.Contains(hover))
                ScrollStyle(Math.Sign(direction));
            else
                ScrollSettings(-Math.Sign(direction) * Math.Min(96, Math.Max(30, settingsView.Height / 2)));
            return;
        }
        if (!ShowSidebar || draggingVolume || dragPosition.HasValue)
            return;
        if (CanStream && (volumeButton.Contains(hover) || volumeSlider.Contains(hover)))
        {
            AdjustVolume(Math.Sign(direction));
            return;
        }
        if (accountOpen)
            return;

        int amount = direction > 0 ? -1 : 1;
        if (queueOpen)
            ScrollQueue(amount);
        else if (IsLibraryPage)
            Scroll(amount);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (EnteringGarden)
        {
            if (key is Keys.Space or Keys.Enter or Keys.Escape)
                ReleaseProviderScene();
            return;
        }
        if (TogetherVisible && togetherOpen)
        {
            TogetherKey(key);
            return;
        }
        if (page == PlayerPage.Settings && !queueOpen)
        {
            if (HandleSettingsKey(key) || !ShowSidebar)
                return;
        }
        if (choosingProvider)
        {
            HandleProviderKey(key);
            return;
        }
        if (IsFollowing)
        {
            switch (key)
            {
                case Keys.Escape: exitThisMenu(); break;
                case Keys.Tab or Keys.L: OpenProviderPicker(); break;
                case Keys.F5: playback.RetryFollow(); break;
                case Keys.Left or Keys.Right when page == PlayerPage.Home && playback.CanAlignFollow && playback.HasFollowTimeline:
                    playback.AlignFollow(playback.PositionMs + (key == Keys.Left ? -1000 : 1000));
                    break;
                case Keys.G: OpenSettings(SettingsGroup.Style); break;
                case Keys.P: OpenSettings(SettingsGroup.Particles); break;
            }
            return;
        }
        if (accountOpen || !ShowSidebar)
        {
            if (AssemblingScan && key is Keys.Enter or Keys.Space or Keys.F5)
                scanTime = ScanSeconds;
            else if (IsLocal && key is Keys.Enter or Keys.Space or Keys.Tab or Keys.Escape or Keys.L)
                HandleLocalKey(key);
            else if (key == Keys.Enter || (key == Keys.F5 && !SignedIn && !WebsitePending))
                UseAccountAction();
            else if (key == Keys.Tab || (!ShowSidebar && (key is Keys.Escape or Keys.L)))
                OpenProviderPicker();
            else if (key is Keys.Escape or Keys.L)
                CloseAccountPanel();
            return;
        }
        if (searchBox.Selected)
        {
            if (key == Keys.Escape)
                ReleaseSearchFocus();
            return;
        }
        switch (key)
        {
            case Keys.Escape or Keys.Back when queueOpen: queueOpen = false; break;
            case Keys.Escape: exitThisMenu(); break;
            case Keys.T when TogetherVisible: OpenTogether(); break;
            case Keys.Space: Toggle(); break;
            case Keys.Left: playback.Seek(playback.PositionMs - SkipMs); break;
            case Keys.Right: playback.Seek(playback.PositionMs + SkipMs); break;
            case Keys.M:
                if (CanStream)
                    CyclePlaybackMode();
                break;
            case Keys.Q: ToggleQueue(); break;
            case Keys.OemPlus or Keys.Add or Keys.OemMinus or Keys.Subtract:
                if (CanStream)
                    AdjustVolume(key is Keys.OemPlus or Keys.Add ? 1 : -1);
                break;
            case Keys.PageUp: ChangeTrack(-1); break;
            case Keys.PageDown: ChangeTrack(1); break;
            case Keys.Up when queueOpen: MoveQueueSelection(-1); break;
            case Keys.Down when queueOpen: MoveQueueSelection(1); break;
            case Keys.Enter when queueOpen: SelectQueuedSong(queueSelection); break;
            case Keys.Up when IsLibraryPage: MoveSelection(-1); break;
            case Keys.Down when IsLibraryPage: MoveSelection(1); break;
            case Keys.Enter when IsLibraryPage: UseSelected(); break;
            case Keys.F5 when IsLibraryPage: RefreshLibrary(); break;
            case Keys.G: OpenSettings(SettingsGroup.Style); break;
            case Keys.P: OpenSettings(SettingsGroup.Particles); break;
            case Keys.L: OpenAccountPanel(); break;
            case Keys.Back when page == PlayerPage.Playlists && view == LibraryView.PlaylistTracks: ShowAccountPlaylists(); break;
            case Keys.Tab when !queueOpen && (page is PlayerPage.Search or PlayerPage.Home):
            case Keys.S:
                SelectPage(PlayerPage.Search);
                FocusSearch();
                break;
            case Keys.I: SelectPage(PlayerPage.Playlists); break;
            default: base.receiveKeyPress(key); break;
        }
    }

    private void SelectPage(PlayerPage next)
    {
        ReleaseSearchFocus();
        if (accountOpen)
            CloseAccountPanel();
        queueOpen = false;
        dragPosition = null;
        bool reselecting = page == next;
        CloseSettings();
        if (next == PlayerPage.Search)
            ShowSearch();
        else if (next == PlayerPage.Playlists && (view != LibraryView.PlaylistTracks || reselecting))
            ShowAccountPlaylists();
        page = next;
    }

    private void ActivateCinematicControl(CinematicControl control)
    {
        cinematicFocus = control;
        switch (control)
        {
            case CinematicControl.Mode: toggleCinematicMode(); break;
            case CinematicControl.EntryAnimation: saveCinematicEntry(!config.AnimateCinematicEntry); break;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (EnteringGarden)
        {
            gardenEntryTime += time.ElapsedGameTime.TotalSeconds;
            scanLeafTime += time.ElapsedGameTime.TotalSeconds;
            if (gardenEntryTime >= GardenEntrySeconds)
                ReleaseProviderScene();
        }
        if (gardenMode && playback.Status == PlaybackStatus.Playing)
            recordTime = (recordTime + time.ElapsedGameTime.TotalSeconds) % 6;
        AdvanceParticlePreview(time);
        AdvanceSettingsScroll(time);
        if (ShowingScanFrames)
            scanLeafTime += time.ElapsedGameTime.TotalSeconds;
        if (choosingProvider)
        {
            if (page != PlayerPage.Settings)
                AdvanceProviderScene(time);
            return;
        }
        if (ShowingScan)
            scanTime += time.ElapsedGameTime.TotalSeconds;
        UpdateAccount();
        if (togetherOpen && TogetherVisible)
        {
            togetherTime += time.ElapsedGameTime.TotalSeconds;
            RefreshTogetherPeers();
        }
        if (queueOpen && playback.QueueCount == 0)
            queueOpen = false;
        else if (queueOpen && (queueMode != playback.Mode || (playback.Mode == PlaybackMode.Heart || playback.IsListening) && queueTrack != playback.Song))
            FocusCurrentQueueTrack();
        else if (queueOpen && playback.IsListening)
            ScrollQueue(0);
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
        FinishDelay();
        FinishColorInput();
        FinishColorDrag();
        FinishVolumeDrag();
        ReleaseSearchFocus();
        CancelRequest();
        CloseAccountPanel();
        ReleaseProviderScene();
        garden?.Dispose();
        togetherArt?.Dispose();
        ReleaseSettingsPreview();
        settingsClip.Dispose();
        base.cleanupBeforeExit();
    }

    public override void draw(SpriteBatch b)
    {
        if (ShowingLoginScene)
            DrawProviders(b);
        else
            DrawPlayerWindow(b);
        drawMouse(b);
    }

    private void DrawPlayerWindow(SpriteBatch b)
    {
        DrawFrame(b);
        if (EnteringGarden)
        {
            DrawArrivingControls(b);
            return;
        }
        if (!ShowSidebar)
        {
            if (page == PlayerPage.Settings)
                DrawSettings(b);
            DrawSettingChoice(b, settingsButton, T(page == PlayerPage.Settings ? "settings.done" : "nav.settings"), selected: false);
        }
        else
        {
            DrawSidebar(b);
            if (accountOpen)
                DrawAccount(b);
            else if (IsFollowing && page == PlayerPage.Home)
                DrawFollow(b);
            else if (GardenLanding)
                DrawGardenHome(b);
            else if (IsLibraryPage)
                DrawLibrary(b);
            else if (page == PlayerPage.Settings)
                DrawSettings(b);
            else
                DrawHome(b);
            if (queueOpen)
                DrawQueue(b);
            if (ShowPlaybackBar)
                DrawPlayback(b);
        }
        DrawClose(b);
        if (TogetherVisible)
            DrawTogether(b);
    }

    private void DrawLibrary(SpriteBatch b)
    {
        switch (view)
        {
            case LibraryView.Search:
                DrawLabel(b, T("playlists.search-tab"), pageTitle, Ink, 1.18f, shrinkToFit: true);
                DrawSearch(b, searchField);
                DrawButton(b, searchAction, T("online.search"), true, primary: true);
                break;
            case LibraryView.AccountPlaylists:
                DrawLabel(b, T("nav.playlists"), pageTitle, Ink, 1.18f, shrinkToFit: true);
                if (entries.Length > 0)
                {
                    var heading = new Rectangle(pageBody.X, refresh.Y, (IsLocal ? playAll : refresh).X - pageBody.X - 8, refresh.Height);
                    string imported = translations.Get("playlists.imported", new { count = entries.Length }).ToString();
                    if (IsLocal && heading.Width < 135)
                        text.DrawSignLabel(b, imported, heading, MutedInk, 13);
                    else
                        DrawLabel(b, imported, heading, MutedInk, 0.91f, shrinkToFit: true);
                }
                if (IsLocal)
                    DrawButton(b, playAll, T("local.add"), true, primary: true);
                DrawButton(b, refresh, T("menu.refresh"), request is null);
                break;
            case LibraryView.PlaylistTracks:
                DrawLabel(b, openedPlaylist!.Name, pageTitle, Ink, 1.18f, shrinkToFit: true);
                DrawButton(b, refresh, T("menu.refresh"), request is null);
                DrawButton(b, libraryBack, T("playlists.back"), true);
                if (CanStream)
                    DrawButton(b, playAll, T("playlists.play-all"), request is null && hasPlayableTracks, primary: true);
                break;
        }

        if ((notice ?? playback.NoticeKey ?? sessionNotice) is { } status)
            DrawLabel(b, T(status), libraryStatus, MutedInk, 0.85f, shrinkToFit: IsKuGou || IsLocal);

        if (entries.Length > 0 && libraryTable.Header.Height > 0)
            DrawTableHeader(b, libraryTable.Header, view != LibraryView.AccountPlaylists);
        int last = Math.Min(firstRow + libraryTable.Capacity, entries.Length);
        for (int index = firstRow; index < last; index++)
            DrawEntry(b, entries[index], libraryTable.Row(index - firstRow), index == selectedRow);

        DrawPagination(b, libraryTable, firstRow, last, entries.Length);
    }

    private void DrawEntry(SpriteBatch b, LibraryEntry entry, Rectangle row, bool selected)
    {
        bool active = entry.Song is { } song && song.Id == playback.Song?.Id;
        if (selected || active)
        {
            FillRounded(b, row, active ? PlayingBackground : HoverBackground, 6);
            FillRounded(b, new Rectangle(row.X + 2, row.Y + 7, 3, row.Height - 14), Accent, 2);
        }
        else if (row.Contains(hover))
            FillRounded(b, row, HoverBackground, 6);
        Fill(b, new Rectangle(row.X, row.Bottom, row.Width, 1), RowLine);

        bool unavailable = CanStream && entry.Song is { CanPlay: false };
        string? detail = entry.Playlist is { } playlist
            ? playlist.TrackCount >= 0 ? translations.Get("playlists.track-count", new { count = playlist.TrackCount }).ToString() : "—"
            : unavailable ? T("online.unavailable-short")
            : entry.Song is { DurationMs: > 0 } timed ? FormatTime(timed.DurationMs) : null;
        Rectangle name = row;
        name.X += 12;
        name.Width -= 24 + DetailWidth(row.Width);
        if (detail is not null)
            DrawLabel(b, detail, DetailColumn(row), MutedInk, 0.81f, centered: true, shrinkToFit: IsLocal);
        Color labelColor = unavailable ? MutedInk : active ? AccentHover : Ink;
        if (entry.Song is { } track && HasArtistColumn(row))
        {
            Rectangle artist = ArtistColumn(row);
            name.Width = artist.X - name.X - 12;
            float size = gardenMode ? Math.Clamp(row.Height / 33f, .79f, 1f) : 1;
            DrawLabel(b, track.Title, name, labelColor, .94f * size);
            DrawLabel(b, track.Artist, artist, MutedInk, .86f * size);
        }
        else if (entry.Song is { Artist.Length: > 0 } compactTrack && row.Height >= 30)
        {
            name.Height = row.Height / 2 + 3;
            DrawLabel(b, compactTrack.Title, name, labelColor, 0.87f);
            name.Y = name.Bottom;
            name.Height = row.Bottom - name.Y;
            DrawLabel(b, compactTrack.Artist, name, MutedInk, 0.71f);
        }
        else
            DrawLabel(b, entry.Song?.Title ?? entry.Label, name, labelColor, 0.94f, shrinkToFit: entry.Playlist is not null);
    }

    private void DrawTableHeader(SpriteBatch b, Rectangle header, bool songs)
    {
        var name = new Rectangle(header.X + 12, header.Y, header.Width - 24, header.Height);
        DrawLabel(b, T(songs ? "library.track" : "library.playlist"), name, MutedInk, 0.78f);
        if (songs && HasArtistColumn(header))
            DrawLabel(b, T("library.artist"), ArtistColumn(header), MutedInk, 0.78f);
        DrawLabel(b, T(songs ? "library.duration" : "library.count"), DetailColumn(header), MutedInk, 0.78f, centered: true);
        Fill(b, new Rectangle(header.X, header.Bottom - 1, header.Width, 1), RowLine);
    }

    private static bool HasArtistColumn(Rectangle row) => row.Width >= 365;
    private static int DetailWidth(int width) => Math.Min(88, width / 3);
    private static Rectangle DetailColumn(Rectangle row)
    {
        int width = DetailWidth(row.Width);
        return new Rectangle(row.Right - width - 5, row.Y, width, row.Height);
    }

    private static Rectangle ArtistColumn(Rectangle row)
    {
        Rectangle detail = DetailColumn(row);
        int x = row.X + (detail.X - row.X) * 56 / 100;
        return new Rectangle(x, row.Y, detail.X - x - 8, row.Height);
    }

    private void DrawSearch(SpriteBatch b, Rectangle field)
    {
        if (gardenMode)
            DrawInset(b, field, searchBox.Selected);
        else
        {
            FillRounded(b, field, searchBox.Selected ? Accent : RowLine, 8);
            Rectangle interior = field;
            interior.Inflate(-1, -1);
            FillRounded(b, interior, Surface, 7);
        }
        bool empty = string.IsNullOrEmpty(searchBox.Text);
        DrawMenuIcon(b, MenuIcon.Search, new Point(field.X + 19, field.Center.Y - 1), MutedInk);
        var label = new Rectangle(field.X + 36, field.Y, field.Width - 45, field.Height);
        DrawLabel(b, empty ? T(IsLocal ? "local.search" : "online.placeholder") : searchBox.Text,
            label, empty ? MutedInk : Ink, gardenMode ? Math.Clamp(field.Height / 42f, .73f, .95f) : .95f, shrinkToFit: empty);
    }

    private void LayoutLibrary()
    {
        bool compact = pageBody.Height < (gardenMode ? 201 : 140);
        int actionHeight = compact ? 25 : pageBody.Height < 230 ? 34 : 40;
        int actionWidth = Math.Min(82, pageBody.Width / 4);
        searchAction = new Rectangle(pageBody.Right - actionWidth, pageBody.Y, actionWidth, actionHeight);
        searchField = new Rectangle(pageBody.X, pageBody.Y, pageBody.Width - actionWidth - 8, actionHeight);
        PositionSearchBox();
        refresh = searchAction;
        libraryBack = new Rectangle(pageBody.X, pageBody.Y, actionWidth, actionHeight);
        int playWidth = Math.Min(125, pageBody.Width / 3);
        playAll = new Rectangle(refresh.X - playWidth - 8, pageBody.Y, playWidth, actionHeight);
        libraryStatus = new Rectangle(pageBody.X + 2, searchField.Bottom + 2, pageBody.Width - 4, compact ? 17 : 23);
        libraryTable = LayoutTable(new Rectangle(pageBody.X, libraryStatus.Bottom + 2, pageBody.Width,
            pageBody.Bottom - libraryStatus.Bottom - 2));
    }

    private TrackTable LayoutTable(Rectangle area)
    {
        int headingHeight = area.Height < 76 ? 0 : gardenMode && area.Height < 160 ? 20 : 23;
        int pagerHeight = Math.Clamp(area.Height / 5, 18, 36);
        int rowSpace = Math.Max(1, area.Height - headingHeight - pagerHeight - 4);
        int rowHeight = Math.Min(gardenMode ? Math.Clamp(width / 26, 24, 43) : 43, rowSpace);
        int capacity = Math.Clamp(rowSpace / rowHeight, 1, 8);
        var heading = new Rectangle(area.X, area.Y, area.Width, headingHeight);
        var rows = new Rectangle(area.X, heading.Bottom, area.Width, rowHeight * capacity);
        int buttonWidth = Math.Min(82, area.Width * 28 / 100);
        int pagerY = Math.Max(rows.Bottom + 4, area.Bottom - pagerHeight);
        var previous = new Rectangle(area.X, pagerY, buttonWidth, pagerHeight);
        var next = new Rectangle(area.Right - buttonWidth, pagerY, buttonWidth, pagerHeight);
        return new TrackTable(heading, rows, previous, next, rowHeight, capacity);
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

    private void Scroll(int amount) => firstRow = Math.Clamp(firstRow + amount, 0, Math.Max(0, entries.Length - libraryTable.Capacity));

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
        else if (selectedRow >= firstRow + libraryTable.Capacity)
            Scroll(selectedRow - firstRow - libraryTable.Capacity + 1);
    }

    private void Toggle()
    {
        if (playback.Song is not null)
            playback.TogglePause();
        else if (IsLibraryPage && !accountOpen && SelectedEntry?.Song is { CanPlay: true } song)
            PlaySong(song);
    }

    private LibraryEntry? SelectedEntry => selectedRow >= 0 && selectedRow < entries.Length ? entries[selectedRow] : null;

    private void UseSelected()
    {
        LibraryEntry? entry = SelectedEntry;
        if (entry?.Song is { } song)
            PlaySong(song);
        else if (entry?.Playlist is { } playlist)
            OpenPlaylist(playlist);
    }

    private void PlaySong(MusicSong song)
    {
        if (playback.IsListening)
        {
            OpenTogether();
            return;
        }
        if (CanStream && song.CanPlay)
        {
            dragPosition = null;
            notice = null;
            if (view == LibraryView.PlaylistTracks)
                playback.PlayPlaylist(PlaylistSongs(), song, openedPlaylist?.Id ?? 0);
            else
                playback.Play(song);
        }
        else
            notice = IsLocal ? "local.audio-error" : "online.unavailable";
    }

    private void PlayAll()
    {
        if (playback.IsListening)
        {
            OpenTogether();
            return;
        }
        if (request is not null || !hasPlayableTracks)
            return;

        dragPosition = null;
        notice = null;
        playback.PlayPlaylist(PlaylistSongs(), playlistId: openedPlaylist?.Id ?? 0);
    }

    private IEnumerable<MusicSong> PlaylistSongs() => entries.Select(entry => entry.Song).OfType<MusicSong>();

    private void ShowSearch()
    {
        if (view == LibraryView.Search)
            return;

        CancelRequest();
        view = LibraryView.Search;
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
        MusicPlaylist? previous = openedPlaylist;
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
            MusicPlaylist[] playlists = await catalog.GetAccountPlaylistsAsync(token).ConfigureAwait(false);
            return playlists.Select(playlist => new LibraryEntry(playlist.Name, Playlist: playlist)).ToArray();
        }, IsLocal ? "local.loading" : "playlists.importing");
    }

    private void OpenPlaylist(MusicPlaylist playlist)
    {
        view = LibraryView.PlaylistTracks;
        openedPlaylist = playlist;
        StartRequest(async token =>
        {
            MusicSong[] songs = await catalog.GetPlaylistSongsAsync(playlist, token).ConfigureAwait(false);
            return SongEntries(songs);
        }, "playlists.loading-tracks");
    }

    private void Search()
    {
        string query = searchBox.Text.Trim();
        if (query.Length == 0)
        {
            FocusSearch();
            return;
        }

        ReleaseSearchFocus();
        searchResult = null;
        StartRequest(async token =>
        {
            MusicSong[] songs = await catalog.SearchAsync(query, token).ConfigureAwait(false);
            return SongEntries(songs);
        }, "online.searching");
    }

    private static LibraryEntry[] SongEntries(MusicSong[] songs) =>
        songs.Select(song => new LibraryEntry(song.Label, Song: song)).ToArray();

    private void ShowResult(LibraryResult result)
    {
        string? status = result.Error;
        if (status is null && result.Entries.Length == 0)
        {
            status = view switch
            {
                LibraryView.Search => "online.no-results",
                LibraryView.AccountPlaylists => IsLocal ? "local.empty" : "playlists.empty",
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
        catch (MusicServiceException error)
        {
            return new LibraryResult(Array.Empty<LibraryEntry>(), error.MessageKey);
        }
        catch (OperationCanceledException)
        {
            return new LibraryResult(Array.Empty<LibraryEntry>());
        }
        catch (Exception error)
        {
            warn($"Could not read music library results ({error.GetType().Name}).");
            return new LibraryResult(Array.Empty<LibraryEntry>(), IsLocal ? "local.read-error" : "online.request-error");
        }
    }

    private void CancelRequest()
    {
        requestCancellation?.Cancel();
        requestCancellation?.Dispose();
        requestCancellation = null;
        request = null;
    }

    private void PositionSearchBox()
    {
        Rectangle input = GardenLanding ? homeField : searchField;
        searchBox.X = input.X;
        searchBox.Y = input.Y;
        searchBox.Width = input.Width;
    }

    private void FocusSearch()
    {
        PositionSearchBox();
        searchBox.SelectMe();
    }

    private void ReleaseSearchFocus()
    {
        searchBox.Selected = false;
        if (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, searchBox))
            Game1.keyboardDispatcher.Subscriber = null;
    }

    private static double FractionAt(Rectangle slider, int x) =>
        Math.Clamp((double)(x - slider.X - 8) / Math.Max(1, slider.Width - 16), 0, 1);

    private void DrawButton(SpriteBatch b, Rectangle rect, string label, bool enabled, bool primary = false)
    {
        bool highlighted = enabled && rect.Contains(hover);
        if (gardenMode)
        {
            Rectangle face = DrawWoodKey(b, rect, primary && enabled ? KeyFinish.Jade : KeyFinish.Oak, highlighted);
            text.DrawSignLabel(b, label, face, !enabled ? MutedInk : primary ? Cream : Ink, Math.Clamp(rect.Height * 4 / 9, 12, 19));
            return;
        }
        Color fill = !enabled ? TrackBackground : primary ? (highlighted ? AccentHover : Accent) : highlighted ? HoverBackground : TrackBackground;
        FillRounded(b, rect, fill, 8);
        if (IsLocal && rect.Width < 80)
        {
            rect.Inflate(-3, 0);
            text.DrawSignLabel(b, label, rect, primary && enabled ? Color.White : enabled ? Ink : MutedInk, 14);
            return;
        }
        DrawLabel(b, label, new Rectangle(rect.X + 4, rect.Y, rect.Width - 8, rect.Height),
            primary && enabled ? Color.White : enabled ? Ink : MutedInk, 0.90f, centered: true, shrinkToFit: !ShowSidebar || IsKuGou || IsLocal);
    }

    private void DrawLabel(SpriteBatch b, string source, Rectangle rect, Color color, float scale = 1, bool centered = false, bool shrinkToFit = false)
        => text.DrawLabel(b, source, rect, color, scale, centered, shrinkToFit);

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

    private static void DrawStroke(SpriteBatch b, Vector2 from, Vector2 to, Color color)
    {
        Vector2 delta = to - from;
        b.Draw(Game1.staminaRect, from, new Rectangle(0, 0, 1, 1), color,
            MathF.Atan2(delta.Y, delta.X), new Vector2(0, 0.5f), new Vector2(delta.Length(), 2), SpriteEffects.None, 0);
    }

    private static string FormatTime(long milliseconds)
    {
        long seconds = milliseconds / 1000;
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private string T(string key) => translations.Get(key).ToString();

    private enum PlayerPage { Home, Search, Playlists, Settings }
    private enum CinematicControl { Mode, EntryAnimation }
    private enum LibraryView { Search, AccountPlaylists, PlaylistTracks }
    private sealed record LibraryEntry(string Label, MusicSong? Song = null, MusicPlaylist? Playlist = null);
    private sealed record LibraryResult(LibraryEntry[] Entries, string? Error = null);

    private readonly record struct TrackTable(Rectangle Header, Rectangle Rows, Rectangle Previous, Rectangle Next,
        int RowHeight, int Capacity)
    {
        public Rectangle Row(int index) => new(Rows.X, Rows.Y + index * RowHeight, Rows.Width, RowHeight - 1);

        public int? HitRow(int x, int y)
        {
            if (!Rows.Contains(x, y))
                return null;
            int index = (y - Rows.Y) / RowHeight;
            return Row(index).Contains(x, y) ? index : null;
        }
    }
}

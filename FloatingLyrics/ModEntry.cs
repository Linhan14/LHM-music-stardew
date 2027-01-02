using System.Runtime.InteropServices;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;

namespace FloatingLyrics;

public sealed partial class ModEntry : Mod
{
    private const float CinematicEntryMs = 650;

    private MusicPlayback? playback;
    private NeteaseWeb? web;
    private QqMusicWeb? qqWeb;
    private KuGouAccount? kuGouLiteAccount;
    private KuGouAccount? kuGouMusicAccount;
    private IReadOnlyDictionary<MusicProvider, MusicService>? services;
    private LyricRenderer? renderer;
    private GameText? text;
    private ModConfig? config;
    private bool? hudBeforeCinematic;
    private float cinematicEntryElapsedMs;
    private readonly IdleTransition idle = new();
    private IdleCamera? idleCamera;
    private IdleClock? idleClock;
    private IdleLyrics? idleLyrics;
    private bool inputThisTick;
    private bool buttonsHeld;
    private bool restoreIdleHud;
    private bool followHintShown;

    private bool CinematicActive => hudBeforeCinematic.HasValue;
    private IClickableMenu? MenuWithLyrics
    {
        get
        {
            if (!config!.ShowLyricsInGameMenu)
                return null;

            var menu = Game1.activeClickableMenu;
            return menu switch
            {
                GameMenu or ShopMenu or StorageContainer => menu,
                PurchaseAnimalsMenu { onFarm: false, namingAnimal: false } => menu,
                // ItemGrabMenu also handles gifts, overflow and the shipping bin.
                ItemGrabMenu { shippingBin: false } grab when
                    grab.source is ItemGrabMenu.source_chest or ItemGrabMenu.source_fishingChest ||
                    grab.sourceItem is Chest || grab.context is Chest => menu,
                _ => null
            };
        }
    }
    private static bool CanShowCinematic => Context.IsPlayerFree && !Game1.eventUp && Game1.currentMinigame is null;

    public override void Entry(IModHelper helper)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            Monitor.Log("LHM music requires the 64-bit Windows edition of Stardew Valley.", LogLevel.Warn);
            return;
        }

        ModConfig settings = helper.ReadConfig<ModConfig>();
        config = settings;
        text = new GameText();
        web = new NeteaseWeb();
        qqWeb = new QqMusicWeb();
        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LHM music");
        string loaderDirectory = Path.Combine(helper.DirectoryPath, "assets", "webview2");
        var netEaseAccount = new NeteaseAccount(web, Path.Combine(appData, "NetEase", "session.dat"), loaderDirectory, LogWarning);
        var qqAccount = new QqMusicAccount(qqWeb, Path.Combine(appData, "QQMusic", "session.dat"), LogWarning);
        kuGouLiteAccount = new KuGouAccount(MusicProvider.KuGouLite, appData, LogWarning);
        kuGouMusicAccount = new KuGouAccount(MusicProvider.KuGouMusic, appData, LogWarning);
        services = new Dictionary<MusicProvider, MusicService>
        {
            [MusicProvider.NetEase] = new(netEaseAccount, new NeteaseCatalog(web, netEaseAccount)),
            [MusicProvider.QqMusic] = new(qqAccount, new QqMusicCatalog(qqWeb, qqAccount, LogWarning)),
            [MusicProvider.KuGouLite] = new(kuGouLiteAccount, new KuGouCatalog(kuGouLiteAccount)),
            [MusicProvider.KuGouMusic] = new(kuGouMusicAccount, new KuGouCatalog(kuGouMusicAccount)),
            [MusicProvider.Local] = new(null, new LocalMusicCatalog(Path.Combine(appData, "Local", "playlists.json")))
        };
        var lyrics = new LyricTransition(() => settings.ResolveParticleSeason(Game1.Date.Season));
        IMusicCatalog? initialCatalog = services.GetValueOrDefault(settings.Provider)?.Catalog;
        playback = new MusicPlayback(initialCatalog, settings.AnimateLyrics, lyrics, LogWarning)
        {
            Volume = settings.PlaybackVolume
        };
        together = new TogetherSession(playback, SignedInProvider, TogetherPeers, SendTogether, NotifyTogether);
        renderer = new LyricRenderer(helper.GameContent, LogWarning);
        idleCamera = new IdleCamera(ModManifest.UniqueID, LogWarning);
        idleClock = new IdleClock(ModManifest.UniqueID, idle, settings, LogWarning);

        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.Events.Input.CursorMoved += OnCursorMoved;
        helper.Events.Input.MouseWheelScrolled += OnWheelScrolled;
        helper.Events.Player.Warped += OnWarped;
        helper.Events.Display.WindowResized += OnWindowResized;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.Multiplayer.ModMessageReceived += OnTogetherMessage;
        helper.Events.Multiplayer.PeerDisconnected += OnTogetherDisconnect;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Display.RenderedActiveMenu += OnRenderedActiveMenu;
        helper.Events.Display.Rendered += OnRendered;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetIdle();
            idleClock?.Dispose();
            idleCamera?.Dispose();
            EndCinematicMode(restoreHud: Context.IsWorldReady);
            playback?.Dispose();
            web?.Dispose();
            qqWeb?.Dispose();
            kuGouLiteAccount?.Dispose();
            kuGouMusicAccount?.Dispose();
            renderer?.Dispose();
            text?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!Context.IsWorldReady || Context.ScreenId != 0)
            return;

        // Capture edits before player shortcuts and the game's number-row bindings.
        if (Game1.activeClickableMenu is PlayerMenu menu &&
            (menu.TryCaptureShortcut(e.Button) || menu.TryCaptureColorInput(e.Button) || menu.TryCaptureIdleInput(e.Button)))
        {
            Helper.Input.Suppress(e.Button);
            return;
        }

        if ((Game1.keyboardDispatcher.Subscriber?.Selected == true || Game1.activeClickableMenu is PlayerMenu { EditingNumber: true }) &&
            e.Button.TryGetKeyboard(out _) && e.Button is not (>= SButton.F1 and <= SButton.F24))
            return;

        if (e.Button == config!.OpenMenuKey)
        {
            TogglePlayerMenu(e.Button);
            return;
        }

        if (Helper.Input.IsSuppressed(e.Button))
            return;

        if (e.Button == SButton.F4 && CinematicActive && CanShowCinematic)
        {
            // Leave the HUD hidden for the original F4 toggle.
            EndCinematicMode(restoreHud: false);
            return;
        }

        if (e.Button == config.CinematicModeKey && config.HasCinematicShortcut &&
            (CanShowCinematic || Game1.activeClickableMenu is PlayerMenu { CanUseCinematicShortcut: true }))
        {
            Helper.Input.Suppress(e.Button);
            ToggleCinematicMode();
        }
    }

    private void TogglePlayerMenu(SButton button)
    {
        if (Game1.activeClickableMenu is PlayerMenu menu)
        {
            Helper.Input.Suppress(button);
            menu.exitThisMenu();
        }
        else if (Context.IsPlayerFree)
        {
            Helper.Input.Suppress(button);
            Game1.activeClickableMenu = new PlayerMenu(playback!, renderer!, text!, Helper.Translation, services!, config!,
                SaveProvider, SaveStyle, SaveParticleStyle, SaveVolume, CinematicActive, ToggleCinematicMode, SaveCinematicEntry,
                SaveShowLyricsInGameMenu, SaveHideLyricsDuringCutscenes, SavePauseMusicDuringCutscenes,
                SaveShortcuts, SaveIdleSettings, LogWarning, together);
        }
    }

    private void ToggleCinematicMode()
    {
        if (Game1.activeClickableMenu is PlayerMenu menu)
            menu.exitThisMenu(playSound: false);

        if (hudBeforeCinematic.HasValue)
            EndCinematicMode(restoreHud: true);
        else if (CanShowCinematic)
        {
            ResetIdle();
            hudBeforeCinematic = Game1.displayHUD;
            Game1.displayHUD = false;
            cinematicEntryElapsedMs = config!.AnimateCinematicEntry ? 0 : CinematicEntryMs;
            renderer!.ResetWorldPositions();
        }
    }

    private void EndCinematicMode(bool restoreHud)
    {
        if (hudBeforeCinematic is not { } previousHud)
            return;

        if (restoreHud)
            Game1.displayHUD = previousHud;
        hudBeforeCinematic = null;
        cinematicEntryElapsedMs = 0;
        renderer!.ResetWorldPositions();
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (Context.ScreenId != 0)
            return;
        RestoreIdleHud();
        if (!Context.IsWorldReady)
        {
            ResetIdle();
            return;
        }
        bool preferJapanese = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ja;
        double elapsedMs = Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds;
        if (CinematicActive && CanShowCinematic)
        {
            Game1.displayHUD = false;
            cinematicEntryElapsedMs = Math.Min(CinematicEntryMs, cinematicEntryElapsedMs + (float)elapsedMs);
        }
        var layout = new LyricLayout(LyricRenderer.LineWidth(Game1.viewport.Width), config!.Style.FontSize, preferJapanese);
        playback!.Update(elapsedMs, layout, CinematicActive, pauseForCutscene: config.PauseMusicDuringCutscenes && Game1.eventUp);
        together?.Update();
        if (config.Provider == MusicProvider.Follow && !followHintShown && playback.Status == PlaybackStatus.Playing &&
            !playback.HasFollowTimeline && (playback.FollowVersions.Length > 1 || playback.HasFollowLyrics) &&
            !CinematicActive && !idle.Active && !Game1.eventUp && Game1.displayHUD && Context.IsPlayerFree)
        {
            string hint = playback.FollowVersions.Length > 1 ? "follow.version-hint" : "follow.sync-hint";
            Game1.showGlobalMessage(Helper.Translation.Get(hint, new { key = config.OpenMenuKey.ToString() }));
            followHintShown = true;
        }
        UpdateIdle(elapsedMs);
        renderer!.Update(Game1.player, playback.Lyrics, elapsedMs);
        text!.TrimCache();
    }

    private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
    {
        if (Context.ScreenId != 0)
            return;
        inputThisTick = true;
        buttonsHeld = e.Pressed.Any() || e.Held.Any();
    }

    private void OnCursorMoved(object? sender, CursorMovedEventArgs e)
    {
        if (Context.ScreenId == 0 && e.OldPosition.ScreenPixels != e.NewPosition.ScreenPixels)
            inputThisTick = true;
    }

    private void OnWheelScrolled(object? sender, MouseWheelScrolledEventArgs e)
    {
        if (Context.ScreenId == 0)
            inputThisTick = true;
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        if (Context.ScreenId == 0 && e.IsLocalPlayer)
            ResetIdle();
    }

    private void OnWindowResized(object? sender, WindowResizedEventArgs e)
    {
        if (Context.ScreenId == 0)
            ResetIdle();
    }

    private void UpdateIdle(double elapsedMs)
    {
        bool input = inputThisTick || buttonsHeld;
        inputThisTick = false;
        // Let the camera ease back underneath a menu, but hand scripted camera movement back immediately.
        bool menuOpen = Game1.activeClickableMenu is not null;
        if (!config!.EnableIdleMode || CinematicActive || (menuOpen && !idle.Active) || Game1.eventUp ||
            Game1.dialogueUp || Game1.currentMinigame is not null || Game1.currentLocation is null || !Game1.displayFarmer ||
            Game1.viewportFreeze || Game1.isViewportOnCustomPath() || Game1.isWarping || Game1.fadeToBlack ||
            Game1.panMode || Game1.HostPaused || Game1.game1.takingMapScreenshot)
        {
            ResetIdle();
            return;
        }

        MusicPlayback music = playback!;
        bool following = config.Provider == MusicProvider.Follow;
        bool playing = music.Status == PlaybackStatus.Playing && music.Timeline.Verses.Count > 0 &&
            (!following || (music.HasFollowTimeline && music.PositionMs < music.DurationMs));
        bool loading = music.WantsPlaying && (following ? music.MatchingLyrics : music.LoadingLyrics);
        bool busy = menuOpen || !Context.CanPlayerMove || Game1.player.isMoving() || Game1.freezeControls;
        bool wasActive = idle.Active;
        idle.Update(elapsedMs, config.IdleDelaySeconds, input || busy, playing, loading);
        if (!idle.Active)
        {
            if (wasActive || idleLyrics is not null)
                ResetIdle();
            return;
        }

        idleCamera!.SetView(idle.Camera, config.IdlePlayerOnRight);
        if (idle.CaptionOpacity <= 0)
            renderer!.ResetWorldPositions();
        bool paused = music.Status == PlaybackStatus.Paused || (music.Status == PlaybackStatus.Opening && !music.WantsPlaying);
        if (paused || (following && !playing))
        {
            // Clear the enlarged captions immediately while the camera eases back.
            idleLyrics?.Dispose();
            idleLyrics = null;
            return;
        }
        idleLyrics ??= new IdleLyrics();
        int rows = IdleLyrics.VisibleRows(Game1.game1.localMultiplayerWindow.Height, config.LyricFontSize);
        idleLyrics.Update(music.Timeline, music.Song?.Title ?? "", music.PositionMs, (float)elapsedMs, rows,
            config.ResolveParticleSeason(Game1.Date.Season), config.AnimateLyrics && idle.PanelOpacity > 0, idle.Leaving,
            music.Lyrics.SungFraction);
    }

    private void RestoreIdleHud()
    {
        if (restoreIdleHud)
        {
            Game1.displayHUD = true;
            restoreIdleHud = false;
        }
    }

    private void ResetIdle()
    {
        RestoreIdleHud();
        idle.Reset();
        idleCamera?.Reset();
        idleLyrics?.Dispose();
        idleLyrics = null;
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        if (Context.ScreenId == 0 && config!.Provider == MusicProvider.Follow)
        {
            followHintShown = false;
            playback!.SelectFollow();
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        if (Context.ScreenId == 0)
        {
            ResetIdle();
            buttonsHeld = inputThisTick = false;
            EndCinematicMode(restoreHud: false);
            together?.Leave();
            togetherSupport.Clear();
            playback!.Stop();
            renderer!.Clear();
            text!.ClearCache();
        }
    }

    private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (CinematicActive || !Context.IsWorldReady || Context.ScreenId != 0)
            return;

        if ((config!.HideLyricsDuringCutscenes && Game1.eventUp) || MenuWithLyrics is not null)
        {
            // Resume beside the farmer without leaving a second caption or old particles behind the menu.
            renderer!.ResetWorldPositions();
            return;
        }

        if (idle.Active && !Game1.game1.takingMapScreenshot)
        {
            // Only mask the HUD for this draw, so F4 and other mods keep their own state.
            if (idle.Camera > 0 && Game1.displayHUD)
            {
                restoreIdleHud = true;
                Game1.displayHUD = false;
            }
            if (idle.CaptionOpacity <= 0)
                return;
        }
        if (Game1.displayFarmer && !(config.PinLyricsToBottom && Game1.game1.takingMapScreenshot))
            renderer!.Draw(e.SpriteBatch, Game1.player, playback!.Lyrics, config.Style, idle.CaptionOpacity);
    }

    private void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
    {
        if (Context.ScreenId != 0 || !Context.IsWorldReady || MenuWithLyrics is not { } menu ||
            Game1.game1.takingMapScreenshot || playback!.Status != PlaybackStatus.Playing ||
            (Game1.eventUp && (config!.HideLyricsDuringCutscenes || config.PauseMusicDuringCutscenes)))
            return;

        renderer!.DrawMenuLyrics(e.SpriteBatch, menu, playback.Lyrics, config!.Style);
    }

    private void OnRendered(object? sender, RenderedEventArgs e)
    {
        if (Context.ScreenId != 0)
            return;
        RestoreIdleHud();
        if ((!CinematicActive && !idle.Active) || !CanShowCinematic || Game1.game1.takingMapScreenshot)
            return;
        int screenHeight = Context.IsSplitScreen
            ? Game1.game1.localMultiplayerWindow.Height
            : e.SpriteBatch.GraphicsDevice.PresentationParameters.BackBufferHeight;
        if (CinematicActive)
            renderer!.DrawCinematic(e.SpriteBatch, playback!.Lyrics, config!.Style, screenHeight,
                cinematicEntryElapsedMs / CinematicEntryMs);
        else
            idleLyrics?.Draw(renderer!, e.SpriteBatch, idle, config!, screenHeight, idleCamera!.LyricsOnLeft);
    }

    private void SaveIdleSettings(IdleSettings settings)
    {
        if (config!.Idle == settings)
            return;
        config.Idle = settings;
        WriteConfig("idle mode");
    }

    private void SaveCinematicEntry(bool enabled)
    {
        config!.AnimateCinematicEntry = enabled;
        if (!enabled && CinematicActive)
            cinematicEntryElapsedMs = CinematicEntryMs;
        WriteConfig("cinematic entry animation");
    }

    private void SaveShowLyricsInGameMenu(bool show)
    {
        config!.ShowLyricsInGameMenu = show;
        WriteConfig("lyrics in game menu");
    }

    private void SaveHideLyricsDuringCutscenes(bool hide)
    {
        config!.HideLyricsDuringCutscenes = hide;
        WriteConfig("lyrics during cutscenes");
    }

    private void SavePauseMusicDuringCutscenes(bool pause)
    {
        config!.PauseMusicDuringCutscenes = pause;
        WriteConfig("music during cutscenes");
    }

    private void SaveVolume(int level)
    {
        if (config!.PlaybackVolume == level)
            return;

        config.MusicMuted = level == 0;
        if (!config.MusicMuted)
            config.MusicVolume = level;
        WriteConfig("music volume");
    }

    private void SaveStyle(LyricStyle style)
    {
        if (config!.Style == style)
            return;
        if (config.PinLyricsToBottom != style.PinLyricsToBottom)
        {
            renderer!.ResetWorldPositions();
            playback!.Lyrics.ClearDissolves();
        }
        if (config.Style.FontSize != style.FontSize || config.Style.OutlineWidth != style.OutlineWidth)
            renderer!.Clear();
        config.Style = style;
        WriteConfig("lyric style");
    }

    private void SaveProvider(MusicProvider provider)
    {
        if (together is { Role: not TogetherRole.Invited })
            together.Leave();
        config!.Provider = provider;
        followHintShown = false;
        WriteConfig("music platform");
    }

    private void SaveParticleStyle(LyricParticleStyle style)
    {
        if (config!.ParticleStyle == style)
            return;
        config.ParticleStyle = style;
        if (!config.DissolveLyrics)
            playback!.Lyrics.ClearDissolves();
        WriteConfig("lyric particle effect");
    }

    private bool SaveShortcuts(SButton openMenu, SButton cinematic)
    {
        config!.OpenMenuKey = openMenu;
        config.CinematicModeKey = cinematic;
        return WriteConfig("shortcuts");
    }

    private bool WriteConfig(string setting)
    {
        try
        {
            Helper.WriteConfig(config!);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogWarning($"Could not save {setting} ({error.GetType().Name}).");
            return false;
        }
    }

    private void LogWarning(string message) => Monitor.Log(message, LogLevel.Warn);
}

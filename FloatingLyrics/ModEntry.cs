using System.Runtime.InteropServices;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace FloatingLyrics;

public sealed class ModEntry : Mod
{
    private const float CinematicEntryMs = 650;

    private MusicPlayback? playback;
    private NeteaseWeb? web;
    private QqMusicWeb? qqWeb;
    private KuGouLiteAccount? kuGouAccount;
    private IReadOnlyDictionary<MusicProvider, MusicService>? services;
    private LyricRenderer? renderer;
    private GameText? text;
    private ModConfig? config;
    private bool? hudBeforeCinematic;
    private float cinematicEntryElapsedMs;
    private readonly IdleTransition idle = new();
    private IdleCamera? idleCamera;
    private IdleLyrics? idleLyrics;
    private bool inputThisTick;
    private bool buttonsHeld;
    private bool restoreIdleHud;

    private bool CinematicActive => hudBeforeCinematic.HasValue;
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
        kuGouAccount = new KuGouLiteAccount(Path.Combine(appData, "KuGouLite", "session.dat"), LogWarning);
        services = new Dictionary<MusicProvider, MusicService>
        {
            [MusicProvider.NetEase] = new(netEaseAccount, new NeteaseCatalog(web, netEaseAccount)),
            [MusicProvider.QqMusic] = new(qqAccount, new QqMusicCatalog(qqWeb, qqAccount, LogWarning)),
            [MusicProvider.KuGouLite] = new(kuGouAccount, new KuGouLiteCatalog(kuGouAccount))
        };
        var lyrics = new LyricTransition(() => settings.ResolveParticleSeason(Game1.Date.Season));
        IMusicCatalog? initialCatalog = services.GetValueOrDefault(settings.Provider)?.Catalog;
        playback = new MusicPlayback(initialCatalog, settings.AnimateLyrics, lyrics, LogWarning)
        {
            Volume = settings.PlaybackVolume
        };
        renderer = new LyricRenderer(helper.GameContent, LogWarning);
        idleCamera = new IdleCamera(ModManifest.UniqueID, LogWarning);

        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.Events.Input.CursorMoved += OnCursorMoved;
        helper.Events.Input.MouseWheelScrolled += OnWheelScrolled;
        helper.Events.Player.Warped += OnWarped;
        helper.Events.Display.WindowResized += OnWindowResized;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Display.Rendered += OnRendered;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetIdle();
            idleCamera?.Dispose();
            EndCinematicMode(restoreHud: Context.IsWorldReady);
            playback?.Dispose();
            web?.Dispose();
            qqWeb?.Dispose();
            kuGouAccount?.Dispose();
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
                SaveHideLyricsDuringCutscenes, SaveShortcuts, SaveIdleSettings, LogWarning);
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
        playback!.Update(elapsedMs, layout, CinematicActive);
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
        bool playing = music.Status == PlaybackStatus.Playing && music.Timeline.Verses.Count > 0;
        bool busy = menuOpen || !Context.CanPlayerMove || Game1.player.isMoving() || Game1.freezeControls;
        idle.Update(elapsedMs, config.IdleDelaySeconds, input || busy, playing, music.LoadingLyrics);
        if (!idle.Active)
        {
            if (idleLyrics is not null)
                ResetIdle();
            return;
        }

        idleCamera!.SetView(idle.Camera, config.IdlePlayerOnRight);
        idleLyrics ??= new IdleLyrics();
        if (idle.CaptionOpacity <= 0)
            renderer!.ResetWorldPositions();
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

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        if (Context.ScreenId == 0)
        {
            ResetIdle();
            buttonsHeld = inputThisTick = false;
            EndCinematicMode(restoreHud: false);
            playback!.Stop();
            renderer!.Clear();
            text!.ClearCache();
        }
    }

    private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (CinematicActive || !Context.IsWorldReady || Context.ScreenId != 0)
            return;

        if (config!.HideLyricsDuringCutscenes && Game1.eventUp)
        {
            // Discard pre-cutscene positions and particle trails, but keep the lyric timeline running.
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
        if (Game1.displayFarmer)
            renderer!.Draw(e.SpriteBatch, Game1.player, playback!.Lyrics, config.Style, idle.CaptionOpacity);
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

    private void SaveHideLyricsDuringCutscenes(bool hide)
    {
        config!.HideLyricsDuringCutscenes = hide;
        WriteConfig("lyrics during cutscenes");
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
        if (config.Style.FontSize != style.FontSize || config.Style.OutlineWidth != style.OutlineWidth)
            renderer!.Clear();
        config.Style = style;
        WriteConfig("lyric style");
    }

    private void SaveProvider(MusicProvider provider)
    {
        config!.Provider = provider;
        WriteConfig("music platform");
    }

    private void SaveParticleStyle(LyricParticleStyle style)
    {
        if (config!.ParticleStyle == style)
            return;
        config.ParticleStyle = style;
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

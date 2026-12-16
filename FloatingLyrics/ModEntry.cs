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
    private MusicService? netEase;
    private MusicService? qqMusic;
    private LyricRenderer? renderer;
    private GameText? text;
    private ModConfig? config;
    private bool? hudBeforeCinematic;
    private float cinematicEntryElapsedMs;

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
        var netEaseAccount = new NeteaseAccount(web, Path.Combine(appData, "NetEase", "session.dat"),
            Path.Combine(helper.DirectoryPath, "assets", "webview2"), LogWarning);
        var qqAccount = new QqMusicAccount(qqWeb, Path.Combine(appData, "QQMusic", "session.dat"), LogWarning);
        netEase = new MusicService(netEaseAccount, new NeteaseCatalog(web, netEaseAccount));
        qqMusic = new MusicService(qqAccount, new QqMusicCatalog(qqWeb, qqAccount, LogWarning));
        var lyrics = new LyricTransition(() => settings.ResolveParticleSeason(Game1.Date.Season));
        IMusicCatalog initialCatalog = settings.Provider == MusicProvider.QqMusic ? qqMusic.Catalog : netEase.Catalog;
        playback = new MusicPlayback(initialCatalog, settings.AnimateLyrics, lyrics, LogWarning)
        {
            Volume = settings.PlaybackVolume
        };
        renderer = new LyricRenderer(helper.GameContent, LogWarning);

        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Display.Rendered += OnRendered;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            EndCinematicMode(restoreHud: Context.IsWorldReady);
            playback?.Dispose();
            web?.Dispose();
            qqWeb?.Dispose();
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
            (menu.TryCaptureShortcut(e.Button) || menu.TryCaptureColorInput(e.Button)))
        {
            Helper.Input.Suppress(e.Button);
            return;
        }

        if ((Game1.keyboardDispatcher.Subscriber?.Selected == true || Game1.activeClickableMenu is PlayerMenu { EditingColorValue: true }) &&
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
            Game1.activeClickableMenu = new PlayerMenu(playback!, renderer!, text!, Helper.Translation, netEase!, qqMusic!, config!,
                SaveProvider, SaveStyle, SaveParticleStyle, SaveVolume, CinematicActive, ToggleCinematicMode, SaveCinematicEntry,
                SaveHideLyricsDuringCutscenes, SaveShortcuts, LogWarning);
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
        if (Context.ScreenId == 0 && Context.IsWorldReady)
        {
            bool preferJapanese = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ja;
            double elapsedMs = Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds;
            if (CinematicActive && CanShowCinematic)
            {
                Game1.displayHUD = false;
                cinematicEntryElapsedMs = Math.Min(CinematicEntryMs, cinematicEntryElapsedMs + (float)elapsedMs);
            }
            var layout = new LyricLayout(LyricRenderer.LineWidth(Game1.viewport.Width), config!.Style.FontSize, preferJapanese);
            playback!.Update(elapsedMs, layout, CinematicActive);
            renderer!.Update(Game1.player, playback.Lyrics, elapsedMs);
            text!.TrimCache();
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        if (Context.ScreenId == 0)
        {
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

        if (Game1.displayFarmer)
            renderer!.Draw(e.SpriteBatch, Game1.player, playback!.Lyrics, config.Style);
    }

    private void OnRendered(object? sender, RenderedEventArgs e)
    {
        if (CinematicActive && Context.ScreenId == 0 && CanShowCinematic)
        {
            int screenHeight = Context.IsSplitScreen
                ? Game1.game1.localMultiplayerWindow.Height
                : e.SpriteBatch.GraphicsDevice.PresentationParameters.BackBufferHeight;
            renderer!.DrawCinematic(e.SpriteBatch, playback!.Lyrics, config!.Style, screenHeight,
                cinematicEntryElapsedMs / CinematicEntryMs);
        }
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

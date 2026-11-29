using System.Runtime.InteropServices;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace FloatingLyrics;

public sealed class ModEntry : Mod
{
    private MusicPlayback? playback;
    private NeteaseWeb? web;
    private QqMusicWeb? qqWeb;
    private MusicService? netEase;
    private MusicService? qqMusic;
    private LyricRenderer? renderer;
    private GameText? text;
    private ModConfig? config;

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
        playback = new MusicPlayback(initialCatalog, settings.AnimateLyrics, lyrics, LogWarning);
        renderer = new LyricRenderer(helper.GameContent, LogWarning);

        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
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
        if (e.Button != config!.OpenMenuKey || !Context.IsWorldReady || Context.ScreenId != 0)
            return;

        if (Game1.activeClickableMenu is PlayerMenu menu)
        {
            Helper.Input.Suppress(e.Button);
            menu.exitThisMenu();
        }
        else if (Context.IsPlayerFree)
        {
            Helper.Input.Suppress(e.Button);
            Game1.activeClickableMenu = new PlayerMenu(playback!, renderer!, text!, Helper.Translation, netEase!, qqMusic!, config,
                SaveProvider, SaveGlow, SaveParticleStyle, LogWarning);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (Context.ScreenId == 0 && Context.IsWorldReady)
        {
            bool preferJapanese = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ja;
            double elapsedMs = Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds;
            playback!.Update(elapsedMs, LyricRenderer.LineWidth(Game1.viewport.Width), preferJapanese);
            renderer!.Update(Game1.player, playback.Lyrics, elapsedMs);
            text!.TrimCache();
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        if (Context.ScreenId == 0)
        {
            playback!.Stop();
            renderer!.Clear();
            text!.ClearCache();
        }
    }

    private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (Context.IsWorldReady && Context.ScreenId == 0 && Game1.displayFarmer)
            renderer!.Draw(e.SpriteBatch, Game1.player, playback!.Lyrics, config!.LyricGlow);
    }

    private void SaveGlow(int level)
    {
        if (config!.LyricGlow == level)
            return;
        config.LyricGlow = level;
        WriteConfig("lyric glow");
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

    private void WriteConfig(string setting)
    {
        try
        {
            Helper.WriteConfig(config!);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogWarning($"Could not save {setting} ({error.GetType().Name}).");
        }
    }

    private void LogWarning(string message) => Monitor.Log(message, LogLevel.Warn);
}

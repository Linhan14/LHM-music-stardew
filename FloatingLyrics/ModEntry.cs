using System.Runtime.InteropServices;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace FloatingLyrics;

public sealed class ModEntry : Mod
{
    private NeteasePlayback? playback;
    private NeteaseCatalog? catalog;
    private NeteaseWeb? web;
    private NeteaseAccount? account;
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

        config = helper.ReadConfig<ModConfig>();
        text = new GameText();
        web = new NeteaseWeb();
        string session = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LHM music", "NetEase", "session.dat");
        account = new NeteaseAccount(web, session, Path.Combine(helper.DirectoryPath, "assets", "webview2"), LogWarning);
        catalog = new NeteaseCatalog(web, account);
        playback = new NeteasePlayback(catalog, config.AnimateLyrics, LogWarning);
        renderer = new LyricRenderer();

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
            Game1.activeClickableMenu = new PlayerMenu(playback!, text!, Helper.Translation, catalog!, account!, config, SaveGlow, LogWarning);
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
        try
        {
            Helper.WriteConfig(config);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogWarning($"Could not save lyric glow ({error.GetType().Name}).");
        }
    }

    private void LogWarning(string message) => Monitor.Log(message, LogLevel.Warn);
}

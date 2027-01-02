using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private Color Ink => gardenMode ? new(79, 39, 19) : new(37, 39, 51);
    private Color MutedInk => gardenMode ? new(112, 67, 34) : new(92, 98, 114);
    private Color Surface => gardenMode ? new(255, 238, 192) : Color.White;
    private Color TrackBackground => gardenMode ? new(255, 222, 156) : new(246, 247, 249);
    private Color RowLine => gardenMode ? new(213, 161, 95) : new(232, 233, 238);
    private static readonly Color ErrorInk = new(160, 39, 63);
    private static readonly Palette SignInTheme = new(new(53, 98, 160), new(39, 77, 133), new(234, 242, 253), new(246, 249, 254), new(220, 232, 250));
    private static readonly Palette NetEaseTheme = new(new(175, 57, 85), new(143, 38, 64), new(251, 232, 236), new(255, 246, 247), new(241, 220, 226));
    private static readonly Palette QqTheme = new(new(40, 119, 84), new(29, 96, 66), new(225, 243, 232), new(243, 250, 245), new(216, 235, 222));

    private Rectangle panel;
    private Rectangle sidebar;
    private Rectangle brand;
    private Rectangle switchPlatform;
    private Rectangle searchTab;
    private Rectangle playlistTab;
    private Rectangle settingsTab;
    private Rectangle settingsButton;
    private Rectangle cinematicShortcut;
    private Rectangle cinematicAction;
    private Rectangle cinematicEntrySetting;
    private Rectangle close;
    private Rectangle main;
    private Rectangle pageTitle;
    private Rectangle pageBody;
    private bool stackedNavigation;

    private bool ShowSidebar => !choosingProvider && SignedIn;
    private bool ShowPlaybackBar => CanStream || (IsFollowing && gardenMode);
    private Palette Theme => gardenMode ? GardenTheme : choosingProvider ? SignInTheme
        : config.Provider switch
        {
            MusicProvider.QqMusic => QqTheme,
            MusicProvider.KuGouLite or MusicProvider.KuGouMusic or MusicProvider.Follow => SignInTheme,
            MusicProvider.Local => QqTheme,
            _ => NetEaseTheme
        };
    private Color Accent => Theme.Accent;
    private Color AccentHover => Theme.Strong;
    private Color PlayingBackground => Theme.Tint;
    private Color HoverBackground => Theme.Rail;
    private Color Line => Theme.Edge;

    private void Layout()
    {
        int viewWidth = Game1.uiViewport.Width;
        int viewHeight = Game1.uiViewport.Height;
        gardenMode = ShowSidebar && (CanStream || IsFollowing) && !gardenUnavailable && viewWidth >= 600 && viewHeight >= 340;
        if (EnteringGarden)
        {
            if (gardenMode)
                scanScene = ScanBounds();
            else
                ReleaseProviderScene();
        }
        if (gardenMode)
        {
            // Leave space for foliage beyond the board, including the trailing stems.
            float scale = Math.Min(1f, Math.Min(viewWidth / 1192f, viewHeight / 704f));
            width = (int)MathF.Round(GardenArt.Width * scale);
            height = (int)MathF.Round(GardenArt.Height * scale);
        }
        else
        {
            width = Math.Clamp(viewWidth - 24, 1, ShowingLoginScene ? (int)(992 * MapleZoom) : 992);
            height = Math.Clamp(viewHeight - 24, 1, ShowingLoginScene ? (int)(MapleBaseHeight * MapleZoom) : 552);
        }
        xPositionOnScreen = (viewWidth - width) / 2;
        yPositionOnScreen = (viewHeight - height) / 2;
        panel = new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height);
        close = new Rectangle(panel.Right - 48, panel.Y + 8, 40, 40);
        int buttonWidth = Math.Min(108, panel.Width / 4);
        settingsButton = new Rectangle(close.X - buttonWidth - 4, close.Y, buttonWidth, close.Height);
        if (ShowingLoginScene)
        {
            LayoutProviders();
            if (ShowingScanFrames)
                LayoutScan();
            return;
        }

        Rectangle footer = gardenMode ? LayoutGarden() : LayoutStandard();
        LayoutLibrary();
        LayoutSettings();
        if (ShowPlaybackBar)
            LayoutPlayback(footer);
        LayoutAccount();
        dragPosition = null;
        Scroll(0);
        KeepSelectionVisible();
        ScrollQueue(0);
    }

    private Rectangle LayoutStandard()
    {
        int footerHeight = CanStream ? (width >= 600 ? 90 : 108) : 0;
        var footer = new Rectangle(panel.X + 1, panel.Bottom - footerHeight - 1, panel.Width - 2, footerHeight);
        stackedNavigation = width < 540 && height >= 430;
        LayoutSidebar(footer.Y);

        int pad = width >= 680 ? 24 : 12;
        int mainX = stackedNavigation ? panel.X + 1 : sidebar.Right;
        int mainY = stackedNavigation ? sidebar.Bottom : panel.Y + 1;
        main = new Rectangle(mainX, mainY, panel.Right - mainX - 1, footer.Y - mainY);
        int titleRight = stackedNavigation ? main.Right - pad : close.X - 8;
        pageTitle = new Rectangle(main.X + pad, main.Y + 8, titleRight - main.X - pad, main.Height < 255 ? 36 : 44);
        int bodyY = pageTitle.Bottom + (main.Height < 255 ? 5 : 10);
        pageBody = new Rectangle(main.X + pad, bodyY, Math.Max(1, main.Width - 2 * pad), Math.Max(1, main.Bottom - pad - bodyY));

        return footer;
    }

    private void LayoutSidebar(int bottom)
    {
        int left = panel.X + 1;
        int top = panel.Y + 1;
        if (stackedNavigation)
        {
            sidebar = new Rectangle(left, top, panel.Width - 2, 92);
            int switchWidth = Math.Min(118, panel.Width / 3);
            switchPlatform = new Rectangle(close.X - switchWidth - 4, top + 7, switchWidth, 40);
            brand = new Rectangle(left + 10, switchPlatform.Y, switchPlatform.X - left - 14, 40);
            int column = (sidebar.Width - 32) / 3;
            searchTab = new Rectangle(left + 10, top + 48, column, 38);
            playlistTab = new Rectangle(searchTab.Right + 6, searchTab.Y, column, 38);
            settingsTab = new Rectangle(playlistTab.Right + 6, searchTab.Y, column, 38);
            return;
        }

        int railWidth = Math.Min(186, Math.Max(90, width / 4));
        sidebar = new Rectangle(left, top, railWidth, bottom - top);
        int navWidth = railWidth - 16;
        bool compact = sidebar.Height < 190;
        brand = new Rectangle(left + 8, top + (compact ? 4 : 8), navWidth, compact ? 30 : 42);
        switchPlatform = new Rectangle(brand.X, bottom - (compact ? 34 : 40), navWidth, compact ? 30 : 34);
        int gap = compact ? 1 : 3;
        int firstY = brand.Bottom + (compact ? 3 : 9);
        int navHeight = Math.Clamp((switchPlatform.Y - firstY - 2 * gap - 4) / 3, 1, 42);
        Rectangle Row(int index) => new(brand.X, firstY + index * (navHeight + gap), navWidth, navHeight);
        searchTab = Row(0);
        playlistTab = Row(1);
        settingsTab = Row(2);
    }

    private void DrawFrame(SpriteBatch b)
    {
        float dim = EnteringGarden ? EntryProgress(.18f, 2.55f) : 1;
        Fill(b, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * (.55f * dim));
        if (gardenMode && LoadGarden(b.GraphicsDevice))
        {
            DrawGarden(b);
            return;
        }
        var shadow = new Rectangle(panel.X, panel.Y + 6, panel.Width, panel.Height);
        FillRounded(b, shadow, Color.Black * 0.27f, 18);
        FillRounded(b, panel, Line, 18);
        Rectangle interior = panel;
        interior.Inflate(-1, -1);
        FillRounded(b, interior, Surface, 17);
    }

    private void DrawSidebar(SpriteBatch b)
    {
        if (gardenMode)
        {
            DrawGardenSidebar(b);
            return;
        }
        // Fill the rail to its divider while retaining the shell's outside corners.
        if (stackedNavigation)
        {
            FillRounded(b, sidebar, Theme.Rail, 17);
            Fill(b, new Rectangle(sidebar.X, sidebar.Bottom - 17, sidebar.Width, 17), Theme.Rail);
            Fill(b, new Rectangle(sidebar.X, sidebar.Bottom - 1, sidebar.Width, 1), Line);
        }
        else
        {
            FillRounded(b, new Rectangle(sidebar.X, sidebar.Y, sidebar.Width + 17, sidebar.Height), Theme.Rail, 17);
            if (CanStream)
                Fill(b, new Rectangle(sidebar.X, sidebar.Bottom - 17, sidebar.Width, 17), Theme.Rail);
            Fill(b, new Rectangle(sidebar.Right, sidebar.Top, 17, sidebar.Height), Surface);
            Fill(b, new Rectangle(sidebar.Right, sidebar.Top, 1, sidebar.Height), Line);
        }

        PlayerPage active = accountOpen ? PlayerPage.Home : page;
        DrawBrand(b, brand, T(ProviderLabel(config.Provider)), ProviderIcon(config.Provider), interactive: true, selected: accountOpen);
        if (IsFollowing)
        {
            DrawNavigation(b, searchTab, T("follow.now"), MenuIcon.Disc, active == PlayerPage.Home);
            DrawNavigation(b, playlistTab, T("follow.stop"), MenuIcon.Close, false);
        }
        else
        {
            DrawNavigation(b, searchTab, T("playlists.search-tab"), MenuIcon.Search, active == PlayerPage.Search);
            DrawNavigation(b, playlistTab, T("nav.playlists"), MenuIcon.Library, active == PlayerPage.Playlists);
        }
        DrawNavigation(b, settingsTab, T("nav.settings"), MenuIcon.Settings, active == PlayerPage.Settings);
        DrawNavigation(b, switchPlatform, T("provider.switch"), MenuIcon.Switch, false);
    }

    private void DrawNavigation(SpriteBatch b, Rectangle bounds, string label, MenuIcon icon, bool selected)
    {
        if (selected || bounds.Contains(hover))
            FillRounded(b, bounds, PlayingBackground, 8);
        if (selected)
            FillRounded(b, new Rectangle(bounds.X, bounds.Y + 8, 3, bounds.Height - 16), Accent, 2);
        Color color = selected ? AccentHover : MutedInk;
        if (bounds.Width < 112 || (IsFollowing && bounds.Width < 150) ||
            (stackedNavigation && bounds.Width < 144 && icon != MenuIcon.Switch))
        {
            bounds.Inflate(-5, 0);
            if (IsFollowing)
                text.DrawSignLabel(b, label, bounds, color, 15);
            else
                DrawLabel(b, label, bounds, color, 0.91f, centered: true, shrinkToFit: true);
            return;
        }
        DrawMenuIcon(b, icon, new Point(bounds.X + 17, bounds.Center.Y), color);
        DrawLabel(b, label, new Rectangle(bounds.X + 32, bounds.Y, bounds.Width - 36, bounds.Height), color, 0.91f,
            shrinkToFit: IsFollowing);
    }

    private void DrawBrand(SpriteBatch b, Rectangle bounds, string label, MenuIcon icon, bool interactive = false, bool selected = false)
    {
        if (interactive && (selected || bounds.Contains(hover)))
            FillRounded(b, bounds, PlayingBackground, 8);
        if (interactive && bounds.Width < (IsFollowing ? 150 : 110))
        {
            if (IsLocal || IsFollowing)
                text.DrawSignLabel(b, label, bounds, AccentHover, 15);
            else
                DrawLabel(b, label, bounds, AccentHover, .92f, centered: true, shrinkToFit: true);
            return;
        }
        int size = Math.Min(36, bounds.Width / 3);
        var mark = new Rectangle(bounds.X + 4, bounds.Center.Y - size / 2, size, size);
        FillRounded(b, mark, PlayingBackground, 10);
        DrawMenuIcon(b, icon, mark.Center, AccentHover);
        if (interactive || bounds.Width >= 112)
            DrawLabel(b, label, new Rectangle(mark.Right + 8, bounds.Y, bounds.Right - mark.Right - 10, bounds.Height),
                Ink, 1.03f, shrinkToFit: !interactive || IsFollowing);
    }

    private void DrawClose(SpriteBatch b)
    {
        bool hovered = close.Contains(hover);
        if (gardenMode)
        {
            Rectangle face = DrawWoodKey(b, close, KeyFinish.Russet, hovered);
            DrawMenuIcon(b, MenuIcon.Close, face.Center, Cream);
            return;
        }
        if (hovered)
            FillRounded(b, close, PlayingBackground, 8);
        DrawMenuIcon(b, MenuIcon.Close, close.Center, hovered ? AccentHover : MutedInk);
    }

    private void DrawHome(SpriteBatch b)
    {
        var mark = new Rectangle(main.Center.X - 22, main.Center.Y - 43, 44, 44);
        FillRounded(b, mark, PlayingBackground, 12);
        DrawMenuIcon(b, MenuIcon.Panel, mark.Center, AccentHover);
        var message = new Rectangle(pageBody.X, mark.Bottom + 8, pageBody.Width, 30);
        DrawLabel(b, T(stackedNavigation ? "menu.select-above" : "menu.select-left"), message, MutedInk, 0.95f, centered: true);
        if (sessionNotice is { } key)
        {
            message.Y = message.Bottom;
            DrawLabel(b, T(key), message, MutedInk, 0.82f, centered: true);
        }
    }

    private void DrawCinematicSettings(SpriteBatch b)
    {
        string key = config.CinematicModeKey.ToString();
        string hint = config.HasCinematicShortcut
            ? translations.Get(cinematicActive ? "cinematic.press-to-exit" : "cinematic.press-to-enter", new { key }).ToString()
            : config.CinematicModeKey == SButton.None
                ? T("cinematic.no-shortcut")
                : translations.Get("cinematic.key-in-use", new { key }).ToString();
        DrawLabel(b, hint, cinematicShortcut, MutedInk, 0.76f, shrinkToFit: true);
        DrawSettingAction(b, cinematicAction, T(cinematicActive ? "cinematic.exit" : "cinematic.enter"));

        DrawToggleRow(b, cinematicEntrySetting, T("cinematic.entry-animation"), config.AnimateCinematicEntry,
            settingsGroup == SettingsGroup.Cinematic && cinematicFocus == CinematicControl.EntryAnimation);
    }

    private static MenuIcon ProviderIcon(MusicProvider provider) => provider switch
    {
        MusicProvider.QqMusic or MusicProvider.Follow => MenuIcon.Wave,
        MusicProvider.Local => MenuIcon.Library,
        _ => MenuIcon.Music
    };

    private static void DrawMenuIcon(SpriteBatch b, MenuIcon icon, Point center, Color color)
    {
        int x = center.X;
        int y = center.Y;
        void Stroke(int x1, int y1, int x2, int y2) => DrawStroke(b, new Vector2(x + x1, y + y1), new Vector2(x + x2, y + y2), color);
        void Ring(int radius)
        {
            int corner = (int)MathF.Round(radius * 0.7f);
            Stroke(0, -radius, corner, -corner);
            Stroke(corner, -corner, radius, 0);
            Stroke(radius, 0, corner, corner);
            Stroke(corner, corner, 0, radius);
            Stroke(0, radius, -corner, corner);
            Stroke(-corner, corner, -radius, 0);
            Stroke(-radius, 0, -corner, -corner);
            Stroke(-corner, -corner, 0, -radius);
        }

        switch (icon)
        {
            case MenuIcon.Clock:
                Ring(8);
                Stroke(0, -5, 0, 0);
                Stroke(0, 0, 4, 2);
                break;
            case MenuIcon.Music:
                FillRounded(b, new Rectangle(x - 7, y + 2, 8, 6), color, 3);
                Stroke(0, 5, 0, -7);
                Stroke(0, -7, 6, -4);
                break;
            case MenuIcon.Wave:
                Stroke(-7, -2, -7, 2);
                Stroke(-3, -5, -3, 5);
                Stroke(1, -8, 1, 8);
                Stroke(5, -4, 5, 4);
                Stroke(9, -1, 9, 1);
                break;
            case MenuIcon.Search:
                Ring(5);
                Stroke(4, 4, 8, 8);
                break;
            case MenuIcon.Library:
                Stroke(-8, -6, 7, -6);
                Stroke(-8, -1, 1, -1);
                Stroke(-8, 4, -2, 4);
                Stroke(7, -6, 7, 4);
                FillRounded(b, new Rectangle(x + 2, y + 3, 6, 5), color, 2);
                break;
            case MenuIcon.Settings:
                Stroke(-8, -6, 8, -6);
                Stroke(-8, 0, 8, 0);
                Stroke(-8, 6, 8, 6);
                FillRounded(b, new Rectangle(x - 6, y - 8, 5, 5), color, 2);
                FillRounded(b, new Rectangle(x + 2, y - 2, 5, 5), color, 2);
                FillRounded(b, new Rectangle(x - 5, y + 4, 5, 5), color, 2);
                break;
            case MenuIcon.Glow:
                Stroke(-4, -5, -4, 8);
                Stroke(-10, 1, 2, 1);
                Stroke(6, -9, 6, -2);
                Stroke(3, -6, 9, -6);
                break;
            case MenuIcon.Leaf:
                Stroke(-7, 8, 1, 0);
                Stroke(-5, 5, -6, -1);
                Stroke(-6, -1, -1, -6);
                Stroke(-1, -6, 8, -7);
                Stroke(8, -7, 5, 1);
                Stroke(5, 1, 1, 5);
                Stroke(1, 5, -5, 5);
                break;
            case MenuIcon.Cinematic:
                Fill(b, new Rectangle(x - 9, y - 6, 18, 3), color);
                Fill(b, new Rectangle(x - 9, y + 3, 18, 3), color);
                Fill(b, new Rectangle(x - 9, y - 3, 2, 6), color);
                Fill(b, new Rectangle(x + 7, y - 3, 2, 6), color);
                break;
            case MenuIcon.Keyboard:
                Stroke(-9, -6, 9, -6);
                Stroke(9, -6, 9, 6);
                Stroke(9, 6, -9, 6);
                Stroke(-9, 6, -9, -6);
                for (int key = -6; key <= 6; key += 4)
                    Fill(b, new Rectangle(x + key - 1, y - 3, 2, 2), color);
                Stroke(-5, 2, 5, 2);
                break;
            case MenuIcon.Switch:
                Stroke(-8, -4, 8, -4);
                Stroke(4, -8, 8, -4);
                Stroke(8, -4, 4, 0);
                Stroke(8, 4, -8, 4);
                Stroke(-4, 0, -8, 4);
                Stroke(-8, 4, -4, 8);
                break;
            case MenuIcon.Disc:
                Ring(8);
                FillRounded(b, new Rectangle(x - 2, y - 2, 4, 4), color, 2);
                break;
            case MenuIcon.Panel:
                Stroke(-9, -7, 9, -7);
                Stroke(9, -7, 9, 7);
                Stroke(9, 7, -9, 7);
                Stroke(-9, 7, -9, -7);
                Stroke(-3, -7, -3, 7);
                break;
            case MenuIcon.Close:
                Stroke(-5, -5, 5, 5);
                Stroke(-5, 5, 5, -5);
                break;
            case MenuIcon.Chevron:
                Stroke(-2, -5, 3, 0);
                Stroke(3, 0, -2, 5);
                break;
        }
    }

    private readonly record struct Palette(Color Accent, Color Strong, Color Tint, Color Rail, Color Edge);
    private enum MenuIcon { Music, Wave, Search, Library, Settings, Glow, Leaf, Cinematic, Keyboard, Switch, Disc, Panel, Close, Chevron, Clock }
}

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private static readonly Palette GardenTheme = new(new(30, 109, 91), new(20, 76, 64),
        new(255, 226, 147), new(255, 235, 175), new(180, 110, 49));
    private static readonly Color Cream = new(255, 244, 201);
    private static readonly Color Brass = new(255, 196, 90);
    private static readonly Color ConsoleText = new(200, 230, 200);
    private static readonly Color SkyInk = new(17, 64, 110);
    // The flowering limb occupies the left of the sky. The entry mask and
    // hit targets share the right-hand opening in board coordinates.
    private static readonly Rectangle HomeOpening = new(576, 161, 462, 181);
    private static readonly Rectangle HomeNotice = new(292, HomeOpening.Bottom - 34, HomeOpening.Right - 292, 34);
    private enum KeyFinish { Oak, Jade, Brass, Russet, Maple }

    private GardenArt? garden;
    private bool gardenMode;
    private bool gardenUnavailable;
    private double recordTime;
    private Rectangle homeField;
    private Rectangle homeAction;
    private bool GardenLanding => gardenMode && !accountOpen && (page == PlayerPage.Home ||
        (page == PlayerPage.Search && entries.Length == 0 && request is null && notice is null));

    // Use the same projected edges for the artwork, text and hit testing.
    private Rectangle WoodRect(int x, int y, int w, int h)
    {
        int X(int value) => panel.X + (int)MathF.Round(value * panel.Width / (float)GardenArt.Width);
        int Y(int value) => panel.Y + (int)MathF.Round(value * panel.Height / (float)GardenArt.Height);
        return new Rectangle(X(x), Y(y), X(x + w) - X(x), Y(y + h) - Y(y));
    }

    private Rectangle LayoutGarden()
    {
        stackedNavigation = false;
        sidebar = WoodRect(29, 35, 186, 436);
        brand = WoodRect(37, 45, 170, 55);
        searchTab = WoodRect(37, 110, 170, 51);
        playlistTab = WoodRect(37, 163, 170, 51);
        settingsTab = WoodRect(37, 216, 170, 51);
        switchPlatform = WoodRect(43, 277, 158, 43);
        close = WoodRect(1030, 45, 44, 46);
        main = WoodRect(232, 36, 852, 431);
        pageTitle = WoodRect(258, 46, 765, 44);
        pageBody = WoodRect(258, 102, 800, 347);
        homeField = WoodRect(HomeOpening.X, HomeOpening.Y + 85, HomeOpening.Width - 122, 51);
        homeAction = WoodRect(HomeOpening.Right - 114, HomeOpening.Y + 83, 114, 57);
        return WoodRect(226, 498, 860, 83);
    }

    private void LayoutGardenPlayback()
    {
        playingBadge = WoodRect(-19, 356, 232, 232);
        playingTitle = WoodRect(246, 510, 190, 30);
        playingDetail = WoodRect(246, 540, 190, 28);
        modeButton = WoodRect(502, 505, 46, 44);
        previousTrack = WoodRect(561, 505, 46, 44);
        playPause = WoodRect(621, 502, 50, 50);
        nextTrack = WoodRect(685, 505, 46, 44);
        elapsedTime = WoodRect(454, 551, 55, 26);
        progress = WoodRect(509, 551, 273, 26);
        totalTime = WoodRect(782, 551, 55, 26);
        volumeButton = WoodRect(855, 518, 44, 44);
        volumeSlider = WoodRect(900, 518, 112, 44);
        queueButton = WoodRect(1021, 518, 50, 44);
    }

    private bool LoadGarden(GraphicsDevice device)
    {
        if (garden is not null && !garden.Board.IsDisposed && garden.Board.GraphicsDevice == device)
            return true;
        try
        {
            garden?.Dispose();
            garden = new GardenArt(device);
            return true;
        }
        catch (Exception error)
        {
            gardenUnavailable = true;
            warn($"Player artwork unavailable. Using compact controls. {error.Message}");
            Layout();
            return false;
        }
    }

    private void DrawGarden(SpriteBatch b)
    {
        Rectangle border = WoodRect(-32, 312, 1184, 352);
        void Layer(Texture2D image, Rectangle dest)
        {
            var shadow = dest;
            shadow.Offset(2, 5);
            b.Draw(image, shadow, Color.Black * .24f);
            b.Draw(image, dest, Color.White);
        }
        // Filter the rotating grooves, then restore pixel sampling for UI glyphs.
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        try
        {
            if (EnteringGarden)
            {
                DrawGardenAssembly(b, garden!);
                return;
            }
            Layer(garden!.Board, panel);
            if (GardenLanding)
                DrawVista(b, garden);
            Layer(garden.Flowers, border);
            DrawRecord(b);
            Layer(garden.Foreground, WoodRect(-32, 476, 272, 180));
        }
        finally
        {
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }
    }

    private void DrawVista(SpriteBatch b, GardenArt art)
    {
        Rectangle view = GardenArt.VistaRegion;
        if (EnteringGarden)
            AssembleLayer(b, art.Vista, view.X, view.Y, 40, 28, 1.63f, .49f, .65f, shadow: false);
        else
            b.Draw(art.Vista, WoodRect(view.X, view.Y, view.Width, view.Height), Color.White);

        // The sky sits behind the lintel and jambs, with the front flowers above it.
        float opacity = EnteringGarden ? EntryProgress(2.35f, 2.63f) : 1;
        if (opacity <= 0)
            return;
        for (int i = 0; i < 4; i++)
        {
            Color shade = new Color(14, 39, 68) * (opacity * .24f / (i + 1));
            Fill(b, WoodRect(view.X, view.Y + i * 3, view.Width, 3), shade);
            Fill(b, WoodRect(view.X + i * 2, view.Y, 2, view.Height), shade * .8f);
            Fill(b, WoodRect(view.Right - (i + 1) * 2, view.Y, 2, view.Height), shade * .53f);
        }
    }

    private Rectangle DrawWoodKey(SpriteBatch b, Rectangle bounds, KeyFinish finish, bool lifted, float opacity = 1)
    {
        bool square = bounds.Width < bounds.Height * 1.5f;
        var source = new Rectangle(square ? 168 : 0, (int)finish * 56, square ? 52 : 164, 56);
        var shadow = bounds;
        shadow.Y += 2;
        b.Draw(garden!.Keys, shadow, source, new Color(62, 25, 13) * (.25f * opacity));
        if (lifted)
            bounds.Y -= 2;
        b.Draw(garden.Keys, bounds, source, Color.White * opacity);
        bounds.Inflate(-Math.Min(8, bounds.Width / 8), 0);
        bounds.Y -= Math.Max(1, bounds.Height / 20);
        return bounds;
    }

    private void DrawGardenSidebar(SpriteBatch b)
    {
        void Key(Rectangle bounds, string key, MenuIcon icon, bool selected, KeyFinish finish, float start)
        {
            bool platform = bounds == brand;
            float t = EnteringGarden ? EntryProgress(start, start + .31f) : 1;
            if (t <= 0)
                return;
            if (!platform)
                bounds.Offset(0, (int)((1 - t) * bounds.Height * .78f));
            Rectangle face = DrawWoodKey(b, bounds, selected ? KeyFinish.Jade : finish, bounds.Contains(hover), t);
            Color ink = selected ? Cream : Ink;
            if (bounds.Width >= 106)
            {
                Color mark = !selected && platform ? config.Provider switch
                {
                    MusicProvider.QqMusic => QqTheme.Strong,
                    MusicProvider.KuGouLite or MusicProvider.KuGouMusic or MusicProvider.Follow => SignInTheme.Strong,
                    MusicProvider.Local => GardenTheme.Strong,
                    _ => NetEaseTheme.Strong
                } : ink;
                DrawMenuIcon(b, icon, new Point(face.X + 15, face.Center.Y), mark * t);
                face.X += 29;
                face.Width -= 32;
            }
            text.DrawSignLabel(b, T(key), face, ink * t, Math.Clamp(face.Height * 2 / 5, 13, 20));
        }
        Key(brand, ProviderLabel(config.Provider), ProviderIcon(config.Provider), accountOpen, KeyFinish.Brass, 2.34f);
        if (IsFollowing)
        {
            Key(searchTab, "follow.now", MenuIcon.Disc, page == PlayerPage.Home, KeyFinish.Maple, 2.72f);
            Key(playlistTab, "follow.stop", MenuIcon.Close, false, KeyFinish.Maple, 2.61f);
        }
        else
        {
            Key(searchTab, "playlists.search-tab", MenuIcon.Search, !accountOpen && page is PlayerPage.Search or PlayerPage.Home, KeyFinish.Maple, 2.72f);
            Key(playlistTab, "nav.playlists", MenuIcon.Library, !accountOpen && page == PlayerPage.Playlists, KeyFinish.Maple, 2.61f);
        }
        Key(settingsTab, "nav.settings", MenuIcon.Settings, !accountOpen && page == PlayerPage.Settings, KeyFinish.Maple, 2.50f);
        Key(switchPlatform, "provider.switch", MenuIcon.Switch, false, KeyFinish.Oak, 2.39f);
    }

    private void DrawInset(SpriteBatch b, Rectangle field, bool focused)
    {
        FillRounded(b, field, focused ? Accent : new Color(161, 87, 36), 5);
        field.Inflate(-2, -2);
        FillRounded(b, field, new Color(227, 168, 94), 4);
        field.Y += 3;
        field.Height -= 3;
        FillRounded(b, field, Surface, 3);
    }

    private bool OverRecord(int x, int y)
    {
        int dx = x - playingBadge.Center.X;
        int dy = y - playingBadge.Center.Y;
        int radius = playingBadge.Width * 114 / 232;
        return dx * dx + dy * dy <= radius * radius;
    }

    private void DrawRecord(SpriteBatch b, float arrival = 1)
    {
        // The disc and printed maple turn together. The reflection stays in
        // room space, with a separate bank of flowers in front of the rim.
        Texture2D disc = garden!.Record;
        Vector2 origin = new(disc.Width / 2f, disc.Height / 2f);
        float scale = playingBadge.Width / (float)disc.Width * MathHelper.Lerp(.20f, 1, arrival);
        float angle = (float)(recordTime * Math.Tau / 6) - (1 - arrival) * .89f;
        Vector2 center = new(playingBadge.X + playingBadge.Width * .5f, playingBadge.Y + playingBadge.Height * .5f);
        center.Y += (1 - arrival) * playingBadge.Height * .41f;
        float opacity = Math.Min(1, arrival * 3);
        void Disc(float dx, float dy, Color tint) =>
            b.Draw(disc, center + new Vector2(dx, dy) * scale, null, tint * opacity, angle, origin, scale, SpriteEffects.None, 0);
        Disc(4, 10, Color.Black * .32f);
        Disc(1, 5, new Color(60, 50, 74));
        Disc(0, 0, Color.White);
        b.Draw(garden.Reflection, center, null, Color.White * (.39f * opacity), 0, origin, scale, SpriteEffects.None, 0);
    }

    private void DrawRecordDetails(SpriteBatch b)
    {
        if (playback.Status == PlaybackStatus.Playing)
        {
            for (int i = 0; i < 2; i++)
            {
                float t = ((float)recordTime / 3 + .5f * i) % 1;
                Point note = WoodRect(162 + (int)(38 * t), 408 - (int)(75 * t), 1, 1).Center;
                float opacity = MathF.Sin(t * MathF.PI);
                DrawMenuIcon(b, MenuIcon.Music, new Point(note.X + 1, note.Y + 2), Ink * opacity);
                DrawMenuIcon(b, MenuIcon.Music, note, Cream * opacity);
            }
        }
        if (!IsFollowing && CanToggle && OverRecord(hover.X, hover.Y))
        {
            int radius = playingBadge.Width / 8;
            Point center = playingBadge.Center;
            var button = new Rectangle(center.X - radius, center.Y - radius, 2 * radius, 2 * radius);
            FillRounded(b, button, new Color(30, 24, 37) * .92f, radius);
            DrawTransportIcon(b, playback.WantsPlaying ? TransportIcon.Pause : TransportIcon.Play, center, Cream);
        }
    }

    private void DrawSkyText(SpriteBatch b, string label, Rectangle bounds, int size)
    {
        text.DrawSignLabel(b, label, bounds, SkyInk, size);
        bounds.Y -= Math.Max(1, size / 11);
        text.DrawSignLabel(b, label, bounds, Color.White, size);
    }

    private void DrawGardenHeading(SpriteBatch b, string label)
    {
        int cx = HomeOpening.Center.X;
        int cy = HomeOpening.Y + 34;
        Rectangle title = WoodRect(cx - 189, cy - 29, 378, 58);
        int size = Math.Max(17, title.Height * 3 / 5);
        DrawSkyText(b, label, title, size);
        for (int side = -1; side <= 1; side += 2)
        {
            int x = cx + side * 207;
            DrawMenuIcon(b, MenuIcon.Music, WoodRect(x, cy, 1, 1).Center, SkyInk);
            Fill(b, WoodRect(x + side * 21 - 3, cy - 3, 6, 6), Color.White);
        }
    }

    private void DrawGardenHome(SpriteBatch b)
    {
        DrawGardenHeading(b, T("menu.listen"));
        DrawSearch(b, homeField);
        DrawButton(b, homeAction, T("online.search"), true, primary: true);
        if ((playback.NoticeKey ?? sessionNotice) is { } key)
        {
            Rectangle noticeArea = WoodRect(HomeNotice.X, HomeNotice.Y, HomeNotice.Width, HomeNotice.Height);
            FillRounded(b, noticeArea, Color.White * .87f, 4);
            DrawLabel(b, T(key), noticeArea, SkyInk, .84f, centered: true, shrinkToFit: true);
        }
    }
}

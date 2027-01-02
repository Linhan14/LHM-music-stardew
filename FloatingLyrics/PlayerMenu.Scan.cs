using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private const double ScanLead = .26;
    private const double ScanSeconds = ScanLead + 2.2;
    private double scanTime;
    private double scanLeafTime;
    private Rectangle scanScene;
    private (bool Alternate, bool Enabled) scanActions;
    private (string Text, int Width, List<string> Lines)? scanNotice;
    private bool AssemblingScan => ShowingScan && !artUnavailable && scanTime < ScanSeconds;
    private bool ReturningToMaple => choosingProvider && !artUnavailable && scanTime > 0;
    private bool ShowingScanFrames => ShowingScan || ReturningToMaple;
    private float ScanTurn => mapleTurn * (1 - MathHelper.SmoothStep(0, 1, (float)(scanTime / ScanLead)));
    private static readonly Color ScanInk = new(83, 37, 17);

    // The source scene is 1000 x 450. On a narrow screen only the decorative
    // branches can extend beyond the viewport. The central 320 units stay visible.
    private Rectangle ScanRect(int x, int y, int w, int h)
    {
        float scale = scanScene.Height / 450f;
        return new Rectangle(scanScene.Center.X + (int)MathF.Round((x - 500) * scale),
            scanScene.Center.Y + (int)MathF.Round((y - 225) * scale),
            Math.Max(1, (int)MathF.Round(w * scale)), Math.Max(1, (int)MathF.Round(h * scale)));
    }

    private static Rectangle ScanBounds()
    {
        var view = Game1.uiViewport;
        int h = Math.Clamp(Math.Min(view.Height - 8, (view.Width - 12) * 450 / 320), 1, 590);
        int w = (int)Math.Round(h * (1000d / 450));
        return new Rectangle((view.Width - w) / 2, (view.Height - h) / 2, w, h);
    }

    private void LayoutScan()
    {
        scanScene = ScanBounds();
        signInSwitch = ScanRect(356, 22, 40, 40);
        settingsButton = ScanRect(573, 23, 38, 38);
        close = ScanRect(612, 23, 38, 38);
        accountTitle = ScanRect(409, 19, 158, 44);
        accountHint = ScanRect(401, 67, 198, 24);
        accountStatus = ScanRect(400, 322, 200, 24);
        Rectangle qr = ScanRect(400, 106, 200, 200);
        if (qr.Width != accountQr.Width && qrAddress is not null)
            ReleaseQr();
        accountQr = qr;
        LayoutScanActions();
    }

    private void LayoutScanActions()
    {
        // Keep the last visible buttons in place as the cancelled login breaks apart.
        if (!ReturningToMaple)
            scanActions = (ShowAlternateAction, CanUseAccountAction);
        accountAction = ScanRect(scanActions.Alternate ? 370 : 436, 348, 128, 40);
        alternateAction = scanActions.Alternate ? ScanRect(502, 348, 128, 40) : Rectangle.Empty;
    }

    private static Rectangle BlendBounds(Rectangle from, Rectangle to, float t)
    {
        int Mix(int a, int b) => (int)MathF.Round(MathHelper.Lerp(a, b, t));
        return new Rectangle(Mix(from.X, to.X), Mix(from.Y, to.Y),
            Mix(from.Width, to.Width), Mix(from.Height, to.Height));
    }

    private void DrawScanAssembly(SpriteBatch b, MapleArt art)
    {
        float phase = (float)Math.Clamp((scanTime - ScanLead) / (ScanSeconds - ScanLead), 0, 1);
        int frame = (int)(phase * MapleArt.ScanLastFrame);
        if (frame == 0)
            DrawMapleTree(b, art, ScanTurn, 1 - MathHelper.SmoothStep(0, 1, (float)(scanTime / ScanLead)));
        else
        {
            Rectangle scene = BlendBounds(mapleBounds, scanScene, MathHelper.SmoothStep(0, 1, phase / .78f));
            Texture2D image = art.Scan(b.GraphicsDevice, frame);
            b.Draw(image, new Rectangle(scene.X, scene.Y + 6, scene.Width, scene.Height),
                new Color(48, 21, 14) * (.36f * phase));
            b.Draw(image, scene, Color.White);
        }

        // The spare signs leave. The selected one is the same sprite
        // throughout, first riding the sill, then capping the growing frame.
        float withdraw = MathHelper.SmoothStep(0, 1, (float)scanTime / .47f);
        if (withdraw < 1)
        {
            DrawPageSign(b, art, 1, (float)Math.Max(0, providerTime - SignEnd), 1 - withdraw);
            foreach (MusicProvider provider in VisibleProviders)
            {
                if (provider == config.Provider)
                    continue;
                var spare = ProviderSign(provider);
                DrawWoodSign(b, art, spare.Board, spare.Track, spare.Lift, 1 - withdraw, Bob(spare.Bob));
            }
        }
        var (start, track, lift, index) = ProviderSign(config.Provider);
        float glide = MathHelper.SmoothStep(0, 1, (float)scanTime / .86f);
        float rise = MathHelper.SmoothStep(0, 1, (phase - .28f) / .56f);
        Rectangle top = BlendBounds(ScanRect(421, 338, 158, 44), accountTitle, rise);
        DrawWoodSign(b, art, BlendBounds(start, top, glide), track, MathHelper.Lerp(lift, 1, glide),
            1, Bob(index), glide);

        if (phase < .85f)
            return;
        DrawScanLeaves(b, art, MathHelper.SmoothStep(0, 1, (phase - .92f) / .08f));
        LayoutScanActions();
        Texture2D controls = art.Controls(b.GraphicsDevice);
        float reveal = MathHelper.SmoothStep(0, 1, (phase - .85f) / .15f);
        Button(signInSwitch, 300, 100);
        Button(settingsButton, 364, 100);
        Button(close, 428, 100);
        Button(accountAction, config.Provider switch
        {
            MusicProvider.QqMusic or MusicProvider.Local => 400,
            MusicProvider.KuGouLite or MusicProvider.KuGouMusic => 600,
            _ => 200
        }, 204, scanActions.Enabled);
        if (scanActions.Alternate)
            Button(alternateAction, 800, 204, !IsLocal || scanActions.Enabled);

        float Bob(int i) => FloatOffset((float)Math.Max(0, providerTime - SignEnd), i);
        void Button(Rectangle target, int x, int y, bool enabled = true)
        {
            int width = y == 100 ? 40 : 128;
            var source = new Rectangle(x - width / 2, y - 20, width, 40);
            var area = RaisedScanButton(target, enabled);
            area.Offset(0, (int)MathF.Round((1 - reveal) * area.Height));
            b.Draw(controls, area, source, (enabled ? Color.White : Color.LightGray) * reveal);
        }
    }

    private void DrawScanLeaves(SpriteBatch b, MapleArt art, float opacity)
    {
        if (opacity <= 0)
            return;

        // Each arc starts at a branch tip and stays outside the wooden rails.
        Fall(0, 240, 149, 46, 125, 18, 0, 5.1f);
        Fall(1, 765, 336, -23, 88, 16, 1.9f, 4.7f);
        Fall(2, 232, 87, -22, 114, 14, 3.4f, 5.8f);

        void Fall(int index, int x, int y, int drift, int drop, int size, float delay, float period)
        {
            float t = (float)((scanLeafTime + delay) % period) / (period * .61f);
            if (t >= 1)
                return;
            float wave = MathF.Sin(8 * t + delay);
            float scale = scanScene.Height / 450f;
            var point = new Vector2(scanScene.Center.X + (x - 500 + drift * t + 12 * wave) * scale,
                scanScene.Center.Y + (y - 225 + drop * t * (.65f + .35f * t) - 5 * wave) * scale);
            float alpha = Math.Clamp(Math.Min(t * 7, (1 - t) * 6), 0, 1) * opacity;
            b.Draw(art.Leaf(b.GraphicsDevice, index), point, null, Color.White * alpha,
                delay + t * 3.4f + wave * .55f, new Vector2(20),
                new Vector2(.78f + .22f * wave, 1) * (size * scale / 40), SpriteEffects.None, 0);
        }
    }

    private Rectangle RaisedScanButton(Rectangle rect, bool enabled)
    {
        if (enabled && !AssemblingScan && !ReturningToMaple && (rect.Contains(hover) ||
            IsLocal && (localFocus == 1 && rect == accountAction || localFocus == 2 && rect == alternateAction)))
            rect.Offset(0, -2);
        return rect;
    }

    private void DrawScanContent(SpriteBatch b)
    {
        LayoutScanActions();
        if (artUnavailable)
        {
            Label(T(ProviderLabel(config.Provider)), accountTitle, ScanInk, 18);
            Label("←", signInSwitch, ScanInk, 20);
            Label(T("nav.settings"), settingsButton, ScanInk, 12);
            Label("×", close, ScanInk, 20);
        }
        string? hint = signInSwitch.Contains(hover) ? (IsLocal && localFromPlayer ? "playlists.back" : "provider.switch") :
            settingsButton.Contains(hover) ? "nav.settings" : close.Contains(hover) ? "menu.close" : null;
        if (IsLocal)
        {
            Label(T("local.instructions"), accountHint, ScanInk, 13);
            DrawLocalImport(b);
            Label(T(hint ?? (localImport is null ? "local.private" : "local.loading")), accountStatus, ScanInk, 12);
            ActionLabel(accountAction, T("local.folder"), scanActions.Enabled, true);
            ActionLabel(alternateAction, T("local.files"), scanActions.Enabled, false);
            return;
        }
        LoginPrompt prompt = accountRequest?.Prompt ?? new LoginPrompt("account.generating");
        string instructions = config.Provider switch
        {
            MusicProvider.KuGouLite => "kugou.instructions",
            MusicProvider.KuGouMusic => "kugou-music.instructions",
            MusicProvider.QqMusic => "qq.instructions",
            _ => "account.instructions"
        };
        string status = prompt.MessageKey switch
        {
            "account.generating" => sessionNotice ?? prompt.MessageKey,
            "account.scanned" when accountStatus.Width < 200 => "account.confirm",
            _ => prompt.MessageKey
        };
        string action = WebsitePending ? "account.web-cancel" :
            IsKuGou && account.HasSession && !prompt.HasQr ? "kugou.retry" :
            prompt.HasQr ? "account.refresh" : "account.retry";
        Label(T(WebsitePending ? "account.web-waiting" : instructions), accountHint, ScanInk, 12);
        if (prompt.HasQr)
            DrawQr(b, prompt);
        else
            DrawScanNotice(b, T(accountError ?? (WebsitePending ? "account.web-instructions" : status)));

        if (hint is not null || prompt.HasQr)
            Label(T(hint ?? status), accountStatus, ScanInk, 13);
        else if (accountError is null && !WebsitePending)
        {
            for (int i = 0; i < 3; i++)
            {
                int dy = (int)Math.Round(Math.Max(0, Math.Sin(scanTime * 6 - i * 1.25)) * 4);
                Fill(b, ScanRect(484 + i * 13, 331 - dy, 6, 6), ScanInk);
            }
        }

        ActionLabel(accountAction, T(action), scanActions.Enabled, true);
        if (scanActions.Alternate)
            ActionLabel(alternateAction, T(IsKuGou ? "kugou.rescan" : "account.web-alternative"), true, false);

        void ActionLabel(Rectangle rect, string label, bool enabled, bool primary)
        {
            Rectangle area = RaisedScanButton(rect, enabled);
            if (artUnavailable)
                Fill(b, area, primary ? Accent : new Color(255, 222, 158));
            area.Inflate(-Math.Max(2, area.Width / 12), 0);
            area.Offset(0, -1);
            Label(label, area, primary ? Color.White : ScanInk, 14);
        }
        void Label(string value, Rectangle bounds, Color color, int size) =>
            text.DrawSignLabel(b, value, bounds, color, Math.Max(11, (int)MathF.Round(size * scanScene.Height / 450f)));
    }

    private void DrawScanNotice(SpriteBatch b, string message)
    {
        Fill(b, accountQr, new Color(255, 242, 209));
        int size = Math.Max(11, (int)MathF.Round(accountQr.Width / 15.5f));
        int lineHeight = size + 5;
        if (scanNotice is not { } cached || cached.Text != message || cached.Width != accountQr.Width)
        {
            using var layout = new TextRasterizer.LineLayout(size, System.Drawing.FontStyle.Bold);
            var wrapped = layout.Split(message, Math.Max(1, accountQr.Width - 16), preferJapanese: false);
            scanNotice = (message, accountQr.Width, wrapped.Lines);
        }
        var lines = scanNotice.Value.Lines;
        int top = accountQr.Center.Y - lines.Count * lineHeight / 2;
        if (!artUnavailable && maple is not null && lines.Count * lineHeight < accountQr.Height * .56f)
        {
            b.Draw(maple.Leaf(b.GraphicsDevice, 0), ScanRect(481, 133, 38, 38), Color.White);
            top += accountQr.Height / 10;
        }
        foreach (string line in lines)
        {
            var row = new Rectangle(accountQr.X + 6, top, accountQr.Width - 12, lineHeight);
            text.DrawSignLabel(b, line, row, accountError is null ? ScanInk : ErrorInk, size);
            top += lineHeight;
        }
    }
}

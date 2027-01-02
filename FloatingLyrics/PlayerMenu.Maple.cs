using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private float mapleTurn;
    private float mapleVelocity;

    private void AdvanceMapleTurn(float dt)
    {
        var view = Game1.uiViewport;
        float target = 0;
        if (hover.X >= 0 && hover.X < view.Width && hover.Y >= 0 && hover.Y < view.Height)
        {
            // The left side turns the crown right. Leave a quiet area at the centre.
            float half = Math.Max(1, (view.Width - 1) * .5f);
            float x = (half - hover.X) / half;
            float t = Math.Max(0, (Math.Abs(x) - .02f) / .98f);
            target = MathF.CopySign(t * (1.4f - .4f * t * t), x);
        }

        // Exact critically damped motion, even across a long frame or a reversal.
        const float rate = 17f;
        float decay = MathF.Exp(-rate * dt);
        float error = mapleTurn - target;
        float step = (mapleVelocity + rate * error) * dt;
        mapleTurn = target + (error + step) * decay;
        mapleVelocity = (mapleVelocity - rate * step) * decay;
        if (Math.Abs(mapleTurn - target) < .0001f && Math.Abs(mapleVelocity) < .002f)
        {
            mapleTurn = target;
            mapleVelocity = 0;
        }
    }

    private Matrix MapleRotation(float turn)
    {
        // Pivot near the roots so the canopy moves more than the login buttons.
        float x = panel.Center.X, y = mapleBounds.Bottom;
        return Matrix.CreateTranslation(-x, -y, 0) *
            Matrix.CreateRotationZ(MathHelper.ToRadians(1.35f) * turn) *
            Matrix.CreateTranslation(x, y, 0);
    }

    private void DrawProviders(SpriteBatch b)
    {
        float turn = ShowingScanFrames ? ScanTurn : mapleTurn;
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            transformMatrix: MapleRotation(turn));
        try
        {
            DrawProviderContent(b);
        }
        finally
        {
            // Keep the pointer and subsequent game UI in normal screen coordinates.
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }
        if (ShowingScan && !AssemblingScan)
            DrawScanContent(b);
    }

    private void DrawMapleTree(SpriteBatch b, MapleArt art, float turn, float opacity)
    {
        double time = providerTime;
        int treeFrame = Math.Min(MapleArt.TreeLastFrame, (int)(time * MapleArt.TreeLastFrame / TreeSeconds));
        var root = MaplePoint(.39f, .93f);
        for (int i = 0; i < 4; i++)
        {
            int w = mapleBounds.Width * (20 - i * 3) / 100;
            int h = Math.Max(2, mapleBounds.Height * (4 - i) / 100);
            FillRounded(b, new Rectangle((int)root.X - w / 2, (int)root.Y - h / 2, w, h),
                new Color(122, 59, 18) * (.046f * opacity * Math.Clamp((treeFrame - 6) / 10f, 0, 1)), h / 2);
        }
        // Ease into the 3D views from the last assembly frame. The GPU clips
        // the rotated sprite to the window after transforming the full quad.
        float yaw = turn * MathHelper.SmoothStep(0, 1, (float)(time - TreeSeconds) / .4f);
        b.Draw(art.Tree(b.GraphicsDevice, treeFrame, yaw), mapleBounds, Color.White);
        if (time >= TreeSeconds)
            DrawFallingLeaves(b, art, (float)(time - TreeSeconds), opacity);
    }

    private void DrawMapleScene(SpriteBatch b, MapleArt art)
    {
        double time = providerTime;
        float progress = (float)Math.Clamp((time - SignStart) / (SignEnd - SignStart), 0, 1);
        float idle = (float)Math.Max(0, time - SignEnd);
        float t = MathHelper.SmoothStep(0, 1, slide);
        // Move the first row behind the trunk in its original spacing. Fade each
        // board separately at the trunk so none reappear on the left of the tree.
        if (Sliding)
            Platforms();
        DrawMapleTree(b, art, mapleTurn, 1);
        if (time < SignStart)
            return;
        if (slide == 0)
            Platforms();
        if (slide > 0)
        {
            int offset = (int)MathF.Round((1 - t) * (kuGouChoice.Right - localChoice.X + localChoice.Width));
            float alpha = MathHelper.SmoothStep(0, 1, t / .52f);
            foreach (MusicProvider provider in SecondPageProviders)
            {
                var (board, track, lift, index) = ProviderSign(provider);
                board.X += offset;
                DrawWoodSign(b, art, board, track, lift, progress, FloatOffset(idle, index), alpha: alpha);
            }
        }
        DrawPageSign(b, art, progress, idle, 1);

        void Platforms()
        {
            float trunk = MaplePoint(.41f, .88f).X;
            int offset = (int)MathF.Round(t * (kuGouChoice.Center.X - trunk + kuGouChoice.Width / 2));
            foreach (MusicProvider provider in ProviderOrder)
            {
                var (board, track, lift, index) = ProviderSign(provider);
                float fadeWidth = Math.Clamp(board.Center.X - trunk, 1, board.Width * .72f);
                board.X -= offset;
                float alpha = MathHelper.SmoothStep(0, 1, (board.Center.X - trunk) / fadeWidth);
                if (alpha > 0)
                    DrawWoodSign(b, art, board, track, lift, progress, FloatOffset(idle, index), alpha: alpha);
            }
        }
    }

    private void DrawPageSign(SpriteBatch b, MapleArt art, float progress, float idle, float opacity)
    {
        float turn = MathHelper.SmoothStep(0, 1, (slide - .30f) / .40f);
        DrawWoodSign(b, art, pageChoice, slide < .5f ? "next" : "previous", pageLift,
            progress, FloatOffset(idle, 2), alpha: opacity * Math.Abs(1 - 2 * turn));
    }

    private Vector2 MaplePoint(float x, float y) =>
        new(mapleBounds.X + x * mapleBounds.Width, mapleBounds.Y + y * mapleBounds.Height);

    private static float FloatOffset(float seconds, int index)
    {
        float amplitude = MathHelper.SmoothStep(0f, 3f, Math.Min(1f, seconds / .55f));
        return amplitude * MathF.Sin(MathF.Tau * (seconds / 3.2f + index / 3f));
    }

    private void DrawWoodSign(SpriteBatch b, MapleArt art, Rectangle board, string track, float lift, float progress, float bob,
        float docking = 0, float alpha = 1)
    {
        bool custom = track is "local" or "follow" or "next" or "previous";
        if (custom)
        {
            float arrive = MathHelper.SmoothStep(0, 1, (progress - .58f) / .42f);
            if (arrive <= 0 || alpha <= 0)
                return;
            board.Y += (int)MathF.Round((1 - arrive) * board.Height);
            alpha *= arrive;
            progress = 1;
        }
        int frame = (int)(MapleArt.BoardLastFrame * progress);
        string artwork = track == "kugou-music" ? "kugou" : track;
        Texture2D texture = art.Board(b.GraphicsDevice, custom ? "plank" : artwork, frame);
        int w = board.Width;
        int y = board.Center.Y + (int)MathF.Round(MathHelper.Lerp(bob, -SignLift, lift) * MapleScale * (1 - docking));

        // The 300 x 84 face is centred at (168, 60). Keep the clear area below
        // the board for rising blocks, then trim it when the assembly is complete.
        var source = new Rectangle(0, 0, texture.Width, frame == MapleArt.BoardLastFrame ? 120 : texture.Height);
        var origin = new Vector2(texture.Width / 2, 60);
        var scale = new Vector2(w / 300f, board.Height / 84f);
        var center = new Vector2(board.Center.X, y);
        var shadow = center + new Vector2(0, MathF.Round((3 + 2 * lift) * MapleScale));
        b.Draw(texture, shadow, source, new Color(65, 32, 14) * (.20f * progress * alpha), 0, origin, scale, SpriteEffects.None, 0);
        b.Draw(texture, center, source, Color.White * alpha, 0, origin, scale, SpriteEffects.None, 0);
        if (custom)
            DrawSignEmblem(b, new Point(board.Center.X - w / 3, y), (int)(board.Height * .56f), track, alpha);

        if (progress <= .79f)
            return;

        float reveal = MathHelper.SmoothStep(0, 1, (progress - .79f) / .21f);
        float opacity = alpha * reveal;
        int labelRise = (int)MathF.Round((1 - reveal) * board.Height * .52f);
        var area = new Rectangle(board.X + w * 27 / 100, y - board.Height / 2 + labelRise, w * 62 / 100, board.Height);
        string label = T(docking > .7f ? ProviderLabel(config.Provider) : SignLabel(track, lift > .5f));
        int size = Math.Max((int)MathF.Round(w * .117f), 12);
        Color accent = track switch
        {
            "local" => GardenTheme.Strong,
            "follow" => SignInTheme.Strong,
            "qq" => new Color(14, 100, 66),
            "kugou" or "kugou-music" => new Color(20, 78, 139),
            _ => new Color(164, 36, 29)
        };
        Color ink = Color.Lerp(new Color(76, 36, 16), accent, lift);
        area.Offset(0, 1);
        text.DrawSignLabel(b, label, area, new Color(255, 242, 186) * opacity, size);
        area.Offset(0, -1);
        text.DrawSignLabel(b, label, area, ink * opacity, size);
    }

    private static string SignLabel(string track, bool raised) => track switch
    {
        "next" => "provider.next",
        "previous" => "provider.previous",
        "local" => "provider.local",
        "follow" => "provider.follow",
        "kugou" => raised ? "provider.kugou-scan" : "provider.kugou-login",
        "kugou-music" => raised ? "provider.kugou-music-scan" : "provider.kugou-music-login",
        "qq" => raised ? "provider.qq-scan" : "provider.qq-login",
        _ => raised ? "provider.netease-scan" : "provider.netease-login"
    };

    private static void DrawSignEmblem(SpriteBatch b, Point center, int size, string track, float alpha)
    {
        int Pixel(int n) => (int)MathF.Round((n - 6) * size / 12f);
        void Block(int x, int y, int w, int h, Color color) =>
            Fill(b, new Rectangle(center.X + Pixel(x), center.Y + Pixel(y),
                Pixel(x + w) - Pixel(x), Pixel(y + h) - Pixel(y)), color * alpha);
        if (track == "follow")
        {
            // A pair of block headphones around a play indicator.
            Block(3, 0, 6, 2, SignInTheme.Strong);
            Block(1, 2, 3, 2, SignInTheme.Strong);
            Block(8, 2, 3, 2, SignInTheme.Strong);
            Block(0, 4, 2, 5, SignInTheme.Strong);
            Block(10, 4, 2, 5, SignInTheme.Strong);
            Block(0, 7, 3, 4, SignInTheme.Accent);
            Block(9, 7, 3, 4, SignInTheme.Accent);
            Block(5, 5, 1, 5, SignInTheme.Strong);
            Block(6, 6, 1, 3, SignInTheme.Strong);
            Block(7, 7, 1, 1, SignInTheme.Strong);
            return;
        }
        if (track == "local")
        {
            Block(0, 2, 5, 3, GardenTheme.Strong);
            Block(0, 3, 12, 8, GardenTheme.Strong);
            Block(1, 4, 10, 2, Cream);
            Block(0, 5, 12, 5, new Color(42, 142, 115));
            Block(0, 5, 12, 1, new Color(94, 182, 125));
            Block(5, 4, 2, 5, GardenTheme.Strong);
            Block(6, 4, 3, 2, GardenTheme.Strong);
            Block(3, 7, 4, 2, GardenTheme.Strong);
            Block(5, 4, 1, 4, Cream);
            Block(6, 4, 2, 1, Cream);
            Block(3, 7, 3, 2, Cream);
            return;
        }
        bool back = track == "previous";
        for (int i = 0; i < 5; i++)
        {
            int x = back ? 6 - i : 3 + i;
            Block(x, 1 + i, 3, 2, ScanInk);
            Block(x, 9 - i, 3, 2, ScanInk);
        }
    }

    private void DrawFallingLeaves(SpriteBatch b, MapleArt art, float seconds, float opacity)
    {
        for (int i = 0; i < 10; i++)
        {
            float age = seconds - i * .24f;
            if (age < 0)
                break;
            float t = age % (4.3f + .33f * (i % 3)) / 3.9f;
            if (t >= 1)
                continue;
            float wave = MathF.Sin(7 * t + i * 2.1f);
            bool drift = i % 2 == 0;
            float x = drift ? .571f + .26f * t : .21f + (i % 5) * .111f + .061f * t;
            float y = drift ? .19f + .059f * (i % 5) - .105f * wave + .34f * t * t : .53f + .413f * t;
            Vector2 p = MaplePoint(x + wave * .024f, y);
            float size = Math.Max(mapleBounds.Width * (.013f + i % 3 * .003f), 7);
            float alpha = Math.Clamp(Math.Min(t * 9, (1 - t) * 6), 0, 1);
            if (p.X < panel.Left + size || p.X > panel.Right - size || p.Y > panel.Bottom - size ||
                p.Y < panel.Top + size)
                continue;
            b.Draw(art.Leaf(b.GraphicsDevice, i % 3), p, null, Color.White * (alpha * opacity), i + 5 * t + wave,
                new Vector2(20), new Vector2(.7f + .3f * wave, 1) * (size / 40), SpriteEffects.None, 0);
        }
    }
}

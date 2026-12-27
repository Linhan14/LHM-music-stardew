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
        DrawMapleTree(b, art, mapleTurn, 1);
        double time = providerTime;
        if (time >= SignStart)
        {
            float progress = (float)Math.Clamp((time - SignStart) / (SignEnd - SignStart), 0, 1);
            float idle = (float)Math.Max(0, time - SignEnd);
            // The upper sign is behind both lower signs during the upward assembly.
            DrawWoodSign(b, art, qqChoice, "qq", qqLift, progress, FloatOffset(idle, 1));
            DrawWoodSign(b, art, netEaseChoice, "netease", netEaseLift, progress, FloatOffset(idle, 0));
            DrawWoodSign(b, art, kuGouChoice, "kugou", kuGouLift, progress, FloatOffset(idle, 2));
        }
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
        int frame = (int)(MapleArt.BoardLastFrame * progress);
        Texture2D texture = art.Board(b.GraphicsDevice, track, frame);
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

        if (progress <= .79f)
            return;

        float opacity = alpha * MathHelper.SmoothStep(0, 1, (progress - .79f) / .21f);
        int labelRise = (int)MathF.Round((1 - opacity) * board.Height * .52f);
        var area = new Rectangle(board.X + w * 27 / 100, y - board.Height / 2 + labelRise, w * 62 / 100, board.Height);
        string label = T(docking > .7f ? ProviderLabel(config.Provider) : track switch
        {
            "kugou" => lift > .5f ? "provider.kugou-scan" : "provider.kugou-login",
            "qq" => lift > .5f ? "provider.qq-scan" : "provider.qq-login",
            _ => lift > .5f ? "provider.netease-scan" : "provider.netease-login"
        });
        int size = Math.Max((int)MathF.Round(w * .117f), 12);
        Color accent = track switch
        {
            "qq" => new Color(14, 100, 66),
            "kugou" => new Color(20, 78, 139),
            _ => new Color(164, 36, 29)
        };
        Color ink = Color.Lerp(new Color(76, 36, 16), accent, lift);
        area.Offset(0, 1);
        text.DrawSignLabel(b, label, area, new Color(255, 242, 186) * opacity, size);
        area.Offset(0, -1);
        text.DrawSignLabel(b, label, area, ink * opacity, size);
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

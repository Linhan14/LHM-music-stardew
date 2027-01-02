using System.Buffers;
using System.IO.Compression;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    // The packed sheet also contains the keys, both sets of wing poses and a nameplate.
    private static readonly Rectangle Stage = new(0, 0, 864, 456);
    private static readonly Color TogetherInk = new(74, 38, 30);
    private Texture2D? togetherArt;
    private bool togetherArtUnavailable;

    private void LoadTogetherArt(GraphicsDevice device)
    {
        if (togetherArtUnavailable || togetherArt is { IsDisposed: false } && togetherArt.GraphicsDevice == device)
            return;
        togetherArt?.Dispose();
        const int width = 864, height = 768, count = width * height * 4;
        byte[] pixels = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            using var source = new ZipArchive(typeof(PlayerMenu).Assembly.GetManifestResourceStream("FloatingLyrics.Together.zip")
                ?? throw new InvalidDataException("Missing Together artwork."));
            MapleArt.ReadPixels(source, "stage", pixels, count);
            togetherArt = new Texture2D(device, width, height);
            togetherArt.SetData(pixels, 0, count);
        }
        catch (Exception error)
        {
            togetherArt?.Dispose();
            togetherArt = null;
            togetherArtUnavailable = true;
            warn($"Listen Together artwork unavailable. {error.Message}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    private void DrawTogetherStage(SpriteBatch b)
    {
        if (togetherArt is null)
        {
            togetherTime = Math.Max(togetherTime, TogetherSeconds);
            FillRounded(b, togetherBox, new Color(160, 219, 250), 12);
            return;
        }

        if (togetherTime < StageReady)
        {
            DrawRisingBlocks(b);
            return;
        }

        var shade = togetherBox;
        shade.Offset(2, 6);
        b.Draw(togetherArt, shade, Stage, Color.Black * (.38f * TogetherProgress(StageReady, TogetherSeconds)));
        b.Draw(togetherArt, togetherBox, Stage, Color.White);
        DrawFallingPetals(b);
    }

    private void DrawTogetherTitle(SpriteBatch b)
    {
        float alpha = TogetherProgress(1.30f, TogetherSeconds);
        if (alpha <= 0)
            return;
        int w = togetherBox.Width, h = togetherBox.Height;
        Rectangle title = new(togetherBox.Center.X - w / 5, togetherBox.Y + h / 12, w * 2 / 5, h / 8);
        int size = Math.Max(20, h / 12);
        string label = T("together.title");
        var shade = title;
        shade.Offset(0, Math.Max(2, size / 12));
        text.DrawSignLabel(b, label, shade, SkyInk * alpha, size);
        text.DrawSignLabel(b, label, title, Color.White * alpha, size);
        for (int side = -1; side <= 1; side += 2)
        {
            int x = title.Center.X + side * Math.Min(size * 3, w / 5);
            int y = title.Center.Y;
            DrawMenuIcon(b, MenuIcon.Music, new Point(x + 1, y + 2), SkyInk * alpha);
            DrawMenuIcon(b, MenuIcon.Music, new Point(x, y), Brass * alpha);
            int d = Math.Max(2, size / 9);
            Fill(b, new Rectangle(x + side * size * 2 / 3 - d / 2, y - d / 2, d, d), Cream * alpha);
        }
        Rectangle cross = DrawTogetherKey(b, togetherClose, KeyFinish.Russet, alpha);
        DrawMenuIcon(b, MenuIcon.Close, cross.Center, Cream * alpha);
    }

    private void DrawTogetherName(SpriteBatch b, string name, bool arrows)
    {
        float alpha = TogetherProgress(1.06f, 1.33f);
        Rectangle board = togetherName;
        board.Offset(0, (int)((1 - alpha) * board.Height * .55f));
        if (togetherArt is null)
            FillRounded(b, board, Cream, 6);
        else
        {
            Rectangle source = new(248, 666, 520, 72);
            var shadow = board;
            shadow.Y += 4;
            b.Draw(togetherArt, shadow, source, Color.Black * (.35f * alpha));
            b.Draw(togetherArt, board, source, Color.White * alpha);
        }
        board.Inflate(-board.Width / 10, 0);
        board.Y -= Math.Max(1, board.Height / 20);
        text.DrawSignLabel(b, name, board, new Color(83, 39, 27) * alpha, Math.Max(14, board.Height * 2 / 5));
        if (!arrows)
            return;
        for (int side = -1; side <= 1; side += 2)
        {
            var face = DrawTogetherKey(b, side < 0 ? togetherPrev : togetherNext, KeyFinish.Brass, alpha);
            var tip = new Vector2(face.Center.X + side * 3, face.Center.Y);
            DrawStroke(b, tip + new Vector2(-side * 6, -6), tip, TogetherInk * alpha);
            DrawStroke(b, tip, tip + new Vector2(-side * 6, 6), TogetherInk * alpha);
        }
    }

    private Rectangle DrawTogetherKey(SpriteBatch b, Rectangle bounds, KeyFinish finish, float alpha,
        string? label = null, bool enabled = true)
    {
        if (enabled && togetherTime >= TogetherSeconds && bounds.Contains(hover))
            bounds.Y -= 2;
        if (togetherArt is not null)
        {
            bool square = label is null;
            var source = new Rectangle(square ? 168 : 0, 472 + 56 * (int)finish, square ? 52 : 164, 56);
            b.Draw(togetherArt, bounds, source, Color.White * (enabled ? alpha : .55f * alpha));
        }
        else
            FillRounded(b, bounds, finish switch { KeyFinish.Jade => Accent, KeyFinish.Russet => ErrorInk, _ => Cream }, 6);
        bounds.Y -= Math.Max(1, bounds.Height / 20);
        if (label is not null)
        {
            bounds.Inflate(-7, 0);
            Color ink = finish == KeyFinish.Jade ? Cream : TogetherInk;
            text.DrawSignLabel(b, label, bounds, ink * alpha, Math.Max(13, bounds.Height * 3 / 8));
        }
        return bounds;
    }

    // Each path starts on a blossom. The wind carries loose petals further
    // across the board than those dropping from the sheltered lower branch.
    private static readonly (int X, int Y, int LandingX)[] PetalPaths =
    {
        (237, 153, 42), (664, 144, 172), (396, 152, 60), (763, 237, 670),
        (337, 128, 52), (593, 105, 205), (508, 123, 94), (718, 226, 536),
        (273, 141, 84), (796, 140, 654), (454, 181, 162), (686, 75, 207),
        (360, 161, 96), (550, 126, 66), (788, 202, 729), (492, 169, 138),
        (623, 47, 75), (180, 179, 42), (735, 94, 515), (310, 185, 48),
        (582, 32, 165), (817, 95, 668), (365, 127, 49), (583, 32, 40),
        (638, 46, 91), (610, 63, 43), (244, 152, 40), (689, 60, 103),
        (332, 125, 56)
    };

    private void DrawFallingPetals(SpriteBatch b)
    {
        float fade = TogetherProgress(StageReady, StageReady + .5f);
        float t = (float)(togetherTime % 60);
        for (int i = 0; i < PetalPaths.Length; i++)
        {
            // Stagger releases, drift with the breeze and tumble independently.
            // All periods divide the minute so the clock can wrap invisibly.
            var start = PetalPaths[i];
            float phase = t * (7 + i % 6) / 60 + i * .618034f;
            float p = phase - MathF.Floor(phase);
            float sway = MathF.Tau * (p * (2 + i % 2) + i * .37f);
            float u = MathHelper.Lerp(start.X, start.LandingX, p) + 19 * MathF.Sin(sway) * MathF.Sin(p * MathF.PI);
            // The uppermost twigs catch a crosswind above the two birds.
            bool lofted = start.Y < 80;
            float landingY = lofted ? 200 + i % 4 * 13 : 419;
            float v = MathHelper.Lerp(start.Y, landingY, p * (.56f + .44f * p)) + 8 * MathF.Cos(sway);
            float opacity = fade * MathHelper.SmoothStep(0, 1, p * 9) *
                MathHelper.SmoothStep(0, 1, (1 - p) * 5);
            // Fade behind the lettering but keep the edges of the sky alive.
            if (v < 112)
                opacity *= 1 - MathHelper.SmoothStep(0, 1, (112 - v) / 22) *
                    MathHelper.SmoothStep(0, 1, (158 - MathF.Abs(u - 432)) / 55);
            if (v > 260 && v < 366)
                opacity *= 1 - MathHelper.SmoothStep(0, 1, (v - 260) / 24) *
                    MathHelper.SmoothStep(0, 1, (366 - v) / 22) *
                    MathHelper.SmoothStep(0, 1, (360 - MathF.Abs(u - 432)) / 80);
            if (opacity < .025f)
                continue;
            int pose = (int)(16 * (phase * 3 + .11f * MathF.Sin(sway) + i * .23f)) & 15;
            var source = new Rectangle(240 + pose * 24, 740, 24, 24);
            float size = (lofted ? 19 : 14) + i * 7 % 11;
            float scale = Math.Max(.36f, size * togetherBox.Height / (24f * Stage.Height));
            var centre = new Vector2(togetherBox.X + u * togetherBox.Width / Stage.Width,
                togetherBox.Y + v * togetherBox.Height / Stage.Height);
            b.Draw(togetherArt!, centre, source, Color.White * opacity, .66f * MathF.Sin(sway) - .48f,
                new Vector2(12, 12), scale, SpriteEffects.None, 0);
        }
    }
}

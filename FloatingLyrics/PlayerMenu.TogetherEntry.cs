using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private const float StageReady = 1.48f;
    private const float TogetherSeconds = 1.62f;
    // Opening the player to answer an incoming invitation bypasses the entrance.
    private double togetherTime = TogetherSeconds;

    private float TogetherProgress(float from, float to) =>
        MathHelper.SmoothStep(0, 1, ((float)togetherTime - from) / (to - from));

    private void DrawRisingBlocks(SpriteBatch b)
    {
        float t = (float)togetherTime;
        if (t < .15f)
            return;

        float glow = TogetherProgress(.15f, .32f) * (1 - TogetherProgress(.72f, 1.06f));
        if (glow > 0)
        {
            for (int i = 1; i <= 4; i++)
            {
                var halo = togetherButton;
                halo.Inflate(i * 3, i * 2);
                FillRounded(b, halo, Brass * (.065f * glow), 6);
            }
            Fill(b, new Rectangle(togetherButton.Left + 5, togetherButton.Top, togetherButton.Width - 10, 3), Cream * glow);
        }

        // All faces come from the final stage. Integer shared edges prevent seams
        // on non-integral UI scales. The sign, not the viewport, is the emitter.
        const int rows = 16, cols = 27;
        int PixelX(int x) => togetherBox.X + x * togetherBox.Width / Stage.Width;
        int PixelY(int y) => togetherBox.Y + y * togetherBox.Height / Stage.Height;
        for (int row = rows - 1; row >= 0; row--)
        {
            int v = row * Stage.Height / rows, bottom = (row + 1) * Stage.Height / rows;
            float high = 1 - row / (rows - 1f);
            for (int column = 0; column < cols; column++)
            {
                int u = column * Stage.Width / cols, right = (column + 1) * Stage.Width / cols;
                int seed = (row * 977 ^ column * 491 ^ ((row + 15) * (column + 89) * 67)) % 127;
                float side = 2f * column / (cols - 1) - 1;
                float launch = .18f + .39f * high + .14f * Math.Abs(side) + .00083f * seed;
                float flight = .46f + .16f * high + .00032f * (126 - seed);
                float p = (t - launch) / flight;
                if (p <= 0)
                    continue;
                var src = new Rectangle(u, v, right - u, bottom - v);
                var face = new Rectangle(PixelX(u), PixelY(v), PixelX(right) - PixelX(u), PixelY(bottom) - PixelY(v));
                if (p >= 1)
                {
                    b.Draw(togetherArt!, face, src, Color.White);
                    continue;
                }

                float arc = 4 * p * (1 - p);
                float drift = MathHelper.SmoothStep(0, 1, p);
                float rise = p * (2 - p);
                int origin = togetherButton.Center.X + (seed % 21 - 10) * togetherButton.Width / 28;
                float x = MathHelper.Lerp(origin, face.Center.X, drift) +
                    arc * togetherBox.Width * (.11f * side + (seed % 11 - 5) * .011f);
                float y = MathHelper.Lerp(togetherButton.Y, face.Center.Y, rise) -
                    arc * togetherBox.Height * (.12f + (seed % 13) * .009f);
                float grow = .22f + .78f * MathHelper.SmoothStep(0, 1, (p - .12f) / .84f);
                int w = Math.Max(2, (int)MathF.Round(face.Width * grow));
                int h = Math.Max(2, (int)MathF.Round(face.Height * grow));
                face = new Rectangle((int)MathF.Round(x) - w / 2, (int)MathF.Round(y) - h / 2, w, h);
                int depth = (int)MathF.Round(h * .24f * Math.Min(1, (1 - p) * 6));
                if (depth > 0)
                {
                    var edge = face;
                    edge.Y += depth;
                    b.Draw(togetherArt!, edge, src, new Color(119, 79, 102));
                    if (p < .42f)
                        Fill(b, edge, new Color(181, 70, 39) * (1 - p / .42f));
                }
                b.Draw(togetherArt!, face, src, Color.White);
                float flash = 1 - MathHelper.SmoothStep(0, 1, p / .73f);
                if (flash > 0)
                    Fill(b, face, (seed % 2 == 0 ? Brass : new Color(255, 175, 147)) * (.83f * flash));
                if (depth > 0)
                    Fill(b, new Rectangle(face.X, face.Y, w, Math.Max(1, depth / 2)), Cream * (.68f * (1 - p)));
            }
        }
    }

    private void DrawFinch(SpriteBatch b, int index)
    {
        float start = .015f + index * .076f;
        float show = TogetherProgress(start, start + .16f);
        if (show <= 0)
            return;
        int side = index == 0 ? -1 : 1;
        float t = (float)togetherTime;
        float flight = TogetherProgress(start, start + 1.42f);
        float arc = 4 * flight * (1 - flight);
        float phase = t * 31 + index * 1.4f;
        int pose = flight < 1 ? 3 + (int)MathF.Round(2 * MathF.Sin(phase)) : 0;
        float x = MathHelper.Lerp(togetherButton.Center.X + side * togetherButton.Width * .42f,
            togetherName.Center.X + side * togetherName.Width * .39f, flight);
        x += side * togetherBox.Width * .14f * arc;
        float y = MathHelper.Lerp(togetherButton.Y, togetherName.Y + 3, MathF.Sqrt(flight));
        y -= togetherBox.Height * (.36f + .055f * index) * arc + 3 * MathF.Sin(phase) * arc;
        // A small breath keeps their feet planted on the top edge of the plank.
        int w = (int)MathF.Round(Math.Max(39, togetherBox.Width * (.075f + .023f * arc)) * show);
        int h = (int)MathF.Round(w * (94f / 96 + .018f * MathF.Sin(t * 3 + index)));
        if (w < 1 || h < 1)
            return;
        var target = new Rectangle((int)x - w / 2, (int)y - h * 87 / 94, w, h);
        var source = new Rectangle(240 + pose * 96, 466 + index * 94, 96, 94);
        var flip = index == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
        var shadow = target;
        shadow.Offset(1, 3);
        b.Draw(togetherArt!, shadow, source, Color.Black * (.28f * show), 0, Vector2.Zero, flip, 0);
        b.Draw(togetherArt!, target, source, Color.White * show, 0, Vector2.Zero, flip, 0);
    }
}

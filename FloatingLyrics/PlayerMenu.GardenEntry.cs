using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private const double GardenEntrySeconds = 3.18;
    private double gardenEntryTime = -1;
    private bool EnteringGarden => gardenEntryTime >= 0;
    private float EntryProgress(float from, float to) =>
        MathHelper.SmoothStep(0, 1, ((float)gardenEntryTime - from) / (to - from));

    private void DrawGardenAssembly(SpriteBatch b, GardenArt art)
    {
        float open = EntryProgress(.29f, 2.12f);
        float join = EntryProgress(.35f, .92f);
        Rectangle oldFrame = ScanRect(350, 31, 300, 390);
        Rectangle frame = BlendBounds(oldFrame, WoodRect(0, 0, 1120, 611), open);
        // The top and bottom stretch out further than the scanner's short rails.
        Rectangle vertical = BlendBounds(oldFrame, WoodRect(0, 0, 1120, 611), EntryProgress(.22f, 1.37f));
        frame.Y = vertical.Y;
        frame.Height = vertical.Height;
        if (join > 0)
            DrawGrowingTimber(b, art.Board, frame, EntryProgress(.35f, .63f));
        if (join < 1)
            DrawDepartingScan(b, oldFrame, 1 - join);

        // The three courses interleave. Every piece is cut from its final
        // sprite, so there is no replacement image at the end of the motion.
        if (gardenEntryTime > .5)
            AssembleLayer(b, art.Board, 0, 0, 48, 30, 1.01f, 1.02f, .76f, timber: true);
        if (gardenEntryTime > 1.04)
            DrawVista(b, art);
        if (gardenEntryTime > 1.36)
            AssembleLayer(b, art.Flowers, -32, 312, 32, 22, 1.92f, .54f, .31f);
        if (gardenEntryTime > 2.22)
            DrawRecord(b, EntryProgress(2.22f, 3.06f));
        if (gardenEntryTime > 1.90)
            AssembleLayer(b, art.Foreground, -32, 476, 23, 20, 2.28f, .18f, .18f);
        if (gardenEntryTime < 2.65)
            DockPlatformSign(b, frame);
    }

    private void DrawDepartingScan(SpriteBatch b, Rectangle oldFrame, float opacity)
    {
        // The QR texture has already been released. Only the empty wooden
        // surround and maple branches are retained during confirmation.
        float lift = EntryProgress(.14f, .96f);
        Rectangle scene = scanScene;
        scene.Inflate((int)(scene.Width * .061f * lift), (int)(scene.Height * .061f * lift));
        Texture2D wood = maple!.Scan(b.GraphicsDevice, MapleArt.ScanLastFrame);
        var shadow = scene;
        shadow.Offset(0, 6);
        b.Draw(wood, shadow, new Color(48, 21, 14) * (.36f * opacity));
        b.Draw(wood, scene, Color.White * opacity);
        DrawScanLeaves(b, maple, opacity);

        // A stepped check briefly replaces the code before the inset opens.
        int unit = Math.Max(3, oldFrame.Width / 44);
        int cx = scene.Center.X, cy = scene.Center.Y - oldFrame.Height / 20;
        for (int i = 0; i < 13; i++)
        {
            float t = EntryProgress(.012f * i, .12f + .012f * i);
            int y = cy + (4 - Math.Abs(i - 4)) * unit + (int)(3 * unit * (1 - t));
            var tile = new Rectangle(cx + (i - 7) * unit, y, 2 * unit, 2 * unit);
            tile.Offset(0, 3);
            Fill(b, tile, new Color(15, 77, 58) * (t * opacity));
            tile.Offset(0, -3);
            Fill(b, tile, new Color(43, 147, 100) * (t * opacity));
        }
    }

    private void DrawGrowingTimber(SpriteBatch b, Texture2D board, Rectangle frame, float alpha)
    {
        // Slide the corner posts apart at their native width. Uncover new
        // lengths of timber between them without widening any of the pegs.
        int rail = Math.Max(1, width * 37 / GardenArt.Width);
        int inner = frame.Width - rail * 2;
        int crop = Math.Clamp((int)MathF.Round(inner * GardenArt.Width / (float)width), 1, 1046);
        var center = new Rectangle(560 - crop / 2, 0, crop, 611);
        var tone = Color.Lerp(Color.White, new Color(181, 130, 96), EntryProgress(.64f, 1.35f));
        var shadow = frame;
        shadow.Offset(2, 5);
        b.Draw(board, shadow, new Rectangle(0, 0, 1120, 611), Color.Black * (.24f * alpha));
        if (gardenEntryTime >= 2.68)
            return;
        b.Draw(board, new Rectangle(frame.X + rail, frame.Y, inner, frame.Height), center, tone * alpha);
        b.Draw(board, new Rectangle(frame.X, frame.Y, rail, frame.Height), new Rectangle(0, 0, 37, 611), Color.White * alpha);
        b.Draw(board, new Rectangle(frame.Right - rail, frame.Y, rail, frame.Height), new Rectangle(1083, 0, 37, 611), Color.White * alpha);
    }

    private void DockPlatformSign(SpriteBatch b, Rectangle frame)
    {
        Rectangle sign = ScanRect(421, 19, 158, 44);
        sign.Y += frame.Y - ScanRect(350, 31, 300, 390).Y;
        float glide = EntryProgress(.85f, 2.36f);
        var target = BlendBounds(sign, brand, glide);
        target.Y += (int)MathF.Round(height * .045f * MathF.Sin(glide * MathF.PI));
        string track = config.Provider switch
        {
            MusicProvider.QqMusic => "qq",
            MusicProvider.KuGouLite => "kugou",
            _ => "netease"
        };
        DrawWoodSign(b, maple!, target, track, 1, 1, 0, 1, 1 - EntryProgress(2.36f, 2.63f));
    }

    private void AssembleLayer(SpriteBatch b, Texture2D image, int x, int y, int stepX, int stepY,
        float first, float spread, float rise, bool timber = false, bool shadow = true)
    {
        float time = (float)gardenEntryTime;
        float complete = first + WaveDelay(spread, rise) + .15f;
        Rectangle all = WoodRect(x, y, image.Width, image.Height);
        // As each course seats, replace the short individual shadows with a
        // single silhouette so neighbouring pieces never shade one another.
        if (!timber && shadow && time > complete - .24f)
        {
            var shade = all;
            shade.Offset(2, 5);
            b.Draw(image, shade, Color.Black * (.24f * EntryProgress(complete - .24f, complete)));
        }
        if (time >= complete)
        {
            b.Draw(image, all, Color.White);
            return;
        }

        // Offset alternate courses. A stable per-block variation keeps the
        // outward wave legible across frame rates and window resizes.
        for (int row = (image.Height - 1) / stepY; row >= 0; row--)
        {
            int v = row * stepY;
            int h = Math.Min(stepY, image.Height - v);
            for (int col = -(row % 2) * (stepX / 2); col < image.Width; col += stepX)
            {
                int u = Math.Max(0, col);
                int w = Math.Min(col + stepX, image.Width) - u;
                float distance = Math.Min(1, Math.Abs(x + u + w * .5f - 560) / 560);
                float altitude = 1 - (v + h * .5f) / image.Height;
                int seed = (u * 73 ^ v * 157 ^ (u + 31) * (v + 11)) % 103;
                float dock = first + WaveDelay(spread * distance, rise * altitude) + seed * .0014f;
                float flight = timber && seed % 3 != 0 ? .28f : .51f + seed * .0008f;
                if (time <= dock - flight)
                    continue;
                var src = new Rectangle(u, v, w, h);
                Rectangle dest = WoodRect(x + u, y + v, w, h);
                float left = Math.Clamp((dock - time) / flight, 0, 1);
                float travel = left * left;
                int path = flight < .3f ? dest.Height * 2 : panel.Bottom - dest.Top + height / 11;
                int drift = (int)MathF.Round((panel.Center.X - dest.Center.X) * travel * .047f);
                dest.Offset(drift, (int)MathF.Round(travel * path));
                float inset = timber ? Math.Min(.21f, left * .44f) : travel * .18f;
                dest.Inflate(-(int)(dest.Width * inset), -(int)(dest.Height * inset));
                float alpha = Math.Min(1, (1 - left) * 4);
                int depth = (int)MathF.Round(Math.Min(1, left * 5) * dest.Height * .21f);
                if (depth > 0)
                {
                    var tileShadow = dest;
                    tileShadow.Offset(2, 5 + depth);
                    b.Draw(image, tileShadow, src, Color.Black * (.24f * alpha));
                    var edge = dest;
                    edge.Offset(0, depth);
                    b.Draw(image, edge, src, new Color(121, 90, 76) * alpha);
                }
                b.Draw(image, dest, src, Color.White * alpha);
                if (timber && depth > 0)
                    Fill(b, new Rectangle(dest.X, dest.Y, dest.Width, 2), Cream * (alpha * .8f));
            }
        }

        static float WaveDelay(float x, float y) =>
            .85f * MathF.Sqrt(x * x + y * y) + .15f * (x + y);
    }

    private void DrawArrivingControls(SpriteBatch b)
    {
        DrawGardenSidebar(b);
        // Use the settled sky and enamel surfaces as masks so the labels can
        // rise into view at native size without allocating another render target.
        Reveal(2.53f, DrawPlayback, garden!.Flowers, new Point(-32, 312), new Rectangle(227, 498, 858, 84));
        Rectangle home = Rectangle.Union(HomeOpening, HomeNotice);
        home.Height += 14; // Include the travel of the notice as it rises.
        Reveal(2.63f, DrawGardenHome, garden.Vista, GardenArt.VistaRegion.Location, home);
        Reveal(2.79f, DrawClose, garden.Vista, GardenArt.VistaRegion.Location, new Rectangle(1027, 41, 50, 68));

        void Reveal(float delay, Action<SpriteBatch> draw, Texture2D surface, Point origin, Rectangle region)
        {
            float t = EntryProgress(delay, delay + .36f);
            if (t <= 0)
                return;
            if (t >= 1)
            {
                draw(b);
                return;
            }
            Matrix place = Matrix.CreateTranslation(0, (int)((1 - t) * panel.Height / 53), 0);
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, transformMatrix: place);
            try { draw(b); }
            finally
            {
                b.End();
                b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
            }
            Rectangle bounds = WoodRect(region.X, region.Y, region.Width, region.Height);
            region.Offset(-origin.X, -origin.Y);
            b.Draw(surface, bounds, region, Color.White * (1 - t));
        }
    }
}

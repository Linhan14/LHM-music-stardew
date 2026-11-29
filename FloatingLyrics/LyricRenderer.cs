using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

internal sealed class LyricRenderer : IDisposable
{
    private const int Margin = 16;
    private const int SideGap = 90;
    private const int HeightAboveFarmer = 92;
    private const int MaxWidth = 350;
    private const int MaxParticles = 16;
    private const int WeatherSheetX = 352;
    private const int SpringSheetY = 1184;
    private const int SummerSheetY = 1200;
    private const int FallSheetY = 1216;
    private const int FrameSize = 16;
    private const int WeatherLastFrame = 10;
    private const float WeatherFrameMs = 99;
    private const float WeatherFrameVariationMs = 72;
    private const float Tilt = MathHelper.Pi / 15;
    private static readonly int[] ButterflyFrames = { 397, 398, 399, 398 };
    private static readonly Color ButterflyGlow = new(193, 226, 255);
    private static readonly Vector2 ParticleCenter = new(FrameSize / 2f);
    private readonly IGameContentHelper gameContent;
    private readonly Action<string> warn;
    private readonly Dictionary<LyricAppearance, Caption> captions = new();
    private readonly List<LyricAppearance> expired = new(4);
    private bool winterSpritesLoaded;
    private Texture2D? butterflySheet;
    private Texture2D? butterflyLight;

    public LyricRenderer(IGameContentHelper gameContent, Action<string> warn)
    {
        this.gameContent = gameContent;
        this.warn = warn;
    }

    public static int LineWidth(int viewportWidth)
    {
        int available = (viewportWidth - 2 * (Margin + SideGap)) / 2 - 2 * TextMask.Padding - 9;
        return Math.Clamp(available, 80, MaxWidth);
    }

    public void Draw(SpriteBatch batch, Farmer farmer, LyricTransition transition, int glowLevel)
    {
        var viewport = Game1.viewport;
        if (viewport.Width < 160 || viewport.Height < 120)
            return;

        GameLocation location = Game1.currentLocation;
        Vector2 viewportOrigin = new(viewport.X, viewport.Y);
        foreach (LyricTransition.Dissolve tail in transition.Dissolving)
        {
            if (captions.TryGetValue(tail.Appearance, out Caption? caption) && ReferenceEquals(caption.Location, location))
                DrawDissolve(batch, caption, caption.Motion.Position - viewportOrigin, tail, glowLevel);
        }
        if (transition.Active is not { } appearance || transition.Opacity <= 0)
            return;

        if (!captions.TryGetValue(appearance, out Caption? active))
        {
            Vector2 feet = farmer.StandingPixel.ToVector2();
            Vector2 anchor = Game1.GlobalToLocal(viewport, feet);
            if (anchor.X < 0 || anchor.X > viewport.Width || anchor.Y < 0 || anchor.Y > viewport.Height)
                return;

            LyricCue cue = appearance.Cue;
            TextMask mask = TextRasterizer.RenderLyric(cue);
            float scale = Math.Min(1, (LineWidth(viewport.Width) + 2 * TextMask.Padding) / (float)mask.Width);
            var (center, rotation) = PositionCaption(anchor, mask.Width * scale, mask.Height * scale, viewport.Width, viewport.Height, cue.OnLeft);
            var motion = new CaptionMotion(viewportOrigin + center, feet, rotation);
            active = new Caption(location, motion, scale, new LyricVisual(batch.GraphicsDevice, mask, cue.StartMs));
            captions.Add(appearance, active);
        }
        if (ReferenceEquals(active.Location, location))
            active.Visual.Draw(batch, active.Motion.Position - viewportOrigin, active.Motion.Rotation, transition.Opacity, glowLevel, active.Scale);
    }

    public void Update(Farmer farmer, LyricTransition transition, double elapsedMs)
    {
        if (transition.Active is { } appearance && captions.TryGetValue(appearance, out Caption? active))
        {
            if (ReferenceEquals(active.Location, Game1.currentLocation))
                active.Motion.Advance(farmer.StandingPixel.ToVector2(), (float)elapsedMs);
            else
            {
                active.Visual.Dispose();
                captions.Remove(appearance);
            }
        }
        ReleaseExpired(transition);
    }

    private void ReleaseExpired(LyricTransition transition)
    {
        expired.Clear();
        foreach (LyricAppearance appearance in captions.Keys)
        {
            bool active = appearance == transition.Active;
            foreach (LyricTransition.Dissolve tail in transition.Dissolving)
                active |= appearance == tail.Appearance;
            if (!active)
                expired.Add(appearance);
        }
        foreach (LyricAppearance appearance in expired)
        {
            captions[appearance].Visual.Dispose();
            captions.Remove(appearance);
        }
    }

    public void Clear()
    {
        foreach (Caption caption in captions.Values)
            caption.Visual.Dispose();
        captions.Clear();
    }

    public void Dispose() => Clear();

    private static (Vector2 Center, float Rotation) PositionCaption(Vector2 anchor, float width, float height, int viewWidth,
        int viewHeight, bool onLeft)
    {
        float cos = MathF.Cos(Tilt);
        float sin = MathF.Sin(Tilt);
        float halfWidth = (width * cos + height * sin) / 2;
        float halfHeight = (width * sin + height * cos) / 2;
        float leftSpace = anchor.X - SideGap - Margin;
        float rightSpace = viewWidth - anchor.X - SideGap - Margin;
        float preferredSpace = onLeft ? leftSpace : rightSpace;
        float alternateSpace = onLeft ? rightSpace : leftSpace;
        if (preferredSpace < Math.Min(2 * halfWidth, 100) && alternateSpace >= 2 * halfWidth)
            onLeft = !onLeft;

        float x = anchor.X + (onLeft ? -1 : 1) * (SideGap + halfWidth);
        float y = anchor.Y - HeightAboveFarmer - halfHeight;
        float clampedX = Math.Clamp(x, Margin + halfWidth, Math.Max(Margin + halfWidth, viewWidth - Margin - halfWidth));
        float clampedY = Math.Clamp(y, Margin + halfHeight, Math.Max(Margin + halfHeight, viewHeight - Margin - halfHeight));
        return (new Vector2(MathF.Round(clampedX), MathF.Round(clampedY)), onLeft ? -Tilt : Tilt);
    }

    private void DrawDissolve(SpriteBatch batch, Caption caption, Vector2 position, LyricTransition.Dissolve tail, int glowLevel)
    {
        caption.Visual.DrawDissolve(this, batch, position, caption.Motion.Rotation, caption.Scale,
            caption.Motion.OnLeft ? -21 : 21, tail.ParticleSeason, tail.AgeMs, tail.Opacity, glowLevel, 1);
    }

    private void DrawParticles(SpriteBatch batch, Particle[] particles, Vector2 origin, Vector2 position,
        float rotation, float textScale, float outward, Season season, float ageMs, float opacity, float effectScale)
    {
        Texture2D? butterflies = season == Season.Winter ? GetButterflySheet() : null;
        int weatherRow = season switch
        {
            Season.Summer => SummerSheetY,
            Season.Fall => FallSheetY,
            _ => SpringSheetY
        };
        Texture2D cursors = Game1.mouseCursors;
        if (butterflies is null && (cursors.Width < WeatherSheetX + (WeatherLastFrame + 1) * FrameSize ||
            cursors.Height < weatherRow + FrameSize))
            return;

        Matrix transform = Matrix.CreateRotationZ(rotation);
        foreach (Particle particle in particles)
        {
            float elapsed = ageMs - particle.DelayMs;
            if (elapsed <= 0)
                continue;
            float fadeIn = LyricTransition.Ease(elapsed / 220);
            float fadeOut = LyricTransition.Ease((LyricTransition.DissolveMs - ageMs) / 1_150);
            float alpha = opacity * fadeIn * fadeOut;
            if (alpha <= 0.01f)
                continue;

            float t = elapsed / (LyricTransition.DissolveMs - particle.DelayMs);
            float sway = MathF.Sin(particle.Phase + MathHelper.TwoPi * 1.4f * t) - MathF.Sin(particle.Phase);
            Vector2 start = Vector2.Transform((particle.Origin - origin) * textScale, transform);
            float driftX = (particle.Drift.X + outward) * t + sway * 9;
            if (butterflies is not null)
            {
                float lift = particle.Drift.Y * 0.36f * t;
                Vector2 butterflyPosition = position + start + new Vector2(driftX, -lift + sway * 3) * effectScale;
                DrawButterfly(batch, butterflies, butterflyPosition, particle, elapsed, alpha, effectScale);
                continue;
            }

            Vector2 drift = new(driftX, particle.Drift.Y * t * t - 12 * MathF.Sin(MathHelper.Pi * t));
            int animationStep = (int)(elapsed / particle.FrameMs) + (int)(particle.Phase * 3);
            Rectangle frame = WeatherFrame(animationStep, weatherRow);
            float angle = rotation + sway * 0.23f + particle.Spin * t;
            batch.Draw(cursors, position + start + drift * effectScale, frame, Color.White * alpha, angle,
                ParticleCenter, particle.Scale * effectScale, SpriteEffects.None, 0);
        }
    }

    // Match the three debris rows on Stardew Valley's cursor sheet.
    private static Rectangle WeatherFrame(int animationStep, int row)
    {
        int frame = animationStep % (2 * WeatherLastFrame);
        if (frame > WeatherLastFrame)
            frame = 2 * WeatherLastFrame - frame;
        return new Rectangle(WeatherSheetX + frame * FrameSize, row, FrameSize, FrameSize);
    }

    private void DrawButterfly(SpriteBatch batch, Texture2D sheet, Vector2 position, Particle particle, float elapsed, float alpha,
        float effectScale)
    {
        float scale = particle.Scale * effectScale;
        if (butterflyLight is { } light)
        {
            float lightScale = scale * 32f / Math.Max(light.Width, light.Height);
            batch.Draw(light, position, null, ButterflyGlow * (alpha * 0.34f), 0,
                new Vector2(light.Width / 2f, light.Height / 2f), lightScale, SpriteEffects.None, 0);
        }

        float speed = (particle.FrameMs - WeatherFrameMs) / WeatherFrameVariationMs;
        float flapMs = MathHelper.Lerp(45, 79, speed);
        int step = (int)(elapsed / flapMs) + (int)(particle.Phase * 3);
        Rectangle frame = AnimatedSprite.GetSourceRect(sheet.Width, FrameSize, FrameSize, ButterflyFrames[step % ButterflyFrames.Length]);
        batch.Draw(sheet, position, frame, Color.White * alpha, 0, ParticleCenter, scale, SpriteEffects.None, 0);
    }

    private Texture2D? GetButterflySheet()
    {
        if (winterSpritesLoaded)
            return butterflySheet;

        winterSpritesLoaded = true;
        // The game's winter critter starts at frame 397 and flaps through frames 398 and 399.
        Texture2D? sheet = LoadGameTexture("TileSheets/critters");
        if (sheet is null)
            return null;
        if (sheet.Width / FrameSize * (sheet.Height / FrameSize) <= ButterflyFrames[2])
        {
            warn("The game's critter sheet is missing the winter butterfly frames. Using spring petals.");
            return null;
        }
        butterflySheet = sheet;
        butterflyLight = LoadGameTexture("LooseSprites/Lighting/pinpointLight");
        return butterflySheet;
    }

    private Texture2D? LoadGameTexture(string asset)
    {
        try
        {
            return gameContent.Load<Texture2D>(asset);
        }
        catch (ContentLoadException)
        {
            warn($"Could not load lyric particle texture {asset}.");
            return null;
        }
    }

    private static Particle[] BuildParticles(TextMask mask, long timestamp)
    {
        const int step = 4;
        var pixels = new List<Vector2>();
        for (int x = 0; x < mask.Width; x += step)
        {
            for (int y = 0; y < mask.Height; y += step)
            {
                byte strongest = 0;
                Vector2 point = default;
                for (int row = y; row < Math.Min(y + step, mask.Height); row++)
                {
                    for (int column = x; column < Math.Min(x + step, mask.Width); column++)
                    {
                        byte alpha = mask.Alpha[row * mask.Width + column];
                        if (alpha > strongest)
                        {
                            strongest = alpha;
                            point = new Vector2(column, row);
                        }
                    }
                }
                if (strongest >= 92)
                    pixels.Add(point);
            }
        }

        var random = new Random(unchecked((int)timestamp));
        int count = Math.Min(pixels.Count, Math.Clamp((mask.Width - 2 * TextMask.Padding) / 20, 5, MaxParticles));
        var particles = new Particle[count];
        for (int i = 0; i < particles.Length; i++)
        {
            int beginning = i * pixels.Count / count;
            int end = (i + 1) * pixels.Count / count;
            Vector2 point = pixels[random.Next(beginning, end)];
            float spread = (point.X / mask.Width - 0.5f) * 38;
            var drift = new Vector2(spread + random.NextSingle() * 36 - 18, 24 + random.NextSingle() * 39);
            particles[i] = new Particle(point, drift, random.NextSingle() * 350, random.NextSingle() * MathHelper.TwoPi,
                1.28f + random.NextSingle() * 0.82f, random.NextSingle() * 1.8f - 0.9f,
                WeatherFrameMs + random.NextSingle() * WeatherFrameVariationMs);
        }
        return particles;
    }

    internal sealed class LyricVisual : IDisposable
    {
        private readonly LyricInk ink;
        private readonly Particle[] particles;

        public LyricVisual(GraphicsDevice device, TextMask mask, long seed)
        {
            particles = BuildParticles(mask, seed);
            ink = LyricInk.Create(device, mask);
        }

        public void Draw(SpriteBatch batch, Vector2 position, float angle, float opacity, int glow, float scale) =>
            ink.Draw(batch, position, angle, opacity, glow, scale);

        public void DrawDissolve(LyricRenderer renderer, SpriteBatch batch, Vector2 position, float angle, float scale,
            float outward, Season season, float ageMs, float opacity, int glow, float effectScale)
        {
            Draw(batch, position, angle, opacity * (1 - LyricTransition.Ease(ageMs / 570f)), glow, scale);
            renderer.DrawParticles(batch, particles, ink.Origin, position, angle,
                scale, outward, season, ageMs, opacity, effectScale);
        }

        public void Dispose() => ink.Dispose();
    }

    private sealed record Caption(GameLocation Location, CaptionMotion Motion, float Scale, LyricVisual Visual);
    private readonly record struct Particle(Vector2 Origin, Vector2 Drift, float DelayMs, float Phase, float Scale, float Spin, float FrameMs);

    private sealed class CaptionMotion
    {
        private const float HorizontalFollow = 0.88f;
        private const float HorizontalWarpDistance = 128;
        private const float CatchUpMs = 250;
        private const float RisePixelsPerSecond = 8;
        private const float LevelingMs = 3_600;
        private readonly Vector2 offset;
        private readonly float initialRotation;
        private float lastFarmerX;
        private float horizontalLag;
        private float ageMs;

        public Vector2 Position { get; private set; }
        public float Rotation { get; private set; }
        public bool OnLeft => initialRotation < 0;

        public CaptionMotion(Vector2 position, Vector2 farmer, float rotation)
        {
            offset = position - farmer;
            initialRotation = rotation;
            lastFarmerX = farmer.X;
            Position = position;
            Rotation = rotation;
        }

        public void Advance(Vector2 farmer, float elapsedMs)
        {
            float deltaX = farmer.X - lastFarmerX;
            lastFarmerX = farmer.X;
            // A large single-tick position jump reanchors the line near the farmer.
            if (MathF.Abs(deltaX) > HorizontalWarpDistance)
                horizontalLag = 0;
            else if (deltaX == 0)
                horizontalLag *= MathF.Exp(-elapsedMs / CatchUpMs);
            else
                horizontalLag += deltaX * (1 - HorizontalFollow);

            ageMs += elapsedMs;
            float rise = ageMs * (RisePixelsPerSecond / 1_000f);
            float leveling = LyricTransition.Ease(ageMs / LevelingMs);
            Position = farmer + offset - new Vector2(horizontalLag, rise);
            Rotation = initialRotation * (1 - leveling);
        }
    }
}

internal sealed class LyricInk : IDisposable
{
    private static readonly Color TextColor = new(255, 246, 222);
    private static readonly Color EdgeColor = new(255, 219, 138);
    private static readonly Color BloomColor = new(255, 148, 45);
    private static readonly Color Shadow = new(28, 22, 35);
    private static readonly Vector2[] ShadowOffsets = { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) };

    private readonly Texture2D fill;
    private readonly Texture2D edge;
    private readonly Texture2D bloom;
    public Vector2 Origin { get; }

    private LyricInk(Texture2D fill, Texture2D edge, Texture2D bloom)
    {
        this.fill = fill;
        this.edge = edge;
        this.bloom = bloom;
        Origin = new Vector2(fill.Width / 2f, fill.Height / 2f);
    }

    public static LyricInk Create(GraphicsDevice device, TextMask mask)
    {
        var layers = CreateGlowMasks(mask);
        Texture2D fill = mask.Upload(device);
        Texture2D? edge = null;
        try
        {
            edge = mask.Upload(device, layers.Edge);
            return new LyricInk(fill, edge, mask.Upload(device, layers.Bloom));
        }
        catch
        {
            edge?.Dispose();
            fill.Dispose();
            throw;
        }
    }

    public void Draw(SpriteBatch batch, Vector2 position, float rotation, float opacity, int glowLevel, float scale = 1)
    {
        if (opacity <= 0.01f)
            return;

        float intensity = glowLevel / (float)ModConfig.MaxGlow;
        if (glowLevel > 0)
            DrawLayer(batch, bloom, position, rotation, scale, BloomColor * ((0.19f + 0.57f * intensity) * opacity));
        foreach (Vector2 offset in ShadowOffsets)
            DrawLayer(batch, fill, position + offset * scale, rotation, scale, Shadow * (0.65f * opacity));
        if (glowLevel > 0)
            DrawLayer(batch, edge, position, rotation, scale, EdgeColor * ((0.25f + 0.75f * intensity) * opacity));
        DrawLayer(batch, fill, position, rotation, scale, TextColor * opacity);
    }

    private void DrawLayer(SpriteBatch batch, Texture2D texture, Vector2 position, float rotation, float scale, Color color) =>
        batch.Draw(texture, position, null, color, rotation, Origin, scale, SpriteEffects.None, 0);

    public void Dispose()
    {
        fill.Dispose();
        edge.Dispose();
        bloom.Dispose();
    }

    private static (byte[] Edge, byte[] Bloom) CreateGlowMasks(TextMask mask)
    {
        const float diagonal = 1.414214f;
        const float radius = 8;
        int width = mask.Width;
        int height = mask.Height;
        var distance = new float[mask.Alpha.Length];
        for (int i = 0; i < distance.Length; i++)
            distance[i] = mask.Alpha[i] >= 96 ? 0 : radius + 1;

        // A two-pass distance field makes the glow follow individual glyph edges.
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                float nearest = distance[i];
                if (x > 0)
                    nearest = Math.Min(nearest, distance[i - 1] + 1);
                if (y > 0)
                {
                    nearest = Math.Min(nearest, distance[i - width] + 1);
                    if (x > 0)
                        nearest = Math.Min(nearest, distance[i - width - 1] + diagonal);
                    if (x + 1 < width)
                        nearest = Math.Min(nearest, distance[i - width + 1] + diagonal);
                }
                distance[i] = nearest;
            }
        }

        var edge = new byte[distance.Length];
        var bloom = new byte[distance.Length];
        for (int y = height - 1; y >= 0; y--)
        {
            for (int x = width - 1; x >= 0; x--)
            {
                int i = y * width + x;
                float nearest = distance[i];
                if (x + 1 < width)
                    nearest = Math.Min(nearest, distance[i + 1] + 1);
                if (y + 1 < height)
                {
                    nearest = Math.Min(nearest, distance[i + width] + 1);
                    if (x > 0)
                        nearest = Math.Min(nearest, distance[i + width - 1] + diagonal);
                    if (x + 1 < width)
                        nearest = Math.Min(nearest, distance[i + width + 1] + diagonal);
                }
                distance[i] = nearest;
                int outsideInk = 255 - mask.Alpha[i];
                edge[i] = (byte)(outsideInk * LyricTransition.Ease((2.75f - nearest) / 2.3f));
                bloom[i] = (byte)(outsideInk * LyricTransition.Ease((radius - nearest) / (radius - 0.5f)));
            }
        }
        return (edge, bloom);
    }
}

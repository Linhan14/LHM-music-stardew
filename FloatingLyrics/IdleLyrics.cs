using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using static FloatingLyrics.LyricRenderer;

namespace FloatingLyrics;

/// <summary>Animate a window of real cues. Song position, not the frame rate, chooses the current verse.</summary>
internal sealed class IdleLyrics : IDisposable
{
    private const float ScrollMs = 480;
    private const int Title = -1;
    private readonly Dictionary<int, LyricVisual> visuals = new();
    private readonly List<Trail> trails = new();
    private Texture2D? shade;
    private LrcTimeline timeline = LrcTimeline.Empty;
    private string title = "";
    private int previousFocus = -1;
    private float from;
    private float ageMs;
    private float duration;
    private Season? exitSeason;
    private float sungFraction = 1;

    internal int First { get; private set; }
    internal int Focus { get; private set; } = -1;
    internal int Rows { get; private set; }
    internal static int VisibleRows(int height, int fontSize) => height >= Math.Max(440, fontSize * 16) ? 5 : 3;
    internal float Offset => MathHelper.Lerp(from, First, Progress);
    private float Progress => duration <= 0 ? 1 : LyricTransition.Ease(ageMs / duration);

    public void Update(LrcTimeline source, string song, long positionMs, float elapsedMs, int rows,
        Season? season, bool animate, bool leaving, float currentFraction = 1)
    {
        for (int i = trails.Count - 1; i >= 0; i--)
        {
            Trail tail = trails[i];
            tail.AgeMs += elapsedMs;
            if (!season.HasValue || tail.AgeMs >= LyricTransition.DissolveMs)
            {
                trails.RemoveAt(i);
                Release(tail.Index);
            }
        }
        if (!leaving || !season.HasValue)
            exitSeason = season;
        if (leaving)
            return;

        sungFraction = currentFraction;
        ageMs += elapsedMs;
        int index = source.VerseAt(positionMs);
        int focus = source.At(positionMs, out long? next) is null ? -1 : index;
        int first = Math.Clamp(index - rows / 2, 0, Math.Max(0, source.Verses.Count - rows));
        if (timeline != source || title != song || rows != Rows || first < First || first > First + 1)
        {
            // A seek, resize or a different track should not sweep the intervening lines past the player.
            ClearRows();
            timeline = source;
            title = song;
            Rows = rows;
            First = first;
            Focus = focus;
            duration = 0;
            return;
        }
        if (first == First && focus == Focus)
            return;

        from = Offset;
        if (first > First)
        {
            if (animate && season is { } trailSeason && visuals.ContainsKey(First))
            {
                if (trails.Count == 9)
                {
                    Release(trails[0].Index);
                    trails.RemoveAt(0);
                }
                trails.Add(new Trail(First, First - from, trailSeason));
            }
            else
                Release(First);
        }
        previousFocus = Focus;
        Focus = focus;
        First = first;
        ageMs = 0;
        duration = animate ? Math.Min(ScrollMs, Math.Max(1, (next - positionMs ?? 800) * 0.8f)) : 0;
    }

    public void Draw(LyricRenderer renderer, SpriteBatch batch, IdleTransition motion, ModConfig config, int screenHeight, bool left)
    {
        if (timeline.Verses.Count == 0 || (motion.PanelOpacity <= 0 && (motion.Camera <= 0 || motion.Leaving)))
            return;
        GraphicsDevice device = batch.GraphicsDevice;
        Viewport view = device.Viewport;
        if (view.Width < 96 || view.Height < 80)
            return;

        LyricStyle style = config.Style;
        float unit = view.Height / (float)Math.Max(1, screenHeight);
        // Rasterize at the larger reading size so the resting lines stay sharp after scrolling.
        int font = (int)MathF.Round(style.FontSize * Math.Clamp(screenHeight / 480f, 1.48f, 2f));
        float step = Math.Min(font * 2.04f * unit, view.Height * 0.83f / (Rows + 1.7f));
        float size = Math.Min(unit, step / (font * 1.86f));
        float width = view.Width * 0.46f;
        float top = (view.Height - (Rows - 1) * step) / 2 + step * 0.84f;
        float fade = motion.Leaving ? 1 - LyricTransition.Ease(motion.ExitMs / 760) : 1;
        float opacity = motion.PanelOpacity;
        float slide = (1 - opacity) * 12 * unit;
        int end = Math.Min(First + Rows, timeline.Verses.Count);

        // Prepare one text texture set per frame during the pan instead of all of them on the reveal frame.
        if (opacity <= 0)
        {
            if (!visuals.ContainsKey(Title))
                GetVisual(Title);
            else
                for (int i = First; i < end; i++)
                {
                    if (visuals.ContainsKey(i))
                        continue;
                    GetVisual(i);
                    break;
                }
            return;
        }

        // A feathered edge keeps the map visible behind the words, even with very dark custom ink.
        shade ??= MakeShade(device);
        Color ink = style.TextColor;
        Color contrast = ink.R * 3 + ink.G * 6 + ink.B < 1100 ? new Color(250, 244, 227) : new Color(9, 11, 20);
        int span = (int)(view.Width * 0.62f);
        batch.Draw(shade, new Rectangle(left ? 0 : view.Width - span, 0, span, view.Height), null,
            contrast * (0.58f * fade * opacity), 0, Vector2.Zero, left ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);

        DrawLine(Title, -1.68f, 1, 1);
        foreach (Trail trail in trails)
        {
            float lift = LyricTransition.Ease(trail.AgeMs / 540);
            DrawLine(trail.Index, MathHelper.Lerp(trail.StartRow, -0.76f, lift), 0.54f * fade, 1, trail);
        }

        for (int i = First; i < end; i++)
        {
            float row = i - Offset;
            float focus = MathHelper.Lerp(i == previousFocus ? 1 : 0, i == Focus ? 1 : 0, Progress);
            float edge = Math.Clamp(Math.Min(row, Rows - 1 - row), 0, 2);
            float alpha = MathHelper.Lerp(0.54f + edge * 0.12f, 1, focus);
            float appear = LyricTransition.Ease(Rows - row);
            DrawLine(i, row, alpha * appear, 1 + 0.15f * focus);
        }

        LyricVisual GetVisual(int index)
        {
            if (!visuals.TryGetValue(index, out LyricVisual? visual))
            {
                // Ellipsize very long titles before they can shrink below the size of the verses.
                TextMask mask = index == Title
                    ? TextRasterizer.RenderSongTitle(title, (int)MathF.Round(font * 1.2f),
                        Math.Max(font * 3, (int)(width / size * 1.12f) - 2 * TextMask.Padding))
                    : TextRasterizer.RenderLyric(timeline.Verses[index], font);
                long seed = index == Title ? 0 : timeline.Verses[index].StartMs;
                visuals.Add(index, visual = new LyricVisual(device, mask, seed, style.OutlineWidth));
            }
            return visual;
        }

        void DrawLine(int index, float row, float alpha, float emphasis, Trail? trail = null)
        {
            if (alpha <= 0)
                return;
            LyricVisual visual = GetVisual(index);
            float scale = Math.Min(size, width / (visual.Size.X * (index == Title ? 1 : 1.15f))) * emphasis;
            float inset = view.Width * 0.095f + visual.Size.X * scale / 2;
            Vector2 center = new(left ? inset : view.Width - inset, top + step * row + slide);
            float exit = motion.ExitMs - Math.Max(0, row + 1) * 32;
            if ((trail?.Season ?? exitSeason) is { } season && (trail is not null || (motion.Leaving && exit > 0)))
            {
                float age = trail?.AgeMs ?? exit;
                float tailFade = 1 - LyricTransition.Ease((motion.ExitMs - 780) / 810);
                visual.DrawDissolve(renderer, batch, center, 0, scale, left ? -18 : 18, season,
                    age, opacity * alpha * tailFade, style, unit);
            }
            else
                visual.Draw(batch, center, 0, opacity * alpha * (exitSeason.HasValue ? 1 : fade), style, scale,
                    index >= 0 && index == Focus ? sungFraction : 1);
        }
    }

    private static Texture2D MakeShade(GraphicsDevice device)
    {
        var pixels = new Color[192];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = Color.White * (1 - LyricTransition.Ease((i / 191f - 0.32f) / 0.68f));
        var texture = new Texture2D(device, pixels.Length, 1);
        texture.SetData(pixels);
        return texture;
    }

    private void Release(int index)
    {
        if (visuals.Remove(index, out LyricVisual? visual))
            visual.Dispose();
    }

    private void ClearRows()
    {
        foreach (LyricVisual visual in visuals.Values)
            visual.Dispose();
        visuals.Clear();
        trails.Clear();
        previousFocus = -1;
    }

    public void Dispose()
    {
        ClearRows();
        shade?.Dispose();
        shade = null;
    }

    private sealed record Trail(int Index, float StartRow, Season Season)
    {
        public float AgeMs { get; set; }
    }
}

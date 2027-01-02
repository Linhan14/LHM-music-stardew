using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace FloatingLyrics;

internal sealed class GameText : IDisposable
{
    private readonly Dictionary<SpriteFont, HashSet<char>> glyphs = new();
    private readonly Dictionary<string, SpriteFont?> fallbackFonts = new();
    private readonly Dictionary<LabelKey, Texture2D> rasterized = new();

    public void DrawLabel(SpriteBatch batch, string source, Rectangle bounds, Color color, float scale, bool centered, bool shrinkToFit = false)
    {
        if (source.Length == 0 || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        if (FindFont(source) is { } font)
        {
            Vector2 size = font.MeasureString(source);
            if (shrinkToFit && size.X * scale > bounds.Width)
                scale = Math.Max(0.55f, bounds.Width / size.X);
            if (size.X * scale > bounds.Width + 0.01f)
            {
                source = Truncate(font, source, bounds.Width / scale);
                size = font.MeasureString(source);
            }
            batch.DrawString(font, source, LabelPosition(bounds, size * scale, centered), color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            return;
        }

        int sizePx = Math.Clamp((int)MathF.Round(Game1.smallFont.LineSpacing * scale * 0.8f), 11, 28);
        DrawRasterLabel(batch, source, bounds, color, sizePx, centered, shrinkToFit, false);
    }

    public void DrawSignLabel(SpriteBatch batch, string label, Rectangle bounds, Color color, int sizePx,
        bool bold = true, int maxEm = 20)
    {
        if (bounds.Width > 0 && bounds.Height > 0)
            DrawRasterLabel(batch, label, bounds, color, sizePx, centered: true, shrinkToFit: true, bold, maxEm);
    }

    private void DrawRasterLabel(SpriteBatch batch, string source, Rectangle bounds, Color color, int sizePx,
        bool centered, bool shrinkToFit, bool bold, int maxEm = 0)
    {
        // Give fallback fonts the same shrink-to-fit behavior as the game's SpriteFont labels.
        int limit = maxEm > 0 ? sizePx * maxEm : shrinkToFit ? (int)MathF.Ceiling(bounds.Width * 1.45f) : bounds.Width;
        var key = new LabelKey(source, limit, sizePx, LocalizedContentManager.CurrentLanguageCode, bold);
        if (!rasterized.TryGetValue(key, out Texture2D? labelTexture))
        {
            TextMask mask = TextRasterizer.Render(source, limit, sizePx, bold);
            labelTexture = mask.Upload(batch.GraphicsDevice);
            rasterized.Add(key, labelTexture);
        }
        const int padding = TextMask.Padding;
        var labelSize = new Vector2(labelTexture.Width - 2 * padding, labelTexture.Height - 2 * padding);
        float fit = shrinkToFit && labelSize.X > bounds.Width ? bounds.Width / labelSize.X : 1;
        Vector2 position = LabelPosition(bounds, labelSize * fit, centered) - new Vector2(padding * fit);
        batch.Draw(labelTexture, position, null, color, 0, Vector2.Zero, fit, SpriteEffects.None, 0);
    }

    public void TrimCache()
    {
        const int maxLabels = 96;
        if (rasterized.Count <= maxLabels)
            return;
        foreach (LabelKey key in rasterized.Keys.Take(rasterized.Count - maxLabels).ToArray())
        {
            rasterized[key].Dispose();
            rasterized.Remove(key);
        }
    }

    public void ClearCache()
    {
        foreach (Texture2D texture in rasterized.Values)
            texture.Dispose();
        rasterized.Clear();
    }

    public void Dispose() => ClearCache();

    private SpriteFont? FindFont(string source)
    {
        SpriteFont font = Game1.smallFont;
        if (source.All(GetGlyphs(font).Contains))
            return font;
        if (GetFallbackAsset(source) is not { } asset)
            return null;

        if (!fallbackFonts.TryGetValue(asset, out SpriteFont? fallback))
        {
            try { fallback = Game1.content.Load<SpriteFont>(asset); }
            catch (ContentLoadException) { fallback = null; }
            fallbackFonts.Add(asset, fallback);
        }
        return fallback is not null && source.All(GetGlyphs(fallback).Contains) ? fallback : null;
    }

    private static Vector2 LabelPosition(Rectangle bounds, Vector2 size, bool centered) =>
        new((int)(centered ? bounds.X + (bounds.Width - size.X) / 2 : bounds.X),
            (int)(bounds.Y + (bounds.Height - size.Y) / 2));

    private static string Truncate(SpriteFont font, string text, float maxWidth)
    {
        const string ellipsis = "...";
        float available = maxWidth - font.MeasureString(ellipsis).X;
        return available <= 0 ? string.Empty : text[..FittingLength(font, text, available)].TrimEnd() + ellipsis;
    }

    private HashSet<char> GetGlyphs(SpriteFont font)
    {
        if (!glyphs.TryGetValue(font, out HashSet<char>? characters))
            glyphs.Add(font, characters = new HashSet<char>(font.Characters));
        return characters;
    }

    private static int FittingLength(SpriteFont font, string text, float maxWidth)
    {
        int low = 0;
        int high = text.Length;
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (font.MeasureString(text[..middle]).X <= maxWidth)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    private static string? GetFallbackAsset(string text)
    {
        if (text.Any(character => character is >= '\uac00' and <= '\ud7af'))
            return "Fonts/SmallFont.ko-KR";
        if (text.Any(character => character is >= '\u3040' and <= '\u30ff'))
            return "Fonts/SmallFont.ja-JP";
        if (text.Any(character => character is >= '\u3000' and <= '\u303f' or >= '\u3400' and <= '\u9fff'))
            return "Fonts/SmallFont.zh-CN";
        return null;
    }

    private readonly record struct LabelKey(string Source, int Width, int PixelSize, LocalizedContentManager.LanguageCode Language, bool Bold);
}

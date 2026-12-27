using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace FloatingLyrics;

internal sealed record TextMask(int Width, int Height, byte[] Alpha)
{
    public const int Padding = 10;

    public Texture2D Upload(GraphicsDevice device, byte[]? alpha = null)
    {
        XnaColor[] pixels = Array.ConvertAll(alpha ?? Alpha, value => new XnaColor(value, value, value, value));
        var texture = new Texture2D(device, Width, Height);
        try
        {
            texture.SetData(pixels);
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }
}

internal static class TextRasterizer
{
    public static TextMask Render(string source, int maxWidth, int pixelSize, bool bold = false)
    {
        using var layout = new LineLayout(pixelSize, bold ? FontStyle.Bold : FontStyle.Regular);
        string line = Normalize(source);
        return layout.Rasterize(line, SelectFamily(line, JapaneseUi), maxWidth);
    }

    public static TextMask RenderLyric(LyricCue cue, int pixelSize)
    {
        using var layout = new LineLayout(pixelSize);
        string line = Normalize(cue.Text);
        return layout.Rasterize(line, cue.FontFamily ?? SelectFamily(line, JapaneseUi));
    }

    public static TextMask RenderSongTitle(string source, int pixelSize, int maxWidth)
    {
        using var layout = new LineLayout(pixelSize, FontStyle.Bold | FontStyle.Italic);
        string line = Normalize(source);
        return layout.Rasterize(line, SelectFamily(line, JapaneseUi), Math.Min(maxWidth, pixelSize * 24));
    }

    private static bool JapaneseUi => LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ja;

    private static string Normalize(string text) => text.Normalize(NormalizationForm.FormC)
        .Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

    private static string SelectFamily(string source, bool preferJapanese)
    {
        bool hasKana = false;
        bool hasHan = false;
        foreach (Rune rune in source.EnumerateRunes())
        {
            int value = rune.Value;
            if (value is >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xA960 and <= 0xA97F
                or >= 0xAC00 and <= 0xD7FF or >= 0xFFA0 and <= 0xFFDC)
                return "Malgun Gothic";
            hasKana |= value is >= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF
                or >= 0xFF66 and <= 0xFF9F or >= 0x1B000 and <= 0x1B16F;
            hasHan |= value is >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF;
        }
        if (hasKana || (hasHan && preferJapanese))
            return "Yu Gothic UI";
        return hasHan ? "Microsoft YaHei UI" : "Segoe UI";
    }

    internal sealed class LineLayout : IDisposable
    {
        private readonly int pixelSize;
        private readonly FontStyle fontStyle;
        private readonly Bitmap sample = new(1, 1, PixelFormat.Format32bppArgb);
        private readonly Graphics measure;
        private readonly StringFormat format = StringFormat.GenericTypographic;
        private readonly Dictionary<string, Font> fonts = new();

        public LineLayout(int pixelSize, FontStyle fontStyle = FontStyle.Regular)
        {
            this.pixelSize = pixelSize;
            this.fontStyle = fontStyle;
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            measure = Graphics.FromImage(sample);
            measure.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public (string FontFamily, List<string> Lines) Split(string source, int maxWidth, bool preferJapanese)
        {
            string remaining = Normalize(source);
            string family = SelectFamily(remaining, preferJapanese);
            Font font = GetFont(family);
            float MeasurePart(string part) => Measure(part, font);
            var lines = new List<string>();
            while (remaining.Length > 0)
            {
                if (MeasurePart(remaining) <= maxWidth)
                {
                    lines.Add(remaining);
                    break;
                }
                int end = FindFittingLength(remaining, maxWidth, MeasurePart);
                end = end == 0 ? StringInfo.GetNextTextElement(remaining).Length : FindPhraseBoundary(remaining, end);
                lines.Add(remaining[..end].TrimEnd());
                remaining = remaining[end..].TrimStart();
            }
            return (family, lines);
        }

        public TextMask Rasterize(string line, string family, int? maxWidth = null)
        {
            Font font = GetFont(family);
            float width = Measure(line, font);
            if (maxWidth is { } limit && width > limit)
            {
                const string ellipsis = "…";
                float ellipsisWidth = Measure(ellipsis, font);
                line = ellipsisWidth > limit ? string.Empty :
                    line[..FindFittingLength(line, limit - ellipsisWidth, part => Measure(part, font))].TrimEnd() + ellipsis;
                width = Math.Min(limit, Measure(line, font));
            }

            const int padding = TextMask.Padding;
            if (font.Italic)
                width += pixelSize * 0.2f; // Allow for the final glyph's overhang.
            int height = (int)Math.Ceiling(font.GetHeight(measure));
            using var image = new Bitmap(Math.Max(1, (int)Math.Ceiling(width)) + 2 * padding, height + 2 * padding,
                PixelFormat.Format32bppArgb);
            using (var canvas = Graphics.FromImage(image))
            {
                canvas.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                canvas.DrawString(line, font, Brushes.White, new PointF(padding, padding), format);
            }
            return new TextMask(image.Width, image.Height, CopyAlpha(image));
        }

        private Font GetFont(string family)
        {
            if (!fonts.TryGetValue(family, out Font? font))
            {
                font = new Font(family, pixelSize, fontStyle, GraphicsUnit.Pixel);
                fonts.Add(family, font);
            }
            return font;
        }

        private float Measure(string text, Font font) => measure.MeasureString(text, font, 32_768, format).Width;

        public void Dispose()
        {
            foreach (Font font in fonts.Values)
                font.Dispose();
            format.Dispose();
            measure.Dispose();
            sample.Dispose();
        }
    }

    private static int FindPhraseBoundary(string text, int end)
    {
        for (int i = end - 1; i >= end / 2; i--)
        {
            if (char.IsWhiteSpace(text[i]) || text[i] is ',' or '.' or '!' or '?' or '，' or '。' or '、' or '！' or '？' or '…')
                return i + 1;
        }
        return end;
    }

    private static int FindFittingLength(string text, float maxWidth, Func<string, float> measure)
    {
        int[] elements = StringInfo.ParseCombiningCharacters(text);
        int low = 0;
        int high = elements.Length;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            int end = middle == elements.Length ? text.Length : elements[middle];
            if (measure(text[..end]) <= maxWidth)
                low = middle;
            else
                high = middle - 1;
        }
        return low == elements.Length ? text.Length : elements[low];
    }

    private static byte[] CopyAlpha(Bitmap bitmap)
    {
        var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var alpha = new byte[bounds.Width * bounds.Height];
            var row = new byte[bounds.Width * 4];
            for (int y = 0; y < bounds.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                for (int x = 0; x < bounds.Width; x++)
                    alpha[y * bounds.Width + x] = row[x * 4 + 3];
            }
            return alpha;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}

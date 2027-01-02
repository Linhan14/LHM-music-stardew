using System.Globalization;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

internal readonly record struct LyricCue(long StartMs, string Text, bool OnLeft, string? FontFamily = null,
    SpicaMark[]? Marks = null);
internal readonly record struct LyricLayout(int Width, int FontSize, bool PreferJapanese);

internal sealed partial class LrcTimeline
{
    private static readonly Regex Timestamp = new(
        @"\G\[(?<minutes>[0-9]{1,8}):(?<seconds>[0-5][0-9])(?:[.:](?<fraction>[0-9]{1,3}))?\]",
        RegexOptions.CultureInvariant);
    private static readonly Regex Offset = new(
        @"^\[offset\s*:\s*([+-]?[0-9]{1,9})\s*\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static LrcTimeline Empty { get; } = new(Array.Empty<LyricCue>());

    private readonly LyricCue[] lines;

    // Empty timestamp markers end the highlight during an instrumental break,
    // but don't take up rows in the scrolling view.
    public IReadOnlyList<LyricCue> Verses { get; }

    private LrcTimeline(LyricCue[] lines)
    {
        this.lines = lines;
        Verses = Array.FindAll(lines, static cue => cue.Text.Length != 0);
    }

    public static LrcTimeline Parse(string content)
    {
        var parsed = new List<Line>();
        long offset = 0;
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } rawLine)
        {
            string line = rawLine.Trim();
            Match tag = Offset.Match(line);
            if (tag.Success)
            {
                offset = long.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture);
                continue;
            }

            MatchCollection timestamps = Timestamp.Matches(line);
            if (timestamps.Count == 0)
                continue;

            Match last = timestamps[^1];
            string lyric = line[(last.Index + last.Length)..].Trim();
            long? origin = null;
            foreach (Match timestamp in timestamps)
            {
                long minutes = long.Parse(timestamp.Groups["minutes"].Value, CultureInfo.InvariantCulture);
                int seconds = int.Parse(timestamp.Groups["seconds"].Value, CultureInfo.InvariantCulture);
                string fraction = timestamp.Groups["fraction"].Value.PadRight(3, '0');
                int milliseconds = int.Parse(fraction, CultureInfo.InvariantCulture);
                long start = minutes * 60_000 + seconds * 1_000 + milliseconds;
                origin ??= start;
                parsed.Add(new Line(start, lyric, origin.Value));
            }
        }

        // A positive offset advances the lyrics. The last entry wins at a duplicate time.
        bool onLeft = true;
        var cues = new List<LyricCue>();
        foreach (var group in parsed.OrderBy(line => line.StartMs).GroupBy(line => line.StartMs))
        {
            Line line = group.Last();
            string text = line.Text;
            SpicaMark[]? marks = null;
            if (SpicaLyricTiming.HasInlineTiming(text))
                (text, marks) = SpicaLyricTiming.Decode(text, line.StartMs - line.OriginMs - offset);
            cues.Add(new LyricCue(line.StartMs - offset, text, onLeft, Marks: marks));
            if (text.Length > 0)
                onLeft = !onLeft;
        }
        return new LrcTimeline(cues.ToArray());
    }

    private static int UpperBound(IReadOnlyList<LyricCue> cues, long positionMs)
    {
        int low = 0;
        int high = cues.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (cues[middle].StartMs <= positionMs)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    public int VerseAt(long positionMs) => UpperBound(Verses, positionMs) - 1;

    public LyricCue? At(long positionMs, out long? nextChangeMs)
    {
        int low = UpperBound(lines, positionMs);
        nextChangeMs = low < lines.Length ? lines[low].StartMs : null;
        return low == 0 || lines[low - 1].Text.Length == 0 ? null : lines[low - 1];
    }

    public LrcTimeline WithSingleLines(LyricLayout settings, long durationMs, CancellationToken cancellationToken)
    {
        if (lines.Length == 0)
            return this;

        const long maxTimePerPart = 2_000;
        const long maxTimePerTextElement = 750;
        using var layout = new TextRasterizer.LineLayout(settings.FontSize);
        var result = new List<LyricCue>(lines.Length);
        bool onLeft = true;
        for (int i = 0; i < lines.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LyricCue line = lines[i];
            if (line.Text.Length == 0)
            {
                result.Add(line with { OnLeft = onLeft });
                continue;
            }

            var (family, parts) = layout.Split(line.Text, settings.Width, settings.PreferJapanese);
            long end = i + 1 < lines.Length ? lines[i + 1].StartMs : Math.Max(durationMs, line.StartMs + 1);
            if (line.Marks is { Length: > 0 })
            {
                int column = 0;
                foreach (string part in parts)
                {
                    int index = line.Text.IndexOf(part, column, StringComparison.Ordinal);
                    if (index < 0)
                        index = column;
                    result.Add(SpicaLyricTiming.Slice(line, index, part, end, onLeft, family));
                    column = Math.Min(line.Text.Length, index + part.Length);
                    onLeft = !onLeft;
                }
                continue;
            }
            long interval = end - line.StartMs;
            long equalTimeBudget = maxTimePerPart * parts.Count;

            // Long intervals give each segment a share based on its text length.
            int[]? weights = parts.Count > 1 && interval > equalTimeBudget
                ? parts.Select(part => new StringInfo(part).LengthInTextElements).ToArray() : null;
            int totalWeight = weights?.Sum() ?? parts.Count;
            long displayTime = weights is null ? interval :
                Math.Min(interval, Math.Max(equalTimeBudget, maxTimePerTextElement * totalWeight));
            int precedingWeight = 0;
            for (int part = 0; part < parts.Count; part++)
            {
                long start = line.StartMs + displayTime * precedingWeight / totalWeight;
                result.Add(new LyricCue(start, parts[part], onLeft, family, line.Marks));
                onLeft = !onLeft;
                precedingWeight += weights?[part] ?? 1;
            }

            if (displayTime < interval)
                result.Add(new LyricCue(line.StartMs + displayTime, string.Empty, onLeft));
        }
        return new LrcTimeline(result.ToArray());
    }

    private readonly record struct Line(long StartMs, string Text, long OriginMs);
}

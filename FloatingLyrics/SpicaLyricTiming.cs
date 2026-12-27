// Adapted from Spica-Kg App/PlayerState.Playback.cs (LyricCursor), revision 2da7929.
// Copyright (c) 2026 to_mo_to. MIT license, see licenses/Spica-Kg-LICENSE.txt.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

// A mark identifies a UTF-16 position in the visible text and its absolute media time.
// Repeated LRC timestamps move all inline marks with the line, including its offset.
internal readonly record struct SpicaMark(int Index, long TimeMs);

internal static class SpicaLyricTiming
{
    private static readonly Regex Inline = new(@"<([0-9]{1,8}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?>",
        RegexOptions.CultureInvariant);

    public static bool HasInlineTiming(string text) => text.Contains('<') && Inline.IsMatch(text);

    public static (string Text, SpicaMark[] Marks) Decode(string lyric, long shift)
    {
        var text = new StringBuilder(lyric.Length);
        var marks = new List<SpicaMark>();
        int start = 0;
        bool sorted = true;
        foreach (Match match in Inline.Matches(lyric))
        {
            text.Append(lyric, start, match.Index - start);
            start = match.Index + match.Length;
            long time = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 60_000 +
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1_000 +
                int.Parse(match.Groups[3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture) + shift;
            if (marks.Count != 0 && time < marks[^1].TimeMs)
                sorted = false;
            marks.Add(new SpicaMark(text.Length, time));
        }
        text.Append(lyric, start, lyric.Length - start);
        string raw = text.ToString();
        string clean = raw.Trim().Normalize();
        int trim = raw.Length - raw.TrimStart().Length;
        if (!sorted || clean.Length != raw.Trim().Length)
            return (clean, Array.Empty<SpicaMark>());
        for (int i = 0; i < marks.Count; i++)
            marks[i] = marks[i] with { Index = Math.Clamp(marks[i].Index - trim, 0, clean.Length) };
        return (clean, marks.ToArray());
    }

    // Null marks keep the original flat colour for untimed sources. An empty array
    // uses the line interval as a fallback when no inline times are present.
    public static float Progress(LyricCue cue, long positionMs, long endMs)
    {
        if (cue.Marks is null || cue.Text.Length == 0)
            return 1;
        var previous = new SpicaMark(0, cue.StartMs);
        foreach (var point in cue.Marks)
        {
            if (positionMs < point.TimeMs)
                return Between(previous, point, positionMs) / cue.Text.Length;
            previous = point;
        }
        return Between(previous, new SpicaMark(cue.Text.Length, endMs), positionMs) / cue.Text.Length;
    }

    private static float Between(SpicaMark first, SpicaMark last, long time)
    {
        if (last.TimeMs <= first.TimeMs)
            return last.Index;
        float fraction = Math.Clamp((time - first.TimeMs) / (float)(last.TimeMs - first.TimeMs), 0, 1);
        return first.Index + (last.Index - first.Index) * fraction;
    }

    public static LyricCue Slice(LyricCue source, int column, string part, long endMs, bool left, string family)
    {
        var marks = source.Marks!;
        var clipped = new List<SpicaMark>();
        long TimeAt(int index)
        {
            var previous = new SpicaMark(0, source.StartMs);
            foreach (var mark in marks)
            {
                if (mark.Index >= index)
                    return Interpolate(previous, mark);
                previous = mark;
            }
            return Interpolate(previous, new SpicaMark(source.Text.Length, endMs));

            long Interpolate(SpicaMark a, SpicaMark b)
            {
                long time = b.Index == a.Index ? b.TimeMs :
                    a.TimeMs + (b.TimeMs - a.TimeMs) * (index - a.Index) / (b.Index - a.Index);
                return Math.Clamp(time, source.StartMs, Math.Max(source.StartMs, endMs - 1));
            }
        }
        long start = column == 0 ? source.StartMs : TimeAt(column);
        foreach (var point in marks)
        {
            if (point.Index >= column && point.Index <= column + part.Length)
                clipped.Add(point with { Index = point.Index - column });
        }
        if (column + part.Length < source.Text.Length && (clipped.Count == 0 || clipped[^1].Index != part.Length))
            clipped.Add(new SpicaMark(part.Length, TimeAt(column + part.Length)));
        return new LyricCue(start, part, left, family, clipped.ToArray());
    }
}

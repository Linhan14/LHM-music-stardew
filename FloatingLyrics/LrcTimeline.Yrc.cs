using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FloatingLyrics;

internal sealed partial class LrcTimeline
{
    private static readonly Regex YrcLine = new(@"^\[([0-9]{1,9}),([0-9]{1,9})\]", RegexOptions.CultureInvariant);
    private static readonly Regex YrcWord = new(@"\(([0-9]{1,9}),([0-9]{1,9}),0\)", RegexOptions.CultureInvariant);

    // YRC marks are absolute milliseconds. Preserve gaps between words as well as
    // the end of each line, so highlighting stops during instrumental breaks.
    internal static LrcTimeline ParseYrc(string content)
    {
        var cues = new List<LyricCue>();
        using var reader = new StringReader(content);
        bool left = true;
        long end = -1;
        while (reader.ReadLine() is { } line)
        {
            var header = YrcLine.Match(line);
            if (!header.Success)
                continue;
            long start = Number(header, 1);
            long duration = Number(header, 2);
            var words = YrcWord.Matches(line);
            if (duration == 0 || words.Count == 0 || words[0].Index != header.Length ||
                cues.Count > 0 && start <= cues[^1].StartMs)
                continue;

            var text = new StringBuilder();
            var marks = new List<SpicaMark>();
            for (int i = 0; i < words.Count; i++)
            {
                Match word = words[i];
                long at = Number(word, 1);
                if (at < start || at > start + duration || i > 0 && at < Number(words[i - 1], 1))
                    return Empty;
                int from = word.Index + word.Length;
                int until = i + 1 < words.Count ? words[i + 1].Index : line.Length;
                long limit = i + 1 < words.Count ? Number(words[i + 1], 1) : start + duration;
                marks.Add(new SpicaMark(text.Length, at));
                text.Append(line, from, until - from);
                marks.Add(new SpicaMark(text.Length, Math.Min(limit, at + Number(word, 2))));
            }
            if (text.Length == 0)
                continue;
            if (end >= 0 && start - end > 500)
                cues.Add(new LyricCue(end, "", left));
            cues.Add(new LyricCue(start, text.ToString(), left, Marks: marks.ToArray()));
            left = !left;
            end = start + duration;
        }
        if (end < 0)
            return Empty;
        cues.Add(new LyricCue(end, "", left));
        return new LrcTimeline(cues.ToArray());

        static long Number(Match m, int group) => long.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
    }
}

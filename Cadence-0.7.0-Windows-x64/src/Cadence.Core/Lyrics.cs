using System.Globalization;
using System.Text.RegularExpressions;

namespace Cadence.Core;

public sealed record LyricLine(double Seconds, string Text);
public sealed record LyricDocument(IReadOnlyList<LyricLine> Lines, string? PlainText = null, bool Instrumental = false)
{
    public bool IsSynced => Lines.Count > 0;

    // A line's time belongs to the recording after applying both the LRC and
    // the listener's offsets. Equal timestamps can represent a translation.
    public (double Start, double End)? Phrase(int index, double offset, double duration, double minimum = 0)
    {
        if ((uint)index >= Lines.Count || !double.IsFinite(duration) || duration <= 0 ||
            !double.IsFinite(offset) || !double.IsFinite(minimum) || minimum < 0) return null;
        double start = Math.Max(0, Lines[index].Seconds + offset);
        if (!(start < duration)) return null;
        // Group very short consecutive lines for the existing two-second A–B loop.
        for (int next = index + 1; next < Lines.Count; next++)
        {
            double end = Math.Min(duration, Lines[next].Seconds + offset);
            if (end > start && end - start >= minimum) return (start, end);
        }
        // Avoid treating an instrumental outro as part of the last phrase.
        double tail = Math.Min(duration, start + 6);
        return tail - start >= minimum ? (start, tail) : null;
    }

    public int ActiveIndex(double position)
    {
        if (!double.IsFinite(position) || Lines.Count == 0 || position < Lines[0].Seconds) return -1;
        int low = 0, high = Lines.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (Lines[middle].Seconds <= position) low = middle + 1; else high = middle - 1;
        }
        return high;
    }
}

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,3}):([0-5]\d)(?:[.:](\d{1,3}))?\]")]
    private static partial Regex Stamp();
    [GeneratedRegex(@"\[offset:([+-]?\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Offset();
    public static LyricDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        double offset = 0;
        var match = Offset().Match(text);
        if (match.Success && long.TryParse(match.Groups[1].Value, out var milliseconds)) offset = milliseconds / 1000d;
        var lines = new List<LyricLine>();
        foreach (var row in text.Replace("\r", "").Split('\n'))
        {
            var stamps = Stamp().Matches(row);
            if (stamps.Count == 0) continue;
            var words = Stamp().Replace(row, "").Trim();
            foreach (Match stamp in stamps)
            {
                var fraction = stamp.Groups[3].Value;
                double second = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture);
                if (fraction.Length > 0) second += int.Parse(fraction, CultureInfo.InvariantCulture) / Math.Pow(10, fraction.Length);
                // Positive LRC offsets advance lyric timing relative to the playback clock.
                lines.Add(new(Math.Max(0, second - offset), words));
            }
        }
        var ordered = lines.OrderBy(line => line.Seconds).DistinctBy(line => (line.Seconds, line.Text)).ToArray();
        return new(ordered, ordered.Length == 0 ? text.Trim() : null);
    }
}

public sealed record TrackIdentity(string Title, string Artist, string Album, double Duration)
{
    public string Key => $"{Title}\u001f{Artist}\u001f{Album}\u001f{Math.Round(Duration)}";
}

public static class LyricMatch
{
    public static bool Accept(TrackIdentity requested, string title, string artist, double duration) =>
        Normalize(requested.Title) == Normalize(title) && Normalize(requested.Artist) == Normalize(artist) &&
        double.IsFinite(duration) && duration > 0 &&
        (Math.Abs(requested.Duration - duration) <= 2 ||
         Math.Abs(Math.Round(requested.Duration) - Math.Round(duration)) <= 2);

    internal static string Normalize(string text)
    {
        var cleaned = text.Trim()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"')
            .Replace('\u2013', '-')
            .Replace('\u2014', '-')
            .Replace(".", "");
        return string.Join(' ', cleaned.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }
}

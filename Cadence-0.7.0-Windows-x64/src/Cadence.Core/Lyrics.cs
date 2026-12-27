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
    [GeneratedRegex(@"\[([0-9]{1,3}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?\]")]
    private static partial Regex Stamp();
    [GeneratedRegex(@"\[offset:([+-]?[0-9]+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Offset();
    public static LyricDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        double offset = 0;
        var match = Offset().Match(text);
        if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds)) offset = milliseconds / 1000d;
        var lines = new List<LyricLine>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } row)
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

public static partial class LyricMatch
{
    [GeneratedRegex(@"\b(?:live|acoustic|remix|instrumental|karaoke|sped\s+up|slowed|demo|piano|unplugged|orchestral|extended|mashup|cover)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VariantWords();

    [GeneratedRegex(@"\s*[\(\[\uFF08]\s*(?:(?:feat\.?|ft\.?|featuring|with)\b[^)\]\uFF09]*|[^)\]\uFF09]*\bremaster(?:ed)?\b[^)\]\uFF09]*|radio\s+edit|single\s+version|album\s+version|original\s+mix|clean|explicit|mono|stereo|from\s+[""'\u201C\u2018][^)\]\uFF09]*)\s*[\)\]\uFF09]", RegexOptions.IgnoreCase)]
    private static partial Regex BracketedSuffix();

    [GeneratedRegex(@"\s+[-–—]\s+(?:(?:(?:19|20)\d{2}\s+)?(?:digital\s+)?remaster(?:ed)?\b.*|radio\s+edit|single\s+version|album\s+version|original\s+mix|from\s+[""'\u201C\u2018].*|(?:feat\.?|ft\.?|featuring|with)\b.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DashSuffix();

    [GeneratedRegex(@"(?:\s*[,&;/、，×]\s*|\s+(?:feat\.|ft\.)\s*|\s+(?:feat|ft|featuring|with|x)\s+)", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSeparators();

    public static bool Accept(TrackIdentity requested, string title, string artist, double duration, bool relaxed = false)
    {
        if (!double.IsFinite(duration) || duration <= 0 || !double.IsFinite(requested.Duration) || requested.Duration <= 0)
            return false;

        if (!relaxed)
        {
            return Normalize(requested.Title) == Normalize(title) &&
                   Normalize(requested.Artist) == Normalize(artist) &&
                   DurationWithin(requested.Duration, duration, 2);
        }

        if (!DurationWithin(requested.Duration, duration, 5)) return false;
        if (!VariantsMatch(requested.Title, title)) return false;

        string reqClean = Normalize(CleanTitle(requested.Title));
        string candClean = Normalize(CleanTitle(title));
        if (string.IsNullOrEmpty(reqClean) || reqClean != candClean) return false;

        return ArtistsMatch(requested.Artist, artist);
    }

    internal static string CleanTitle(string title)
    {
        string trimmed = title.Trim();
        if (trimmed.Length == 0) return "";

        string current = trimmed;
        for (int pass = 0; pass < 6; pass++)
        {
            string next = BracketedSuffix().Replace(current, static m => VariantWords().IsMatch(m.Value) ? m.Value : "");
            next = DashSuffix().Replace(next, static m => VariantWords().IsMatch(m.Value) ? m.Value : "");
            next = CollapseSpaces(next);
            if (next.Length == 0) return current;
            if (string.Equals(next, current, StringComparison.Ordinal)) break;
            current = next;
        }
        return current;
    }

    internal static string PrimaryArtist(string artist)
    {
        string trimmed = artist.Trim();
        if (trimmed.Length == 0) return "";
        foreach (string part in ArtistSeparators().Split(trimmed))
        {
            string candidate = CollapseSpaces(part);
            if (candidate.Length > 0) return candidate;
        }
        return trimmed;
    }

    internal static bool ArtistsMatch(string requestedArtist, string candidateArtist)
    {
        string reqFull = Normalize(requestedArtist);
        string candFull = Normalize(candidateArtist);
        if (reqFull.Length == 0 || candFull.Length == 0) return false;
        if (reqFull == candFull) return true;

        var reqTokens = ArtistTokens(requestedArtist);
        var candTokens = ArtistTokens(candidateArtist);
        if (reqTokens.Length == 0 || candTokens.Length == 0) return false;
        if (reqTokens[0] == candTokens[0]) return true;

        var reqSet = new HashSet<string>(reqTokens, StringComparer.Ordinal);
        var candSet = new HashSet<string>(candTokens, StringComparer.Ordinal);
        return reqSet.IsSubsetOf(candSet) || candSet.IsSubsetOf(reqSet);
    }

    internal static bool VariantsMatch(string leftTitle, string rightTitle)
    {
        var left = ExtractVariants(leftTitle);
        var right = ExtractVariants(rightTitle);
        return left.SetEquals(right);
    }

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
        return CollapseSpaces(cleaned).ToUpperInvariant();
    }

    private static bool DurationWithin(double requested, double candidate, double toleranceSeconds) =>
        Math.Abs(requested - candidate) <= toleranceSeconds ||
        Math.Abs(Math.Round(requested) - Math.Round(candidate)) <= toleranceSeconds;

    private static HashSet<string> ExtractVariants(string title)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in VariantWords().Matches(title))
            set.Add(CollapseSpaces(match.Value).ToUpperInvariant());
        return set;
    }

    private static string[] ArtistTokens(string artist)
    {
        var tokens = new List<string>();
        foreach (string part in ArtistSeparators().Split(artist))
        {
            string norm = Normalize(part);
            if (norm.Length > 0) tokens.Add(norm);
        }
        return tokens.ToArray();
    }

    private static string CollapseSpaces(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

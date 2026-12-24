using System.Text.RegularExpressions;

namespace Cadence.Core;

public sealed partial class LocalLyricLibrary(string directory)
{
    private const long MaxFileBytes = 1_000_000;
    private static readonly char[] InvalidWindowsFileChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex SpacedDash();

    [GeneratedRegex(@"[-–—]")]
    private static partial Regex AnyDash();

    public LyricsResult? TryLoad(TrackIdentity track)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(track.Title))
            return null;

        try
        {
            if (!Directory.Exists(directory)) return null;

            var dirInfo = new DirectoryInfo(directory);
            var matches = new List<(int MatchRank, int ExtRank, int ExactRank, string FullPath)>();

            foreach (var file in dirInfo.EnumerateFiles())
            {
                string ext = file.Extension;
                int extRank;
                if (ext.Equals(".lrc", StringComparison.OrdinalIgnoreCase)) extRank = 0;
                else if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)) extRank = 1;
                else continue;

                if (file.Length <= 0 || file.Length > MaxFileBytes) continue;

                string stem = Path.GetFileNameWithoutExtension(file.Name);
                if (string.IsNullOrWhiteSpace(stem)) continue;

                if (TryMatchStem(stem, track, out int matchRank, out int exactRank))
                    matches.Add((matchRank, extRank, exactRank, file.FullName));
            }

            if (matches.Count == 0) return null;

            foreach (var candidate in matches
                .OrderBy(m => m.MatchRank)
                .ThenBy(m => m.ExtRank)
                .ThenBy(m => m.ExactRank)
                .ThenBy(m => m.FullPath, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string text = File.ReadAllText(candidate.FullPath);
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var doc = LrcParser.Parse(text);
                    if (!doc.IsSynced && string.IsNullOrWhiteSpace(doc.PlainText)) continue;
                    return new LyricsResult(doc, doc.IsSynced ? "Synced lyrics · Local library" : "Unsynced lyrics · Local library");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryMatchStem(string stem, TrackIdentity track, out int matchRank, out int exactRank)
    {
        matchRank = int.MaxValue;
        exactRank = int.MaxValue;
        bool hasArtist = !string.IsNullOrWhiteSpace(track.Artist);

        if (hasArtist)
        {
            foreach (var (left, right) in EnumerateSplits(stem))
            {
                if (ArtistsMatchFilename(track.Artist, left) && TitlesMatchFilename(track.Title, right, out bool exactTitle))
                {
                    int rank = exactTitle ? 0 : 1;
                    if (1 < matchRank || (1 == matchRank && rank < exactRank))
                    {
                        matchRank = 1;
                        exactRank = rank;
                    }
                }
                else if (TitlesMatchFilename(track.Title, left, out bool exactTitleRev) && ArtistsMatchFilename(track.Artist, right))
                {
                    int rank = exactTitleRev ? 0 : 1;
                    if (2 < matchRank || (2 == matchRank && rank < exactRank))
                    {
                        matchRank = 2;
                        exactRank = rank;
                    }
                }
            }
        }

        if (matchRank < int.MaxValue) return true;

        if (TitlesMatchFilename(track.Title, stem, out bool exactTitleOnly))
        {
            matchRank = 3;
            exactRank = exactTitleOnly ? 0 : 1;
            return true;
        }

        return false;
    }

    private static IEnumerable<(string Left, string Right)> EnumerateSplits(string stem)
    {
        bool yieldedSpaced = false;
        foreach (Match m in SpacedDash().Matches(stem))
        {
            string left = stem[..m.Index].Trim();
            string right = stem[(m.Index + m.Length)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                yieldedSpaced = true;
                yield return (left, right);
            }
        }
        if (yieldedSpaced) yield break;

        foreach (Match m in AnyDash().Matches(stem))
        {
            string left = stem[..m.Index].Trim();
            string right = stem[(m.Index + m.Length)..].Trim();
            if (left.Length > 0 && right.Length > 0)
                yield return (left, right);
        }
    }

    private static bool TitlesMatchFilename(string trackTitle, string fileTitle, out bool exact)
    {
        exact = false;
        if (!LyricMatch.VariantsMatch(trackTitle, fileTitle)) return false;

        string normTrack = NormalizeFilenamePart(trackTitle);
        string normFile = NormalizeFilenamePart(fileTitle);
        if (normTrack.Length == 0 || normFile.Length == 0) return false;
        if (normTrack == normFile)
        {
            exact = true;
            return true;
        }

        string cleanTrack = NormalizeFilenamePart(LyricMatch.CleanTitle(trackTitle));
        string cleanFile = NormalizeFilenamePart(LyricMatch.CleanTitle(fileTitle));
        return cleanTrack.Length > 0 && cleanTrack == cleanFile;
    }

    private static bool ArtistsMatchFilename(string trackArtist, string fileArtist)
    {
        string normTrack = NormalizeFilenamePart(trackArtist);
        string normFile = NormalizeFilenamePart(fileArtist);
        if (normTrack.Length == 0 || normFile.Length == 0) return false;
        if (normTrack == normFile) return true;
        if (LyricMatch.ArtistsMatch(trackArtist, fileArtist)) return true;
        return LyricMatch.ArtistsMatch(StripInvalidFileChars(trackArtist), StripInvalidFileChars(fileArtist));
    }

    private static string NormalizeFilenamePart(string value) =>
        LyricMatch.Normalize(StripInvalidFileChars(value));

    private static string StripInvalidFileChars(string value)
    {
        if (value.IndexOfAny(InvalidWindowsFileChars) < 0) return value;
        var chars = new char[value.Length];
        int length = 0;
        foreach (char c in value)
        {
            if (Array.IndexOf(InvalidWindowsFileChars, c) < 0)
                chars[length++] = c;
        }
        return new string(chars, 0, length);
    }
}

using System.Security.Cryptography;
using System.Text;

namespace Cadence.Core;

// The original document stays authoritative for seeking, offsets and line loops.
public sealed class EnglishLines
{
    public string[] Originals { get; }
    public string?[] Captions { get; }
    public string FileName { get; }

    public EnglishLines(LyricDocument song)
    {
        Originals = song.IsSynced ? song.Lines.Select(line => line.Text).ToArray()
            : (song.PlainText ?? "").ReplaceLineEndings("\n").Split('\n');
        Captions = new string?[Originals.Length];
        // Re-timings of the same lyric text can reuse a reviewed translation.
        string signature = string.Join('\n', Originals.Select(Normalize).Where(s => s.Length > 0));
        FileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..24].ToLowerInvariant() + ".en.txt";
    }

    private static string Normalize(string line) => line.Trim().Normalize(NormalizationForm.FormC);
    public void ApplyReviewed(string text)
    {
        var rows = text.TrimEnd('\r', '\n').ReplaceLineEndings("\n").Split('\n');
        if (rows.Length != Originals.Count(s => !string.IsNullOrWhiteSpace(s))) return;
        int row = 0;
        for (int i = 0; i < Originals.Length; i++)
            if (!string.IsNullOrWhiteSpace(Originals[i])) Set(i, rows[row++]);
    }

    public bool Set(int index, string? translation)
    {
        if ((uint)index >= Originals.Length || string.IsNullOrWhiteSpace(translation) ||
            translation.Length > 1500 || !Originals[index].Any(char.IsLetter)) return false;
        string result = translation.Trim();
        if (string.Equals(result, Originals[index].Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        Captions[index] = result;
        return true;
    }

    public int[] Pending(int active)
    {
        // Translate the visible lines first, then look ahead. Only request each
        // distinct phrase once, even when a chorus repeats throughout a song.
        int start = Math.Clamp(active - 2, 0, Originals.Length);
        return Enumerable.Range(start, Originals.Length - start).Concat(Enumerable.Range(0, start))
            .Where(i => Captions[i] == null && Originals[i].Length <= 1200 && Originals[i].Any(char.IsLetter))
            .DistinctBy(i => Originals[i], StringComparer.Ordinal).ToArray();
    }

    public void ApplyAutomatic(int index, string text)
    {
        if ((uint)index >= Originals.Length || Captions[index] != null || !Set(index, text)) return;
        for (int i = 0; i < Originals.Length; i++)
            if (Captions[i] == null && Originals[i] == Originals[index]) Captions[i] = Captions[index];
    }
}

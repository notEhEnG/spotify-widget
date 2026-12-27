using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cadence.Core;

public sealed record PinnedPlaylist(string Name, string Uri)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Kind => Uri.Split(':')[1];
}

public sealed class PinnedPlaylistStore(string? path)
{
    private static readonly Regex Link = new(
        @"\A(?:spotify:(?<kind>album|track|playlist):(?<id>[a-zA-Z0-9]{22})|https://open\.spotify\.com/(?:intl-[a-z]{2}/)?(?<kind>album|track|playlist)/(?<id>[a-zA-Z0-9]{22})/?(?:[?#][^\s]*)?)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private List<PinnedPlaylist> _items = [];
    public IReadOnlyList<PinnedPlaylist> Items => _items.AsReadOnly();
    public static string? ParseUri(string? link)
    {
        if (link is not { Length: <= 2048 } || link.Any(char.IsControl)) return null;
        var m = Link.Match(link.Trim());
        return m.Success ? $"spotify:{m.Groups["kind"].Value}:{m.Groups["id"].Value}" : null;
    }

    private static PinnedPlaylist Validate(string? name, string? link)
    {
        var uri = ParseUri(link) ?? throw new ArgumentException("Use a Spotify playlist, album or track link.");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 96 || name.Any(char.IsControl))
            throw new ArgumentException("Enter a name of up to 96 characters.");
        return new(name.Trim(), uri);
    }

    public void Reload()
    {
        if (path is null) return;
        if (!File.Exists(path)) { _items = []; return; }
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Pin file too large.");
        var saved = JsonSerializer.Deserialize<List<PinnedPlaylist?>>(File.ReadAllBytes(path), Json)
            ?? throw new InvalidDataException("Expected a list of pins.");
        var valid = saved.Select(p => Validate(p?.Name, p?.Uri)).ToList();
        if (valid.Select(p => p.Uri).Distinct().Count() != valid.Count || valid.Count > 500)
            throw new InvalidDataException("Keep up to 500 unique pins.");
        _items = valid;
    }

    public void Pin(string name, string link)
    {
        var pin = Validate(name, link);
        if (_items.Any(p => p.Uri == pin.Uri)) throw new ArgumentException("That link is already pinned.");
        if (_items.Count >= 500) throw new ArgumentException("Remove a pin before adding more.");
        Commit([.._items, pin]);
    }

    public void Rename(int index, string name)
    {
        var next = _items.ToList();
        next[index] = Validate(name, next[index].Uri);
        Commit(next);
    }

    public void Move(int index, int to)
    {
        var next = _items.ToList();
        var pin = next[index];
        next.RemoveAt(index);
        next.Insert(to, pin);
        Commit(next);
    }

    public void Remove(int index)
    {
        var next = _items.ToList();
        next.RemoveAt(index);
        Commit(next);
    }

    private void Commit(List<PinnedPlaylist> next)
    {
        if (path is not null)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(file, next, Json);
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        _items = next;
    }
}

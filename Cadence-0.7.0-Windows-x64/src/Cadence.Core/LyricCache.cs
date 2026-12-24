using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cadence.Core;

public sealed class LyricDiskCache(string directory, int maxEntries = 128)
{
    private sealed record CachedPayload(string? SyncedLrc, string? PlainText, bool Instrumental, string Status, DateTimeOffset SavedUtc);

    public LyricsResult? TryLoad(TrackIdentity track)
    {
        try
        {
            var path = PathFor(track);
            if (!File.Exists(path)) return null;
            var payload = JsonSerializer.Deserialize<CachedPayload>(File.ReadAllText(path));
            if (payload is null) return null;

            LyricDocument? doc = payload.Instrumental
                ? new([], Instrumental: true)
                : !string.IsNullOrWhiteSpace(payload.SyncedLrc)
                    ? LrcParser.Parse(payload.SyncedLrc)
                    : !string.IsNullOrWhiteSpace(payload.PlainText)
                        ? new([], payload.PlainText)
                        : null;

            return doc is null ? null : new LyricsResult(doc, payload.Status.Contains("cached", StringComparison.OrdinalIgnoreCase) ? payload.Status : payload.Status + " · cached");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(TrackIdentity track, string? syncedLrc, string? plainText, bool instrumental, string status)
    {
        if (!instrumental && string.IsNullOrWhiteSpace(syncedLrc) && string.IsNullOrWhiteSpace(plainText)) return;
        try
        {
            Directory.CreateDirectory(directory);
            var payload = new CachedPayload(syncedLrc, plainText, instrumental, status, DateTimeOffset.UtcNow);
            File.WriteAllText(PathFor(track), JsonSerializer.Serialize(payload));
            PruneIfNeeded();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string PathFor(TrackIdentity track)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(track.Key)))[..24].ToLowerInvariant();
        return Path.Combine(directory, hash + ".json");
    }

    private void PruneIfNeeded()
    {
        try
        {
            var files = new DirectoryInfo(directory).GetFiles("*.json");
            if (files.Length <= maxEntries) return;
            foreach (var stale in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - maxEntries))
            {
                try { stale.Delete(); } catch { }
            }
        }
        catch { }
    }
}

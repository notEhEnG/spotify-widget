using System.Net;
using System.Text.Json;

namespace Cadence.Core;

public sealed record LyricsResult(LyricDocument? Document, string Status);

public sealed class LyricsClient(HttpClient http)
{
    private readonly SemaphoreSlim _serial = new(1);
    private readonly Dictionary<string, (DateTimeOffset Expires, LyricsResult Result)> _cache = new();
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;
    public async Task<LyricsResult> GetAsync(TrackIdentity track, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(track.Title) || string.IsNullOrWhiteSpace(track.Artist) || !double.IsFinite(track.Duration) || track.Duration is < 1 or > 3600)
            return new(null, "Lyrics need a song title, artist and duration.");
        await _serial.WaitAsync(cancellation);
        try
        {
            if (_cache.TryGetValue(track.Key, out var hit) && hit.Expires > DateTimeOffset.UtcNow) return hit.Result;
            if (_retryAfter > DateTimeOffset.UtcNow) return new(null, "Lyrics provider is busy. Try again later.");
            string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(track.Title) + "&artist_name=" + Uri.EscapeDataString(track.Artist) +
                "&duration=" + Math.Round(track.Duration).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(track.Album)) url += "&album_name=" + Uri.EscapeDataString(track.Album);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Cadence/0.2.0 (local-only Windows music widget; https://lrclib.net/docs)");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                _retryAfter = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(1));
                if (_retryAfter <= DateTimeOffset.UtcNow) _retryAfter = DateTimeOffset.UtcNow.AddSeconds(5);
                return new(null, "Lyrics provider is busy. Try again later.");
            }
            if (response.StatusCode == HttpStatusCode.NotFound) return Remember(track, new(null, "No matching lyrics found. You can load a local LRC."));
            if (!response.IsSuccessStatusCode) return new(null, "Lyrics are temporarily unavailable. Try again later.");
            if (response.Content.Headers.ContentLength is > 1_000_000) return new(null, "Lyrics response was too large.");
            await using var input = await response.Content.ReadAsStreamAsync(cancellation);
            using var buffer = new MemoryStream();
            byte[] block = new byte[8192];
            int read;
            while ((read = await input.ReadAsync(block, cancellation)) > 0)
            {
                if (buffer.Length + read > 1_000_000) return new(null, "Lyrics response was too large.");
                await buffer.WriteAsync(block.AsMemory(0, read), cancellation);
            }
            buffer.Position = 0;
            using var json = await JsonDocument.ParseAsync(buffer, cancellationToken: cancellation);
            var root = json.RootElement;
            var title = root.TryGetProperty("trackName", out var t) ? t.GetString() ?? "" : "";
            var artist = root.TryGetProperty("artistName", out var a) ? a.GetString() ?? "" : "";
            var duration = root.TryGetProperty("duration", out var d) ? d.GetDouble() : 0;
            if (!LyricMatch.Accept(track, title, artist, duration)) return Remember(track, new(null, "Lyrics did not match this recording."));
            if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.GetBoolean())
                return Remember(track, new(new([], Instrumental: true), "Instrumental · no lyrics"));
            string? synced = root.TryGetProperty("syncedLyrics", out var s) ? s.GetString() : null;
            string? plain = root.TryGetProperty("plainLyrics", out var p) ? p.GetString() : null;
            if (!string.IsNullOrWhiteSpace(synced)) return Remember(track, new(LrcParser.Parse(synced), "Synced lyrics · LRCLIB"));
            if (!string.IsNullOrWhiteSpace(plain)) return Remember(track, new(new([], plain), "Unsynced lyrics · LRCLIB"));
            return Remember(track, new(null, "No lyrics available for this track."));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        { return new(null, "Lyrics are offline. Playback controls still work."); }
        finally { _serial.Release(); }
    }
    private LyricsResult Remember(TrackIdentity track, LyricsResult result)
    {
        // Bounded in-memory cache only; lyrics are never saved to disk.
        if (_cache.Count >= 32) _cache.Remove(_cache.Keys.First());
        _cache[track.Key] = (DateTimeOffset.UtcNow.AddMinutes(10), result);
        return result;
    }
}

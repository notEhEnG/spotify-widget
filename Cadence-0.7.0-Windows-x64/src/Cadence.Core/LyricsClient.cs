using System.Net;
using System.Text.Json;

namespace Cadence.Core;

public sealed record LyricsResult(LyricDocument? Document, string Status);

public sealed class LyricsClient(HttpClient http, LyricDiskCache? diskCache = null)
{
    private readonly SemaphoreSlim _serial = new(1);
    private readonly Dictionary<string, (DateTimeOffset Expires, LyricsResult Result)> _cache = new();
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;
    public bool UseDiskCache { get; set; } = diskCache is not null;

    public async Task<LyricsResult> GetAsync(TrackIdentity track, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(track.Title) || string.IsNullOrWhiteSpace(track.Artist) || !double.IsFinite(track.Duration) || track.Duration is < 1 or > 3600)
            return new(null, "Lyrics need a song title, artist and duration.");
        await _serial.WaitAsync(cancellation);
        try
        {
            if (_cache.TryGetValue(track.Key, out var hit) && hit.Expires > DateTimeOffset.UtcNow) return hit.Result;
            if (UseDiskCache && diskCache?.TryLoad(track) is { } diskHit)
                return Remember(track, diskHit);
            if (_retryAfter > DateTimeOffset.UtcNow) return new(null, "Lyrics provider is busy. Try again later.");
            string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(track.Title) + "&artist_name=" + Uri.EscapeDataString(track.Artist) +
                "&duration=" + Math.Round(track.Duration).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(track.Album)) url += "&album_name=" + Uri.EscapeDataString(track.Album);

            var primary = await FetchJsonAsync(url, cancellation);
            if (primary.Error is not null) return primary.Error;

            string fallbackStatus = "No matching lyrics found. You can load a local LRC.";
            if (primary.Json is not null)
            {
                using (primary.Json)
                {
                    var candidate = TryParseCandidate(track, primary.Json.RootElement, out bool matched);
                    if (candidate is not null)
                        return SaveAndRemember(track, candidate.Value);
                    fallbackStatus = matched ? "No lyrics available for this track." : "Lyrics did not match this recording.";
                }
            }

            // Fall back to /api/search when /api/get misses due to album naming or returns a mismatched/empty row.
            string searchUrl = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(track.Title) +
                "&artist_name=" + Uri.EscapeDataString(track.Artist);
            var search = await FetchJsonAsync(searchUrl, cancellation);
            if (search.Error is not null)
                return search.Status == HttpStatusCode.TooManyRequests ? search.Error : Remember(track, new(null, fallbackStatus));

            if (search.Json is not null)
            {
                using (search.Json)
                {
                    if (search.Json.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        ParsedCandidate? best = null;
                        foreach (var item in search.Json.RootElement.EnumerateArray())
                        {
                            var candidate = TryParseCandidate(track, item, out _);
                            if (candidate is not null && (best is null || IsBetter(candidate.Value, best.Value)))
                                best = candidate.Value;
                        }
                        if (best is not null)
                            return SaveAndRemember(track, best.Value);
                    }
                }
            }

            return Remember(track, new(null, fallbackStatus));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        { return new(null, "Lyrics are offline. Playback controls still work."); }
        finally { _serial.Release(); }
    }

    private readonly record struct ParsedCandidate(string? Synced, string? Plain, bool Instrumental, string Status, double DurationDelta, bool AlbumMatch)
    {
        public int KindRank => !string.IsNullOrWhiteSpace(Synced) ? 3 : !string.IsNullOrWhiteSpace(Plain) ? 2 : 1;
    }

    private static bool IsBetter(ParsedCandidate candidate, ParsedCandidate current)
    {
        if (candidate.KindRank != current.KindRank) return candidate.KindRank > current.KindRank;
        if (Math.Abs(candidate.DurationDelta - current.DurationDelta) > 0.05) return candidate.DurationDelta < current.DurationDelta;
        return candidate.AlbumMatch && !current.AlbumMatch;
    }

    private async Task<(HttpStatusCode Status, JsonDocument? Json, LyricsResult? Error)> FetchJsonAsync(string url, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Cadence/0.7.0 (Windows Spotify companion; https://github.com/notEhEnG/spotify-widget)");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            _retryAfter = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(1));
            if (_retryAfter <= DateTimeOffset.UtcNow) _retryAfter = DateTimeOffset.UtcNow.AddSeconds(5);
            return (response.StatusCode, null, new(null, "Lyrics provider is busy. Try again later."));
        }
        if (response.StatusCode == HttpStatusCode.NotFound) return (response.StatusCode, null, null);
        if (!response.IsSuccessStatusCode) return (response.StatusCode, null, new(null, "Lyrics are temporarily unavailable. Try again later."));
        if (response.Content.Headers.ContentLength is > 1_000_000) return (response.StatusCode, null, new(null, "Lyrics response was too large."));
        await using var input = await response.Content.ReadAsStreamAsync(cancellation);
        using var buffer = new MemoryStream();
        byte[] block = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(block, cancellation)) > 0)
        {
            if (buffer.Length + read > 1_000_000) return (response.StatusCode, null, new(null, "Lyrics response was too large."));
            await buffer.WriteAsync(block.AsMemory(0, read), cancellation);
        }
        buffer.Position = 0;
        var json = await JsonDocument.ParseAsync(buffer, cancellationToken: cancellation);
        return (response.StatusCode, json, null);
    }

    private static ParsedCandidate? TryParseCandidate(TrackIdentity track, JsonElement root, out bool matched)
    {
        matched = false;
        if (root.ValueKind != JsonValueKind.Object) return null;
        var title = root.TryGetProperty("trackName", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        var artist = root.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
        var duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
        if (!LyricMatch.Accept(track, title, artist, duration)) return null;
        matched = true;
        var album = root.TryGetProperty("albumName", out var alb) && alb.ValueKind == JsonValueKind.String ? alb.GetString() ?? "" : "";
        bool albumMatch = !string.IsNullOrWhiteSpace(track.Album) && !string.IsNullOrWhiteSpace(album) &&
            LyricMatch.Normalize(track.Album) == LyricMatch.Normalize(album);
        double delta = Math.Abs(track.Duration - duration);
        if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
            return new(null, null, true, "Instrumental · no lyrics", delta, albumMatch);
        string? synced = root.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        string? plain = root.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        if (!string.IsNullOrWhiteSpace(synced))
            return new(synced, null, false, "Synced lyrics · LRCLIB", delta, albumMatch);
        if (!string.IsNullOrWhiteSpace(plain))
            return new(null, plain, false, "Unsynced lyrics · LRCLIB", delta, albumMatch);
        return null;
    }

    private LyricsResult SaveAndRemember(TrackIdentity track, ParsedCandidate candidate)
    {
        if (UseDiskCache) diskCache?.Save(track, candidate.Synced, candidate.Plain, candidate.Instrumental, candidate.Status);
        LyricDocument document = candidate.Instrumental
            ? new([], Instrumental: true)
            : !string.IsNullOrWhiteSpace(candidate.Synced)
                ? LrcParser.Parse(candidate.Synced)
                : new([], candidate.Plain);
        return Remember(track, new(document, candidate.Status));
    }
    private LyricsResult Remember(TrackIdentity track, LyricsResult result)
    {
        if (_cache.Count >= 32) _cache.Remove(_cache.Keys.First());
        _cache[track.Key] = (DateTimeOffset.UtcNow.AddMinutes(10), result);
        return result;
    }
}

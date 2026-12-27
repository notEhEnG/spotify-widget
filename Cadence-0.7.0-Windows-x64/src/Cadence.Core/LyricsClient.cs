using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Cadence.Core;

public sealed record LyricsResult(LyricDocument? Document, string Status);

public sealed class LyricsClient(HttpClient http, LyricDiskCache? diskCache = null, LocalLyricLibrary? localLibrary = null)
{
    private const string UserAgent = "Cadence/0.8.0 (Windows Spotify companion; https://github.com/notEhEnG/spotify-widget)";
    private const string NetEaseUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + UserAgent;
    private const int MaxResponseBytes = 1_000_000;

    private readonly SemaphoreSlim _serial = new(1);
    private readonly Dictionary<string, (DateTimeOffset Expires, LyricsResult Result)> _cache = new();
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;
    public bool UseDiskCache { get; set; } = diskCache is not null;

    public async Task<LyricsResult> GetAsync(TrackIdentity track, CancellationToken cancellation, bool refresh = false)
    {
        if (string.IsNullOrWhiteSpace(track.Title) || string.IsNullOrWhiteSpace(track.Artist) || !double.IsFinite(track.Duration) || track.Duration is < 1 or > 3600)
            return new(null, "Lyrics need a song title, artist and duration.");

        // 0) Local library takes immediate priority and is not cached so new .lrc/.txt files work right away.
        if (localLibrary?.TryLoad(track) is { Document: not null } localHit)
            return localHit;

        await _serial.WaitAsync(cancellation);
        try
        {
            // 1) RAM cache & persistent disk cache.
            if (!refresh && _cache.TryGetValue(track.Key, out var hit) && hit.Expires > DateTimeOffset.UtcNow) return hit.Result;
            if (!refresh && UseDiskCache && diskCache?.TryLoad(track) is { } diskHit)
                return Remember(track, diskHit);

            // 2) Provider rate-limit cooldown.
            if (_retryAfter > DateTimeOffset.UtcNow) return new(null, "Lyrics provider is busy. Try again later.");

            string fallbackStatus = "No matching lyrics found. You can load a local LRC.";
            ParsedCandidate? bestFallback = null;

            // 3) LRCLIB Pass 1 (/api/get): exact metadata query.
            string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(track.Title) +
                "&artist_name=" + Uri.EscapeDataString(track.Artist) +
                "&duration=" + Math.Round(track.Duration).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(track.Album)) url += "&album_name=" + Uri.EscapeDataString(track.Album);

            var primary = await FetchLrcLibJsonAsync(url, cancellation);
            if (primary.Error is not null) return primary.Error;

            if (primary.Json is not null)
            {
                using (primary.Json)
                {
                    var candidate = TryParseLrcLibCandidate(track, primary.Json.RootElement, relaxed: false, out bool matched);
                    if (candidate is { IsSynced: true } or { Instrumental: true })
                        return SaveAndRemember(track, candidate.Value);
                    if (candidate is not null)
                        bestFallback = candidate.Value;
                    else
                        fallbackStatus = matched ? "No lyrics available for this track." : "Lyrics did not match this recording.";
                }
            }

            string cleanedTitle = LyricMatch.CleanTitle(track.Title);
            string primaryArtist = LyricMatch.PrimaryArtist(track.Artist);
            if (string.IsNullOrWhiteSpace(cleanedTitle)) cleanedTitle = track.Title.Trim();
            if (string.IsNullOrWhiteSpace(primaryArtist)) primaryArtist = track.Artist.Trim();

            // 4) LRCLIB Pass 2 (/api/search?track_name=<cleaned>&artist_name=<primary>).
            bool pass2EmptyArray = false;
            string searchUrl = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(cleanedTitle) +
                "&artist_name=" + Uri.EscapeDataString(primaryArtist);
            var pass2 = await TrySearchLrcLibAsync(track, searchUrl, cancellation);
            if (pass2.RateLimitedError is not null) return pass2.RateLimitedError;
            pass2EmptyArray = pass2.EmptyArray;
            if (pass2.Best is { IsSynced: true })
                return SaveAndRemember(track, pass2.Best.Value);
            if (pass2.Best is not null && (bestFallback is null || IsBetter(pass2.Best.Value, bestFallback.Value)))
                bestFallback = pass2.Best.Value;

            // 5) LRCLIB Pass 3 (broad /api/search?q=<cleaned> <primary>).
            bool runBroadSearch = !string.Equals(cleanedTitle, track.Title, StringComparison.Ordinal) ||
                !string.Equals(primaryArtist, track.Artist, StringComparison.Ordinal) ||
                pass2EmptyArray;
            if (runBroadSearch)
            {
                string broadUrl = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString($"{cleanedTitle} {primaryArtist}".Trim());
                var pass3 = await TrySearchLrcLibAsync(track, broadUrl, cancellation);
                if (pass3.RateLimitedError is not null) return pass3.RateLimitedError;
                if (pass3.Best is { IsSynced: true })
                    return SaveAndRemember(track, pass3.Best.Value);
                if (pass3.Best is not null && (bestFallback is null || IsBetter(pass3.Best.Value, bestFallback.Value)))
                    bestFallback = pass3.Best.Value;
            }

            // 6) NetEase Cloud Music fallback when no synced lyrics found yet.
            var netEase = await TryFetchNetEaseAsync(track, cleanedTitle, primaryArtist, cancellation);
            if (netEase is { IsSynced: true })
                return SaveAndRemember(track, netEase.Value);
            if (netEase is not null && (bestFallback is null || IsBetter(netEase.Value, bestFallback.Value)))
                bestFallback = netEase.Value;

            // 7) Lyrics.ovh unsynced fallback only if no synced and no plain/instrumental candidate was found yet.
            if (bestFallback is null)
            {
                var ovh = await TryFetchLyricsOvhAsync(cleanedTitle, primaryArtist, cancellation);
                if (ovh is not null)
                    return SaveAndRemember(track, ovh.Value);
            }

            // 8) Return best plain/instrumental fallback if found, otherwise remember unavailable status.
            if (bestFallback is not null)
                return SaveAndRemember(track, bestFallback.Value);

            return Remember(track, new(null, fallbackStatus));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        { return new(null, "Lyrics are offline. Playback controls still work."); }
        finally { _serial.Release(); }
    }

    private readonly record struct ParsedCandidate(string? Synced, string? Plain, bool Instrumental, string Status, double DurationDelta, bool AlbumMatch, bool IsStrict)
    {
        public bool IsSynced => !string.IsNullOrWhiteSpace(Synced);
        public int KindRank => IsSynced ? 3 : !string.IsNullOrWhiteSpace(Plain) ? 2 : 1;
    }

    private static bool IsBetter(ParsedCandidate candidate, ParsedCandidate current)
    {
        if (candidate.KindRank != current.KindRank) return candidate.KindRank > current.KindRank;
        if (candidate.IsStrict != current.IsStrict) return candidate.IsStrict;
        if (Math.Abs(candidate.DurationDelta - current.DurationDelta) > 0.05) return candidate.DurationDelta < current.DurationDelta;
        return candidate.AlbumMatch && !current.AlbumMatch;
    }

    private async Task<(ParsedCandidate? Best, bool EmptyArray, LyricsResult? RateLimitedError)> TrySearchLrcLibAsync(
        TrackIdentity track, string url, CancellationToken cancellation)
    {
        try
        {
            var response = await FetchLrcLibJsonAsync(url, cancellation);
            if (response.Status == HttpStatusCode.TooManyRequests)
                return (null, false, response.Error);
            if (response.Error is not null || response.Json is null)
                return (null, false, null);

            using (response.Json)
            {
                if (response.Json.RootElement.ValueKind != JsonValueKind.Array)
                    return (null, false, null);

                int count = 0;
                ParsedCandidate? best = null;
                foreach (var item in response.Json.RootElement.EnumerateArray())
                {
                    count++;
                    var candidate = TryParseLrcLibCandidate(track, item, relaxed: true, out _);
                    if (candidate is not null && (best is null || IsBetter(candidate.Value, best.Value)))
                        best = candidate.Value;
                }
                return (best, count == 0, null);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        {
            return (null, false, null);
        }
    }

    private async Task<ParsedCandidate?> TryFetchNetEaseAsync(
        TrackIdentity track, string cleanedTitle, string primaryArtist, CancellationToken cancellation)
    {
        try
        {
            using var netEaseCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            netEaseCts.CancelAfter(TimeSpan.FromSeconds(6));

            string query = $"{cleanedTitle} {primaryArtist}".Trim();
            using var searchRequest = new HttpRequestMessage(HttpMethod.Post, "https://music.163.com/api/cloudsearch/pc")
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("s", query),
                    new KeyValuePair<string, string>("type", "1"),
                    new KeyValuePair<string, string>("limit", "8")
                ])
            };
            searchRequest.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
            searchRequest.Headers.TryAddWithoutValidation("User-Agent", NetEaseUserAgent);

            using var searchResponse = await http.SendAsync(searchRequest, HttpCompletionOption.ResponseHeadersRead, netEaseCts.Token);
            if (!searchResponse.IsSuccessStatusCode) return null;

            using var searchJson = await ReadJsonCappedAsync(searchResponse, netEaseCts.Token);
            if (searchJson is null || searchJson.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!searchJson.RootElement.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return null;
            if (!resultEl.TryGetProperty("songs", out var songsEl) || songsEl.ValueKind != JsonValueKind.Array) return null;

            var matchedSongs = new List<(long Id, double Delta, bool AlbumMatch, bool IsStrict)>();
            foreach (var song in songsEl.EnumerateArray())
            {
                if (song.ValueKind != JsonValueKind.Object) continue;
                if (!song.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out long id) || id <= 0) continue;
                string name = song.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() ?? "" : "";
                double dtMs = song.TryGetProperty("dt", out var dtEl) && dtEl.ValueKind == JsonValueKind.Number ? dtEl.GetDouble() : 0;
                double duration = dtMs / 1000.0;

                var artistNames = new List<string>();
                if (song.TryGetProperty("ar", out var arEl) && arEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ar in arEl.EnumerateArray())
                    {
                        if (ar.ValueKind == JsonValueKind.Object &&
                            ar.TryGetProperty("name", out var arNameEl) &&
                            arNameEl.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(arNameEl.GetString()))
                        {
                            artistNames.Add(arNameEl.GetString()!);
                        }
                    }
                }
                string joinedArtists = string.Join(", ", artistNames);
                if (!LyricMatch.Accept(track, name, joinedArtists, duration, relaxed: true)) continue;

                bool isStrict = LyricMatch.Accept(track, name, joinedArtists, duration, relaxed: false);
                string album = song.TryGetProperty("al", out var alEl) && alEl.ValueKind == JsonValueKind.Object &&
                    alEl.TryGetProperty("name", out var alNameEl) && alNameEl.ValueKind == JsonValueKind.String
                    ? alNameEl.GetString() ?? ""
                    : "";
                bool albumMatch = !string.IsNullOrWhiteSpace(track.Album) && !string.IsNullOrWhiteSpace(album) &&
                    LyricMatch.Normalize(track.Album) == LyricMatch.Normalize(album);
                double delta = Math.Abs(track.Duration - duration);
                matchedSongs.Add((id, delta, albumMatch, isStrict));
            }

            if (matchedSongs.Count == 0) return null;

            ParsedCandidate? bestPlain = null;
            foreach (var song in matchedSongs
                .OrderByDescending(s => s.IsStrict)
                .ThenBy(s => s.Delta)
                .ThenByDescending(s => s.AlbumMatch)
                .DistinctBy(s => s.Id)
                .Take(2))
            {
                using var lyricRequest = new HttpRequestMessage(HttpMethod.Get, $"https://music.163.com/api/song/lyric?id={song.Id}&lv=1&tv=-1");
                lyricRequest.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
                lyricRequest.Headers.TryAddWithoutValidation("User-Agent", NetEaseUserAgent);

                using var lyricResponse = await http.SendAsync(lyricRequest, HttpCompletionOption.ResponseHeadersRead, netEaseCts.Token);
                if (!lyricResponse.IsSuccessStatusCode) continue;

                using var lyricJson = await ReadJsonCappedAsync(lyricResponse, netEaseCts.Token);
                if (lyricJson is null || lyricJson.RootElement.ValueKind != JsonValueKind.Object) continue;
                if (!lyricJson.RootElement.TryGetProperty("lrc", out var lrcEl) || lrcEl.ValueKind != JsonValueKind.Object) continue;
                if (!lrcEl.TryGetProperty("lyric", out var textEl) || textEl.ValueKind != JsonValueKind.String) continue;

                string? rawLrc = textEl.GetString();
                if (string.IsNullOrWhiteSpace(rawLrc)) continue;

                var parsed = LrcParser.Parse(rawLrc);
                if (parsed.IsSynced)
                    return new ParsedCandidate(rawLrc, null, false, "Synced lyrics · NetEase", song.Delta, song.AlbumMatch, song.IsStrict);

                if (!string.IsNullOrWhiteSpace(parsed.PlainText) && bestPlain is null)
                    bestPlain = new ParsedCandidate(null, parsed.PlainText, false, "Unsynced lyrics · NetEase", song.Delta, song.AlbumMatch, song.IsStrict);
            }

            return bestPlain;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        {
            return null;
        }
    }

    private async Task<ParsedCandidate?> TryFetchLyricsOvhAsync(
        string cleanedTitle, string primaryArtist, CancellationToken cancellation)
    {
        try
        {
            using var ovhCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            ovhCts.CancelAfter(TimeSpan.FromSeconds(6));

            string url = "https://api.lyrics.ovh/v1/" + Uri.EscapeDataString(primaryArtist) + "/" + Uri.EscapeDataString(cleanedTitle);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd(UserAgent);

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ovhCts.Token);
            if (!response.IsSuccessStatusCode) return null;

            using var json = await ReadJsonCappedAsync(response, ovhCts.Token);
            if (json is null || json.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!json.RootElement.TryGetProperty("lyrics", out var lyricsEl) || lyricsEl.ValueKind != JsonValueKind.String) return null;

            string? plain = lyricsEl.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(plain)) return null;

            return new ParsedCandidate(null, plain, false, "Unsynced lyrics · Lyrics.ovh", 0, false, false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException or FormatException)
        {
            return null;
        }
    }

    private async Task<(HttpStatusCode Status, JsonDocument? Json, LyricsResult? Error)> FetchLrcLibJsonAsync(string url, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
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
        if (response.Content.Headers.ContentLength is > MaxResponseBytes) return (response.StatusCode, null, new(null, "Lyrics response was too large."));

        var json = await ReadJsonCappedAsync(response, cancellation);
        if (json is null) return (response.StatusCode, null, new(null, "Lyrics response was too large."));
        return (response.StatusCode, json, null);
    }

    private static async Task<JsonDocument?> ReadJsonCappedAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        if (response.Content.Headers.ContentLength is > MaxResponseBytes) return null;
        await using var input = await response.Content.ReadAsStreamAsync(cancellation);
        using var buffer = new MemoryStream();
        byte[] block = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(block, cancellation)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes) return null;
            await buffer.WriteAsync(block.AsMemory(0, read), cancellation);
        }
        buffer.Position = 0;
        return await JsonDocument.ParseAsync(buffer, cancellationToken: cancellation);
    }

    private static ParsedCandidate? TryParseLrcLibCandidate(TrackIdentity track, JsonElement root, bool relaxed, out bool matched)
    {
        matched = false;
        if (root.ValueKind != JsonValueKind.Object) return null;
        var title = root.TryGetProperty("trackName", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        var artist = root.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
        var duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;

        bool isStrict = LyricMatch.Accept(track, title, artist, duration, relaxed: false);
        if (!isStrict && (!relaxed || !LyricMatch.Accept(track, title, artist, duration, relaxed: true)))
            return null;

        matched = true;
        var album = root.TryGetProperty("albumName", out var alb) && alb.ValueKind == JsonValueKind.String ? alb.GetString() ?? "" : "";
        bool albumMatch = !string.IsNullOrWhiteSpace(track.Album) && !string.IsNullOrWhiteSpace(album) &&
            LyricMatch.Normalize(track.Album) == LyricMatch.Normalize(album);
        double delta = Math.Abs(track.Duration - duration);

        if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
            return new(null, null, true, "Instrumental · no lyrics", delta, albumMatch, isStrict);

        string? synced = root.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        string? plain = root.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        if (!string.IsNullOrWhiteSpace(synced) && LrcParser.Parse(synced).IsSynced)
            return new(synced, null, false, "Synced lyrics · LRCLIB", delta, albumMatch, isStrict);
        if (!string.IsNullOrWhiteSpace(plain))
            return new(null, plain, false, "Unsynced lyrics · LRCLIB", delta, albumMatch, isStrict);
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

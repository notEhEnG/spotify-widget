using System.Text.Json;

namespace Cadence.Core;

public sealed partial class SpotifyClient
{
    private static JsonElement Property(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement json, string key) =>
        Property(json, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static IEnumerable<JsonElement> Items(JsonElement json) =>
        json.ValueKind == JsonValueKind.Array ? json.EnumerateArray() : [];

    private static bool ValidUri(string? uri, string type)
    {
        var prefix = "spotify:" + type + ":";
        return uri is not null && uri.StartsWith(prefix, StringComparison.Ordinal) &&
            uri.Length == prefix.Length + 22 && uri[prefix.Length..].All(char.IsAsciiLetterOrDigit);
    }

    private static string RequireUri(string uri, string type)
    {
        if (!ValidUri(uri, type)) throw new SpotifyException($"Select a Spotify {type} to continue.");
        return uri;
    }

    private static string? Cover(JsonElement json)
    {
        foreach (var image in Items(Property(json, "images")))
        {
            if (Uri.TryCreate(Text(image, "url"), UriKind.Absolute, out var url) &&
                url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 &&
                (url.Host.EndsWith(".scdn.co", StringComparison.OrdinalIgnoreCase) ||
                 url.Host.EndsWith(".spotifycdn.com", StringComparison.OrdinalIgnoreCase)))
                return url.AbsoluteUri;
        }
        return null;
    }

    private static SpotifyTrack? Track(JsonElement json, int offset = 0)
    {
        var uri = Text(json, "uri");
        if (!ValidUri(uri, "track") || Property(json, "is_local").ValueKind == JsonValueKind.True) return null;
        var artists = Items(Property(json, "artists")).Select(a => Text(a, "name")).Where(s => !string.IsNullOrWhiteSpace(s));
        return new SpotifyTrack(uri!, Text(json, "name") ?? "Untitled", string.Join(", ", artists),
            Cover(Property(json, "album")), offset);
    }

    private static SpotifyPlaylist? Playlist(JsonElement json)
    {
        var uri = Text(json, "uri");
        if (!ValidUri(uri, "playlist")) return null;
        var total = Property(Property(json, "items"), "total");
        if (total.ValueKind != JsonValueKind.Number) total = Property(Property(json, "tracks"), "total");
        return new SpotifyPlaylist(uri!, Text(json, "name") ?? "Untitled",
            total.ValueKind == JsonValueKind.Number && total.TryGetInt32(out int count) ? count : -1, Cover(json));
    }

    private async Task<IReadOnlyList<T>> PagesAsync<T>(string endpoint, Func<JsonElement, int, T?> parse, CancellationToken ct)
        where T : class
    {
        var generation = Volatile.Read(ref _generation);
        int offset = 0;
        var rows = new List<T>();
        while (true)
        {
            // Never send an access token to a URL taken from a response.
            var page = await ApiAsync(HttpMethod.Get, $"{endpoint}?limit=50&offset={offset}", null, ct, generation)
                .ConfigureAwait(false);
            var items = Property(page, "items");
            if (items.ValueKind != JsonValueKind.Array)
                throw new SpotifyException("Spotify did not provide these items. Open them in Spotify.");
            foreach (var item in items.EnumerateArray())
            {
                // Local files, episodes and deleted songs still occupy positions in a playlist.
                if (parse(item, offset++) is { } row) rows.Add(row);
            }
            if (items.GetArrayLength() == 0 || string.IsNullOrEmpty(Text(page, "next"))) return rows;
            if (offset > 100000) throw new SpotifyException("Spotify's library paging limit was reached.");
        }
    }

    public Task<IReadOnlyList<SpotifyPlaylist>> GetPlaylistsAsync(CancellationToken ct = default) =>
        PagesAsync("me/playlists", (item, _) => Playlist(item), ct);

    public Task<IReadOnlyList<SpotifyTrack>> GetPlaylistTracksAsync(string playlistUri, CancellationToken ct = default)
    {
        var id = RequireUri(playlistUri, "playlist")[("spotify:playlist:".Length)..];
        return PagesAsync($"playlists/{id}/items", (row, position) =>
            Track(Property(row, "item"), position) ?? Track(Property(row, "track"), position), ct);
    }

    public Task<IReadOnlyList<SpotifyTrack>> GetLikedSongsAsync(CancellationToken ct = default) =>
        PagesAsync("me/tracks", (row, position) => Track(Property(row, "track"), position), ct);

    public async Task<SpotifyQueue> GetQueueAsync(CancellationToken ct = default)
    {
        var json = await ApiAsync(HttpMethod.Get, "me/player/queue", null, ct).ConfigureAwait(false);
        return new SpotifyQueue(Track(Property(json, "currently_playing")),
            Items(Property(json, "queue")).Select(item => Track(item)).OfType<SpotifyTrack>().ToArray());
    }

    public async Task<SpotifyTrack?> GetCurrentTrackAsync(CancellationToken ct = default)
    {
        var json = await ApiAsync(HttpMethod.Get, "me/player", null, ct).ConfigureAwait(false);
        return Track(Property(json, "item"));
    }

    public async Task<SpotifySearch> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length == 0) return new SpotifySearch([], []);
        if (query.Length > 250) throw new SpotifyException("Use a shorter Spotify search.");
        var path = $"search?q={Uri.EscapeDataString(query)}&type=track,playlist&limit=10";
        var json = await ApiAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        return new SpotifySearch(
            Items(Property(Property(json, "tracks"), "items")).Select(t => Track(t)).OfType<SpotifyTrack>().ToArray(),
            Items(Property(Property(json, "playlists"), "items")).Select(Playlist).OfType<SpotifyPlaylist>().ToArray());
    }

    public async Task<IReadOnlyList<SpotifyDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var json = await ApiAsync(HttpMethod.Get, "me/player/devices", null, ct).ConfigureAwait(false);
        return Items(Property(json, "devices")).Select(d =>
        {
            string id = Text(d, "id") ?? "";
            return new SpotifyDevice(id, Text(d, "name") ?? "Unknown device", Text(d, "type") ?? "",
                Property(d, "is_active").ValueKind == JsonValueKind.True,
                id.Length == 0 || Property(d, "is_restricted").ValueKind == JsonValueKind.True);
        }).ToArray();
    }

    public Task PlayAsync(string uri, int? offset = null, CancellationToken ct = default)
    {
        if (offset < 0) throw new SpotifyException("Choose an available playlist position.");
        object body = ValidUri(uri, "playlist")
            ? offset is int index ? new { context_uri = uri, offset = new { position = index } } : new { context_uri = uri }
            : new { uris = new[] { RequireUri(uri, "track") } };
        return ApiAsync(HttpMethod.Put, "me/player/play", body, ct);
    }

    public Task QueueAsync(string trackUri, CancellationToken ct = default) =>
        ApiAsync(HttpMethod.Post, "me/player/queue?uri=" + Uri.EscapeDataString(RequireUri(trackUri, "track")), null, ct);

    public Task SetLikedAsync(string trackUri, bool liked, CancellationToken ct = default) =>
        ApiAsync(liked ? HttpMethod.Put : HttpMethod.Delete,
            "me/library?uris=" + Uri.EscapeDataString(RequireUri(trackUri, "track")), null, ct);

    public async Task<bool> IsLikedAsync(string trackUri, CancellationToken ct = default)
    {
        var json = await ApiAsync(HttpMethod.Get, "me/library/contains?uris=" +
            Uri.EscapeDataString(RequireUri(trackUri, "track")), null, ct).ConfigureAwait(false);
        if (json.ValueKind != JsonValueKind.Array || json.GetArrayLength() != 1 ||
            json[0].ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new SpotifyException("Spotify could not confirm the saved status. Try again.");
        return json[0].GetBoolean();
    }

    public Task TransferAsync(string deviceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) throw new SpotifyException("Choose an available Spotify device.");
        return ApiAsync(HttpMethod.Put, "me/player", new { device_ids = new[] { deviceId } }, ct);
    }
}

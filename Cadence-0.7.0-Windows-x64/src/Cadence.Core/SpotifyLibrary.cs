using System.Net;

namespace Cadence.Core;

public sealed record SpotifyTrack(string Uri, string Title, string Artist, string? ImageUrl = null, int Offset = 0);
// Spotify can return playlist metadata without access to its contents.
public sealed record SpotifyPlaylist(string Uri, string Name, int TrackCount, string? ImageUrl = null);
public sealed record SpotifyDevice(string Id, string Name, string Type, bool IsActive, bool IsRestricted);
public sealed record SpotifyQueue(SpotifyTrack? Current, IReadOnlyList<SpotifyTrack> Upcoming);
public sealed record SpotifySearch(IReadOnlyList<SpotifyTrack> Tracks, IReadOnlyList<SpotifyPlaylist> Playlists);

public sealed class SpotifyException(string message, HttpStatusCode? statusCode = null, TimeSpan? retryAfter = null)
    : Exception(message)
{
    public HttpStatusCode? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public interface ISpotifyClient : IDisposable
{
    bool IsConnected { get; }
    bool IsDemo { get; }
    string ClientId { get; }
    Task SignInAsync(string clientId, Action<Uri> openBrowser, CancellationToken ct = default);
    Task SignOutAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SpotifyPlaylist>> GetPlaylistsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SpotifyTrack>> GetPlaylistTracksAsync(string playlistUri, CancellationToken ct = default);
    Task<IReadOnlyList<SpotifyTrack>> GetLikedSongsAsync(CancellationToken ct = default);
    Task<SpotifyQueue> GetQueueAsync(CancellationToken ct = default);
    Task<SpotifyTrack?> GetCurrentTrackAsync(CancellationToken ct = default);
    Task<SpotifySearch> SearchAsync(string query, CancellationToken ct = default);
    Task<IReadOnlyList<SpotifyDevice>> GetDevicesAsync(CancellationToken ct = default);
    Task PlayAsync(string uri, int? offset = null, CancellationToken ct = default);
    Task QueueAsync(string trackUri, CancellationToken ct = default);
    Task SetLikedAsync(string trackUri, bool liked, CancellationToken ct = default);
    Task<bool> IsLikedAsync(string trackUri, CancellationToken ct = default);
    Task TransferAsync(string deviceId, CancellationToken ct = default);
}

/// <summary>Session-only fixtures. No browser, disk, player or HTTP dependencies.</summary>
public sealed class DemoSpotifyClient : ISpotifyClient
{
    private static readonly SpotifyTrack[] Tracks =
    [
        new("spotify:track:0000000000000000000001", "Sign", "Aimer"),
        new("spotify:track:0000000000000000000002", "After the Rain", "Cadence"),
        new("spotify:track:0000000000000000000003", "Window Seat", "Echo Park"),
        new("spotify:track:0000000000000000000004", "Blue Hour", "Luna House"),
        new("spotify:track:0000000000000000000005", "Porcelain", "Paper Lanterns"),
        new("spotify:track:0000000000000000000006", "Cloud Atlas", "Eastward"),
        new("spotify:track:0000000000000000000007", "Quiet Streets", "Cadence"),
        new("spotify:track:0000000000000000000008", "Last Light", "Echo Park")
    ];

    private static readonly SpotifyPlaylist[] Playlists =
        new[] { "Night train", "Window seat", "After the rain", "Small hours", "Sunday coffee", "Long way home" }
        .Select((name, i) => new SpotifyPlaylist($"spotify:playlist:{i + 1:D22}", name, Tracks.Length - i)).ToArray();
    private readonly HashSet<string> _liked = [Tracks[1].Uri, Tracks[4].Uri, Tracks[6].Uri];
    private readonly List<SpotifyTrack> _upcoming = [.. Tracks.Skip(1).Take(5)];
    private string _activeDevice = "desktop";

    public bool IsConnected { get; private set; } = true;
    public bool IsDemo => true;
    public string ClientId => "";

    private static Task<T> Result<T>(T value, CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.FromCanceled<T>(ct) : Task.FromResult(value);

    public Task SignInAsync(string clientId, Action<Uri> openBrowser, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IsConnected = false;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SpotifyPlaylist>> GetPlaylistsAsync(CancellationToken ct = default) =>
        Result<IReadOnlyList<SpotifyPlaylist>>(Playlists, ct);

    public Task<IReadOnlyList<SpotifyTrack>> GetPlaylistTracksAsync(string playlistUri, CancellationToken ct = default)
    {
        var first = Array.FindIndex(Playlists, p => p.Uri == playlistUri);
        return Result<IReadOnlyList<SpotifyTrack>>(Tracks.Skip(Math.Max(0, first))
            .Select((track, i) => track with { Offset = i }).ToArray(), ct);
    }

    public Task<IReadOnlyList<SpotifyTrack>> GetLikedSongsAsync(CancellationToken ct = default) =>
        Result<IReadOnlyList<SpotifyTrack>>(Tracks.Where(t => _liked.Contains(t.Uri)).ToArray(), ct);

    public Task<SpotifyQueue> GetQueueAsync(CancellationToken ct = default) =>
        Result(new SpotifyQueue(Tracks[0], _upcoming.ToArray()), ct);

    public Task<SpotifyTrack?> GetCurrentTrackAsync(CancellationToken ct = default) =>
        Result<SpotifyTrack?>(Tracks[0], ct);

    public Task<SpotifySearch> SearchAsync(string query, CancellationToken ct = default)
    {
        bool Matches(string text) => text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
        return Result(new SpotifySearch(Tracks.Where(t => Matches(t.Title + " " + t.Artist)).ToArray(),
            Playlists.Where(p => Matches(p.Name)).ToArray()), ct);
    }

    public Task<IReadOnlyList<SpotifyDevice>> GetDevicesAsync(CancellationToken ct = default) =>
        Result<IReadOnlyList<SpotifyDevice>>([
            new("desktop", "This computer", "Computer", _activeDevice == "desktop", false),
            new("phone", "My phone", "Smartphone", _activeDevice == "phone", false),
            new("speaker", "Living room", "Speaker", false, true)
        ], ct);

    public Task PlayAsync(string uri, int? offset = null, CancellationToken ct = default) =>
        Task.FromException(new SpotifyException("Demo only. No playback command sent."));

    public Task QueueAsync(string trackUri, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (Tracks.FirstOrDefault(t => t.Uri == trackUri) is { } track) _upcoming.Add(track);
        return Task.CompletedTask;
    }

    public Task SetLikedAsync(string trackUri, bool liked, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (liked) _liked.Add(trackUri);
        else _liked.Remove(trackUri);
        return Task.CompletedTask;
    }

    public Task<bool> IsLikedAsync(string trackUri, CancellationToken ct = default) =>
        Result(_liked.Contains(trackUri), ct);

    public Task TransferAsync(string deviceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (deviceId is "phone" or "desktop") _activeDevice = deviceId;
        return Task.CompletedTask;
    }

    public void Dispose() { }
}

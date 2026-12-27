using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Cadence.Core;

/// <summary>Commands go only to Spotify's Web API. Constructing a client performs no network I/O.</summary>
public sealed partial class SpotifyClient : ISpotifyClient
{
    public const string RedirectUri = "http://127.0.0.1:43821/callback";
    private const string TokenUrl = "https://accounts.spotify.com/api/token";
    private const string ApiUrl = "https://api.spotify.com/v1/";
    private readonly HttpClient _http;
    private readonly ISpotifyTokenStore _store;
    private readonly Func<string, string, Action<Uri>, CancellationToken, Task<string>> _requestCode;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private volatile SpotifySession? _session;
    private CancellationTokenSource? _signIn;
    private long _retryAt;
    private int _generation;

    public bool IsConnected => _session is not null;
    public bool IsDemo => false;
    public string ClientId => _session?.ClientId ?? "";

    public SpotifyClient(string dataDirectory) : this(
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false },
        new SpotifyTokenStore(dataDirectory)) { }

    internal SpotifyClient(HttpMessageHandler handler, ISpotifyTokenStore store,
        Func<string, string, Action<Uri>, CancellationToken, Task<string>>? requestCode = null)
    {
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(18),
            MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Cadence/0.8.0");
        _store = store;
        _requestCode = requestCode ?? SpotifyAuthorization.RequestCodeAsync;
        _session = store.Load();
    }

    public async Task SignInAsync(string clientId, Action<Uri> openBrowser, CancellationToken ct = default)
    {
        clientId = clientId.Trim();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        if (Interlocked.CompareExchange(ref _signIn, attempt, null) is not null)
            throw new SpotifyException("Finish the current Spotify sign-in in your browser.");
        try
        {
            CheckRateLimit();
            var verifier = SpotifyAuthorization.Verifier();
            var code = await _requestCode(clientId, verifier, openBrowser, attempt.Token)
                .ConfigureAwait(false);
            await _sessionLock.WaitAsync(attempt.Token).ConfigureAwait(false);
            try
            {
                var session = await ExchangeAsync(clientId, null, new()
                {
                    ["grant_type"] = "authorization_code", ["code"] = code,
                    ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier
                }, attempt.Token).ConfigureAwait(false);
                attempt.Token.ThrowIfCancellationRequested();
                _store.Save(session);
                _session = session;
                Interlocked.Increment(ref _generation);
            }
            finally { _sessionLock.Release(); }
        }
        finally { Interlocked.CompareExchange(ref _signIn, null, attempt); }
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        try { Volatile.Read(ref _signIn)?.Cancel(); }
        catch (ObjectDisposedException) { /* Sign-in already finished. */ }
        await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
        try { ForgetSession(); }
        finally { _sessionLock.Release(); }
    }

    private void ForgetSession()
    {
        _session = null;
        Interlocked.Increment(ref _generation);
        _store.Clear();
    }

    private async Task<SpotifySession> ExchangeAsync(string clientId, string? oldRefreshToken,
        Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = clientId;
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
        using var response = await SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (oldRefreshToken != null && response.StatusCode == HttpStatusCode.BadRequest &&
                Text(await ReadAsync(response, ct).ConfigureAwait(false), "error") == "invalid_grant")
            {
                ForgetSession();
                throw new SpotifyException("Your Spotify authorization expired. Connect again in Settings.");
            }
            throw new SpotifyException("Spotify could not authorize Cadence. Check the Client ID and reconnect.", response.StatusCode);
        }
        var json = await ReadAsync(response, ct).ConfigureAwait(false);
        var access = Text(json, "access_token");
        var refresh = Text(json, "refresh_token") ?? oldRefreshToken;
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh) ||
            Property(json, "expires_in") is not { ValueKind: JsonValueKind.Number } ttl ||
            !ttl.TryGetInt32(out int seconds) || seconds is <= 0 or > 86400)
            throw new SpotifyException("Spotify returned an incomplete sign-in. Please reconnect.");
        return new SpotifySession(clientId, access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds));
    }

    private async Task<SpotifySession> AuthenticateAsync(int generation, SpotifySession? rejected, CancellationToken ct)
    {
        await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = _session;
            if (generation != Volatile.Read(ref _generation) || current is null)
                throw new SpotifyException("Connect Spotify in Settings to use this feature.");
            if (!ReferenceEquals(current, rejected) && current.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(45))
                return current;
            var refreshed = await ExchangeAsync(current.ClientId, current.RefreshToken, new()
            {
                ["grant_type"] = "refresh_token", ["refresh_token"] = current.RefreshToken
            }, ct).ConfigureAwait(false);
            _store.Save(refreshed);
            _session = refreshed;
            return refreshed;
        }
        finally { _sessionLock.Release(); }
    }

    private async Task<JsonElement> ApiAsync(HttpMethod method, string path, object? body, CancellationToken ct,
        int? generation = null)
    {
        var account = generation ?? Volatile.Read(ref _generation);
        SpotifySession? rejected = null;
        while (true)
        {
            var session = await AuthenticateAsync(account, rejected, ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(method, ApiUrl + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await SendAsync(request, ct).ConfigureAwait(false);
            if (account != Volatile.Read(ref _generation))
                throw new SpotifyException("Spotify account changed. Reopen the library.");
            if (response.StatusCode == HttpStatusCode.Unauthorized && rejected is null)
            {
                rejected = session;
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var message = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "Spotify authorization failed. Reconnect in Settings.",
                    HttpStatusCode.Forbidden when path.StartsWith("playlists/", StringComparison.Ordinal) =>
                        "Spotify restricted this playlist. Check its visibility or open it in Spotify.",
                    HttpStatusCode.Forbidden when path.StartsWith("me/player", StringComparison.Ordinal) =>
                        "Spotify restricted this action. Playback controls may need Premium. Windows controls still work.",
                    HttpStatusCode.Forbidden => "Spotify denied access. Check app access and reconnect in Settings.",
                    HttpStatusCode.NotFound when path.StartsWith("me/player", StringComparison.Ordinal) =>
                        "Start playback in Spotify or select an available device.",
                    HttpStatusCode.NotFound => "Spotify could not find this item.",
                    _ => "Spotify could not complete this request. Please try again."
                };
                throw new SpotifyException(message, response.StatusCode);
            }
            return method == HttpMethod.Get ? await ReadAsync(response, ct).ConfigureAwait(false) : default;
        }
    }

    private void CheckRateLimit()
    {
        var remaining = Interlocked.Read(ref _retryAt) - Environment.TickCount64;
        if (remaining > 0)
            throw new SpotifyException($"Spotify is busy. Retry in {(remaining + 999) / 1000}s.",
                HttpStatusCode.TooManyRequests, TimeSpan.FromMilliseconds(remaining));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        CheckRateLimit();
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or IOException ||
            e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new SpotifyException("Cannot reach Spotify. Check your connection. Windows controls still work.");
        }
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromSeconds(30);
            var until = Environment.TickCount64 + Math.Max(1000L, (long)Math.Ceiling(delay.TotalMilliseconds));
            long previous;
            do { previous = Interlocked.Read(ref _retryAt); }
            while (previous < until && Interlocked.CompareExchange(ref _retryAt, until, previous) != previous);
            response.Dispose();
            CheckRateLimit();
            throw new SpotifyException("Please retry your Spotify request.", HttpStatusCode.TooManyRequests);
        }
        if ((int)response.StatusCode >= 500)
        {
            response.Dispose();
            throw new SpotifyException("Spotify is temporarily unavailable. Try again shortly.", response.StatusCode);
        }
        return response;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0) return default;
        try { return await response.Content.ReadFromJsonAsync<JsonElement>(ct).ConfigureAwait(false); }
        catch (JsonException) { throw new SpotifyException("Spotify returned an unreadable response. Try again."); }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _http.Dispose();
        _session = null;
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Web;
using Cadence.Core;

internal static class SpotifyTests
{
    private const string ClientId = "0123456789abcdef0123456789abcdef";
    private const string Track = "spotify:track:0123456789012345678901";
    private const string Playlist = "spotify:playlist:9876543210987654321098";
    private const string Song = """{"uri":"spotify:track:0123456789012345678901","name":"Station","artists":[{"name":"One"},{"name":"Two"}],"album":{"images":[{"url":"https://i.scdn.co/image/cover"}]}}""";
    private static SpotifySession Fresh => new(ClientId, "access-fixture", "refresh-fixture", DateTimeOffset.UtcNow.AddHours(1));

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }

    public static async Task Run()
    {
        Pkce();
        if (OperatingSystem.IsWindows()) TokenProtection();
        await SignInAsync();
        await RefreshAsync();
        await FailuresAsync();
        await EndpointsAsync();
        await FixturesAsync();
    }

    private static void Pkce()
    {
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"; // RFC 7636 Appendix B
        Require(SpotifyAuthorization.Challenge(verifier) == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE S256 vector");
        var random = SpotifyAuthorization.Verifier();
        Require(random.Length == 43 && random != SpotifyAuthorization.Verifier() &&
            random.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'), "independent PKCE verifiers");
        var url = SpotifyAuthorization.AuthorizationUri(ClientId, verifier, random);
        var args = HttpUtility.ParseQueryString(url.Query);
        Require(url.GetLeftPart(UriPartial.Path) == "https://accounts.spotify.com/authorize" &&
            args["redirect_uri"] == SpotifyClient.RedirectUri && args["state"] == random &&
            args["code_challenge_method"] == "S256" && args["code_challenge"] == SpotifyAuthorization.Challenge(verifier) &&
            args["scope"] == "user-read-playback-state user-modify-playback-state playlist-read-private " +
            "playlist-read-collaborative user-library-read user-library-modify" &&
            !url.Query.Contains(verifier) && !url.Query.Contains("secret"), "least-privilege authorization URL");

        static string? Parse(string query, string host = "127.0.0.1:43821") =>
            SpotifyAuthorization.ParseCallback($"GET {query} HTTP/1.1\r\nHost: {host}\r\n\r\n", "abc");
        Require(Parse("/callback?state=abc&code=one%2Btwo") == "one+two" &&
            Parse("/callback?state=abc&error=access_denied") == "", "loopback callback");
        foreach (var query in new[] { "/callback?code=one", "/callback?state=other&code=one",
            "/other?state=abc&code=one", "/callback?state=abc&code=1&code=2" })
            Require(Parse(query) == null, "ignore mismatched callback");
        Require(Parse("/callback?state=abc&code=one", "example.invalid") == null, "ignore mismatched host");
    }

    private static void TokenProtection()
    {
        var folder = Directory.CreateTempSubdirectory("cadence-token-test-");
        try
        {
            var store = new SpotifyTokenStore(folder.FullName);
            var session = Fresh;
            store.Save(session);
            var file = folder.GetFiles().Single();
            var bytes = File.ReadAllBytes(file.FullName);
            Require(file.Name == "spotify-auth.bin" && bytes.AsSpan().IndexOf("access-fixture"u8) < 0 &&
                bytes.AsSpan().IndexOf("refresh-fixture"u8) < 0 && store.Load() == session, "DPAPI round trip");
            bytes[^1] ^= 1;
            File.WriteAllBytes(file.FullName, bytes);
            Require(store.Load() is null && File.Exists(file.FullName), "damaged token remains unmodified");
            store.Save(session);
            store.Clear();
            Require(store.Load() is null && !folder.EnumerateFiles().Any(), "remove encrypted session");
        }
        finally { folder.Delete(recursive: true); }
    }

    private static async Task SignInAsync()
    {
        var memory = new MemoryStore(null);
        string? challenge = null;
        using var client = new SpotifyClient(new FakeHandler(async request =>
        {
            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync());
            Require(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == "https://accounts.spotify.com/api/token" &&
                request.Headers.Authorization == null && form["grant_type"] == "authorization_code" &&
                form["client_id"] == ClientId && form["code"] == "fixture-code" &&
                form["redirect_uri"] == SpotifyClient.RedirectUri && form["client_secret"] == null &&
                SpotifyAuthorization.Challenge(form["code_verifier"]!) == challenge, "authorization code exchange");
            return Json("""{"access_token":"access-fixture","refresh_token":"refresh-fixture","expires_in":3600}""");
        }), memory, (id, verifier, open, _) =>
        {
            open(SpotifyAuthorization.AuthorizationUri(id, verifier, "fixture-state"));
            return Task.FromResult("fixture-code");
        });
        await client.SignInAsync(ClientId, uri => challenge = HttpUtility.ParseQueryString(uri.Query)["code_challenge"]);
        Require(client.IsConnected && client.ClientId == ClientId && memory.Session?.RefreshToken == "refresh-fixture",
            "authorized session saved");
    }

    private static async Task RefreshAsync()
    {
        var memory = new MemoryStore(Fresh);
        int apiCalls = 0, refreshes = 0;
        using var client = new SpotifyClient(new FakeHandler(async request =>
        {
            if (request.RequestUri!.Host == "accounts.spotify.com")
            {
                var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync());
                Require(request.Headers.Authorization == null && form["grant_type"] == "refresh_token" &&
                    form["client_id"] == ClientId && form["refresh_token"] == "refresh-fixture" &&
                    form["client_secret"] is null, "PKCE refresh format");
                refreshes++;
                return Json("""{"access_token":"replaced","expires_in":3600}""");
            }
            apiCalls++;
            Require(request.Headers.Authorization?.Parameter == (apiCalls == 1 ? "access-fixture" : "replaced"), "401 token retry");
            return apiCalls == 1 ? new(HttpStatusCode.Unauthorized) : Json("""{"items":[]}""");
        }), memory);
        await client.GetPlaylistsAsync();
        Require(apiCalls == 2 && refreshes == 1 && memory.Session is { AccessToken: "replaced", RefreshToken: "refresh-fixture" },
            "401 refresh once and retain omitted refresh token");
        await client.SignOutAsync();
        Require(memory.Session == null && !client.IsConnected, "sign out");
        await ExpectAsync(() => client.GetPlaylistsAsync(), null);
        Require(apiCalls == 2, "signed out makes no requests");

        var expired = new MemoryStore(Fresh with { ExpiresAt = DateTimeOffset.UtcNow });
        int count = 0;
        using var second = new SpotifyClient(new FakeHandler(async request =>
        {
            if (request.RequestUri!.Host != "accounts.spotify.com") return new(HttpStatusCode.NoContent);
            Interlocked.Increment(ref count);
            await Task.Yield();
            return Json("""{"access_token":"rotated","refresh_token":"new","expires_in":3600}""");
        }), expired);
        await Task.WhenAll(second.GetCurrentTrackAsync(), second.GetCurrentTrackAsync());
        Require(count == 1 && expired.Session?.RefreshToken == "new", "concurrent refresh rotates only once");
    }

    private static async Task FailuresAsync()
    {
        int count = 0;
        using var blocked = new SpotifyClient(new FakeHandler(_ =>
        {
            count++;
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
            return Task.FromResult(response);
        }), new MemoryStore(Fresh));
        var error = await ExpectAsync(() => blocked.GetQueueAsync(), HttpStatusCode.TooManyRequests);
        await ExpectAsync(() => blocked.GetDevicesAsync(), HttpStatusCode.TooManyRequests);
        Require(count == 1 && error.RetryAfter?.TotalSeconds > 55, "429 Retry-After gate across actions");

        foreach (var invalid in new[] { false, true })
        {
            var expired = new MemoryStore(Fresh with { ExpiresAt = DateTimeOffset.UtcNow });
            using var client = new SpotifyClient(new FakeHandler(_ => Task.FromResult(invalid
                ? Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest)
                : new(HttpStatusCode.ServiceUnavailable))), expired);
            await ExpectAsync(() => client.GetPlaylistsAsync(), invalid ? null : HttpStatusCode.ServiceUnavailable);
            Require(client.IsConnected != invalid && (expired.Session == null) == invalid, "only revoked grants remove access");
        }

        using var offline = new SpotifyClient(new FakeHandler(_ => throw new HttpRequestException("access-fixture")), new MemoryStore(Fresh));
        await ExpectAsync(() => offline.GetCurrentTrackAsync(), null);
        using var free = new SpotifyClient(new FakeHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))), new MemoryStore(Fresh));
        Require((await ExpectAsync(() => free.PlayAsync(Track), HttpStatusCode.Forbidden)).Message.Contains("Premium"), "403 guidance");
    }

    private static async Task EndpointsAsync()
    {
        var calls = new List<(string Method, string Path, string Body)>();
        using var client = new SpotifyClient(new FakeHandler(async req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            Require(req.RequestUri.Host == "api.spotify.com" && req.Headers.Authorization?.Scheme == "Bearer", "API origin");
            calls.Add((req.Method.Method, path, req.Content == null ? "" : await req.Content.ReadAsStringAsync()));
            if (req.Method != HttpMethod.Get) return new(HttpStatusCode.NoContent);
            if (path.StartsWith("/v1/playlists/9876543210987654321098/items?"))
                return path.EndsWith("offset=0") ? Json("""{"items":[null,{"item":null}],"next":"https://ignored.invalid"}""")
                    : Json("{\"items\":[{\"item\":" + Song + "}]}");
            if (path.StartsWith("/v1/me/playlists?")) return Json("{\"items\":[{\"uri\":\"" + Playlist + "\",\"items\":{\"total\":3}}]}");
            if (path.StartsWith("/v1/me/tracks?")) return Json("{\"items\":[{\"track\":" + Song + "}]}");
            if (path.StartsWith("/v1/me/library/contains?uris=")) return Json("[true]");
            if (path == "/v1/me/player") return Json("{\"item\":" + Song + "}");
            if (path == "/v1/me/player/queue") return Json("{\"currently_playing\":" + Song + ",\"queue\":[" + Song + ",null]}");
            if (path == "/v1/me/player/devices") return Json("""{"devices":[{"id":"device","is_active":true},{"id":null}]}""");
            if (path.StartsWith("/v1/search?q=a%26b&") && path.EndsWith("limit=10"))
                return Json("{\"tracks\":{\"items\":[" + Song + "]},\"playlists\":{\"items\":[null]}}");
            throw new InvalidOperationException("Unexpected endpoint");
        }), new MemoryStore(Fresh));

        Require((await client.GetPlaylistsAsync()).Single().TrackCount == 3, "playlist counts");
        var track = (await client.GetPlaylistTracksAsync(Playlist)).Single();
        Require(track is { Offset: 2, Artist: "One, Two", ImageUrl: "https://i.scdn.co/image/cover" }, "unavailable offsets");
        Require((await client.GetLikedSongsAsync()).Single().Uri == Track && await client.IsLikedAsync(Track), "liked tracks");
        Require((await client.GetCurrentTrackAsync())?.Uri == Track && (await client.GetQueueAsync()).Upcoming.Count == 1, "player and queue");
        Require((await client.SearchAsync("a&b")).Tracks.Count == 1 && (await client.GetDevicesAsync())[1].IsRestricted, "search and restricted devices");
        await client.PlayAsync(Playlist, track.Offset);
        var body = JsonSerializer.Deserialize<JsonElement>(calls[^1].Body);
        Require(calls[^1].Method == "PUT" && calls[^1].Path == "/v1/me/player/play" &&
            body.GetProperty("context_uri").GetString() == Playlist && body.GetProperty("offset").GetProperty("position").GetInt32() == 2, "context playback");
        await client.PlayAsync(Track);
        Require(JsonSerializer.Deserialize<JsonElement>(calls[^1].Body).GetProperty("uris")[0].GetString() == Track, "single playback");
        await client.QueueAsync(Track);
        Require(calls[^1].Method == "POST" && calls[^1].Path == "/v1/me/player/queue?uri=" + Uri.EscapeDataString(Track), "queue command");
        foreach (bool liked in new[] { true, false })
        {
            await client.SetLikedAsync(Track, liked);
            Require(calls[^1].Method == (liked ? "PUT" : "DELETE") &&
                calls[^1].Path == "/v1/me/library?uris=" + Uri.EscapeDataString(Track), "library mutation");
        }
        await client.TransferAsync("device");
        Require(calls[^1].Method == "PUT" && calls[^1].Path == "/v1/me/player" &&
            JsonSerializer.Deserialize<JsonElement>(calls[^1].Body).GetProperty("device_ids")[0].GetString() == "device", "device transfer");
    }

    private static async Task FixturesAsync()
    {
        using var demo = new DemoSpotifyClient();
        var playlist = (await demo.GetPlaylistsAsync())[0];
        var song = (await demo.GetPlaylistTracksAsync(playlist.Uri))[0];
        Require(demo.IsDemo && demo.IsConnected && song == (await demo.GetQueueAsync()).Current, "deterministic demo");
        await demo.SetLikedAsync(song.Uri, true);
        Require(await demo.IsLikedAsync(song.Uri), "demo session likes");
        await ExpectAsync(() => demo.PlayAsync(song.Uri), null);
    }

    private static async Task<SpotifyException> ExpectAsync(Func<Task> run, HttpStatusCode? expected)
    {
        try { await run(); }
        catch (SpotifyException error)
        {
            Require(error.StatusCode == expected && !error.Message.Contains("access-fixture"), "safe error notice");
            return error;
        }
        throw new InvalidOperationException("Spotify request should have failed");
    }

    private sealed class MemoryStore(SpotifySession? session) : ISpotifyTokenStore
    {
        public SpotifySession? Session { get; private set; } = session;
        public SpotifySession? Load() => Session;
        public void Save(SpotifySession value) => Session = value;
        public void Clear() => Session = null;
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> run) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => run(request);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

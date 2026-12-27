using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web;

namespace Cadence.Core;

internal static class SpotifyAuthorization
{
    internal const string Scopes = "user-read-playback-state user-modify-playback-state playlist-read-private " +
        "playlist-read-collaborative user-library-read user-library-modify";
    private static readonly Uri Redirect = new(SpotifyClient.RedirectUri);

    internal static string Verifier() => Base64Url(RandomNumberGenerator.GetBytes(32));
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static Uri AuthorizationUri(string clientId, string verifier, string state) => new(
        "https://accounts.spotify.com/authorize?response_type=code&client_id=" + Uri.EscapeDataString(clientId) +
        "&redirect_uri=" + Uri.EscapeDataString(SpotifyClient.RedirectUri) +
        "&scope=" + Uri.EscapeDataString(Scopes) + "&state=" + Uri.EscapeDataString(state) +
        "&code_challenge_method=S256&code_challenge=" + Challenge(verifier));

    // Ignore unrelated requests (e.g. favicon, stale tabs, a callback from another login).
    internal static string? ParseCallback(string request, string state)
    {
        var lines = request.Split("\r\n");
        var fields = lines[0].Split(' ');
        if (fields.Length != 3 || fields[0] != "GET" ||
            !fields[1].StartsWith(Redirect.AbsolutePath + "?", StringComparison.Ordinal) ||
            !lines.Skip(1).Any(line => line.Equals("Host: " + Redirect.Authority, StringComparison.OrdinalIgnoreCase)))
            return null;

        var query = HttpUtility.ParseQueryString(fields[1][(Redirect.AbsolutePath.Length + 1)..]);
        if (query["state"] != state) return null;
        if (query["error"] is not null) return "";
        return query.GetValues("code") is [var code] && !string.IsNullOrWhiteSpace(code) ? code : null;
    }

    internal static async Task<string> RequestCodeAsync(string clientId, string verifier,
        Action<Uri> openBrowser, CancellationToken ct)
    {
        if (clientId.Length != 32 || !clientId.All(char.IsAsciiHexDigit))
            throw new SpotifyException("Enter the 32-character Client ID from your Spotify developer dashboard.");
        ct.ThrowIfCancellationRequested();
        var state = Verifier();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        using var listener = new TcpListener(IPAddress.Loopback, Redirect.Port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start(4);
            try { openBrowser(AuthorizationUri(clientId, verifier, state)); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new SpotifyException("Could not open your browser. Check your default browser and retry.");
            }
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(deadline.Token).ConfigureAwait(false);
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                using var stream = client.GetStream();
                string? result = null;
                try
                {
                    var bytes = new byte[16384];
                    int length = 0;
                    while (length < bytes.Length)
                    {
                        var read = await stream.ReadAsync(bytes.AsMemory(length), readTimeout.Token).ConfigureAwait(false);
                        if (read == 0) break;
                        length += read;
                        var end = bytes.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
                        if (end < 0) continue;
                        result = ParseCallback(Encoding.ASCII.GetString(bytes, 0, end), state);
                        break;
                    }
                    var status = result == null ? "400 Bad Request" : "200 OK";
                    var text = result switch
                    {
                        null => "This request does not match Cadence sign-in. Return to Spotify and try again.",
                        "" => "Sign-in was cancelled. You can close this tab.",
                        _ => "Return to Cadence to check your connection. You can close this tab."
                    };
                    var response = $"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\n" +
                        $"Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n{text}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response), readTimeout.Token).ConfigureAwait(false);
                }
                catch (IOException) { /* Browser went away. A complete callback still counts. */ }
                catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }
                if (result == "") throw new SpotifyException("Spotify sign-in was declined.");
                if (result is not null) return result;
            }
        }
        catch (SocketException)
        {
            throw new SpotifyException($"Cannot open the sign-in callback on port {Redirect.Port}. Close any other sign-in and retry.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SpotifyException("Spotify sign-in timed out. Retry and approve access in your browser.");
        }
    }
}

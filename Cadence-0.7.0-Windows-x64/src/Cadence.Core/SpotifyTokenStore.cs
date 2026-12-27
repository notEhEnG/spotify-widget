using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

[assembly: InternalsVisibleTo("Cadence.Tests")]

namespace Cadence.Core;

internal sealed record SpotifySession(string ClientId, string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)
{
    public override string ToString() => "[Spotify session]";
}

internal interface ISpotifyTokenStore
{
    SpotifySession? Load();
    void Save(SpotifySession session);
    void Clear();
}

internal sealed class SpotifyTokenStore(string directory) : ISpotifyTokenStore
{
    private readonly string _path = Path.Combine(directory, "spotify-auth.bin");

    public SpotifySession? Load()
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !File.Exists(_path) || new FileInfo(_path).Length is 0 or > 65536) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser);
            try
            {
                var session = JsonSerializer.Deserialize<SpotifySession>(plain);
                return session is { ClientId.Length: > 0, AccessToken.Length: > 0, RefreshToken.Length: > 0 }
                    ? session : null;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException
            or JsonException or PlatformNotSupportedException)
        {
            // A copied profile belongs to another Windows user. Leave its bytes intact.
            return null;
        }
    }

    public void Save(SpotifySession session)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var plain = JsonSerializer.SerializeToUtf8Bytes(session);
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            try
            {
                File.WriteAllBytes(temp, encrypted);
                File.Move(temp, _path, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException
            or PlatformNotSupportedException)
        {
            throw new SpotifyException("Could not protect Spotify access. Check your Windows profile and data folder.");
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Clear()
    {
        try { File.Delete(_path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SpotifyException("Could not remove spotify-auth.bin. Check folder permissions and disconnect again.");
        }
    }
}

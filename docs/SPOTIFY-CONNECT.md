# Connect Spotify to Cadence

Spotify Connect is optional. Windows media controls, local marks, pinned links and session history work without signing in. Connect to browse your Spotify library, search, queue songs or choose a playback device. Spotify still plays the audio.

## Set up in four steps

1. Open the [Spotify Developer Dashboard](https://developer.spotify.com/dashboard) and choose **Create app**. Give your personal app a name and description. Select Web API if prompted. Spotify’s [Personal tier](https://developer.spotify.com/personal/documentation/web-api/concepts/apps) requires Premium.
2. Add `http://127.0.0.1:43821/callback` under **Redirect URIs** and save. Copy the address exactly, without a trailing slash. Spotify checks the [scheme, address, port and path](https://developer.spotify.com/personal/documentation/web-api/concepts/redirect_uri).
3. From the app overview, copy the **Client ID** into Cadence under **Settings → Spotify Connect**. Keep the Client Secret private. Cadence never needs it.
4. Select **Connect Spotify**. Check the account and permissions in your browser, approve the request and return to Cadence. Open immersive mode with **F11**, then press **P** to open your library.

To sync future marks, enable **Sync marks with Liked Songs**. Local marks stay on your PC. Cadence checks the active Spotify song against the title and artist reported by Windows before sending a like or unlike. If they differ, the change stays local.

## Access and privacy

Cadence uses [authorization code with PKCE](https://developer.spotify.com/personal/documentation/web-api/concepts/authorization-code-pkce-flow). A temporary listener accepts the return from your browser only on this PC's IPv4 loopback address. It closes after sign-in, cancellation or a three-minute timeout. Cadence does not read browser cookies or your Spotify password.

| Spotify scopes | What they allow |
| --- | --- |
| `playlist-read-private`, `playlist-read-collaborative` | Browse private and collaborative playlists you can access |
| `user-library-read`, `user-library-modify` | Read Liked Songs and save or remove tracks |
| `user-read-playback-state`, `user-modify-playback-state` | Read playback, queue and devices, start playback, add to the queue and transfer playback |

Cadence encrypts the Client ID and tokens in `data/spotify-auth.bin` using Windows DPAPI for the current Windows user. Tokens are excluded from `settings.jsonl`. Keep your data folder private. Copying it to a different Windows profile may require reconnecting.

Choose **Disconnect Spotify** to remove the local authorization file. To revoke access at Spotify, remove your app from [your account’s app permissions](https://www.spotify.com/account/apps/).

## If something goes wrong

- **Invalid redirect or port in use** — Check the saved address in the Dashboard. Close any other sign-in using port 43821, then try again.
- **No active device** — Start a song in the Spotify app. Choose an available device in Cadence. Some devices restrict remote commands.
- **Access denied (403)** — Check Premium, the account you authorized and playlist visibility. [Spotify’s December 2026 changes](https://developer.spotify.com/personal/documentation/web-api/references/changes/december-2026) allow accessible user playlists subject to authorization. Some results may lack a track count or playable items.
- **Rate limited (429)** — Wait for the displayed cooldown. Cadence respects Spotify’s retry interval and does not automatically repeat that command.
- **Expired authorization (401)** — Cadence attempts a refresh and retries once. If access expired or was revoked, reconnect. Spotify documents [refresh-token rotation and expiry](https://developer.spotify.com/personal/documentation/web-api/concepts/refresh-tokens).
- **Offline** — Keep using Windows media controls and local marks. Retry Spotify actions after connectivity returns.

The demo and UI verification modes use sample library data. They never authorize an account or issue live Spotify commands.

# Cadence v0.8.0

Press **F11** to enter immersive mode, then **P** to open the library or **F1** to see keyboard shortcuts.

## What's new

- **This PC** keeps pinned Spotify links, the current session's history and local marks close to playback. Windows media controls remain the default and require no extra sign-in.
- **Optional Spotify Connect** adds playlists, Liked Songs, the queue, search and device transfer. [Set up your Client ID](https://github.com/notEhEnG/spotify-widget/blob/v0.8.0/docs/SPOTIFY-CONNECT.md). Sign-in uses PKCE and per-user Windows DPAPI. Syncing future marks to Spotify is a separate opt-in.
- **Lyrics** gain adjustable size, a dimmer, adaptive shading, timing controls, retry and local file loading. Use **G** for the gallery, **H** to pin controls, and **Shift+M** to switch monitors.
- **Floating player** adds fullscreen access, artwork and title transitions, customizable card and Ghost Mode opacity, an Alt-accessible exit, and optional startup at Windows sign-in. Reduced motion disables transitions.

## Install or upgrade

Download **Cadence-0.8.0-Windows-x64.zip**, extract it into a new folder, and use **Start-Cadence.cmd**. To upgrade, quit the old copy and copy its entire `data` folder beside the new `app\Cadence.exe` before launching. Keep the old folder until you confirm the new one works.

The **Offline Translator** ZIP is optional. Extract its `Translator` folder beside `app`. The bundled model is licensed for noncommercial use. See [installation and checksums](https://github.com/notEhEnG/spotify-widget/blob/v0.8.0/docs/INSTALLATION.md).

## Verification and limits

The portable release includes the .NET 10 runtime for Windows x64. See `release-manifest.json` for test results and `SHA256SUMS.txt` for file checksums. The demo and offscreen UI checks use fictional library data and send no playback commands. Account authorization, real device transfer and multi-monitor movement need separate live checks. Spotify access depends on account, app and device eligibility.

# Cadence releases

## 0.8.0 — 27 December 2026

Open fullscreen with **F11** and press **P** for the new library. Pins, recent songs and local marks work without a separate login. Spotify Connect adds optional online library, queue and device controls. Press **F1** for shortcuts or **H** to keep playback controls visible.

The portable app remains self-contained on Windows x64. Extract it into a new folder and copy the previous `data\` folder beside the new `Cadence.exe` after quitting the old copy. If you enabled Windows startup, disable it in the old copy before switching. Keep the original folder until you have checked your settings and files.

| Package | Contents |
| --- | --- |
| `Cadence-0.8.0-Windows-x64.zip` | Portable application, launchers, setup script and documentation |
| `Cadence-0.8.0-Offline-Translator-Windows-x64.zip` | Optional local translator. Extract `Translator\` beside `app\`. |
| `SHA256SUMS.txt` | Checksums for the release archives and executable |
| `release-manifest.json` | Build metadata, verification summary, sizes and hashes |
| `RELEASE_NOTES_v0.8.0.md` | Changes, upgrade instructions and verification scope |

The demo and offscreen checks use fixtures. Live authorization and Spotify device playback require a separate account-based check. See `docs/SPOTIFY-CONNECT.md` in the portable package for setup.

## 0.7.1 — 25 December 2026

Upgrades automatic lyrics fetching to a 4-stage, zero-login/zero-cookie pipeline: local `app\data\lyrics\` auto-loading (`.lrc`/`.txt`), smart multi-pass LRCLIB matching (Spotify tag cleaning, multi-artist matching, tiered ±2s/±5s duration tolerance, and version-variant safety guard), NetEase Cloud Music synced `.lrc` fallback, and Lyrics.ovh unsynced plain-text fallback. Built with .NET SDK `10.0.404` targeting `net10.0-windows10.0.19041.0` (`win-x64`) and verified with offline core tests, live multi-provider lyrics checks, and offscreen WPF UI verification. Published as a **self-contained Windows x64 portable package** (`SelfContained=true`) — **no .NET Desktop Runtime installation is required**.

Release assets (`v0.7.1`):
- `Cadence-0.7.1-Windows-x64.zip` — self-contained portable app (`app\Cadence.exe`), launchers (`Start-Cadence.cmd`, `Preview-Cadence.cmd`, `Preview-Immersive.cmd`, `Preview-English.cmd`, `Install-Offline-Translator.cmd`), `scripts\Setup-English.ps1`, documentation (`README.md`, `CHANGELOG.md`, `RELEASES.md`, `docs\`).
- `Cadence-0.7.1-Offline-Translator-Windows-x64.zip` — optional pre-bundled `Translator\` add-on (NLLB-200 distilled 600M CTranslate2 `int8`, CC BY-NC 4.0 + embedded Python 3.14.3); extract beside `app\`.
- `SHA256SUMS.txt` — SHA-256 verification hashes for both archives and `app\Cadence.exe`.
- `release-manifest.json` — machine-readable release metadata (version, SDK, verification counts, byte sizes, and SHA-256 hashes).

## 0.7.0 — 24 December 2026

24 offline core behavioral checks (plus live LRCLIB check), 213 base / 223 bilingual offscreen WPF checks, and 13 native window-placement/dock checks passed. Built with .NET SDK `10.0.404` targeting `net10.0-windows10.0.19041.0` (`win-x64`). Published as a **self-contained Windows x64 portable package** (`SelfContained=true`) — **no .NET Desktop Runtime installation is required**.

Release assets (`v0.7.0`):
- `Cadence-0.7.0-Windows-x64.zip` — self-contained portable app (`app\Cadence.exe`), launchers (`Start-Cadence.cmd`, `Preview-Cadence.cmd`, `Preview-Immersive.cmd`, `Preview-English.cmd`, `Install-Offline-Translator.cmd`), `scripts\Setup-English.ps1`, documentation (`README.md`, `CHANGELOG.md`, `RELEASES.md`, `docs\`).
- `Cadence-0.7.0-Offline-Translator-Windows-x64.zip` — optional pre-bundled `Translator\` add-on (NLLB-200 distilled 600M CTranslate2 `int8`, CC BY-NC 4.0 + embedded Python 3.14.3); extract beside `app\`.
- `SHA256SUMS.txt` — SHA-256 verification hashes for both archives and `app\Cadence.exe`.

## 0.6.5 development build — 6 December 2026

15 core, 143 offscreen WPF, and 9 native window-placement checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. The package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.6.4 development build — 6 December 2026

15 core, 140 offscreen WPF, and 9 native window-placement checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. The package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.6.3 development build — 6 December 2026

15 core, 140 offscreen WPF, and 9 native window-placement checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. The package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.6.2 development build — 6 December 2026

15 core, 138 offscreen WPF, and 9 native window-placement checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. The package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.6.1 development build — 6 December 2026

15 core, 128 offscreen WPF, and 7 native window-placement checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. The package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.6.0 development build — 6 December 2026

15 core checks and 128 offscreen WPF checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. This package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, live playback test, or physical drag test.

# Cadence releases

## 0.5.0 development build — 6 December 2026

15 core checks and 118 offscreen WPF checks passed. Built with SDK 10.0.404 and Windows SDK projection 10.0.20348.56. This package requires the x64 .NET 10 Desktop Runtime. No release tag, deployment, or live playback test.

# Cadence releases

## 0.4.0 development build — 6 December 2026

15 core checks and 108 offscreen WPF checks passed. Built with SDK 10.0.404 and the cached Windows SDK projection 10.0.20348.56. The package uses .NET 10 Desktop Runtime for Windows x64. No release tag, deployment, or live playback test.

# Releases

## 0.3.0 development build — 6 December 2026

15 core checks and 95 offscreen WPF checks passed. Built from local sources with .NET SDK 10.0.404, x64 Desktop Runtime 10.0.15 and cached Windows SDK projection 10.0.20348.56. No release tag, deployment, or live playback test.

# Release procedure

1. Confirm the desired SemVer version with the owner before any release/tag preparation.
2. Update `Directory.Build.props`, native manifest, displayed client User-Agent and changelog
   consistently. A future public LRCLIB client should have a real project/contact URL and
   review the provider's current registration and distribution requirements.
3. Run `scripts/Build.ps1`, inspect PNGs, and perform read-only live integration on a normal desktop.
4. Trial actual playback controls, long listening, reconnects, suspend/resume, mixed-DPI monitors,
   unavailable lyrics and shortcut conflicts. Record observed limits rather than claiming no bugs.
5. Prepare a newly named portable ZIP, hashes and validation notes. Preserve earlier binaries/data.
6. Obtain explicit owner authorization before publishing, pushing or creating a release.

Windows startup registration is an opt-in setting for the current user. A Game Bar extension would be
a separate deliverable. To revert, use an earlier preserved build and retain your original preferences.

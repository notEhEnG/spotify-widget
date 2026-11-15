# Verification — 15 November 2026

Status: **tested locally**, version `0.1.0`. Not published, deployed or verified by hosted CI.
Selected portable build: `output/Cadence-0.1.0-candidate/`.

## Evidence

- `dotnet restore Cadence.slnx --locked-mode`: passed with the isolated Microsoft SDK `10.0.404`.
- `dotnet publish src/Cadence.Windows/Cadence.Windows.csproj -c Release --no-restore`:
  native WPF self-contained build succeeded with no reported compile warnings or errors.
- `dotnet run --project tests/Cadence.Tests -c Release --no-restore -- --report <new-json>`:
  **15 passed, 0 failed**. Checks interpolation, pause/resume/seek bounds, LRC parsing/offsets,
  matching, cache, 404/429 behavior, invalid/oversized replies, cancellation, instrumental/plain
  lyrics, no network requests on invalid metadata and append-only settings recovery.
- `Cadence.exe --verify-ui --output <new-folder>`: **31 checks passed**, with offscreen native WPF PNGs;
  test playback uses a local fixture, with **zero real Spotify playback commands**.
- `Cadence.exe --probe --output <new-folder>`: connected to the running Spotify app. Track/artist,
  album and artwork were present; duration/position were valid; transport/seek availability was
  exposed. Actual play, pause, skip and seek commands were not sent to the owner's music.
- The live probe verified tray hide/restore, a stopped animation timer while hidden, and global
  shortcut registration plus its own-window hide/restore message handler. Ctrl+Alt+M returned
  Win32 error 1409 (already registered); Ctrl+Alt+Shift+M succeeded. No existing shortcut was changed.
- A separate `--live-lyrics` check retrieved synced lyrics using LRCLIB's public documentation
  sample. No current user song metadata was sent. Song text was not printed or stored as evidence.

Machine-readable results:

- [Core tests](output/delivery/core-tests.json)
- [UI checks](output/ui-shipping/ui-verification.json)
- [Live session/tray probe](output/live-delivery/live-probe.json)
- [Packaging and hashes](output/delivery/package.json)

Visual inspection covers actual offscreen-rendered WPF screenshots of synced lyrics, album art,
mini mode, plain lyrics and disconnected state. These are native controls, not HTML mockups.

## What remains unverified

No claim of zero bugs or better performance than Game Bar is made. Full-speed motion was not
benchmarked against another widget. The 33 ms timer interval is a requested update cadence.
Long sessions, sleep/resume, Spotify restart during a slow cover request, mixed-DPI monitors,
screen-reader use and real playback commands need further user trials. Lyrics coverage depends
on LRCLIB and exact recording metadata. The app is a desktop window, not an exclusive-fullscreen
Game Bar overlay. Windows x64 is the only packaged architecture.

The live probe's working-set snapshot was about 165 MiB; this is one brief observation, not a
steady-state or hidden-state benchmark. The uncompressed portable runtime bundle is about 196 MiB.

## Resolved failures and setup effects

- The sandbox account could not access the media-session service or Windows SDK discovery path.
  Build/live checks succeeded from the normal desktop account.
- Two runtime package downloads initially timed out; NuGet retried and publish completed.
- Visual review caught mini-mode clipping caused by a fixed-height row after its tabs collapsed.
  The row now collapses too; all view footers are checked against the actual window bounds.
- Ctrl+Alt+M was occupied; a verified fallback was added and its label is shown in the UI/tray.
- SDK files were downloaded into this project and checked against Microsoft's SHA-512 metadata.
  No system .NET installation was replaced. The first .NET CLI invocation automatically created
  a development HTTPS certificate in the user's certificate store; **no trust command was run**.
  Subsequent build scripts disable that first-run certificate action.

Earlier builds and outputs remain preserved. No user files were deleted, moved or renamed.

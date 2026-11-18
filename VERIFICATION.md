# Verification — 15 November 2026

Status: **tested locally**, development version `0.2.0`. Not published, deployed or verified by hosted CI.
Selected portable build: `output/Cadence-click-feedback/Cadence/`. Earlier builds remain preserved.

## Pointer feedback — 18 November 2026

- `scripts/Build.ps1 -OutputName Cadence-click-feedback` passed 15 core tests,
  portable publish and 65 WPF checks.
- `Cadence.exe --verify-drag --output output/Cadence-click-feedback/desktop` passed 38
  native input checks. The Pin button uses the same template as Windows sound output.
  Clicking it left keyboard focus without painting a focus outline. Tab moved focus
  to Windows sound output and displayed the neutral outline. The probe uses demo playback.

Evidence: [desktop checks](output/Cadence-click-feedback/desktop/drag-verification.json),
[pointer screenshot](output/Cadence-click-feedback/desktop/pointer-focus.png),
[keyboard screenshot](output/Cadence-click-feedback/desktop/keyboard-focus.png).

## Balanced transport refinement — 18 November 2026

- `scripts/Build.ps1 -OutputName Cadence-balanced` passed locked restore, 15 core tests,
  portable publish and 65 WPF checks. The fixtures assert title/artist-only metadata, the demo
  timestamps, equal skip sizing, center alignment, and plain secondary controls at 360 and
  300 logical pixels. Playback, seek, cover tint and reduced motion checks also passed.
- `Cadence.exe --verify-drag --output output/Cadence-balanced/desktop` passed 36 input
  checks, including compact control geometry, seeking, shuffle, marks, and menu navigation.
  Playback commands on this build were exercised in demo mode.
- The read-only live probe reconnected to Spotify, read artwork and timing, and passed
  tray hide and restore. Both global shortcut combinations were occupied during the probe.

Evidence: [comparison](design-qa.md), [WPF checks](output/Cadence-balanced/ui/ui-verification.json),
[desktop checks](output/Cadence-balanced/desktop/drag-verification.json),
[live read](output/Cadence-balanced/live/live-probe.json).

## Compact card and native overflow — 18 November 2026

- `scripts/Build.ps1 -OutputName Cadence-player` passed locked restore, **15 core tests**,
  portable publish and **59 WPF checks**. Tests cover the 360 × 202 card, 300-pixel minimum,
  transparent corners, palette changes, two wave layers, pause, seek and reduced motion.
- `Cadence.exe --verify-drag --output output/Cadence-player/desktop` passed **34 native input
  checks**. Real mouse and keyboard input exercised drag, resize, seek, demo play/pause,
  repeat choices, shuffle, local marking, wave and size toggles, and popover focus, dismissal
  and screen-edge placement. Clip and layout were checked at the current Windows display scale.
- `Cadence.exe --probe --verify-current-transport --output output/Cadence-player/live` read a
  live paused Spotify session. Spotify accepted a seek to its current position and an
  unchanged repeat setting. Spotify declined the redundant pause request. Live next,
  previous and play/pause transitions were covered in the demo only.
- Spotify reported shuffle and repeat but no speed control. The backend does not provide
  a Spotify track URL or a cast selector. The speaker goes to Windows Sound settings. No
  Windows device selection was performed. Both global shortcut candidates were occupied
  during the probe. Tray hide and restore passed.
- The previous settings journal was copied byte for byte. The launchers select the new
  local build, with no release tag. Multi-monitor transitions and extended performance
  remain unverified.

Evidence: [design review](design-qa.md), [WPF checks](output/Cadence-player/ui/ui-verification.json),
[desktop checks](output/Cadence-player/desktop/drag-verification.json),
[live Spotify probe](output/Cadence-player/live/live-probe.json).

## Cover-driven playback preview — 18 November 2026

- `scripts/Build.ps1 -OutputName Cadence-cover-preview` passed locked restore, 15 core tests,
  portable publish and 57 WPF checks. These include a warm cover replacing the original,
  the wave taking the new colour, disconnect fallback, and transparent corners at 360 × 226.
- `Cadence.exe --verify-drag --output output/Cadence-cover-preview/desktop` passed 21 real-mouse
  checks. These include Repeat all, Repeat one, Repeat off and both time display modes.
  The first build's exact 39-pixel control assertion was amended to allow subpixel rounding at
  the current display scale. The narrow layout screenshot and subsequent check passed.
- `Cadence.exe --probe --output output/Cadence-cover-preview/live` read the live artwork and
  playback state. Spotify advertised repeat and shuffle. Tray hide/restore passed. Both global
  shortcuts were occupied during the probe. Playback and repeat commands were exercised only
  in the demo.

Evidence: [original cover](output/Cadence-cover-preview/ui/03-mini.png),
[alternate cover](output/Cadence-cover-preview/ui/09-alternate-cover.png),
[WPF checks](output/Cadence-cover-preview/ui/ui-verification.json),
[mouse checks](output/Cadence-cover-preview/desktop/drag-verification.json),
[Spotify probe](output/Cadence-cover-preview/live/live-probe.json).

## Compact waveform preview — 18 November 2026

- `scripts/Build.ps1 -OutputName Cadence-wave` passed locked restore, all 15 core tests,
  self-contained Windows publish and 54 offscreen WPF checks. The screenshots confirm a
  360 × 206 Mini card and 300-pixel minimum width, with fully transparent corner pixels.
  The checks also cover wave movement during play, stable paused frames, and Reduce motion.
- `Cadence.exe --verify-drag --output output/Cadence-wave/desktop` passed 16 checks with
  real Windows mouse input, including three drag areas, rounded-corner resizing, track click
  and playhead drag, play/pause, shuffle, pin, gear, background changes and hide.
- `Cadence.exe --probe --output output/Cadence-wave/live` read a live Spotify desktop session,
  artwork and a valid timeline and confirmed shuffle is available. Tray hide and restore
  worked. Both shortcut candidates were unavailable during the probe. The probe did not send
  real Spotify playback actions or request online lyrics. Cross-monitor DPI behavior remains unverified.
- Copied the earlier settings journal byte for byte into the new build. The earlier executable
  and settings journal still exist. This is a local build of the existing development version 0.2.0.

Evidence: [Mini](output/Cadence-wave/ui/03-mini.png),
[core tests](output/Cadence-wave/core-tests.json), [WPF checks](output/Cadence-wave/ui/ui-verification.json),
[mouse checks](output/Cadence-wave/desktop/drag-verification.json), [Spotify probe](output/Cadence-wave/live/live-probe.json).

## 15 November 0.2.0 results

- `dotnet restore Cadence.slnx --locked-mode`: passed with isolated SDK `10.0.404`.
- `dotnet run --project tests/Cadence.Tests -c Release --no-restore -- --report <new-json>`:
  **15 passed, 0 failed**, including background preference validation and writing a new settings
  snapshot after a partial final row without removing prior data.
- `dotnet publish src/Cadence.Windows -c Release --no-restore -o output/Cadence-0.2.0`: succeeded.
- `Cadence.exe --verify-ui --output output/glass-release-ui`: **46 checks passed**. Includes Mini,
  narrow Mini, Artwork, Lyrics, plain lyrics, missing artwork, Glass/Album blur, settings switches,
  no routine footer, and separation of drag areas from controls. Screenshots visually reviewed.
- `Cadence.exe --verify-drag --output output/glass-release-desktop`: **7 checks passed** with actual
  desktop mouse input: drag Mini from its cover, title and empty glass; open settings; choose Glass;
  choose Album blur; close settings. Cursor position was restored. Windows accepted native acrylic.
  The settings window was captured from the desktop and checked to remain entirely on screen.
- `Cadence.exe --probe --output output/glass-release-live`: passed against live Spotify with artwork,
  artist, album and valid timeline. Tray hide/restore, stopped hidden timer, and shortcut handler passed.
  Ctrl+Alt+M was occupied; Ctrl+Alt+Shift+M registered. No live playback or online lyrics commands
  were sent by these verification modes. Live playback controls remain untested.
- The first styled Popup failed real pointer clicks and was replaced with an owned settings window.
  A later desktop screenshot caught its lower edge beyond the display; it now clamps native pixel
  bounds to the monitor work area after layout. The final desktop screenshot includes every action.
- One settings test exposed a partial-row append bug, fixed by preserving the partial row and starting
  the next JSON snapshot on a new line. A later test needed its expected client version updated to 0.2.0.

Evidence: [core](output/glass-release-core/core-tests.json),
[UI](output/glass-release-ui/ui-verification.json),
[desktop interactions](output/glass-release-desktop/drag-verification.json),
[live integration](output/glass-release-live/live-probe.json), and
[package hashes](output/glass-release-package.json).

Visuals: [Mini with album blur](output/glass-release-ui/03-mini.png),
[plain glass](output/glass-release-ui/06-mini-glass.png),
[narrow Mini](output/glass-release-ui/07-mini-narrow.png),
[settings on the desktop](output/glass-release-desktop/desktop-settings.png).

The album background reuses the decoded cover supplied by the Windows Spotify media session;
it does not fetch Spotify Canvas videos or unrelated wallpapers. Glass remains when artwork is
missing or explicitly selected. No extra artwork endpoint or account was added. Mini is the new
default for fresh settings; existing preferences are preserved during this local update.

## Previous 0.1.0 evidence

Previous selected build: `output/Cadence-0.1.0-candidate/`.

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

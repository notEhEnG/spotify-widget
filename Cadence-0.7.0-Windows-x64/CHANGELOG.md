# Changelog

## 0.8.0 (2026-12-27)

### Library and playback

- Press **P** in fullscreen to pin Spotify playlist, album and track links, revisit songs from this session and browse locally marked tracks.
- Optional Spotify Connect adds playlists, Liked Songs, Up Next, search and device transfer. Windows media controls remain the default. Syncing marks to Spotify requires a separate opt-in and a matching active song.
- Browser sign-in uses PKCE and a loopback callback. Windows DPAPI protects tokens for the current user. Offline demos and UI checks use sample library data.

### Fullscreen and floating player

- Added lyric size and scene dimming, adaptive contrast, a source indicator, per-track timing controls, retry and local import in fullscreen.
- Added pinnable controls, shortcut help, display switching, track and action notices, and cancel buttons for active sleep and A–B tools.
- Added fullscreen buttons on the widget and top dock, an **Exit Ghost** control while holding Alt, independent Ghost and card opacity controls, and a shortcut to the lyrics folder.
- Windows startup is off by default and applies only to the selected copy of Cadence. Existing 0.7.x preference journals remain readable.

---

## 0.7.1 (2026-12-25)

### 4-Stage Automatic Lyrics Engine (Zero Login / Zero Cookies)
- **Auto-Load Local `.lrc` / `.txt` Library (`app/data/lyrics/`):** Added `LocalLyricLibrary` to automatically load `Artist - Title.lrc`, `Title - Artist.lrc`, or `Title.lrc` (or `.txt`, preferring `.lrc`, up to 1 MB) placed in `app/data/lyrics/` beside `Cadence.exe`. Auto-loads immediately on track change — even with **Online lyrics** turned off — takes priority over online providers and cache, and handles Windows-sanitized filenames and dash variants (`-`, `–`, `—`).
- **Smart Multi-Pass LRCLIB Matching:** Upgraded `LyricMatch` and `LyricsClient` to try strict `/api/get` (±2s rounded) first, then structured `/api/search` and broad `/api/search?q=` with safe Spotify tag cleaning (`- Remastered`, `(20xx Remaster)`, `(feat. ...)`, `(with ...)`, `- Radio Edit`, `- Single Version`, `- Album Version`, `- Original Mix`, `(Clean)`, `(Explicit)`, `(Mono)`, `(Stereo)`, `- From "..."`), multi-artist matching (`,`, `&`, `;`, `/`, `feat.`, `with`, `x`, `×`, `、`, `，`, and primary artist), and tiered ±5s duration fallback while preferring strict and synced matches.
- **Version-Variant Safety Guard:** Preserves strict protection against conflating meaningful recording variants (`Live`, `Acoustic`, `Remix`, `Instrumental`, `Karaoke`, `Sped Up`, `Slowed`, `Demo`, `Piano`, `Unplugged`, `Orchestral`, `Extended`, `Mashup`, `Cover`).
- **NetEase Cloud Music Synced Fallback:** When LRCLIB does not have synced lyrics, automatically falls back to NetEase Cloud Music (`music.163.com`) for synced `.lrc` lyrics (expanding international + CJK/Mandarin/Hokkien/Cantonese/J-Pop/K-Pop coverage) with full metadata/duration validation, 1 MB response caps, and zero login/cookies.
- **Lyrics.ovh Unsynced Fallback:** When neither LRCLIB nor NetEase yields synced or plain lyrics, falls back to `api.lyrics.ovh` (6-second timeout, 1 MB cap, zero login/cookies) for plain-text lyrics.
- Updated HTTP User-Agent to `Cadence/0.7.1 (Windows Spotify companion; https://github.com/notEhEnG/spotify-widget)`.

### Documentation
- Updated README, Installation & Upgrading (`app\data\lyrics\` preservation), Immersive & Lyrics (full 4-stage pipeline), and Troubleshooting (dedicated **Exiting Ghost Mode** guide and multi-provider/local-library lyrics troubleshooting) for `v0.7.1`.

---

## 0.7.0 (2026-12-24)

### Immersive Fullscreen & Audio-Reactive Visuals
- Added **Immersive fullscreen lyrics** (`F11`, **More options → Immersive lyrics**, or the **Immersive** button in Lyrics view) covering the active monitor with auto-hiding chrome and cursor (2.6s idle, 8s with Gallery open) and a live top-right exit target.
- Added **6 interactive scenes**: **Eclipse**, **Vinyl** (spinning album label and tracking tonearm), **Afterglow**, **Midnight**, **Opal**, and **Tide**.
- Added **4 lyric ink modes** (`C`): **Prism** (five-stop reactive gradient), **Album**, **Sweep**, and **White**, plus **3 reading layouts** (`L`): **Flow**, **Focus**, and **Scene**, accessible from the **`G`** scene gallery.
- Added local **WASAPI playback loopback** FFT spectrum analysis (`Audio-reactive wave`, no microphone) driving dual-layer waveform motion, bass-reactive light swells, and treble Prism shifts, with full **Reduce motion** support.
- Added **Phrase Looping** (`R` / **Loop line**, 2-second minimum grouped phrase, 6-second cap on the final line) and interactive **light bursts** (`B` or click empty space).

### Offline English Subtitles
- Added optional local **Offline English subtitles** (`T` or Gallery toggle) powered by Meta AI's **NLLB-200 distilled 600M** (CTranslate2 `int8`, **CC BY-NC 4.0**) inside an embedded Python 3.14.3 runtime over private anonymous pipes (`english.py`).
- Added automatic language detection across 80+ languages, visible-first batch translation, chorus deduplication, automatic cancellation on track change/exit, and support for hand-reviewed subtitle overrides in `data/translations/<fingerprint>.en.txt`.
- Added `Preview-Immersive.cmd`, `Preview-English.cmd`, and `scripts/Setup-English.ps1` (with SHA-256 model verification, Python Authenticode verification, and `-VerifyOnly` mode).

### Floating Views, Audio Controls & Lyrics Reliability
- Added **Lyric Strip** floating pill view (`Ctrl+Shift+L`), click-through **Ghost Mode** (`Ctrl+Alt+G`, hold `Alt` to interact), right-edge track-change **Edge Peek**, inline **volume & Windows audio output device switcher** popover, click-to-seek synced lyrics, per-track saved lyric timing offsets (`TrackOffsets`), and optional local disk lyric caching (`data/lyrics-cache`).
- Fixed **LRCLIB** lyrics matching: added rounded ±2-second duration tolerance consistent with LRCLIB `/api/get`, typography/abbreviation normalization (smart quotes, dashes, periods such as `Mr.` vs `Mr`), and automatic **`/api/search` fallback** ranking synced over plain over instrumental by closest duration and album match.
- Switched release publishing to **self-contained Windows x64** (`SelfContained=true`, `win-x64`) so no separate `.NET 10` Desktop Runtime installation is required.

---

## Earlier Development History

### 0.6.5 development build (2026-12-06)

- Match the play/pause finish to Previous and Next in the dock and floating card, with a slightly larger play/pause button.


### 0.6.4 development build (2026-12-06)

- Use a solid black play/pause control with a white icon and a thin neutral rim in both layouts. Keep the existing waveform color behavior.


### 0.6.3 development build (2026-12-06)

- Give the play/pause button a brighter glass highlight, a fine inner rim, and an album-tinted reflection.
- Add distinct hover and press feedback to the shared dock and floating play button style.


### 0.6.2 development build (2026-12-06)

- Reduce the Mini player to 178 units high, and Compact Mini to 156.
- Rebalance the top dock with a smaller footprint, elapsed time, and a low-profile waveform that follows the selected palette.
- Expand album details and playback tools without unpinning the top dock. Use Float player or drag out to undock.
- Apply a translucent black play/pause button with a pale icon in both layouts.


### 0.6.1 development build (2026-12-06)

- Recheck the last pointer position on release so fast drops still snap.
- Increase the top-center drop zone and tuck the player if it extends beyond the right edge.
- Keep undocked drops inside the target monitor's work area.
- Include the build version in the window title and show a clear error if a package launcher cannot find its executable.


### 0.6.0 development build (2026-12-06)

- Tuck the floating player into an expandable or draggable tab at the right edge.
- Snap to a compact, centered player at the top of the monitor.
- Restore the previous floating view and size after expanding or dragging out.
- Suspend unnecessary waveform and progress updates while docked.


### 0.5.0 development build (2026-12-06)

- Show sharp album artwork with a dark readability overlay. Switch the background to Plain to hide it.
- Add Sunset, Aurora and Prism waveform gradients alongside the default Album color. Choose with swatches from More options or Settings.
- Save waveform color independently of visibility and intensity.


### 0.4.0 development build (2026-12-06)

- Added a 15-, 30-, or 60-minute sleep timer with an on-card countdown and pause from the tray.
- Added track-scoped A–B loops, with start and end markers and a highlighted range below the seek line.
- Added a dedicated header menu for playback tools and visible Playing, Paused, and Waiting states.
- Matched the primary play button to the album palette and animated the play/pause icon when playback changes.


### 0.3.0 development build (2026-12-06)

- Show the target time and available synchronized lyric while hovering or scrubbing.
- Support one-second keyboard seeks with Shift + Left/Right.
- Animate incoming track titles and view content. Respect Reduce motion.
- Switch between two offline demo tracks using the transport controls.

- Move the widget in one native update per pointer position and hold the waveform steady during drags.

- Switch directly between Mini, Artwork and Lyrics from the top of More options.

- Style the tray menu with dark rows, icons, and a marker for the current view.
- Add Restart Cadence and make the launchers request a graceful replacement of an existing instance.

- Give Artwork and Lyrics Mini's centered track line, timeline-first layout and smaller transport controls.
- Show the cover-coloured waveform in every view. Reduce motion keeps a steady wave shape as progress advances.

- Close More options with a second click on its trigger. Place the menu clear of the player when space permits.
- Add icons to More options and Settings. Drag the Settings header and preview appearance changes while it stays open.
- Use dark, rounded tooltips and a consistent menu hover highlight.

- Give toolbar buttons a brief tint while pressed and show the focus outline only during keyboard navigation.

- Center the Mini transport around Play, with matching Previous and Next buttons and lighter
  shuffle, mark and overflow actions. Keep only the title and artist in the centered track line.
- Use a quieter blue surface, equal header icon spacing and a blue status dot. Keep the live
  wave colour tied to the cover. The demo shows Sign · Aimer at 0:48 of 3:38.

- Restyle Mini as a 360 × 202 dark artwork card with centered track information, two overlapping
  album-coloured wave layers and a 178-high compact setting.
- Add a three-dot popover for repeat, shuffle, restart, appearance, pinning, copy, settings
  and hide. Show speed controls when the current Windows media session supports them.
- Add a local track mark and a shortcut to Windows sound output settings. Persist the mark,
  size, waveform intensity and start-hidden preference in the settings journal.

- Give Mini stronger cover and title hierarchy, a dark layered surface and a centered
  play button. Use a cover-derived accent for the wave, playhead, status dot and play ring.
- Add repeat off/all/one where the active session supports it. Click the right time label
  to switch between duration and remaining time. The selection survives a restart.

- Shrink Mini to 360 × 206 with transparent rounded corners, a text-only header, and a clearer
  album background. Keep pin, settings, hide, transport controls and inset mouse resizing.
- Put the cyan seek track above circular transport controls and animate a smooth wave along played progress.
  The wave pauses with playback and respects Reduce motion.
- Show a selected shuffle control when Windows reports that the current media session supports it.
- Remember Mini's width separately from Artwork and Lyrics. Keep existing preferences and
  expanded-view width when transitioning to the compact build.

### 0.2.0 development preview — 15 November 2026

- Glass appearance based on the owner's reference, native Windows acrylic where available, mint
  controls, pin/gear icons and no routine playback/shortcut footer.
- Album blur reuses the current Windows Spotify artwork, with a selectable Glass background and
  automatic fallback when artwork is missing.
- Matching settings panel with view/background selectors, switches, lyrics actions and shortcut.
- Drag Mini from artwork, text, header or empty glass; controls and seeking remain interactive.
- Mini default and responsive narrow layout; display-bound settings placement and real mouse checks.
- Preserve new preferences after an interrupted settings-journal write without removing old data.

### 0.1.0 initial development preview

- Initial local preview: native floating Spotify widget with Mini, Artwork and Lyrics views.
- Local Windows media integration, album artwork, interpolation, playback controls and seeking.
- Hide/restore, tray menu, shortcut fallback, always-on-top and append-only preference storage.
- Optional LRCLIB lyrics, local LRC/text import, timing adjustment and unavailable/offline states.
- Behavioural tests, offscreen UI checks and read-only live integration probe.

Development package version: `0.2.0`. No tag, public release or deployment has been made.

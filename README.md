# Cadence

**A floating Spotify player and fullscreen lyrics for Windows 10 and 11.** Cadence follows the active Windows media session without a separate login. Pin Spotify links, browse songs heard this session or add [Spotify Connect](docs/SPOTIFY-CONNECT.md) for playlists, Liked Songs and queue controls.

<p align="center">
  <img src="docs/assets/eclipse.png" alt="Cadence Immersive Fullscreen — Eclipse scene with Prism synced lyrics" width="880" />
</p>

<p align="center">
  <a href="https://github.com/notEhEnG/spotify-widget/releases/latest"><strong>Download Latest Release (v0.8.0)</strong></a>
  &nbsp;·&nbsp;
  <a href="docs/INSTALLATION.md">Installation</a>
  &nbsp;·&nbsp;
  <a href="docs/IMMERSIVE-AND-LYRICS.md">Immersive &amp; Lyrics</a>
  &nbsp;·&nbsp;
  <a href="docs/SPOTIFY-CONNECT.md">Spotify Connect</a>
  &nbsp;·&nbsp;
  <a href="docs/BUILDING.md">Build from Source</a>
  &nbsp;·&nbsp;
  <a href="docs/TROUBLESHOOTING.md">Troubleshooting</a>
</p>

---

## Screenshot Showcase

All screenshots below are rendered from Cadence's built-in offline demo fixtures (no personal Spotify data or commercial lyrics).

| Floating Mini Card | Inline Synchronized Lyrics |
| :---: | :---: |
| <img src="docs/assets/mini.png" alt="Cadence Mini view" width="360" /> | <img src="docs/assets/lyrics.png" alt="Cadence Lyrics view" width="420" /> |

| Top-Center Dock | Immersive Vinyl Scene (`Album` Ink) |
| :---: | :---: |
| <img src="docs/assets/top-dock.png" alt="Cadence Top-Center Dock" width="360" /> | <img src="docs/assets/vinyl.png" alt="Cadence Immersive Vinyl scene" width="480" /> |

| Library drawer | Up Next |
| :---: | :---: |
| <img src="docs/assets/library.png" alt="Offline playlist browser in the immersive library" width="440" /> | <img src="docs/assets/queue.png" alt="Sample current song and playback queue" width="440" /> |

| Keyboard shortcuts | Ghost Mode |
| :---: | :---: |
| <img src="docs/assets/shortcuts.png" alt="Fullscreen shortcut reference" width="440" /> | <img src="docs/assets/ghost.png" alt="Ghost Mode controls on the floating card" width="360" /> |

### Offline Bilingual Subtitles (`Midnight` Scene)

<p align="center">
  <img src="docs/assets/midnight-bilingual.png" alt="Cadence Midnight scene with offline English subtitles" width="380" />
</p>

---

## Try the library

Open **Preview-Immersive.cmd**, then press **P**. The preview uses sample playlists, tracks and devices. In the regular app, choose **This PC → Pinned → + Pin link** to keep a playlist, album or song handy. **Recent** is session history. **Marked** keeps songs on this PC.

For live playlists, Liked Songs, queue and device transfer, follow the [four-step Spotify Connect guide](docs/SPOTIFY-CONNECT.md). Syncing marks to Spotify has its own switch.

## Key Features

- **Fullscreen controls** — Press **F11** to enter, **?** to see the shortcuts and **H** to keep controls visible. Use **G** for text size and scene dimming, **[** and **]** for lyric timing, or **Shift+M** to move to another monitor.
- **Floating controls** — Hold **Alt** and select **Exit Ghost** to restore pointer interaction. Set Ghost opacity and card background opacity separately in Settings. Windows startup is optional.

- **Flexible Floating Views** — Switch seamlessly between **Mini** (`360 × 178`, plus **Compact Mini** at `156` height), **Artwork**, **Lyrics**, and a sleek **Lyric Strip** pill (`Ctrl+Shift+L`). Toggle click-through **Ghost Mode** (`Ctrl+Alt+G`; hold `Alt` to temporarily interact).
- **Smart Edge Docking** — Drag to the **top center** of any monitor to snap into a slim docked bar with expandable details, or drag to the **right edge** to tuck behind a minimal arrow tab with automatic track-change **Edge Peek**.
- **Immersive Fullscreen Lyrics (`F11`)** — Six reactive scenes (**Eclipse**, **Vinyl**, **Afterglow**, **Midnight**, **Opal**, **Tide**), four lyric ink styles (**Prism**, **Album**, **Sweep**, **White**), and three reading layouts (**Flow**, **Focus**, **Scene**).
- **Audio-Reactive Visuals** — Local WASAPI loopback spectrum analysis drives dual-layer waveform motion, bass-reactive light swells, and treble highlights without using a microphone. Respects **Reduce motion**.
- **4-Stage Synchronized Lyrics & Phrase Looping** — Zero Spotify login or cookie scraping:
  1. **Auto-Load Local Library (`app/data/lyrics/`):** Drop `Artist - Title.lrc`, `Title - Artist.lrc`, or `Title.lrc` (or `.txt`) beside `Cadence.exe` for instant offline loading that takes priority over online providers.
  2. **Smart Multi-Pass [LRCLIB](https://lrclib.net/docs) Matching:** Strict `/api/get` (±2s rounded) followed by `/api/search` and broad `/api/search?q=` with safe Spotify tag cleaning (`- Remastered`, `(feat. ...)`, `(with ...)`, `- Radio Edit`, `- Single Version`), multi-artist matching, tiered ±5s duration fallback, and a variant safety guard (`Live`, `Acoustic`, `Remix`, `Karaoke`, `Sped Up`/`Slowed` are checked separately).
  3. **NetEase Cloud Music Fallback:** Automatic synced `.lrc` fallback with strong international, CJK (Mandarin, Hokkien, Cantonese), J-Pop, and K-Pop coverage.
  4. **Lyrics.ovh Fallback:** Unsynced plain-text lyrics fallback when no synced match is available.
  Also supports manual `.lrc`/`.txt` import, per-track timing offsets (±10s in 0.5s steps), click-to-seek synced lines, and fullscreen phrase looping (**`R`**).
- **Optional Offline English Subtitles** — Translate non-English lyrics locally on your CPU using Meta AI's NLLB-200 distilled 600M (CTranslate2 int8) over private anonymous pipes — zero cloud translation calls. Supports reviewed overrides in `data/translations/<fingerprint>.en.txt`.
- **Playback & Audio Tools** — Built-in **Sleep Timer** (15 / 30 / 60 min), track-scoped **A–B Loop**, inline volume slider and Windows audio output device switcher, local track marks, plus shuffle, repeat, and playback rate controls whenever exposed by Windows media sessions.

---

## Quick Start

Cadence `0.8.0` is shipped as a **self-contained portable Windows x64 archive** — **no `.NET` runtime installation is required**.

1. Go to [**Releases → Latest**](https://github.com/notEhEnG/spotify-widget/releases/latest) and download **`Cadence-0.8.0-Windows-x64.zip`**.
2. Extract the ZIP to a writable folder (for example, `C:\Apps\Cadence-0.8.0-Windows-x64`).
3. Open Spotify desktop and double-click **`Start-Cadence.cmd`**.
   - Want to explore without Spotify? Try **`Preview-Cadence.cmd`**, **`Preview-Immersive.cmd`**, or **`Preview-English.cmd`**.
4. *(Optional)* Enable **Offline English Subtitles** by either:
   - Downloading **`Cadence-0.8.0-Offline-Translator-Windows-x64.zip`** from the same release and extracting its `Translator\` folder directly beside `app\`, **or**
   - Running **`Install-Offline-Translator.cmd`** inside your extracted folder.
5. *(Recommended)* Verify download integrity against **`SHA256SUMS.txt`** (and inspect **`release-manifest.json`**) from the release page.

For full setup, Windows SmartScreen guidance, upgrading with existing settings, and clean removal, see [**docs/INSTALLATION.md**](docs/INSTALLATION.md).

---

## Privacy & Architecture

Cadence is built on native Windows APIs (`WPF` + `.NET 10`) with a local-first privacy model:

| Area | Behavior |
| --- | --- |
| **Windows playback** | Uses Windows System Media Transport Controls (SMTC). No developer app or separate login is needed. |
| **Optional Spotify Connect** | Uses the official Web API with your Client ID and browser authorization (PKCE). Windows DPAPI protects tokens in `data/spotify-auth.bin`. Cadence never reads Spotify cookies or asks for a Client Secret. |
| **Windows startup** | Enabling startup adds a per-user Run entry for this copy of Cadence. Turn it off before moving or removing that copy. |
| **Lyrics Pipeline** | **Local first, online opt-in.** Always checks `data/lyrics/` locally first (even with Online lyrics off). When **Online lyrics** is explicitly enabled, queries a 4-stage pipeline — **Local `data/lyrics/` → LRCLIB (`lrclib.net`, smart multi-pass) → NetEase Cloud Music (`music.163.com`, synced fallback) → Lyrics.ovh (`api.lyrics.ovh`, unsynced fallback)** — sending only track metadata (title, artist, album, duration) with zero login/cookies, strict metadata/duration validation, 1 MB response caps, and `429` backoff. Cached locally in `data/lyrics-cache/` when disk caching is enabled. |
| **Audio Reactivity** | Uses local Windows WASAPI playback loopback (`AUDCLNT_STREAMFLAGS_LOOPBACK`) for in-memory FFT analysis only. Never opens a microphone or records audio. |
| **Offline Translation** | Runs a local embedded Python 3.14.3 + CTranslate2 worker communicating exclusively over anonymous `stdin`/`stdout` pipes. Lyrics are never sent to a remote translation API or written to command-line arguments or logs. |
| **Local storage** | Files beside `Cadence.exe` include `data/settings.jsonl`, `data/pinned-playlists.json`, `data/lyrics/`, `data/lyrics-cache/`, `data/translations/` and optional diagnostics in `data/errors.log`. Keep this folder private. |

---

## Documentation

- [**Installation & Upgrading**](docs/INSTALLATION.md) — System requirements, portable ZIP setup, SmartScreen note, both Offline Translator install methods, upgrading without losing settings, and uninstalling.
- [**Immersive Mode, Lyrics & Shortcuts**](docs/IMMERSIVE-AND-LYRICS.md) — 4-stage automatic lyrics pipeline (`data/lyrics/` → LRCLIB → NetEase → Lyrics.ovh), local `.lrc`/`.txt` library & import, timing offsets, fullscreen scenes/inks/layouts, complete keyboard shortcut reference, and reviewed translation file format.
- [**Building & Verifying from Source**](docs/BUILDING.md) — `.NET 10.0.404` SDK setup, locked restore, core tests, self-contained publish, `Build.ps1` / `Package-Release.ps1`, and CLI verification flags.
- [**Troubleshooting**](docs/TROUBLESHOOTING.md) — SmartScreen, Spotify desktop vs. browser sessions, multi-provider lyrics & local `data/lyrics/` overrides, exiting Ghost Mode, global hotkey fallback, acrylic/DPI, offline translator verification, and error logs.
- [**Changelog**](https://github.com/notEhEnG/spotify-widget/blob/main/Cadence-0.7.0-Windows-x64/CHANGELOG.md) and [**release history**](https://github.com/notEhEnG/spotify-widget/blob/main/Cadence-0.7.0-Windows-x64/RELEASES.md) — Also available beside this README in the portable ZIP.
- [**Contributing**](https://github.com/notEhEnG/spotify-widget/blob/main/CONTRIBUTING.md) — Branching, verification expectations, and privacy rules for contributors.

---

## License & Attribution

- **Cadence** is an independent desktop companion for Windows and is **not affiliated with, endorsed by, or sponsored by Spotify AB**.
- **Offline English Translator Model:** Powered by Meta AI's [NLLB-200 distilled 600M](https://huggingface.co/facebook/nllb-200-distilled-600M), quantized to CTranslate2 `int8` by [myDubber](https://huggingface.co/mydubber-org/nllb-200-distilled-600M-ct2-int8). This model is distributed under the **Creative Commons Attribution-NonCommercial 4.0 International ([CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/))** license and is strictly for noncommercial use. The full model card and license are included inside `Translator/model/`.
- **Optional Online Lyrics:** Provided by [LRCLIB](https://lrclib.net/docs) (primary), with automatic fallbacks to NetEase Cloud Music (synced `.lrc`) and [Lyrics.ovh](https://lyrics.ovh/) (unsynced plain text) when **Online lyrics** is explicitly enabled by the user.

# Cadence

**A native Windows 10/11 desktop companion for Spotify** — floating mini player, edge docking, synchronized lyrics, audio-reactive fullscreen visuals, and optional offline English subtitles, with zero Spotify login or API keys required.

<p align="center">
  <img src="docs/assets/eclipse.png" alt="Cadence Immersive Fullscreen — Eclipse scene with Prism synced lyrics" width="880" />
</p>

<p align="center">
  <a href="https://github.com/notEhEnG/spotify-widget/releases/latest"><strong>Download Latest Release (v0.7.0)</strong></a>
  &nbsp;·&nbsp;
  <a href="docs/INSTALLATION.md">Installation</a>
  &nbsp;·&nbsp;
  <a href="docs/IMMERSIVE-AND-LYRICS.md">Immersive &amp; Lyrics</a>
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

### Offline Bilingual Subtitles (`Midnight` Scene)

<p align="center">
  <img src="docs/assets/midnight-bilingual.png" alt="Cadence Midnight scene with offline English subtitles" width="380" />
</p>

---

## Key Features

- **Flexible Floating Views** — Switch seamlessly between **Mini** (`360 × 178`, plus **Compact Mini** at `156` height), **Artwork**, **Lyrics**, and a sleek **Lyric Strip** pill (`Ctrl+Shift+L`). Toggle click-through **Ghost Mode** (`Ctrl+Alt+G`; hold `Alt` to temporarily interact).
- **Smart Edge Docking** — Drag to the **top center** of any monitor to snap into a slim docked bar with expandable details, or drag to the **right edge** to tuck behind a minimal arrow tab with automatic track-change **Edge Peek**.
- **Immersive Fullscreen Lyrics (`F11`)** — Six reactive scenes (**Eclipse**, **Vinyl**, **Afterglow**, **Midnight**, **Opal**, **Tide**), four lyric ink styles (**Prism**, **Album**, **Sweep**, **White**), and three reading layouts (**Flow**, **Focus**, **Scene**).
- **Audio-Reactive Visuals** — Local WASAPI loopback spectrum analysis drives dual-layer waveform motion, bass-reactive light swells, and treble highlights without using a microphone. Respects **Reduce motion**.
- **Synchronized Lyrics & Phrase Looping** — Opt-in [LRCLIB](https://lrclib.net/docs) integration with rounded ±2s duration matching, punctuation/abbreviation normalization, and automatic `/api/search` fallback. Import local `.lrc`/`.txt` files, save per-track timing offsets (±10s in 0.5s steps), click any synced line to seek, or press **`R`** in fullscreen to loop the current lyric phrase.
- **Optional Offline English Subtitles** — Translate non-English lyrics locally on your CPU using Meta AI's NLLB-200 distilled 600M (CTranslate2 int8) over private anonymous pipes — zero cloud translation calls. Supports reviewed overrides in `data/translations/<fingerprint>.en.txt`.
- **Playback & Audio Tools** — Built-in **Sleep Timer** (15 / 30 / 60 min), track-scoped **A–B Loop**, inline volume slider and Windows audio output device switcher, local track marks, plus shuffle, repeat, and playback rate controls whenever exposed by Windows media sessions.

---

## Quick Start

Cadence `0.7.0` is shipped as a **self-contained portable Windows x64 archive** — **no `.NET` runtime installation is required**.

1. Go to [**Releases → Latest**](https://github.com/notEhEnG/spotify-widget/releases/latest) and download **`Cadence-0.7.0-Windows-x64.zip`**.
2. Extract the ZIP to a writable folder (for example, `C:\Apps\Cadence-0.7.0-Windows-x64`).
3. Open Spotify desktop and double-click **`Start-Cadence.cmd`**.
   - Want to explore without Spotify? Try **`Preview-Cadence.cmd`**, **`Preview-Immersive.cmd`**, or **`Preview-English.cmd`**.
4. *(Optional)* Enable **Offline English Subtitles** by either:
   - Downloading **`Cadence-0.7.0-Offline-Translator-Windows-x64.zip`** from the same release and extracting its `Translator\` folder directly beside `app\`, **or**
   - Running **`Install-Offline-Translator.cmd`** inside your extracted folder.
5. *(Recommended)* Verify download integrity against **`SHA256SUMS.txt`** from the release page.

For full setup, Windows SmartScreen guidance, upgrading with existing settings, and clean removal, see [**docs/INSTALLATION.md**](docs/INSTALLATION.md).

---

## Privacy & Architecture

Cadence is built on native Windows APIs (`WPF` + `.NET 10`) with a local-first privacy model:

| Area | Behavior |
| --- | --- |
| **Spotify Integration** | Reads the active Windows System Media Transport Controls (`SMTC`) session. No Spotify developer app, OAuth login, API keys, cookies, or private Spotify endpoints are used. |
| **Online Lyrics** | **Off by default.** When explicitly enabled, sends only track title, artist, album, and rounded duration to `lrclib.net` with a polite User-Agent and `429` backoff. Cached locally in `data/lyrics-cache` when disk caching is enabled. |
| **Audio Reactivity** | Uses local Windows WASAPI playback loopback (`AUDCLNT_STREAMFLAGS_LOOPBACK`) for in-memory FFT analysis only. Never opens a microphone or records audio. |
| **Offline Translation** | Runs a local embedded Python 3.14.3 + CTranslate2 worker communicating exclusively over anonymous `stdin`/`stdout` pipes. Lyrics are never sent to a remote translation API or written to command-line arguments or logs. |
| **Local Storage** | Portable files live beside `Cadence.exe` in `data/`: append-only preferences in `data/settings.jsonl`, optional lyric cache in `data/lyrics-cache/`, optional reviewed subtitles in `data/translations/`, and exception-only diagnostics in `data/errors.log` (no song metadata). |

---

## Documentation

- [**Installation & Upgrading**](docs/INSTALLATION.md) — System requirements, portable ZIP setup, SmartScreen note, both Offline Translator install methods, upgrading without losing settings, and uninstalling.
- [**Immersive Mode, Lyrics & Shortcuts**](docs/IMMERSIVE-AND-LYRICS.md) — Opt-in LRCLIB matching, local `.lrc`/`.txt` import, timing offsets, fullscreen scenes/inks/layouts, complete keyboard shortcut reference, and reviewed translation file format.
- [**Building & Verifying from Source**](docs/BUILDING.md) — `.NET 10.0.404` SDK setup, locked restore, core tests, self-contained publish, `Build.ps1` / `Package-Release.ps1`, and CLI verification flags.
- [**Troubleshooting**](docs/TROUBLESHOOTING.md) — SmartScreen, Spotify desktop vs. browser sessions, lyrics sync/matching, global hotkey fallback, acrylic/DPI, offline translator verification, and error logs.
- [**Changelog**](Cadence-0.7.0-Windows-x64/CHANGELOG.md) & [**Release Notes**](Cadence-0.7.0-Windows-x64/RELEASES.md) — Version history and build verification records.
- [**Contributing**](CONTRIBUTING.md) — Branching, verification expectations, and privacy rules for contributors.

---

## License & Attribution

- **Cadence** is an independent desktop companion for Windows and is **not affiliated with, endorsed by, or sponsored by Spotify AB**.
- **Offline English Translator Model:** Powered by Meta AI's [NLLB-200 distilled 600M](https://huggingface.co/facebook/nllb-200-distilled-600M), quantized to CTranslate2 `int8` by [myDubber](https://huggingface.co/mydubber-org/nllb-200-distilled-600M-ct2-int8). This model is distributed under the **Creative Commons Attribution-NonCommercial 4.0 International ([CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/))** license and is strictly for noncommercial use. The full model card and license are included inside `Translator/model/`.
- **Optional Online Lyrics:** Provided by [LRCLIB](https://lrclib.net/docs) when explicitly opted in by the user.

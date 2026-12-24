# Immersive Mode, Synchronized Lyrics & Offline Subtitles

Cadence combines opt-in synchronized lyrics, local `.lrc` support, per-track timing offsets, an audio-reactive fullscreen visualizer, and optional local offline English subtitles.

---

## 1. Online Lyrics (Opt-In LRCLIB)

Online lyrics are **off by default**. Cadence never contacts any lyrics server until you explicitly turn on **Settings → Online lyrics**.

When enabled:
- Cadence sends only the active track's **title**, **artist**, **album**, and **rounded duration** to [LRCLIB](https://lrclib.net/docs) over HTTPS using the User-Agent `Cadence/0.7.0 (Windows Spotify companion; https://github.com/notEhEnG/spotify-widget)`.
- No Spotify credentials, cookies, user IDs, or listening history are ever transmitted.
- Switching tracks immediately cancels any in-flight lyrics request.
- Provider `404` responses are handled cleanly as unavailable; `429 Too Many Requests` responses honor `Retry-After` (minimum 1-minute cooldown) without spamming retries; responses larger than 1 MB are rejected.

### How Matching & `/api/search` Fallback Work (0.7.0)

1. **Primary lookup (`/api/get`):** Queries LRCLIB with title, artist, album (when present), and rounded duration in seconds.
2. **Strict validation with smart tolerance:**
   - **Duration:** Accepts responses within **±2 seconds** using both raw difference and rounded-second difference (`Math.Abs(Math.Round(requested) - Math.Round(duration)) <= 2`), matching LRCLIB's integer-second storage.
   - **Typography & abbreviation normalization:** Case-insensitive comparison that normalizes smart quotes (`’`/`‘`/`“`/`”`), en/em dashes (`–`/`—`), excess whitespace, and abbreviation periods (so `Mr. Know It All` matches `Mr Know It All`).
   - Still rejects mismatched live/remix cuts, different artists, or out-of-range durations so wrong lyrics never appear.
3. **Automatic `/api/search` fallback:** If `/api/get` misses (e.g., due to deluxe/single album naming differences) or returns a mismatched/empty entry, Cadence automatically falls back to `/api/search` using title + artist, filters candidates through the same strict matcher, and picks the best match in priority order:
   1. **Synced lyrics** over plain lyrics over instrumental
   2. **Closest duration** to the active recording
   3. **Matching album name** as tie-breaker
4. **Local caching:** Valid results are cached in memory for 10 minutes (up to 32 tracks) and, when **Persist lyric cache** is on (enabled by default once Online lyrics is turned on), stored locally in `data/lyrics-cache/` for instant offline repeat playback.

---

## 2. Local `.lrc` / `.txt` Import & Timing Offsets

### Importing Local Lyrics
Open **Settings → Open lyrics file** and choose any `.lrc` or `.txt` file:
- Applies to the **current track** only.
- Supports standard `[mm:ss]`, `[mm:ss.xx]`, `[mm:ss.xxx]`, multi-timestamp lines (`[00:12.50][01:04.20]Chorus`), and `[offset:+/-ms]` LRC header tags.
- Plain untimed `.txt` files (or `.lrc` files without valid timestamps) display as clean scrollable text in both the Lyrics card and Immersive fullscreen.

### Per-Track Timing Offsets
If synced lyrics run slightly early or late for a specific recording:
- Use the **`-`** and **`+`** buttons at the bottom-right of the **Lyrics** view to nudge timing in **0.5-second steps** (up to **±10.0 seconds**).
- Offsets are automatically saved **per track** in `data/settings.jsonl` (`TrackOffsets`, retaining up to 200 tracks).
- Saved offsets are respected everywhere: the **Lyrics** view, **Lyric Strip**, timeline hover seek previews, **Immersive** fullscreen lyrics, and **Phrase Looping (`R`)**.

### Clicking Lyrics & Hover Seeking
- **Click any synced line** (or its English subtitle line) to jump playback directly to that timestamp when Spotify/SMTC exposes seeking.
- **Hover over the waveform timeline** in either the floating card or fullscreen player to preview the exact timestamp and corresponding synced lyric without seeking; drag and release to scrub.

---

## 3. Immersive Fullscreen Mode (`F11`)

Launch fullscreen lyrics in any of three ways:
- Press **`F11`** while Cadence is focused
- Open **More options (`⋮`) → Immersive lyrics**
- Click the **Immersive** button inside the **Lyrics** view

Immersive mode expands to fill the monitor containing the widget (covering the taskbar), remembers your preferred **Scene**, **Layout**, **Lyric ink**, and **English subtitles** setting, and restores your previous floating/docked window layout when you exit.

### Scenes (`V` or Gallery `G`)

| Scene | Visual Style |
| --- | --- |
| **Eclipse** | Sunrise over a ringed planet with reactive starbursts and deep-space parallax. |
| **Vinyl** | Spinning vinyl pressing with the active album artwork on the center label and a tracking tonearm that follows song progress. |
| **Afterglow** | An orbiting beacon of light drifting over a twilight lake with each lyric phrase. |
| **Midnight** | A glowing passing train crossing a rainlit canal beneath a city skyline and moon. |
| **Opal** | Iridescent liquid glass ribbons that bend dynamically with pointer movement. |
| **Tide** | Flowing luminous ribbons tracing the music in colors extracted from the album cover. |

### Lyric Ink Modes (`C` or Gallery `G`)

| Ink Mode | Behavior |
| --- | --- |
| **Prism** | Five-stop reactive gradient on the active line that shifts with each lyric and musical energy. |
| **Album** | Draws warm/cool highlight tones directly from the active track's album artwork. |
| **Sweep** | Progressively illuminates the active line left-to-right based on elapsed time between consecutive lyric timestamps. |
| **White** | Clean, high-contrast solid white active text with no gradient. |

### Reading Layouts (`L` or Gallery `G`)

| Layout | Behavior |
| --- | --- |
| **Flow** | Displays the active line centered with surrounding past and upcoming context lines (up to 5 bilingual pairs when subtitles are active). |
| **Focus** | Spotlights a single synced lyric (or one bilingual pair) at larger scale. |
| **Scene** | Hides lyrics completely so you can enjoy the audio-reactive scene and player bar unobstructed. |

### Audio-Reactive Visuals, Light Bursts & Phrase Looping

- **WASAPI Loopback Reactivity:** When **Waveform** and **Audio-reactive wave** are enabled, Cadence performs local in-memory FFT analysis on Windows' default playback mix (`AUDCLNT_STREAMFLAGS_LOOPBACK`). Bass attacks swell scene lighting while higher frequencies brighten stars and shift **Prism** gradients. No microphone is ever accessed. Enabling **Settings → Reduce motion** holds scenes still, keeps a steady waveform, and disables interactive bursts.
- **Interactive Light Bursts (`B` or Click):** Press **`B`** to launch light bursts without waking the hidden player chrome, or click any empty space in the scene to place a burst at the cursor.
- **Phrase Loop (`R` or `Loop line` button):** Rewinds and loops the currently active synced lyric phrase (requires a seekable track with synced lyrics and no active A–B loop):
  - Very short consecutive lines are automatically grouped to meet a **2-second minimum** loop length.
  - The final lyric line caps its loop at **6 seconds** so long instrumental outros are not repeated.
  - An aquamarine range indicator appears under the fullscreen waveform. Press **`R`** again, seek outside the range, or exit fullscreen to stop looping.
- **Auto-Hide Chrome & Exit:** The player bar, gallery trigger, **X** button, and mouse cursor fade out automatically after **2.6 seconds** of inactivity (**8 seconds** while the gallery is open). Move the pointer or press a key to reveal them. The top-right screen corner remains a live click target to exit even while faded out.

---

## 4. Complete Keyboard Shortcuts

### Global Shortcuts *(Work from Anywhere on Windows)*

| Shortcut | Action |
| --- | --- |
| **`Ctrl + Alt + M`** | Hide or restore Cadence *(automatically falls back to **`Ctrl + Alt + Shift + M`** if occupied by another app)* |
| **`Ctrl + Alt + G`** | Toggle click-through **Ghost Mode** *(hold **`Alt`** while Ghost Mode is active to temporarily interact with the card)* |

### Floating Widget & Docked Views

| Shortcut | Action |
| --- | --- |
| **`F11`** | Open Immersive fullscreen lyrics |
| **`Ctrl + L`** | Switch to **Lyrics** view |
| **`Ctrl + Shift + L`** | Switch to **Lyric Strip** pill view |
| **`Space`** | Play / Pause *(when focus is not on a button or slider)* |
| **`Escape`** | Close More options / Settings / Dock details, or hide Cadence to the tray |
| **`Left` / `Right`** *(timeline focused)* | Seek backward / forward by **5 seconds** |
| **`Shift + Left` / `Shift + Right`** *(timeline focused)* | Seek backward / forward by **1 second** |
| **`Home` / `End`** *(timeline focused)* | Jump to start / end of track |
| **`Up` / `Down` / `Left` / `Right` / `Enter`** *(in More options)* | Navigate menu rows and inline option choices |

### Immersive Fullscreen (`F11`)

| Shortcut | Action |
| --- | --- |
| **`F11`** or **`Escape`** | Exit fullscreen and return to your previous view *(if the Gallery is open, **`Escape`** closes the Gallery first)* |
| **`G`** | Open or close the **Gallery** (scenes, layouts, lyric ink, and English subtitles toggle) |
| **`V`** | Cycle through the 6 **Scenes** (`Afterglow` → `Midnight` → `Opal` → `Tide` → `Eclipse` → `Vinyl`) |
| **`L`** | Cycle **Lyric layout** (`Flow` → `Focus` → `Scene`) |
| **`C`** | Cycle **Lyric ink** (`Prism` → `Album` → `Sweep` → `White`) |
| **`T`** | Toggle **Offline English subtitles** on or off |
| **`R`** | Toggle **Loop line** (phrase repeat) for the current synced lyric |
| **`B`** | Emit a **light burst** without revealing hidden player controls |
| **`Space`** | Play / Pause *(or activate the focused button)* |
| **`Tab`** / **Arrow keys** | Keyboard navigation with local focus highlight cue |

---

## 5. Offline English Subtitles & Reviewed Translations

When the optional Offline Translator is installed beside `app\` (see [INSTALLATION.md](INSTALLATION.md#4-optional-install-the-offline-english-translator)), press **`T`** in fullscreen or toggle **English subtitles** in the **`G`** gallery.

### How Local Translation Works
- Cadence spawns `..\Translator\runtime\python.exe -I -B -X utf8 app\english.py` and passes lyric lines exclusively over **anonymous `stdin`/`stdout` pipes**. Nothing is sent over the network or written to logs.
- Supports **80+ source languages** (fast script detection for Japanese, Korean, and Chinese, plus `py3langid` for other languages) translated into English via Meta AI's **NLLB-200 distilled 600M** (CTranslate2 `int8`, CPU-only).
- Songs detected as already English are skipped (`Already English`), and ASCII/English interjections inside non-Latin tracks are left untouched.
- Cadence prioritizes translating the **currently visible lines first** (starting 2 lines before the active line), deduplicates repeated chorus lines so each unique phrase is translated only once, and automatically cancels the worker if you switch tracks or exit fullscreen.
- Automatic translations stay in memory only. If the translator add-on is not installed or unavailable, the original lyrics always remain cleanly visible.

### Reviewed Translation Overrides (`data/translations/<fingerprint>.en.txt`)

Because automated machine translation of poetic lyrics can be imperfect, you can provide hand-reviewed English lines for any lyric document by saving a UTF-8 file at:

```text
app\data\translations\<fingerprint>.en.txt
```

#### Exact Fingerprint Specification
1. Take every line of the lyric document (synced line texts in order, or lines of plain text).
2. For each line: `Trim()` leading/trailing whitespace and apply Unicode **NFC normalization** (`NormalizationForm.FormC`).
3. Omit any empty/blank lines.
4. Join the remaining nonblank lines with a single Unix newline (`\n` / LF), with **no trailing newline**.
5. Compute the **SHA-256** hash of the resulting UTF-8 bytes and take the **first 24 lowercase hexadecimal characters**, followed by `.en.txt`.

#### File Rules
- Supply **exactly one English line per nonblank original line**, including repeated chorus lines.
- Maximum file size: `1 MB`.
- If the nonblank line count does not match the original lyric document, the override file is safely ignored and Cadence falls back to automatic translation (if installed).
- Because the fingerprint is computed from the lyric text rather than timestamps, re-timed versions of the same lyrics automatically reuse your reviewed translation.

#### PowerShell Helper to Compute a Fingerprint from an `.lrc` or `.txt` File

```powershell
$raw = Get-Content -LiteralPath '.\song.lrc' -Raw -Encoding UTF8
$lines = $raw -replace "`r", "" -split "`n" | ForEach-Object {
    ($_ -replace '\[\d{1,3}:[0-5]\d(?:[.:]\d{1,3})?\]', '').Trim().Normalize([Text.NormalizationForm]::FormC)
} | Where-Object { $_.Length -gt 0 -and $_ -notmatch '^\[[a-zA-Z]+:.*\]$' }
$sig = ($lines -join "`n")
$bytes = [Text.UTF8Encoding]::new($false).GetBytes($sig)
$hash = ([Security.Cryptography.SHA256]::HashData($bytes) | ForEach-Object { $_.ToString('x2') }) -join ''
"$($hash.Substring(0, 24)).en.txt"
```

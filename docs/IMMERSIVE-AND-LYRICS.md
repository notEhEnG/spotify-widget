# Immersive Mode, Synchronized Lyrics & Offline Subtitles

Press **F11** to enter fullscreen, **P** for your library and **?** for keyboard help. Lyrics, local links and marks work without a separate Spotify login. [Spotify Connect](SPOTIFY-CONNECT.md) adds account features independently of online lyric lookup.

---

## 1. Automatic Lyrics Lookup

Whenever the active track changes, Cadence resolves lyrics through four ordered stages:

| Stage | Source | Requires Online Lyrics? | Synced Support | Priority & Notes |
| :---: | --- | :---: | :---: | --- |
| **1** | **Local Library (`app\data\lyrics\`)** | No (works offline) | `.lrc` & `.txt` | Checked first on every track change; overrides online providers and cache immediately. |
| **2** | **LRCLIB (`lrclib.net`)** | Yes (opt-in) | Synced & plain | Smart 3-pass lookup (`/api/get` → `/api/search` → broad `/api/search?q=`) with Spotify tag cleaning, multi-artist matching, ±2s strict / ±5s relaxed duration matching, and variant safety guard. |
| **3** | **NetEase Cloud Music (`music.163.com`)** | Yes (opt-in) | Synced `.lrc` | Automatic fallback when LRCLIB has no synced match. Strong international + CJK (Mandarin, Hokkien, Cantonese), J-Pop, and K-Pop coverage. |
| **4** | **Lyrics.ovh (`api.lyrics.ovh`)** | Yes (opt-in) | Plain text | Final unsynced plain-text fallback when neither LRCLIB nor NetEase finds synced or plain lyrics. |

Online providers are **off by default**. Cadence never contacts any lyrics server until you explicitly turn on **Settings → Online lyrics** — only Stage 1 (your local `app\data\lyrics\` folder) runs while Online lyrics is off.

When **Online lyrics** is enabled:
- Cadence sends only the active track's **title**, **artist**, **album**, and **duration** over HTTPS using the User-Agent `Cadence/0.8.0 (Windows Spotify companion; https://github.com/notEhEnG/spotify-widget)`.
- Lyrics providers do not receive your Spotify authorization tokens, cookies or listening history.
- Switching tracks immediately cancels any in-flight network requests.
- Every provider enforces a **1 MB response size cap**, strict metadata/duration validation, and graceful error handling. HTTP `429 Too Many Requests` responses on LRCLIB honor `Retry-After` (minimum 1-minute cooldown) without spamming retries or firing fallback calls.

### Stage 1: Auto-Load Local `.lrc` / `.txt` Library (`app\data\lyrics\`)

Drop your own `.lrc` or `.txt` files into `app\data\lyrics\` (directly inside the portable `data\` folder beside `Cadence.exe`):

- **Supported filename patterns** (matched in priority order, case-insensitive):
  1. `Artist - Title.lrc` (also accepts `–` or `—` separators)
  2. `Title - Artist.lrc`
  3. `Title.lrc` *(used only if no artist + title file matched)*
- `.lrc` files are preferred over `.txt` files, and files larger than `1 MB` are skipped.
- Filename matching automatically ignores invalid Windows filename characters (`< > : " / \ | ? *`) and normalizes smart punctuation and Spotify suffixes, so tracks with colons, slashes, or remaster tags still match cleanly.
- **Works completely offline** (even with **Online lyrics** turned off) and **always overrides online results**. Local library files are read directly on track change rather than locked behind the 10-minute network cache, so dropping or editing a file takes effect immediately.
- Displays status `Synced lyrics · Local library` (for timed `.lrc`) or `Unsynced lyrics · Local library` (for plain text).

### Stage 2: Smart Multi-Pass LRCLIB Matching

1. **Pass 1 — Strict `/api/get`:** Queries [LRCLIB](https://lrclib.net/docs) with exact title, artist, album (when present), and rounded duration.
   - **Strict duration check:** Accepts within **±2 seconds** using both raw and rounded-second difference (`Math.Abs(Math.Round(requested) - Math.Round(duration)) <= 2`).
   - **Typography & abbreviation normalization:** Normalizes smart quotes (`’`/`‘`/`“`/`”`), en/em dashes (`–`/`—`), excess whitespace, and abbreviation periods (so `Mr. Know It All` matches `Mr Know It All`).
   - If a strict synced or instrumental match is returned, Cadence caches and displays it immediately in a single HTTP request. If only plain lyrics match, Cadence holds them as a fallback while checking for synced lyrics in later passes/providers.
2. **Pass 2 — Structured `/api/search`:** Queries `track_name=<cleaned>&artist_name=<primary>` using cleaned metadata:
   - **Safe Spotify tag cleaning:** Strips noisy edition/feature suffixes such as `- Remastered...`, `(20xx Remaster)`, `(feat. ...)`, `(ft. ...)`, `(with ...)`, `- Radio Edit`, `- Single Version`, `- Album Version`, `- Original Mix`, `(Clean)`, `(Explicit)`, `(Mono)`, `(Stereo)`, and `- From "..."`.
   - **Multi-artist matching:** Splits artist lists on `,`, `&`, `;`, `/`, `feat.`, `ft.`, `featuring`, `with`, `x`, `×`, `、`, and `，`, matching full lists, primary (first) artist, or subset artist tokens while still rejecting unrelated artists.
   - **Tiered duration tolerance:** Strict matches (±2s) always rank ahead of relaxed matches (**±5s**).
   - **Version-variant safety guard:** Meaningful recording variants — **`Live`**, **`Acoustic`**, **`Remix`**, **`Instrumental`**, **`Karaoke`**, **`Sped Up`**, **`Slowed`**, **`Demo`**, **`Piano`**, **`Unplugged`**, **`Orchestral`**, **`Extended`**, **`Mashup`**, and **`Cover`** — are **never** stripped or conflated. If the playing track and a candidate disagree on a variant tag, the candidate is rejected so wrong cuts never appear.
3. **Pass 3 — Broad `/api/search?q=`:** Runs if Pass 2 did not find synced lyrics and either tag/artist cleaning changed the query or Pass 2 returned empty.
4. **Candidate ranking:** Across search passes, Cadence ranks accepted matches by:
   1. **Strict match** over relaxed match
   2. **Synced lyrics** over plain lyrics over instrumental
   3. **Closest duration** to the active recording
   4. **Matching album name** as tie-breaker

### Stage 3: NetEase Cloud Music Synced `.lrc` Fallback

If LRCLIB does not return synced lyrics (and no `429` cooldown is active), Cadence automatically queries NetEase Cloud Music's public search and lyric endpoints (`music.163.com`) with zero login or cookies:
- Adds strong synced `.lrc` coverage for international tracks as well as **CJK (Mandarin, Hokkien, Cantonese), J-Pop, and K-Pop** catalogs.
- Every search candidate is checked through the same metadata, variant-guard, and duration validation (`±5s` relaxed, preferring strict matches and closest duration) with a `1 MB` response cap.
- When timed `.lrc` lines are returned, Cadence caches and displays them with status `Synced lyrics · NetEase`.
- Any NetEase network or parsing failure is handled silently so it never hides valid LRCLIB plain lyrics.

### Stage 4: Lyrics.ovh Unsynced Fallback & Caching

- If neither LRCLIB nor NetEase yields synced or plain lyrics, Cadence makes a final best-effort lookup against [Lyrics.ovh](https://lyrics.ovh/) (`api.lyrics.ovh`, 6-second timeout, 1 MB cap, zero login/cookies) and displays plain scrollable text (`Unsynced lyrics · Lyrics.ovh`).
- If LRCLIB already provided valid plain lyrics in Stage 2 and Stage 3 found no synced upgrade, Cadence falls back to those LRCLIB plain lyrics.
- **Local caching:** Valid online results are cached in memory for 10 minutes (up to 32 tracks) and, when **Persist lyric cache** is on (enabled by default once Online lyrics is turned on), stored locally in `app\data\lyrics-cache\` for instant offline repeat playback.

---

## 2. Manual `.lrc` / `.txt` Import & Timing Offsets

### Importing Local Lyrics on Demand
Choose **Settings → Lyrics folder** to open the automatic library. To select one file for the current song, use **Settings → Open lyrics file** or **Load .lrc** in fullscreen.
- Applies to the **current track** immediately.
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

Use any of these controls to enter fullscreen.
- Press **`F11`** while Cadence is focused
- Open **More options (`⋮`) → Immersive lyrics**
- Choose the fullscreen icon on the floating player or top dock, or **Immersive** in Lyrics view.

Use **Shift+M** to switch displays when more than one is connected. Cadence remembers your preferred display and restores your previous widget layout on exit.

### Library and playlists

Open the right-hand drawer with **P** or the library button. On wide displays the lyrics move aside. On narrower displays the drawer overlays them. Press **Escape** or click outside to close it.

| Location | What to do |
| --- | --- |
| **This PC → Pinned** | Select **+ Pin link** and paste a Spotify playlist, album or track URL or URI. Give it a name. Select the pin to open it in Spotify. Manage pins to rename, reorder or remove them. |
| **This PC → Recent / Marked** | Browse the current session or saved local marks. Copy a title and artist or open the song in Spotify. |
| **Spotify → Playlists** | Filter playlists, open one and choose **Play Playlist** or select a track to start at that position. |
| **Spotify → Liked** | Filter saved tracks. To send future mark changes to Spotify, enable **Sync marks with Liked Songs** in Settings. |
| **Spotify → Queue** | See the current track and upcoming songs. Select **+ Queue** on a playlist or search result to add it. |
| **Spotify → Search** | Search tracks and playlists or transfer playback to an available device. |

Spotify tabs require [optional setup](SPOTIFY-CONNECT.md) outside the offline preview. Pins live in `app/data/pinned-playlists.json`. If editing by hand, close Cadence first. Use a JSON array with one `name` and `uri` per object, up to 500 unique pins.

### Readability and timing

Open **G** to adjust **Text size** from Small to Extra Large and **Dim scene** from 0% to 65%. Close the gallery to see the lyric source and timing controls. **[** shifts lyrics earlier, **]** later. Use **Retry** to look again or **Load .lrc** for a local file. Select the active sleep or A–B badge to cancel that tool.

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
- **Auto-hide** — Controls fade after 2.6 seconds of inactivity. Hover over the player or top controls, keep a panel open, or press **H** to keep controls visible. When controls are hidden, a track change briefly shows the new song without revealing the player.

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
| **F11** / **Esc** | Exit fullscreen. Esc closes the current panel first. |
| **P** | Open or close the library |
| **H** | Pin or unpin playback controls |
| **?** / **F1** | Show or close keyboard help |
| **Shift+M** | Switch monitor |
| **Ctrl+Plus** / **Ctrl+Minus** | Increase or decrease lyric size |
| **[** / **]** | Shift lyrics earlier or later by 0.5 seconds |
| **Left** / **Right** | Seek 5 seconds. Hold Shift for 1 second. |
| **Up** / **Down** | Change volume by 5% |
| **M** | Mute or unmute |
| **N** / **Shift+P** | Next or previous track |
| **`G`** | Open or close the **Gallery** (scenes, layouts, lyric ink, and English subtitles toggle) |
| **`V`** | Cycle through the 6 **Scenes** (`Afterglow` → `Midnight` → `Opal` → `Tide` → `Eclipse` → `Vinyl`) |
| **`L`** | Cycle **Lyric layout** (`Flow` → `Focus` → `Scene`) |
| **`C`** | Cycle **Lyric ink** (`Prism` → `Album` → `Sweep` → `White`) |
| **`T`** | Toggle **Offline English subtitles** on or off |
| **`R`** | Toggle **Loop line** (phrase repeat) for the current synced lyric |
| **`B`** | Emit a **light burst** without revealing hidden player controls |
| **`Space`** | Play / Pause *(or activate the focused button)* |
| **Tab** | Move focus between controls. Text fields and sliders keep their own editing keys. |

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

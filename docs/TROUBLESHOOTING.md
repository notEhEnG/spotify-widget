# Troubleshooting Cadence

Common issues and quick fixes for Cadence `0.7.0` on Windows 10/11.

---

## 1. Windows SmartScreen Says "Windows Protected Your PC"

Cadence is an unsigned open-source portable build, so Windows Defender SmartScreen may warn on first launch.

1. Verify the SHA-256 checksum of your downloaded ZIP against `SHA256SUMS.txt` on the [GitHub Release](https://github.com/notEhEnG/spotify-widget/releases/latest).
2. Click **More info** → **Run anyway**.
3. If PowerShell blocks `Setup-English.ps1` or launchers show repeated prompts, unblock the extracted folder:
   ```powershell
   Get-ChildItem -Path '.\Cadence-0.7.0-Windows-x64' -Recurse | Unblock-File
   ```

---

## 2. Spotify Is Not Detected or Controls Are Disabled

Cadence connects via Windows **System Media Transport Controls (`SMTC`)** — not the Spotify web API.

- **Spotify Desktop vs. Browser:** By default, Cadence listens specifically for the **Spotify Desktop app** (`SourceAppUserModelId` containing `spotify`). Browser tabs (Chrome, Edge, Firefox) running Spotify Web Player usually report the browser's app ID rather than Spotify's.
  - **Fix:** Either use the Spotify Desktop app for Windows, or turn on **Settings → Other media apps** so Cadence attaches to the current active Windows media session.
- **Stuck on "Open Spotify desktop and play a song":**
  - In Spotify Desktop, check **Settings → Display → Show desktop overlay when using media keys** is enabled (disabling Windows media integration in Spotify can stop SMTC updates).
  - Start playing a track briefly in Spotify so Windows publishes a fresh session.
- **Missing Shuffle / Repeat / Playback Speed / Seek:**
  - Cadence only enables transport buttons that the active Windows media session explicitly exposes. Some desktop players or browser tabs do not expose shuffle, repeat, rate, or timeline seeking over SMTC.
- **Read-only diagnostic check:** Run the built-in probe without touching playback:
  ```powershell
  .\app\Cadence.exe --probe --output .\probe-out
  ```
  Inspect `probe-out\live-probe.json` to see the detected `source`, `connected` state, and hotkey status.

---

## 3. Lyrics Are Missing, Mismatched, or Out of Sync

- **Lyrics say online lyrics are off:** Online lyrics are **opt-in** and disabled by default. Enable **Settings → Online lyrics**.
- **Track shows "No matching lyrics found" or "Lyrics did not match this recording":**
  - Cadence validates track title, artist, and duration within **±2 rounded seconds** (with automatic `/api/search` fallback) so wrong cuts or live versions are not displayed.
  - If LRCLIB does not have a matching recording, download or create a local `.lrc` / `.txt` file and load it via **Settings → Open lyrics file**.
- **"Lyrics provider is busy. Try again later."**
  - LRCLIB returned HTTP `429`. Cadence respects the provider cooldown automatically; wait a minute before retrying.
- **Lyrics are early or late:**
  - Open **Lyrics** view and click **`-`** or **`+`** (bottom-right) to adjust timing in `0.5s` increments up to `±10s`. The offset is saved per track automatically.
- **Stale cached lyric after a fix or local edit:**
  - Quit Cadence and delete the cached entry inside `app\data\lyrics-cache\` (or disable **Persist lyric cache** in Settings).

---

## 4. Global Hotkey (`Ctrl+Alt+M`) or Ghost Mode (`Ctrl+Alt+G`) Doesn't Work

- **Show/Hide shortcut fallback:** Cadence first registers **`Ctrl+Alt+M`**. If another application (such as NVIDIA Overlay, Discord, or PowerToys) already owns it, Cadence automatically falls back to **`Ctrl+Alt+Shift+M`**. Check **Settings** or hover over the **tray icon** to see which shortcut is active.
- **Both shortcuts occupied:** If both combinations are taken by other apps, Settings displays *"Restore from the tray icon"*. Double-click the music-note icon in the Windows system tray (or right-click → Show/Hide) to toggle Cadence, or free one of those hotkeys in the conflicting app.
- **Can't click Cadence in Ghost Mode:** Ghost Mode makes the card click-through (`WS_EX_TRANSPARENT`) at reduced opacity.
  - **Hold `Alt`** to temporarily restore full opacity and interact with buttons/drag.
  - Press **`Ctrl+Alt+G`** or uncheck **Ghost Mode** in the tray menu to turn Ghost Mode off.
- **Fullscreen games:** Cadence is a standard floating desktop window, not an exclusive-fullscreen DirectX/Game Bar overlay. In games, use **Borderless Windowed** mode if you want the floating card or Lyric Strip visible above the game.

---

## 5. Acrylic Transparency, High-DPI Scaling, or Docking Quirks

- **Glass background looks flat or opaque:** Windows Acrylic depends on OS transparency settings (**Windows Settings → Personalization → Colors → Transparency effects**). Switch between **Album** (sharp cover art with dark readability tint) and **Plain/Glass** in Settings.
- **Mixed-DPI multi-monitor setups:** Docking calculates snap zones and work-area clamping per monitor. If you change Windows display scaling while Cadence is open and a dock position looks off, choose **Float player** (or drag the card away from the edge) and re-dock, or restart Cadence from the tray menu.
- **Reduce GPU/CPU animation overhead:** Turn on **Settings → Reduce motion** (holds immersive scenes steady, disables bursts and entrance animations, and keeps a static waveform) or turn off **Waveform** / **Audio-reactive wave**.

---

## 6. Offline English Subtitles Show "Unavailable" or Use High CPU

- **Status shows `Unavailable`:**
  1. Confirm the `Translator\` folder sits **directly beside `app\`** (i.e. `Cadence-0.7.0-Windows-x64\Translator\runtime\python.exe` and `...\Translator\model\model.bin` — **not** nested as `Translator\Translator\...` and **not** inside `app\`).
  2. Run the integrity verifier from the extracted root folder without downloading anything:
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\scripts\Setup-English.ps1 -OutputRoot . -VerifyOnly
     ```
     This verifies SHA-256 hashes of all 6 model files, the Python Software Foundation Authenticode signature on `python.exe`, and `ctranslate2` / `sentencepiece` / `py3langid` imports.
  3. Note that `Unavailable` also appears if a track is in a language outside the supported NLLB-200 + `py3langid` language list.
- **Status shows `Already English`:** Cadence intentionally skips translation for tracks detected as English.
- **Translation takes a few seconds or raises CPU usage:**
  - NLLB-200 distilled 600M runs locally on CPU (`int8`, `OMP_NUM_THREADS=2`, `intra_threads=3`, batch size 5) so no GPU or cloud service is required.
  - Visible lines are translated first, repeated lines are cached, and the worker automatically terminates when you switch songs, toggle subtitles off (`T`), or exit fullscreen (`F11`/`Esc`).
- **Reviewed `.en.txt` file isn't loading:**
  - Confirm the filename matches the exact 24-character lowercase SHA-256 fingerprint of trimmed, NFC-normalized nonblank lines joined by LF (see [IMMERSIVE-AND-LYRICS.md](IMMERSIVE-AND-LYRICS.md#reviewed-translation-overrides-datatranslationsfingerprintentxt)).
  - Ensure the file has the **exact same number of lines** as nonblank lines in the source lyrics (including chorus repetitions) and is under `1 MB`.

---

## 7. "Cadence Is Already Running" or Launcher Errors

- **`Start-Cadence.cmd` says Cadence is missing:** Keep the `app\` folder beside `Start-Cadence.cmd` — do not move only the `.cmd` file to your Desktop (create a Windows Shortcut to `Start-Cadence.cmd` instead).
- **"An older version of Cadence is running":** Right-click the old tray icon, choose **Quit Cadence**, wait for the icon to disappear, and then launch the new version.
- **"Cadence is still closing":** Wait a few seconds for the previous instance's tray icon to exit, then double-click `Start-Cadence.cmd` again.

---

## 8. Diagnostic Logs & Recovering Preferences

- **`app\data\errors.log`:** When an unexpected UI exception occurs, Cadence appends a UTC timestamp, exception type, and message to `data\errors.log` beside `Cadence.exe`. No song titles, lyrics, or personal details are intentionally logged. Include the relevant lines from `data\errors.log` (plus your Windows version and steps to reproduce) when reporting a bug.
- **Settings won't save:** Make sure Cadence is extracted to a **user-writable folder** (not a read-only directory or inside a ZIP preview window — always extract the full ZIP first).
- **Corrupted settings file:** `app\data\settings.jsonl` is append-only; if a write is interrupted during a crash or power loss, Cadence automatically falls back to the last valid snapshot. To reset to factory defaults, quit Cadence and rename or delete `app\data\settings.jsonl`.

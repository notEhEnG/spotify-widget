# Troubleshooting Cadence

Common issues and quick fixes for Cadence `0.8.0` on Windows 10/11.

---

## 1. Windows SmartScreen Says "Windows Protected Your PC"

Cadence is an unsigned open-source portable build, so Windows Defender SmartScreen may warn on first launch.

1. Verify the SHA-256 checksum of your downloaded ZIP against `SHA256SUMS.txt` on the [GitHub Release](https://github.com/notEhEnG/spotify-widget/releases/latest).
2. Click **More info** → **Run anyway**.
3. If PowerShell blocks `Setup-English.ps1` or launchers show repeated prompts, unblock the extracted folder:
   ```powershell
   Get-ChildItem -Path '.\Cadence-0.8.0-Windows-x64' -Recurse | Unblock-File
   ```

---

## 2. Spotify Is Not Detected or Controls Are Disabled

The floating playback buttons use Windows **System Media Transport Controls (SMTC)**. Optional Spotify Connect handles the online library and device actions separately.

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

### Library, queue or device picker is empty

- Press **F11**, then **P** and choose **This PC** for local pins and marks. **Recent** starts fresh each session. Preview launchers show samples only.
- For live playlists and devices, open **Settings → Spotify Connect**. Check the [four setup steps](SPOTIFY-CONNECT.md), especially the callback address and the account you approved.
- If Spotify shows **403**, confirm Premium and access to the selected playlist. Start playback in the Spotify app if there is no active device. For **429**, wait until the displayed cooldown ends.
- If a mark only changes locally, check **Sync marks with Liked Songs**. Cadence checks the title and artist against Spotify before sending a like. A different song on another device can prevent a match.
- If pins fail to load, keep a copy of `app\data\pinned-playlists.json` and check that each entry has a name and a unique Spotify link. Use **Reload pins** after correcting the file.

## 3. Lyrics Are Missing, Mismatched, or Out of Sync

- **Lyrics say online lyrics are off:** Online lyrics are **opt-in** and disabled by default. Enable **Settings → Online lyrics** to activate automatic multi-provider lookup (LRCLIB → NetEase Cloud Music → Lyrics.ovh). Note that local `.lrc`/`.txt` files in `app\data\lyrics\` still auto-load even with Online lyrics turned off.
- **Track shows "No matching lyrics found" or "Lyrics did not match this recording":**
  - Cadence queries **LRCLIB** (strict `/api/get` ±2s, then smart multi-pass `/api/search` & `/api/search?q=` with Spotify tag cleaning, multi-artist matching, and tiered ±5s duration tolerance), then falls back to **NetEase Cloud Music** (synced `.lrc`) and **Lyrics.ovh** (plain text).
  - Meaningful variants (`Live`, `Acoustic`, `Remix`, `Karaoke`, `Sped Up`/`Slowed`, etc.) are checked separately to reduce mismatches. If a recording still does not match, load the correct local file.
  - **Permanent local override:** Drop a custom `Artist - Title.lrc`, `Title - Artist.lrc`, or `Title.lrc` (or `.txt`) file into **`app\data\lyrics\`** beside `Cadence.exe`. Cadence auto-loads it immediately on every track change and prioritizes it over all online providers and cached results.
  - **One-off file load:** Use **Settings → Open lyrics file** to load any `.lrc` or `.txt` file for the current track.
- **My file in `app\data\lyrics\` isn't auto-loading:**
  - Verify the folder is `app\data\lyrics\` (directly inside `data\` beside `Cadence.exe`), the extension is `.lrc` or `.txt`, and the file size is under `1 MB`.
  - Name the file `Artist - Title.lrc` (recommended), `Title - Artist.lrc`, or `Title.lrc`. Remove Windows-forbidden characters (`< > : " / \ | ? *`) from the filename — Cadence strips the same characters from track metadata when matching.
- **"Lyrics provider is busy. Try again later."**
  - LRCLIB returned HTTP `429`. Cadence respects the provider's `Retry-After` cooldown automatically (minimum 1 minute); wait a moment before retrying, or place a local `.lrc` in `app\data\lyrics\`.
- **Lyrics are early or late:**
  - Press **[** or **]** in fullscreen to adjust timing by 0.5 seconds, up to ±10 seconds per track. Close the gallery or library to see the source, **Retry** and **Load .lrc** controls.
- **Stale cached lyric after a fix or upgrade:**
  - Quit Cadence and delete the cached entry inside `app\data\lyrics-cache\` (or disable **Persist lyric cache** in Settings). Note that placing a file in `app\data\lyrics\` bypasses the cache automatically.

---

## 4. Exiting Ghost Mode (Click-Through)

Ghost Mode makes the floating widget click-through (`WS_EX_TRANSPARENT`) at reduced opacity so you can work in windows behind it. Because clicks pass straight through the card, use any of these three ways to exit Ghost Mode:

1. **Global shortcut:** Press **`Ctrl + Alt + G`** from anywhere on Windows to toggle Ghost Mode off immediately.
2. **System tray menu:** Right-click the Cadence music-note icon in the Windows system tray (bottom-right taskbar / overflow tray) and **uncheck Ghost mode**.
3. **Hold Alt** to restore full opacity and pointer input, then select **Exit Ghost** on the card. Under **Settings → Ghost opacity**, choose a level between 35% and 90%.

---

## 5. Global Hotkey (`Ctrl+Alt+M`) or Ghost Mode (`Ctrl+Alt+G`) Doesn't Work

- **Show/Hide shortcut fallback:** Cadence first registers **`Ctrl+Alt+M`**. If another application (such as NVIDIA Overlay, Discord, or PowerToys) already owns it, Cadence automatically falls back to **`Ctrl+Alt+Shift+M`**. Check **Settings** or hover over the **tray icon** to see which shortcut is active.
- **Both shortcuts occupied:** If both combinations are taken by other apps, Settings displays *"Restore from the tray icon"*. Double-click the music-note icon in the Windows system tray (or right-click → Show/Hide) to toggle Cadence, or free one of those hotkeys in the conflicting app.
- **`Ctrl+Alt+G` conflict:** If another app owns `Ctrl+Alt+G`, exit or toggle Ghost Mode via the system tray menu or by holding **`Alt`** and clicking **`···`** → **Ghost mode** (see [Section 4](#4-exiting-ghost-mode-click-through)).
- **Fullscreen games:** Cadence is a standard floating desktop window, not an exclusive-fullscreen DirectX/Game Bar overlay. In games, use **Borderless Windowed** mode if you want the floating card or Lyric Strip visible above the game.

---

## 6. Acrylic Transparency, High-DPI Scaling, or Docking Quirks

- **Glass background looks flat or opaque:** Windows Acrylic depends on OS transparency settings (**Windows Settings → Personalization → Colors → Transparency effects**). Switch between **Album** (sharp cover art with dark readability tint) and **Plain/Glass** in Settings.
- **Mixed-DPI multi-monitor setups:** Docking calculates snap zones and work-area clamping per monitor. If you change Windows display scaling while Cadence is open and a dock position looks off, choose **Float player** (or drag the card away from the edge) and re-dock, or restart Cadence from the tray menu.
- **Reduce GPU/CPU animation overhead:** Turn on **Settings → Reduce motion** (holds immersive scenes steady, disables bursts and entrance animations, and keeps a static waveform) or turn off **Waveform** / **Audio-reactive wave**.

---

## 7. Offline English Subtitles Show "Unavailable" or Use High CPU

- **Status shows `Unavailable`:**
  1. Confirm the `Translator\` folder sits **directly beside `app\`** (i.e. `Cadence-0.8.0-Windows-x64\Translator\runtime\python.exe` and `...\Translator\model\model.bin` — **not** nested as `Translator\Translator\...` and **not** inside `app\`).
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

## 8. "Cadence Is Already Running" or Launcher Errors

- **`Start-Cadence.cmd` says Cadence is missing:** Keep the `app\` folder beside `Start-Cadence.cmd` — do not move only the `.cmd` file to your Desktop (create a Windows Shortcut to `Start-Cadence.cmd` instead).
- **"An older version of Cadence is running":** Right-click the old tray icon, choose **Quit Cadence**, wait for the icon to disappear, and then launch the new version.
- **"Cadence is still closing":** Wait a few seconds for the previous instance's tray icon to exit, then double-click `Start-Cadence.cmd` again.

---

### Windows starts an older copy

Turn off **Start Cadence when I sign in to Windows** in the original copy. Quit it, launch the new copy and enable startup there. Cadence refuses to replace another copy's startup entry.

### Fullscreen controls disappear or lyrics are hard to read

Press **H** to pin controls. Press **G** and increase **Text size** or **Dim scene**. Press **Shift+M** to cycle connected displays. For a floating card, use **Settings → Card background opacity**.

## 9. Diagnostic Logs & Recovering Preferences

Keep `spotify-auth.bin`, OAuth callback links, personal playlists and unredacted logs out of support reports.

- **`app\data\errors.log`:** When an unexpected UI exception occurs, Cadence appends a UTC timestamp, exception type, and message to `data\errors.log` beside `Cadence.exe`. No song titles, lyrics, or personal details are intentionally logged. Include the relevant lines from `data\errors.log` (plus your Windows version and steps to reproduce) when reporting a bug.
- **Settings won't save:** Make sure Cadence is extracted to a **user-writable folder** (not a read-only directory or inside a ZIP preview window — always extract the full ZIP first).
- **Corrupted settings file:** `app\data\settings.jsonl` is append-only; if a write is interrupted during a crash or power loss, Cadence automatically falls back to the last valid snapshot. To reset to factory defaults, quit Cadence and rename or delete `app\data\settings.jsonl`.

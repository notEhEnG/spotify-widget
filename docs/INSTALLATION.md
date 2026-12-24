# Installing & Upgrading Cadence

This guide covers installing the portable Windows release, setting up the optional Offline English Translator, upgrading while keeping your preferences, and cleanly removing Cadence.

---

## System Requirements

| Requirement | Details |
| --- | --- |
| **Operating System** | Windows 10 (version 2004 / build `19041` or later) or Windows 11, **64-bit (`x64`)** |
| **Runtime** | **None required.** Cadence `0.7.1` is published as a self-contained Windows `x64` application — you do **not** need to install the `.NET` Desktop Runtime. |
| **Media Source** | Spotify Desktop app for Windows (recommended), or any Windows app that publishes to System Media Transport Controls (`SMTC`) when **Other media apps** is enabled in Settings. |
| **Disk Space** | ~220 MB for the portable app; +~750 MB if you install the optional Offline English Translator add-on. |
| **Folder Permissions** | Extract to any writable user folder so Cadence can store portable settings in `app\data\`. |

> [!TIP]
> Avoid extracting Cadence into `C:\Program Files\` unless you intend to manage write permissions manually. A user-writable folder such as `C:\Apps\Cadence-0.7.1-Windows-x64` or `%LOCALAPPDATA%\Cadence` works out of the box.

---

## 1. Install the Portable App

1. Download **`Cadence-0.7.1-Windows-x64.zip`** (and optionally **`SHA256SUMS.txt`** and **`release-manifest.json`**) from the [latest GitHub Release](https://github.com/notEhEnG/spotify-widget/releases/latest).
2. *(Recommended)* Verify the archive checksum in PowerShell:
   ```powershell
   Get-FileHash .\Cadence-0.7.1-Windows-x64.zip -Algorithm SHA256
   ```
   Compare the output hash against the corresponding line in `SHA256SUMS.txt`.
3. Extract `Cadence-0.7.1-Windows-x64.zip` to a writable folder.

### Portable Folder Layout

```text
Cadence-0.7.1-Windows-x64\
├── app\
│   ├── Cadence.exe                  # Self-contained Windows x64 application
│   ├── english.py                   # Local pipe worker for optional English subtitles
│   └── data\                        # Created on first run (settings.jsonl, lyrics\, lyrics-cache\, translations\, errors.log)
├── docs\                            # Offline copy of documentation guides
├── scripts\
│   └── Setup-English.ps1            # Optional translator downloader & verifier
├── Start-Cadence.cmd                # Launch Cadence connected to Spotify / Windows media
├── Preview-Cadence.cmd              # Offline Mini/Lyrics demo (no audio, no Spotify commands)
├── Preview-Immersive.cmd            # Offline Eclipse + Prism fullscreen demo
├── Preview-English.cmd              # Offline Midnight bilingual Japanese -> English demo
├── Install-Offline-Translator.cmd   # Automated optional translator setup
├── README.md
├── CHANGELOG.md
└── RELEASES.md
```

---

## 2. First Launch & Windows SmartScreen

Because Cadence is an independent open-source release without a paid Authenticode code-signing certificate, Windows Defender SmartScreen may display **"Windows protected your PC"** the first time you run `Start-Cadence.cmd` or `Cadence.exe`.

1. Verify your ZIP's SHA-256 hash matches `SHA256SUMS.txt` on the official release page.
2. In the SmartScreen prompt, click **More info**, then click **Run anyway**.
3. Alternatively, before extracting or launching, you can clear the browser's download zone flag in PowerShell:
   ```powershell
   Unblock-File .\Cadence-0.7.1-Windows-x64.zip
   ```

---

## 3. Launchers & Preview Modes

Double-click any `.cmd` launcher in the extracted folder:

| Launcher | Underlying Flags | Purpose |
| --- | --- | --- |
| **`Start-Cadence.cmd`** | `--replace` | Connects to Spotify desktop (or all Windows media apps if enabled in Settings). Gracefully replaces an already-running Cadence instance. |
| **`Preview-Cadence.cmd`** | `--demo --replace` | Launches the regular floating widget with built-in offline fixture tracks and simulated playback. Never controls Spotify or modifies `data/settings.jsonl`. |
| **`Preview-Immersive.cmd`** | `--demo --immersive --replace` | Opens directly into fullscreen **Eclipse** with **Prism** synced demo lyrics. |
| **`Preview-English.cmd`** | `--demo --immersive --bilingual --replace` | Opens fullscreen **Midnight** with the built-in Japanese fixture and **English subtitles** enabled (requires the optional Offline Translator installed beside `app\`). |

> [!NOTE]
> Closing the main Cadence window with **X** or **Escape** hides it to the system tray instead of quitting. Double-click the music-note tray icon or press **`Ctrl+Alt+M`** to restore it. To exit completely, choose **Quit Cadence** from the tray menu or Settings.

---

## 4. Optional: Install the Offline English Translator

Offline English subtitles use Meta AI's **NLLB-200 distilled 600M** (CTranslate2 `int8`, licensed under **CC BY-NC 4.0** for noncommercial use) running inside an isolated embedded Python 3.14.3 runtime. Cadence never downloads models on its own.

Choose **either** method below:

### Method A: Pre-Bundled Add-on ZIP *(Recommended — No Python Required)*

1. Download **`Cadence-0.7.1-Offline-Translator-Windows-x64.zip`** from the [v0.7.1 GitHub Release](https://github.com/notEhEnG/spotify-widget/releases/latest).
2. *(Recommended)* Verify its SHA-256 checksum against `SHA256SUMS.txt`.
3. Extract the archive **directly into your `Cadence-0.7.1-Windows-x64\` folder** so that `Translator\` sits directly beside `app\`:
   ```text
   Cadence-0.7.1-Windows-x64\
   ├── app\
   │   ├── Cadence.exe
   │   └── english.py
   └── Translator\
       ├── model\                   # NLLB-200 CT2 int8 weights, SentencePiece model, LICENSE
       └── runtime\                 # Embedded Python 3.14.3 + ctranslate2/sentencepiece/py3langid
   ```
4. Test it by double-clicking **`Preview-English.cmd`**.

### Method B: Automated Setup Script *(Requires System Python + `pip`)*

If you prefer not to download the large add-on ZIP and already have Python with `pip` available on your `PATH`:

1. Double-click **`Install-Offline-Translator.cmd`** inside `Cadence-0.7.1-Windows-x64\`, **or** run in PowerShell from the extracted folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\Setup-English.ps1 -OutputRoot .
   ```
2. The script downloads the pinned Hugging Face model files (verifying every file's SHA-256 hash), downloads the official embedded Python 3.14.3 runtime (verifying its Python Software Foundation Authenticode signature), installs the pinned binary wheels (`ctranslate2==4.9.4`, `sentencepiece==0.2.3`, `py3langid==0.4.0`, `numpy==2.5.5`, `pyyaml==6.0.5`) into `Translator\runtime\packages`, and runs an import/model sanity check.

### Verify an Existing Translator Installation

You can verify integrity at any time without downloading anything:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Setup-English.ps1 -OutputRoot . -VerifyOnly
```

Expected output: `Local English translator verified.`

---

## 5. Upgrading While Keeping Your Settings

Cadence stores all user state in a single portable `data\` folder beside `Cadence.exe` (`app\data\` in the release bundle, or `output\<build>\data\` in older dev folders).

1. Right-click the Cadence tray icon and choose **Quit Cadence** so the running instance flushes its final state and releases its single-instance lock.
2. Extract the new release ZIP into a fresh folder (do not overwrite an active folder while Cadence is running).
3. Copy your existing `data\` folder into the new release's `app\data\` directory:
   - `app\data\settings.jsonl` — all UI preferences, window widths/positions, wave palettes, marked tracks, and per-track lyric timing offsets (append-only journal).
   - `app\data\lyrics\` — your custom auto-loaded `.lrc` and `.txt` lyrics library.
   - `app\data\lyrics-cache\` — optional cached online lyric responses for offline repeat playback.
   - `app\data\translations\` — any reviewed `.en.txt` English subtitle overrides you created.
4. *(If installed)* Move or copy your `Translator\` folder beside the new `app\` folder, or run `-VerifyOnly` to confirm it is intact.
5. Launch **`Start-Cadence.cmd`** in the new folder.

---

## 6. Clean Portable Uninstall

Cadence does not write to the Windows Registry, does not register auto-start tasks, and does not install system-wide runtimes or services.

1. Right-click the Cadence tray icon and click **Quit Cadence**.
2. Delete the extracted `Cadence-0.7.1-Windows-x64` folder.

That completely removes Cadence, its settings, caches, logs, and optional translator files.

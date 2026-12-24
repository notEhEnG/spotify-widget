# Building & Verifying from Source

This guide explains how to build, test, verify, and package Cadence `0.7.0` from source on Windows.

---

## Prerequisites

- **OS:** Windows 10 (build `19041`+) or Windows 11, 64-bit (`x64`)
- **.NET SDK:** **`10.0.404`** (pinned in `Cadence-0.7.0-Windows-x64/global.json` with `rollForward: latestPatch`)
- **PowerShell:** Windows PowerShell 5.1 or PowerShell 7+
- *(Optional, for local translator setup)* Python with `pip` on `PATH` and `curl.exe` (included with Windows 10/11)

> [!NOTE]
> All project files live inside the `Cadence-0.7.0-Windows-x64\` directory in this repository. Run commands from that directory unless noted otherwise.

---

## Repository Source Layout

```text
Cadence-0.7.0-Windows-x64/
├── Cadence.slnx                  # Solution file (Cadence.Core, Cadence.Windows, Cadence.Tests)
├── Directory.Build.props         # Version 0.7.0, TreatWarningsAsErrors, RestorePackagesWithLockFile
├── global.json                   # Pins .NET SDK 10.0.404
├── src/
│   ├── Cadence.Core/             # Target: net10.0 (clock, LRC parser, LRCLIB client, cache, spectrum, settings, EnglishLines)
│   └── Cadence.Windows/          # Target: net10.0-windows10.0.19041.0, win-x64, SelfContained=true (WPF UI, SMTC, WASAPI, scenes, english.py)
├── tests/
│   └── Cadence.Tests/            # Standalone behavioral test runner (zero external test framework overhead)
└── scripts/
    ├── Build.ps1                 # Full local verification build (locked restore -> tests -> publish -> --verify-ui)
    ├── Package-Release.ps1       # Reproducible release packager (portable ZIP, Translator add-on ZIP, SHA256SUMS.txt, manifest)
    └── Setup-English.ps1         # Optional NLLB-200 + embedded Python 3.14.3 local provisioner & verifier
```

---

## Manual Build, Test & Publish

From `Cadence-0.7.0-Windows-x64\`:

```powershell
# 1. Restore locked NuGet packages (enforces packages.lock.json)
dotnet restore Cadence.slnx --locked-mode

# 2. Build Release solution (warnings are treated as errors)
dotnet build Cadence.slnx -c Release --no-restore

# 3. Run offline core behavioral test suite (24 checks, zero network or live Spotify calls)
dotnet run --project tests/Cadence.Tests -c Release --no-build

# Optional: save JSON test report or run the opt-in public LRCLIB smoke check
dotnet run --project tests/Cadence.Tests -c Release --no-build -- --report artifacts/core-tests.json
dotnet run --project tests/Cadence.Tests -c Release --no-build -- --live-lyrics

# 4. Publish self-contained Windows x64 application
dotnet publish src/Cadence.Windows -c Release --no-restore -o artifacts/Cadence
```

### Publish Configuration

`src/Cadence.Windows/Cadence.Windows.csproj` configures:
- `<TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>`
- `<RuntimeIdentifier>win-x64</RuntimeIdentifier>`
- `<SelfContained>true</SelfContained>`
- `<PublishSingleFile>false</PublishSingleFile>`

The resulting `artifacts/Cadence/` folder contains `Cadence.exe`, `english.py`, and the bundled `.NET 10` Windows desktop runtime DLLs so end users need no separate runtime installation.

---

## Automated Scripts

### 1. Local Verification Build (`scripts/Build.ps1`)

Runs locked restore, executes `Cadence.Tests` with a JSON report, publishes a Release build into a new timestamped folder under `output/build-<timestamp>/Cadence`, runs offscreen `--verify-ui` verification, copies `README.md`, and prints the SHA-256 hash of `Cadence.exe`:

```powershell
.\scripts\Build.ps1
```

Optional parameters:
- `-SdkPath <path>` — override the `dotnet.exe` path (auto-detects `.tools\dotnet-10.0.404\dotnet.exe` if present, otherwise uses `dotnet` from `PATH`).
- `-OutputName <name>` — custom folder name under `output\` instead of `build-<timestamp>` (fails if the folder already exists so previous outputs are never overwritten).

### 2. Reproducible Release Packaging (`scripts/Package-Release.ps1`)

Creates the clean distribution bundles under `output/release-0.7.0/`:
- `Cadence-0.7.0-Windows-x64.zip` — portable self-contained app, launchers (`Start-Cadence.cmd`, `Preview-*.cmd`, `Install-Offline-Translator.cmd`), `scripts\Setup-English.ps1`, `README.md`, `CHANGELOG.md`, `RELEASES.md`, and `docs\`. Strictly excludes personal `data\`, `PROJECT_MEMORY.md`, and temporary artifacts.
- `Cadence-0.7.0-Offline-Translator-Windows-x64.zip` — optional pre-bundled `Translator\` add-on archive (extracts directly beside `app\`).
- `SHA256SUMS.txt` — SHA-256 hashes for both ZIPs and `app\Cadence.exe`.
- `release-manifest.json` — build metadata, SDK version, test summary, file sizes, and hashes.

```powershell
.\scripts\Package-Release.ps1
```

### 3. Provisioning or Verifying the Local Translator (`scripts/Setup-English.ps1`)

```powershell
# Download & verify into output\Translator (for local dev builds in output\<name>)
.\scripts\Setup-English.ps1

# Provision into a custom parent directory (parent of the folder containing Cadence.exe)
.\scripts\Setup-English.ps1 -OutputRoot "C:\Apps\Cadence-0.7.0-Windows-x64"

# Verify hashes, Authenticode signature, and Python/CTranslate2 imports without downloading
.\scripts\Setup-English.ps1 -VerifyOnly
```

---

## CLI Flags & Verification Modes

`Cadence.exe` supports built-in preview, read-only probe, and automated verification flags. All verification and demo modes use local fixtures and **never send commands to a live Spotify session or overwrite `data/settings.jsonl`**.

| Flag | Description |
| --- | --- |
| `--replace` | Signals an already-running Cadence instance (same live or demo mutex) to save and exit gracefully, then takes over after up to 15 seconds. Used by all `.cmd` launchers. |
| `--demo` | Runs in offline fixture mode with two built-in demo tracks (`Sign · Aimer` and an alternate cover/track), original fixture lyrics, and a simulated playback clock. |
| `--immersive` | Combined with `--demo`, opens directly into fullscreen **Eclipse** immersive lyrics. |
| `--bilingual` | Combined with `--demo --immersive`, opens fullscreen **Midnight** with the built-in Japanese fixture and **English subtitles** enabled. |
| `--probe` | Read-only live integration probe against the active Windows SMTC session. Writes `live-probe.json` (connection state, source app, tray/hotkey checks, working set) without modifying playback or sending lyrics requests. Exits `0` if a track is active, `2` if waiting. |
| `--verify-current-transport` | Optional companion to `--probe` that confirms current state/position/repeat calls without changing the active song. |
| `--verify-ui` | Runs the headless offscreen WPF visual & behavioral suite (213 checks) rendering real WPF visuals and saving PNG screenshots + `ui-verification.json`. Exits `0` on `PASS`. |
| `--output <dir>` | Sets the output directory for `--verify-ui`, `--verify-dock`, `--verify-drag`, or `--probe` reports and screenshots. |
| `--verify-english` | Combined with `--verify-ui`, additionally tests the live offline `Translator\` Python/NLLB-200 worker against the built-in Japanese fixture (requires `Translator\` beside the app folder). |
| `--verify-drag` | Exercises real desktop drag handling against the demo window without touching live playback. |
| `--verify-dock` | Runs native HWND window-placement and docking verification (13 checks: right-edge tab tuck, top-center dock, details expand/collapse, fullscreen monitor bounds, keyboard focus cue, work-area clamping) and writes `native-dock-verification.json`. |

### Example Verification Runs

```powershell
# Offscreen UI verification (base 213 checks)
Start-Process .\artifacts\Cadence\Cadence.exe -ArgumentList '--verify-ui --output artifacts/ui' -Wait -WindowStyle Hidden

# Native HWND dock & fullscreen bounds verification (13 checks)
Start-Process .\artifacts\Cadence\Cadence.exe -ArgumentList '--verify-dock --output artifacts/dock' -Wait -WindowStyle Hidden

# Read-only live Spotify/SMTC session probe
Start-Process .\artifacts\Cadence\Cadence.exe -ArgumentList '--probe --output artifacts/probe' -Wait
```

---

## Continuous Integration

GitHub Actions (`.github/workflows/ci.yml`) runs automatically on `windows-latest` for pushes and pull requests:

1. Installs `.NET 10.0.404`.
2. Runs `dotnet restore Cadence.slnx --locked-mode`.
3. Runs `dotnet build Cadence.slnx -c Release --no-restore`.
4. Runs `dotnet run --project tests/Cadence.Tests -c Release --no-build`.
5. Publishes `src/Cadence.Windows` in `Release`.
6. Executes `Cadence.exe --verify-ui --output artifacts/ui` and uploads the generated verification artifacts.

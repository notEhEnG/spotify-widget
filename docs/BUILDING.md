# Building & Verifying from Source

Build Cadence `0.8.0` on Windows using the solution inside the existing `Cadence-0.7.0-Windows-x64` source directory. The directory name is retained for compatibility with scripts and CI.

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
├── Directory.Build.props         # Version 0.8.0, TreatWarningsAsErrors, RestorePackagesWithLockFile
├── global.json                   # Pins .NET SDK 10.0.404
├── src/
│   ├── Cadence.Core/             # net10.0, playback, lyrics, settings, pins and optional Spotify client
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

# 3. Run offline checks, including mocked Spotify responses and Windows DPAPI
dotnet run --project tests/Cadence.Tests -c Release --no-build

# Optional JSON report or live public lyrics-provider checks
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

The locked `System.Security.Cryptography.ProtectedData` 10.0.15 package provides the managed interface to Windows DPAPI. Cadence uses `DataProtectionScope.CurrentUser` for the optional Spotify session. Keep the lock files in sync with package changes.

The source launchers use `output\Cadence-0.8.0-Windows-x64\Cadence.exe`. A manual publish to `artifacts\Cadence` is independent of that folder.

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

The default output is `output/release-0.8.0/`. The translator add-on requires a prepared `output/Translator/` folder. Use `-SkipTranslator` for a portable-only package.
- `Cadence-0.8.0-Windows-x64.zip` — portable self-contained app, launchers (`Start-Cadence.cmd`, `Preview-*.cmd`, `Install-Offline-Translator.cmd`), `scripts\Setup-English.ps1`, `README.md`, `CHANGELOG.md`, `RELEASES.md`, and `docs\`. Strictly excludes personal `data\`, `PROJECT_MEMORY.md`, and temporary artifacts.
- `Cadence-0.8.0-Offline-Translator-Windows-x64.zip` — optional pre-bundled `Translator\` add-on archive (extracts directly beside `app\`).
- `SHA256SUMS.txt` — SHA-256 hashes for both ZIPs and `app\Cadence.exe`.
- `release-manifest.json` — build metadata, SDK version, test summary, file sizes, and hashes.

```powershell
.\scripts\Package-Release.ps1 -Version 0.8.0
```

### 3. Provisioning or Verifying the Local Translator (`scripts/Setup-English.ps1`)

```powershell
# Download & verify into output\Translator (for local dev builds in output\<name>)
.\scripts\Setup-English.ps1

# Provision into a custom parent directory (parent of the folder containing Cadence.exe)
.\scripts\Setup-English.ps1 -OutputRoot "C:\Apps\Cadence-0.8.0-Windows-x64"

# Verify hashes, Authenticode signature, and Python/CTranslate2 imports without downloading
.\scripts\Setup-English.ps1 -VerifyOnly
```

---

## CLI Flags & Verification Modes

The regular offline tests use an injected HTTP handler and simulated OAuth callback. They exercise PKCE, DPAPI on Windows, token refresh, rate limits and API commands without an account. The separate `--live-lyrics` test contacts public lyrics providers. It does not authorize Spotify.

The `--demo` and `--verify-ui` paths use a sample library and simulated startup preferences. They do not read the live Spotify token file, register Windows startup or send playback commands. Use `--probe` separately to inspect the real Windows media session.

| Flag | Description |
| --- | --- |
| `--replace` | Signals an already-running Cadence instance (same live or demo mutex) to save and exit gracefully, then takes over after up to 15 seconds. Used by the app and preview launchers. |
| `--demo` | Runs in offline fixture mode with two built-in demo tracks (`Sign · Aimer` and an alternate cover/track), original fixture lyrics, and a simulated playback clock. |
| `--immersive` | Combined with `--demo`, opens directly into fullscreen **Eclipse** immersive lyrics. |
| `--bilingual` | Combined with `--demo --immersive`, opens fullscreen **Midnight** with the built-in Japanese fixture and **English subtitles** enabled. |
| `--probe` | Read-only live integration probe against the active Windows SMTC session. Writes `live-probe.json` (connection state, source app, tray/hotkey checks, working set) without modifying playback or sending lyrics requests. Exits `0` if a track is active, `2` if waiting. |
| `--verify-current-transport` | Optional companion to `--probe` that confirms current state/position/repeat calls without changing the active song. |
| `--verify-ui` | Exercises offscreen WPF rendering with local fixtures and writes PNGs and `ui-verification.json`. Inspect the library, queue, monitor layout, shortcuts and Ghost Mode captures alongside the report. |
| `--output <dir>` | Sets the output directory for `--verify-ui`, `--verify-dock`, `--verify-drag`, or `--probe` reports and screenshots. |
| `--verify-english` | Combined with `--verify-ui`, additionally tests the live offline `Translator\` Python/NLLB-200 worker against the built-in Japanese fixture (requires `Translator\` beside the app folder). |
| `--verify-drag` | Exercises real desktop drag handling against the demo window without touching live playback. |
| `--verify-dock` | Runs native HWND window-placement and docking verification (right-edge tab tuck, top-center dock, details expand/collapse, fullscreen monitor bounds, keyboard focus cue, work-area clamping) and writes `native-dock-verification.json`. |

### Example Verification Runs

```powershell
# Offscreen UI verification
Start-Process .\artifacts\Cadence\Cadence.exe -ArgumentList '--verify-ui --output artifacts/ui' -Wait -WindowStyle Hidden

# Native HWND dock and fullscreen bounds verification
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

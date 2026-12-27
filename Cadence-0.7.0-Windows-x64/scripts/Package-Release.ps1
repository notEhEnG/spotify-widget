param(
    [string]$Version = '0.8.0',
    [string]$SdkPath,
    [string]$OutputDir,
    [string]$TranslatorSource,
    [switch]$SkipBuild,
    [switch]$LiveLyrics,
    [switch]$TranslatorOnly,
    [switch]$SkipTranslator,
    [switch]$ExcludeDocAssets
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$projectRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $projectRoot

function Resolve-ToolDir {
    param([string]$RelativePath)
    foreach ($base in @($projectRoot, $repoRoot)) {
        $candidate = Join-Path $base $RelativePath
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}

if (-not $SdkPath) {
    $localSdk = Resolve-ToolDir '.tools\dotnet-10.0.404\dotnet.exe'
    $SdkPath = if ($localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$cliHome = Resolve-ToolDir '.tools\cli-home'
if ($cliHome) { $env:DOTNET_CLI_HOME = $cliHome }
$nugetCache = Resolve-ToolDir '.tools\nuget'
if ($nugetCache) { $env:NUGET_PACKAGES = $nugetCache }

if (-not $OutputDir) {
    $OutputDir = Join-Path $projectRoot ("output\release-$Version")
}
if (-not $TranslatorSource) {
    $TranslatorSource = Join-Path $projectRoot 'output\Translator'
}

[IO.Directory]::CreateDirectory($OutputDir) | Out-Null

$bundleName = "Cadence-$Version-Windows-x64"
$stagingRoot = Join-Path $OutputDir ("staging\$bundleName")
$appDir = Join-Path $stagingRoot 'app'
$portableZipPath = Join-Path $OutputDir "$bundleName.zip"
$translatorZipName = "Cadence-$Version-Offline-Translator-Windows-x64.zip"
$translatorZipPath = Join-Path $OutputDir $translatorZipName

function Assert-NoPersonalData {
    param(
        [Parameter(Mandatory)][string]$RootPath,
        [switch]$AllowPythonPackagesData
    )

    $resolvedRoot = (Resolve-Path -LiteralPath $RootPath).Path.TrimEnd('\', '/')
    $alwaysForbiddenDirNames = @('lyrics-cache', 'translations', '.git', '.tools', 'Archived', '__pycache__')
    $rootOrAppForbiddenDirNames = @('data', 'bin', 'obj')
    $forbiddenFilePattern = '(?i)^(settings\.jsonl|spotify-auth\.bin.*|pinned-playlists\.json.*|errors\.log|PROJECT_MEMORY\.md|desktop\.ini)$|\.(user|pyc|lrc)$'

    $violations = New-Object System.Collections.Generic.List[string]
    foreach ($item in Get-ChildItem -LiteralPath $resolvedRoot -Recurse -Force) {
        $rel = $item.FullName.Substring($resolvedRoot.Length + 1).Replace('\', '/')
        $inPythonPackages = $AllowPythonPackagesData -and ($rel -like 'runtime/packages/*' -or $rel -like 'Translator/runtime/packages/*')
        if ($item.PSIsContainer) {
            if ($alwaysForbiddenDirNames -contains $item.Name) {
                $violations.Add("Forbidden directory: $rel")
            } elseif ((-not $inPythonPackages) -and ($rootOrAppForbiddenDirNames -contains $item.Name)) {
                $violations.Add("Forbidden directory: $rel")
            }
        } else {
            if ($item.Name -match $forbiddenFilePattern) {
                $violations.Add("Forbidden file: $rel")
            }
        }
    }

    if ($violations.Count -gt 0) {
        throw ("Privacy/hygiene check failed for ${RootPath}:`n - " + ($violations -join "`n - "))
    }
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory)][string]$SourceDir,
        [Parameter(Mandatory)][string]$DestinationZip,
        [string]$EntryPrefix = ''
    )

    $resolvedSource = (Resolve-Path -LiteralPath $SourceDir).Path.TrimEnd('\', '/')
    $tempZip = "$DestinationZip.tmp"
    if (Test-Path -LiteralPath $tempZip) { Remove-Item -LiteralPath $tempZip -Force }

    $files = Get-ChildItem -LiteralPath $resolvedSource -Recurse -File -Force |
        Sort-Object { $_.FullName.Substring($resolvedSource.Length + 1).Replace('\', '/') }

    $archive = [System.IO.Compression.ZipFile]::Open($tempZip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($resolvedSource.Length + 1).Replace('\', '/')
            $entryName = if ($EntryPrefix) { ($EntryPrefix.TrimEnd('/') + '/' + $rel) } else { $rel }
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $file.FullName,
                $entryName,
                [System.IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }

    if (Test-Path -LiteralPath $DestinationZip) { Remove-Item -LiteralPath $DestinationZip -Force }
    Move-Item -LiteralPath $tempZip -Destination $DestinationZip
}

function Write-LauncherCmd {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Content
    )
    $crlf = ($Content -replace "`r?`n", "`r`n")
    [System.IO.File]::WriteAllText($Path, $crlf, [System.Text.Encoding]::ASCII)
}

# 1. Optional Offline Translator Add-on ZIP
$translatorVerified = $false
if (-not $SkipTranslator) {
    if (-not (Test-Path -LiteralPath $TranslatorSource)) {
        throw "Translator source folder not found: $TranslatorSource"
    }
    $translatorParent = Split-Path -Parent $TranslatorSource
    $setupScript = Join-Path $projectRoot 'scripts\Setup-English.ps1'
    Write-Host "Verifying Translator at $TranslatorSource ..."
    & $setupScript -OutputRoot $translatorParent -VerifyOnly
    if ($LASTEXITCODE -ne 0) { throw "Setup-English.ps1 -VerifyOnly failed with exit code $LASTEXITCODE." }
    $translatorVerified = $true

    $topEntries = @(Get-ChildItem -LiteralPath $TranslatorSource -Force | Select-Object -ExpandProperty Name | Sort-Object)
    if (($topEntries -join ',') -ne 'model,runtime') {
        throw "Unexpected top-level items in Translator folder: $($topEntries -join ', '). Expected only: model, runtime."
    }
    Assert-NoPersonalData -RootPath $TranslatorSource -AllowPythonPackagesData

    Write-Host "Creating $translatorZipPath ..."
    New-DeterministicZip -SourceDir $TranslatorSource -DestinationZip $translatorZipPath -EntryPrefix 'Translator'
    $tInfo = Get-Item -LiteralPath $translatorZipPath
    $tHash = (Get-FileHash -LiteralPath $translatorZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ("Built {0} ({1:N0} bytes, {2:N2} MB) SHA256={3}" -f $translatorZipName, $tInfo.Length, ($tInfo.Length / 1MB), $tHash)
} elseif (Test-Path -LiteralPath $translatorZipPath) {
    $translatorVerified = $true
}

if ($TranslatorOnly) {
    return
}

# 2. Restore, test, publish, and verify UI
$coreReportPath = Join-Path $OutputDir 'core-tests.json'
$uiReportPath = Join-Path $OutputDir 'ui-verification.json'

if (-not $SkipBuild) {
    Push-Location $projectRoot
    try {
        Write-Host 'Restoring packages (locked mode)...'
        & $SdkPath restore Cadence.slnx --locked-mode
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE." }

        Write-Host 'Running Cadence.Tests (Release)...'
        if (Test-Path -LiteralPath $coreReportPath) { Remove-Item -LiteralPath $coreReportPath -Force }
        & $SdkPath run --project tests/Cadence.Tests -c Release -- --report $coreReportPath
        if ($LASTEXITCODE -ne 0) { throw "Cadence.Tests failed with exit code $LASTEXITCODE." }

        if ($LiveLyrics) {
            Write-Host 'Running Cadence.Tests live LRCLIB public fixture check...'
            & $SdkPath run --project tests/Cadence.Tests -c Release --no-build -- --live-lyrics
            if ($LASTEXITCODE -ne 0) { throw "Cadence.Tests --live-lyrics failed with exit code $LASTEXITCODE." }
        }

        Write-Host "Publishing self-contained Release build to $appDir ..."
        if (Test-Path -LiteralPath $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
        [IO.Directory]::CreateDirectory($appDir) | Out-Null
        & $SdkPath publish src/Cadence.Windows -c Release --no-restore -o $appDir
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

        Write-Host 'Running offscreen UI verification...'
        $uiTemp = Join-Path $OutputDir '_ui-verify-temp'
        if (Test-Path -LiteralPath $uiTemp) { Remove-Item -LiteralPath $uiTemp -Recurse -Force }
        $proc = Start-Process -FilePath (Join-Path $appDir 'Cadence.exe') `
            -ArgumentList ('--verify-ui --output "' + $uiTemp + '"') `
            -WindowStyle Hidden -Wait -PassThru
        if ($proc.ExitCode -ne 0) {
            throw "Offscreen UI verification failed with exit code $($proc.ExitCode). Inspect $uiTemp."
        }
        $uiJson = Get-Item -LiteralPath (Join-Path $uiTemp 'ui-verification.json') -ErrorAction SilentlyContinue
        if (-not $uiJson) { throw "UI verification did not emit a JSON report in $uiTemp." }
        $uiData = Get-Content -LiteralPath $uiJson.FullName -Raw | ConvertFrom-Json
        if ($uiData.status -ne 'PASS' -or $uiData.liveSpotifyCommandsSent -ne 0 -or $uiData.networkLyricsRequestsSent -ne 0) {
            throw "UI verification status was '$($uiData.status)', expected 'PASS'."
        }
        Copy-Item -LiteralPath $uiJson.FullName -Destination $uiReportPath -Force
        Remove-Item -LiteralPath $uiTemp -Recurse -Force
    } finally {
        Pop-Location
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $appDir 'Cadence.exe'))) {
    throw "Published Cadence.exe not found at $appDir"
}

# 3. Clean launchers and helper script inside staging
Write-Host "Writing launchers and setup script into $stagingRoot ..."
[IO.Directory]::CreateDirectory((Join-Path $stagingRoot 'scripts')) | Out-Null
Copy-Item -LiteralPath (Join-Path $projectRoot 'scripts\Setup-English.ps1') `
    -Destination (Join-Path $stagingRoot 'scripts\Setup-English.ps1') -Force

$launcherSpecs = [ordered]@{
    'Start-Cadence.cmd'     = '--replace'
    'Preview-Cadence.cmd'   = '--demo --replace'
    'Preview-Immersive.cmd' = '--demo --immersive --replace'
    'Preview-English.cmd'   = '--demo --immersive --bilingual --replace'
}

foreach ($name in $launcherSpecs.Keys) {
    $args = $launcherSpecs[$name]
    $content = @"
@echo off
setlocal
set "player=%~dp0app\Cadence.exe"
if not exist "%player%" (
    echo Cadence $Version is missing. Keep the app folder beside this launcher.
    pause
    exit /b 1
)
start "" "%player%" $args
"@
    Write-LauncherCmd -Path (Join-Path $stagingRoot $name) -Content $content
}

$translatorInstallerCmd = @"
@echo off
setlocal
set "setup=%~dp0scripts\Setup-English.ps1"
if not exist "%setup%" (
    echo scripts\Setup-English.ps1 is missing. Keep the scripts folder beside this launcher.
    pause
    exit /b 1
)
echo Installing the optional Cadence Offline English Translator into "%~dp0Translator"...
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%setup%" -OutputRoot "%~dp0."
if errorlevel 1 (
    echo.
    echo Offline Translator installation failed. Review the message above.
    pause
    exit /b 1
)
echo.
echo Offline Translator installed and verified beside app\.
pause
"@
Write-LauncherCmd -Path (Join-Path $stagingRoot 'Install-Offline-Translator.cmd') -Content $translatorInstallerCmd

# 4. Copy documentation into staging
$readmeSrc = if (Test-Path -LiteralPath (Join-Path $repoRoot 'README.md')) {
    Join-Path $repoRoot 'README.md'
} else {
    Join-Path $projectRoot 'README.md'
}
Copy-Item -LiteralPath $readmeSrc -Destination (Join-Path $stagingRoot 'README.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'CHANGELOG.md') -Destination (Join-Path $stagingRoot 'CHANGELOG.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'RELEASES.md') -Destination (Join-Path $stagingRoot 'RELEASES.md') -Force

$docsSrc = if (Test-Path -LiteralPath (Join-Path $repoRoot 'docs')) {
    Join-Path $repoRoot 'docs'
} elseif (Test-Path -LiteralPath (Join-Path $projectRoot 'docs')) {
    Join-Path $projectRoot 'docs'
} else {
    $null
}

$stagingDocs = Join-Path $stagingRoot 'docs'
if (Test-Path -LiteralPath $stagingDocs) { Remove-Item -LiteralPath $stagingDocs -Recurse -Force }
if ($docsSrc) {
    [IO.Directory]::CreateDirectory($stagingDocs) | Out-Null
    foreach ($md in Get-ChildItem -LiteralPath $docsSrc -Filter '*.md' -File) {
        Copy-Item -LiteralPath $md.FullName -Destination (Join-Path $stagingDocs $md.Name) -Force
    }
    $assetsSrc = Join-Path $docsSrc 'assets'
    if ((-not $ExcludeDocAssets) -and (Test-Path -LiteralPath $assetsSrc)) {
        Copy-Item -LiteralPath $assetsSrc -Destination (Join-Path $stagingDocs 'assets') -Recurse -Force
    }
}

# 5. Hygiene / privacy gate before zipping
Assert-NoPersonalData -RootPath $stagingRoot

# 6. Create portable ZIP (root entries: app/, scripts/, docs/, *.cmd, *.md)
Write-Host "Creating $portableZipPath ..."
New-DeterministicZip -SourceDir $stagingRoot -DestinationZip $portableZipPath

# 7. Generate SHA256SUMS.txt and release-manifest.json
$exePath = Join-Path $appDir 'Cadence.exe'
$hashTargets = @(
    [ordered]@{ label = "$bundleName.zip"; path = $portableZipPath }
)
if (Test-Path -LiteralPath $translatorZipPath) {
    $hashTargets += [ordered]@{ label = $translatorZipName; path = $translatorZipPath }
}
$hashTargets += [ordered]@{ label = 'app/Cadence.exe'; path = $exePath }

$shaLines = New-Object System.Collections.Generic.List[string]
$artifactList = New-Object System.Collections.Generic.List[object]

foreach ($t in $hashTargets) {
    $item = Get-Item -LiteralPath $t.path
    $hash = (Get-FileHash -LiteralPath $t.path -Algorithm SHA256).Hash.ToLowerInvariant()
    $shaLines.Add("$hash  $($t.label)")
    $artifactList.Add([ordered]@{
        name      = $t.label
        sizeBytes = $item.Length
        sizeMB    = [Math]::Round($item.Length / 1MB, 2)
        sha256    = $hash
    })
}

$shaSumsPath = Join-Path $OutputDir 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText($shaSumsPath, ($shaLines -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))

$sdkVersion = (& $SdkPath --version).Trim()
$coreSummary = if (Test-Path -LiteralPath $coreReportPath) {
    Get-Content -LiteralPath $coreReportPath -Raw | ConvertFrom-Json
} else { $null }
$uiSummary = if (Test-Path -LiteralPath $uiReportPath) {
    Get-Content -LiteralPath $uiReportPath -Raw | ConvertFrom-Json
} else { $null }

$manifest = [ordered]@{
    name              = 'Cadence'
    version           = $Version
    builtUtc          = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    dotnetSdk         = $sdkVersion
    runtimeIdentifier = 'win-x64'
    selfContained     = $true
    verification      = [ordered]@{
        coreTests          = if ($coreSummary) {
            [ordered]@{
                passed             = $coreSummary.passed
                failed             = $coreSummary.failed
                total              = ($coreSummary.passed + $coreSummary.failed)
                liveLyricsVerified = [bool]$LiveLyrics
            }
        } else { $null }
        uiVerification     = if ($uiSummary) {
            [ordered]@{
                status                    = $uiSummary.status
                checkCount                = @($uiSummary.checks).Count
                liveSpotifyCommandsSent   = $uiSummary.liveSpotifyCommandsSent
                networkLyricsRequestsSent = $uiSummary.networkLyricsRequestsSent
            }
        } else { $null }
        translatorVerified = $translatorVerified
    }
    artifacts         = $artifactList
}

$manifestPath = Join-Path $OutputDir 'release-manifest.json'
$manifestJson = $manifest | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($manifestPath, $manifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

$notesName = "RELEASE_NOTES_v$Version.md"
$notes = Join-Path $projectRoot $notesName
if (Test-Path -LiteralPath $notes) {
    Copy-Item -LiteralPath $notes -Destination (Join-Path $OutputDir $notesName) -Force
}

Write-Host ''
Write-Host '=== Release packaging complete ==='
Get-Content -LiteralPath $shaSumsPath

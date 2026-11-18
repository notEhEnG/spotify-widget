param(
    [string]$SdkPath,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]*$')][string]$OutputName
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $SdkPath) {
    $localSdk = Join-Path $projectRoot '.tools\dotnet-10.0.404\dotnet.exe'
    $SdkPath = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools\cli-home'
$env:NUGET_PACKAGES = Join-Path $projectRoot '.tools\nuget'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$outputRoot = Join-Path $projectRoot ('output\' + $(if ($OutputName) { $OutputName } else { 'build-' + $stamp }))
if (Test-Path -LiteralPath $outputRoot) { throw "Output already exists: $outputRoot" }
$appFolder = Join-Path $outputRoot 'Cadence'
Push-Location $projectRoot
try {
    & $SdkPath restore Cadence.slnx --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed.' }
    & $SdkPath run --project tests/Cadence.Tests -c Release -- --report (Join-Path $outputRoot 'core-tests.json')
    if ($LASTEXITCODE -ne 0) { throw 'Behavioural tests failed.' }
    & $SdkPath publish src/Cadence.Windows -c Release --no-restore -o $appFolder
    if ($LASTEXITCODE -ne 0) { throw 'Native publish failed.' }
    $arguments = '--verify-ui --output "' + (Join-Path $outputRoot 'ui') + '"'
    $process = Start-Process -FilePath (Join-Path $appFolder 'Cadence.exe') -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw 'Offscreen UI verification failed. See the preserved output folder.' }
    [System.IO.File]::Copy((Join-Path $projectRoot 'README.md'), (Join-Path $appFolder 'README.md'), $false)
    Get-FileHash -LiteralPath (Join-Path $appFolder 'Cadence.exe') -Algorithm SHA256
    Write-Output ('Verified build: ' + $appFolder)
} finally { Pop-Location }

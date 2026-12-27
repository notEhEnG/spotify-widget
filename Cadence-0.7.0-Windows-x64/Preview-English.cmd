@echo off
setlocal
set "player=%~dp0output\Cadence-0.8.0-Windows-x64\Cadence.exe"
if not exist "%player%" (
    echo Cadence 0.8.0 is missing. Keep the output folder beside this launcher.
    pause
    exit /b 1
)
start "" "%player%" --demo --immersive --bilingual --replace

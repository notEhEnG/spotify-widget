@echo off
setlocal
set "player=%~dp0output\LyricsMultiSource\Cadence.exe"
if not exist "%player%" (
    echo Cadence 0.7.1 is missing. Keep the output folder beside this launcher.
    pause
    exit /b 1
)
start "" "%player%" --demo --immersive --bilingual --replace

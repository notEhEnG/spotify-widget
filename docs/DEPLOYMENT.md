# Local delivery

Cadence is a portable native desktop application, with no backend service or credentials.
The selected local build is `output/Cadence-click-feedback/Cadence/`. Launch it with
`Start Cadence.cmd`, or use `Preview Cadence.cmd` for fixture playback.
If a previous Cadence instance is running, choose Quit in its tray menu before starting the new build.
Keep all DLLs, resources and runtime files together. No installer is required.

Normal user mode connects to the desktop media session. `--demo` shows local fixtures;
`--verify-ui --output <new-folder>` runs isolated offscreen checks and closes;
`--probe --output <new-folder>` reads the current media session and briefly exercises the widget's
own tray/shortcut, then closes. Add `--verify-current-transport` to reassert the current play/pause
state, paused position and repeat setting where supported. Both modes keep online lyrics off.
`--verify-drag --output <new-folder>` uses a demo window and real mouse input to check dragging,
inset resizing, seeking, menu navigation and settings. It briefly moves the cursor and restores its position. Run it only on an interactive
desktop, not CI. It never controls Spotify or enables online lyrics.

Preferences are stored in the build folder's `data/settings.jsonl`; errors may be appended
to `data/errors.log`. This build carries forward the settings journal from
`output/Cadence-player/Cadence/data/settings.jsonl`. Its separate Mini width starts at 360 when the journal
has no Mini width. Earlier build folders and
data remain intact. No registry autorun, scheduled task or production deployment is configured.

For any future release, record version, Git revision, environment, executable/ZIP SHA-256 and
verification outcome. Switching back to an older build preserves both versions and their data.

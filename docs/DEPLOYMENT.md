# Local delivery

Cadence is a portable native desktop application, with no backend service or credentials.
The selected build is `output/Cadence-0.2.0/`; `Start Cadence.cmd` launches it.
Keep all DLLs, resources and runtime files together. No installer is required.

Normal user mode connects to the desktop media session. `--demo` shows local fixtures;
`--verify-ui --output <new-folder>` runs isolated offscreen checks and closes;
`--probe --output <new-folder>` reads the current media session and briefly exercises the widget's
own tray/shortcut, then closes. The probe sends no playback commands and no online lyrics requests.
`--verify-drag --output <new-folder>` uses a demo window and real mouse input to check dragging
and settings. It briefly moves the cursor and restores its position. Run it only on an interactive
desktop, not CI. It never controls Spotify or enables online lyrics.

Preferences are stored in the build folder's `data/settings.jsonl`; errors may be appended
to `data/errors.log`. A fresh build starts with default preferences. Earlier build folders and
data remain intact. No registry autorun, scheduled task or production deployment is configured.

For any future release, record version, Git revision, environment, executable/ZIP SHA-256 and
verification outcome. Switching back to an older build preserves both versions and their data.

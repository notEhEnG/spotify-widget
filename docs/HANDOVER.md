# Handover — 15 November 2026

The owner requested a smooth Spotify widget and chose a floating desktop window over Win+G.
The project is a local native WPF prototype, package `0.1.0`, named Cadence.

Read `PROJECT_MEMORY.md`, then inspect Git status and the latest commits. Read only relevant
source files. Never lose existing files or old binaries; use new output folders for revisions.

Selected build: `output/Cadence-0.1.0-candidate/`. Launch with the root CMD file. Live session
metadata and cover art have been tested against the installed Spotify app. Real playback
commands were deliberately not sent during automated tests. Online lyrics are opt-in; a public
documentation sample was used for the external provider check, not the owner's current song.

The normal Ctrl+Alt+M shortcut was occupied in this desktop session. The fallback
Ctrl+Alt+Shift+M registered and its own-window hide/restore message path was verified.
Tray restoration is always available. Current shortcut appears in the tray tooltip.

No public release, installation, startup task or backend. The only setup side effect outside
the project was the .NET CLI's first-run creation of a development HTTPS certificate; no trust
command was run. Later build scripts disable that automatic certificate step.

Next: user listening trial, actual controls, resume/reconnect, screen reader and mixed-DPI checks.
See VERIFICATION.md for the exact tested boundaries.

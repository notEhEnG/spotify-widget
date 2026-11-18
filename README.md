# Cadence — floating Spotify companion

A native Windows desktop widget for the Spotify desktop app. Shows now-playing track, artist,
album and artwork, with playback controls and optional synchronized lyrics. It is a separate
floating window, not a Win+G/Game Bar extension. This is an independent local prototype.

## Start

Double-click **Start Cadence.cmd** in this folder. Keep its portable build folder intact.
Spotify desktop should already be open; start a song there if the widget is waiting.
No Spotify developer account, API key or separate Spotify login is used.

- **Mini / Artwork / Lyrics:** choose a view in the gear settings or tray menu. Mini is the default.
- **Compact Mini:** 360 × 226 by default, with a larger cover and a highlighted play button. The
  cover supplies the colour of the wave, playhead and play ring. The wave uses playback position
  and pauses with the song. Reduce motion uses a plain seek track.
- **Background:** choose Album blur to reuse the current Spotify cover, or Glass for no wallpaper.
  Mini uses a clearer cover behind the controls. Missing artwork falls back to a dark card.
- **Hide:** click the X, press Escape, or use the global shortcut. Hiding stops the animation timer.
- **Restore:** double-click the music-note tray icon, or use its menu.
- **Shortcut:** tries Ctrl+Alt+M, then Ctrl+Alt+Shift+M if the first is occupied. The active shortcut is shown in settings and the tray tooltip.
- **Always on top:** toggle the pin button. Drag the header, cover, song details or empty glass to reposition;
  buttons and the timeline keep their normal actions. Drag just inside the bottom-right edge to
  resize. Mini remembers its width separately from Artwork and Lyrics.
- **Controls:** previous/play/pause/next and timeline seeking, when Spotify exposes those controls to Windows.
  Shuffle and repeat appear when the active media session exposes both their state and control.
  Repeat cycles through off, all and one. Click the time on the right to switch between duration
  and time remaining.
- **Keyboard:** Space plays/pauses when focus is not on a button/slider; focused buttons use normal Space activation. Focus the timeline and use Left/Right for 5-second seeks, Home/End for start/end. Ctrl+L opens Lyrics.
- **Settings:** the gear opens a matching glass panel with switches, view/background choices and lyrics options.
  Close with its X, Escape, or by clicking outside. The routine playback/shortcut footer has been removed.
- **Quit:** choose Quit Cadence in settings or the tray menu. Closing the main window hides it instead of quitting.

## Lyrics

Online lyrics are **off by default**. Enabling them sends only the current song's title, artist,
album and duration to [LRCLIB](https://lrclib.net/docs). Spotify continues to play the music.
Lyrics can be unavailable, unsynced, mismatched, or delayed. Missing data leaves controls working.
The client checks title/artist/duration, cancels old track requests, caches in memory and honors
provider cooldowns. No Spotify cookies or private Spotify endpoints are used.

For offline lyrics, use `Settings → Open lyrics file` and select a `.lrc` or `.txt` file. It applies
to the current track only. The ± buttons adjust timing by half a second, within ±10 seconds.
The included demo uses original fixture text, not commercial song lyrics.

## Status and limits

Development version `0.2.0`, tested locally. See [VERIFICATION.md](VERIFICATION.md) for actual results and
[the Mini preview](output/Cadence-cover-preview/ui/03-mini.png) or [settings](output/Cadence-cover-preview/ui/08-settings.png). This is not claimed bug-free or proven
faster than Game Bar. Longer listening sessions, sleep/resume and mixed-DPI monitors still need
user trials. A floating desktop window is not an exclusive-fullscreen game overlay.

The desktop Spotify app is the default source. The settings option to include other Windows
media apps is optional; browser tabs are not guaranteed to identify themselves as Spotify.
Artwork, timeline accuracy and available controls depend on what the media app publishes.
The optional lyrics service has its own availability and track coverage.

## Privacy and files

No startup task, registry autorun entry or Spotify modification is installed. No Spotify playback
history or lyrics are saved to disk. Preferences are appended to `data/settings.jsonl` beside
the executable, preserving earlier snapshots. Keep the app in a writable folder. Unexpected
error type/message can be appended to `data/errors.log`; no song details are intentionally logged.
Build caches and local QA output stay ignored by Git. See [handover](docs/HANDOVER.md).

## Build and test

Requires Windows 11, .NET SDK `10.0.404` and the locked Windows SDK targeting packages.
The user-facing portable build includes the .NET runtime and does not require an SDK install.
This checkout has an isolated SDK under `.tools/dotnet-10.0.404/`; it does not replace system .NET.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

Build scripts preserve earlier output folders. Source logic is in `src/Cadence.Core`, native UI
and media integration in `src/Cadence.Windows`, and behavioural tests in `tests/Cadence.Tests`.
The active layout is `GlassWidgetWindow.xaml`; the original `WidgetWindow.xaml` remains preserved
and excluded from WPF Page compilation. `--verify-drag` runs an explicit desktop demo interaction
check, briefly moving its own window and restoring the cursor; it is not used in unattended CI.
There is no server backend. Source-check CI builds on Windows with locked dependencies.

See [contributing](CONTRIBUTING.md), [release procedure](RELEASES.md),
[local delivery](docs/DEPLOYMENT.md), [maintenance](docs/MAINTENANCE.md),
and [primary sources](docs/SOURCES.md).

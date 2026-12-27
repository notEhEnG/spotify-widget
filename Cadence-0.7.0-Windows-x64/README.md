# Cadence — floating Spotify companion

A native Windows desktop widget for the Spotify desktop app. Shows now-playing track, artist,
album and artwork, with playback controls and optional synchronized lyrics. It is a separate
floating window that runs independently of the Windows Game Bar.

## Cadence 0.8.0

Use **F11** for fullscreen, **P** to open the library and **F1** to see shortcuts. Choose **This PC** for pinned Spotify links, session history and local marks. Choose **Spotify** for your playlists, Liked Songs, queue, search and playback devices after [optional setup](../docs/SPOTIFY-CONNECT.md).

In **Settings**, set the card background opacity, Ghost opacity or optional Windows startup. Hold **Alt** in Ghost Mode and select **Exit Ghost**. Disable startup before moving the app to a different folder.

## Immersive lyrics

Double-click **Preview-Immersive.cmd** to try Eclipse and Prism with original lyrics. **Preview-Cadence.cmd** opens the regular demo. Both use a simulated playback clock without audio. **Start-Cadence.cmd** connects to the active Spotify desktop session.

### English subtitles

**Preview-English.cmd** opens Midnight with a Japanese sample and the offline translator. English subtitles start enabled. Press **T** in fullscreen or select **English subtitles** in the **G** gallery to toggle them. Each smaller translation moves with its original lyric. Click either line to seek. Focus mode shows one pair. Plain text scrolls with its translation.

Translation runs on the CPU and can take a few seconds. Cadence requests the visible phrases first. It skips songs identified as English. Detection and meaning can be imperfect, particularly with mixed languages and short poetic phrases. If the translator is missing or fails, the original words stay visible. Closing fullscreen or switching tracks stops the translation worker.

The translator reads lyrics locally over a private process pipe. It sends no lyrics to a translation service. Automatic translations stay in memory. Reviewed English text can be placed in `data/translations/<fingerprint>.en.txt` beside the executable. The fingerprint is the first 24 lowercase hex digits of the SHA-256 of the UTF-8 source lines, trimmed, NFC-normalized, blank lines omitted and joined by LF without a trailing LF. Supply one translation per nonblank original line, including repetitions. A mismatched row count is ignored.

The local translator uses Meta AI's [NLLB-200 distilled 600M](https://huggingface.co/facebook/nllb-200-distilled-600M), [quantized for CTranslate2 by myDubber](https://huggingface.co/mydubber-org/nllb-200-distilled-600M-ct2-int8). The model carries a **CC BY-NC 4.0** noncommercial license. Its model card and license are in `output/Translator/model`. Keep `output/Translator` beside `output/Cadence-0.8.0-Windows-x64`. For a fresh local setup on Windows x64 with Python and pip, run `scripts/Setup-English.ps1` once. Use `-VerifyOnly` to check existing files without downloading anything. For a separate published build, set `-OutputRoot` to the parent of the directory containing Cadence.exe.

### Controls

Press **F11** with the player focused or choose **More options → Immersive lyrics**. The Lyrics view also has an **Immersive** button. The image fills your preferred monitor and follows the track's saved timing offset. Untimed text scrolls with the mouse wheel. **Reduce motion** keeps the background still and changes lines without sliding.

Move the pointer to reveal the **X** and player bar. They fade with the pointer after 2.6 seconds of inactivity. Click the top-right corner or press **Esc** or **F11** to return to your previous view. The corner stays clickable after the X fades. **Space** plays or pauses, or activates the focused button.

Press **G** to adjust scenes, lyric layout, colors, text size and scene dimming. Press **H** to pin the controls. They also stay visible while a panel is open. Close the gallery or library to see the source badge, timing adjustments, **Retry** and **Load .lrc**. Select a sleep or A–B badge to cancel that tool.

| Key | In fullscreen |
| --- | --- |
| **P** / **G** | Toggle the library or gallery. |
| **H** / **Shift+M** | Pin controls or switch monitor. |
| **?** / **F1** | Show or close keyboard help. |
| **Ctrl+Plus / Ctrl+Minus** | Adjust lyric size. |
| **[** / **]** | Move lyrics earlier or later by half a second. |
| **Left / Right** | Seek five seconds, or one second with Shift. |
| **Up / Down** | Change volume by 5%. |
| **M** | Mute or unmute. |
| **N / Shift+P** | Next or previous track. |
| **C** | Cycle through **Prism**, **Album**, **Sweep** and **White**. Prism changes its gradient with each line and the music. Album draws colors from the cover. Sweep lights the line according to elapsed time between lyric timestamps. It estimates progress within the line. |
| **L** | Switch between **Flow** (surrounding lines), **Focus** (one synced line) and **Scene** (visuals only). Untimed lyrics scroll in both reading layouts. |
| **V** | Switch scenes. The landscape button beside volume does the same. |
| **B** | Send a burst of light over the scene without showing the player. Click empty space to place it yourself. |
| **R** | Replay and loop the current synced line. Short lines are grouped for a minimum two-second loop. An aquamarine mark shows the range under the waveform. Press **R** again, seek outside the range or leave fullscreen to stop. |

Loop line needs a seekable track with synchronized text and no existing A–B loop. The final line loops for up to six seconds to avoid repeating a long outro.

The player bar follows the controls the media app exposes. Hover over the timeline to preview a timestamp and the corresponding synced line. Drag the timeline or click a synced lyric to jump to it when seeking is available. The plus marks a track locally. Check the volume tooltip for its target. It controls the Spotify session when available and system volume otherwise.

**Eclipse** puts a sunrise over a ringed planet. **Vinyl** spins a pressing with the track's artwork on the label, and its tonearm tracks playback progress. **Afterglow** follows each line with an orbiting light over a twilight lake. **Midnight** follows a passing train across a rainlit canal. **Opal** bends iridescent glass with the pointer. **Tide** traces the music in the cover's colors.

The fullscreen timeline shares the widget's two waveform layers, colors and intensity. With **Waveform** and **Audio-reactive wave** on, bass attacks swell the light and higher frequencies brighten the stars and change the Prism gradient. Cadence analyses the Windows default playback mix locally, including other sounds on that output. It uses no microphone. The offline demo simulates a rhythm. **Reduce motion** keeps a steady wave and disables the bursts and continuous animation.

Hover over the waveform to see the time under the pointer. With synced lyrics loaded, the same bubble shows the line at that time, including your timing offset. Drag to scrub and release to seek. With the timeline focused, Shift + Left/Right seeks one second and Left/Right seeks five. Track and view changes use short entrance animations. Settings → Reduce motion disables them.

## Docking


- **Right edge.** Drag the widget toward the right edge of a monitor and release it to tuck it behind an arrow tab. Click the arrow to open the full player, or drag it left to place the player yourself.
- **Top center.** Drag the widget up near the center of a monitor and release it to snap into a slim player. It shows the cover, song, artist, playback controls, elapsed time, and a low-profile waveform. Click the down arrow to expand docked details with the album, duration, and playback tools. Click it again to collapse. Choose **Float player** or drag the song area away to restore the floating view.
- Docking uses the work area of the monitor where you drop the widget. Expanding restores the previous Mini, Artwork, or Lyrics view and size. Docking is temporary. Restarting Cadence opens the floating view.
- Cadence suspends visual updates while tucked, except when an active A–B loop needs playback updates. The top player draws the waveform at a lower update rate and stops progress updates while playback is paused.

## Playback tools

- **Sleep timer:** select **Tools** in the header, then choose 15, 30, or 60 minutes. The button displays the countdown. Reopen the menu to change the duration or cancel. The timer can pause while Cadence is hidden in the tray and follows the same media app across tracks. It clears if that app disconnects or Cadence quits.
- **A–B loop:** seek to the start and choose **Set loop start (A)**. Seek at least two seconds forward and choose **Set loop end (B)**. The highlighted range sits under the timeline. Cadence seeks back to A when playback reaches B. Choose **Clear loop** to stop repeating. Changing tracks, seeking outside a completed loop, or hiding Cadence also clears it.
- Both tools use the controls the active media app exposes to Windows. Loop timing depends on the app's timeline and how quickly it accepts a seek.

## Start

Double-click **Start-Cadence.cmd** in this source folder. Keep `output\Cadence-0.8.0-Windows-x64\Cadence.exe` with its runtime files under `output`. The portable ZIP uses `app\Cadence.exe` instead.
Spotify desktop should already be open; start a song there if the widget is waiting.
Windows playback controls need no separate login. The optional Spotify library uses a personal developer Client ID and browser authorization.
Opening Start Cadence again asks the running widget to save and quit, then opens the selected build.
For the first switch from an older build, choose Quit from its tray menu before starting again.

- **Mini / Artwork / Lyrics:** choose a view at the top of More options, in Settings, or in the tray menu. Mini is
  360 × 178 by default. Compact makes the card 156 units high. Every view puts the track and timeline
  above the same transport controls.
- **Play/pause:** The button shares the same finish as Previous and Next, with a slightly larger hit area.
- **Waveform:** use More options → Wave colors or the palette swatches in Settings. Choose Album for the cover-derived accent, Sunset for gold, coral and pink, Aurora for mint, cyan and lavender, or Prism for lavender, magenta and peach. The gradient colors both wave layers and the played portion of the timeline. The palette saves independently from waveform visibility and motion settings.
- **Background:** Album background shows the current cover as sharp, cropped artwork behind the controls. A dark overlay keeps labels readable. Turning it off, or choosing Plain in Settings, hides the cover from the background. The Artwork view still shows the dedicated album cover in either setting.
- **Hide:** click the X, press Escape, or use the global shortcut. Hiding stops the animation timer.
- **Tray:** double-click the music-note icon to restore the player. Right-click to show or hide it,
  switch views, restart Cadence, or quit. A check marks the current view.
- **Shortcut:** tries Ctrl+Alt+M, then Ctrl+Alt+Shift+M if the first is occupied. The active shortcut is shown in settings and the tray tooltip.
- **Always on top:** toggle the pin button. Drag the header, song details or empty glass to reposition;
  buttons and the timeline keep their normal actions. Drag just inside the bottom-right edge to
  resize. Mini remembers its width separately from Artwork and Lyrics.
  The waveform holds steady while you move the window and catches up with playback on release.
- **Controls:** previous/play/pause/next and timeline seeking, when Spotify exposes those controls to Windows.
  Shuffle and repeat appear when the active media session exposes both their state and control.
  Repeat offers Off, All and One in More options. Click the time on the right to switch between
  duration and time remaining. Marks are local by default. The speaker opens volume and output controls.
- **Keyboard:** Space plays/pauses when focus is not on a button/slider; focused buttons use normal Space activation. Focus the timeline and use Left/Right for 5-second seeks, Home/End for start/end. Ctrl+L opens Lyrics.
- **More options:** use the three dots for playback, appearance, track copy and window actions.
  Click the three dots again to dismiss the menu. Use arrows and Enter to select a row.
  Escape closes the menu and returns focus to the trigger.
- **Settings:** opens beside the player when there's room. Drag the Settings header to move it
  and see appearance changes on the player as you make them. Close Settings with its X or Escape.
  Settings also includes waveform intensity and the option to start hidden in the tray.
- **Quit:** choose Quit Cadence in settings or the tray menu. Closing the main window hides it instead of quitting.

## Lyrics

Online lyrics are **off by default**. Enabling them sends only the current song's title, artist,
album and duration to lyrics providers. Cadence tries [LRCLIB](https://lrclib.net/docs), NetEase and Lyrics.ovh after checking your local files. Spotify continues to play the music.
Lyrics can be unavailable, unsynced, mismatched, or delayed. Missing data leaves controls working.
The client checks title/artist/duration, cancels old track requests, caches in memory and honors
provider cooldowns. No Spotify cookies or private Spotify endpoints are used.

For automatic lyrics, use **Settings → Lyrics folder** and add `Artist - Title.lrc` or `.txt` files. For a one-time import, use **Open lyrics file**. It applies
to the current track only. The ± buttons adjust timing by half a second, within ±10 seconds.
The included demo uses original fixture text, not commercial song lyrics.

## Status and limits

The offline demo uses sample songs, playlists and controls. It does not exercise live Spotify playback or user authorization.
Longer listening sessions, sleep/resume and mixed-DPI monitors still need
user trials. A floating desktop window is not an exclusive-fullscreen game overlay.

The desktop Spotify app is the default source. The settings option to include other Windows
media apps is optional; browser tabs are not guaranteed to identify themselves as Spotify.
Artwork, timeline accuracy and available controls depend on what the media app publishes.
The optional lyrics service has its own availability and track coverage.

## Privacy and files

The app stores preferences and track marks you add in `data/settings.jsonl` beside the executable.
The journal preserves earlier snapshots. Pins are in `data/pinned-playlists.json`. Optional Spotify tokens live in `data/spotify-auth.bin`, encrypted for your Windows profile. The lyrics cache uses `data/lyrics-cache`.
Keep the app in a writable folder. Cadence records unexpected exceptions in `data/errors.log`. Remove personal details before sharing diagnostics.

## Build and test

Use Windows and .NET SDK 10.0.404. Run `scripts/Build.ps1` for a locked restore, tests, self-contained publish and offscreen checks in a new output folder. See [Building from source](../docs/BUILDING.md) for manual commands and release packaging.

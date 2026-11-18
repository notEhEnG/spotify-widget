# Changelog

## Unreleased

- Give toolbar buttons a brief tint while pressed and show the focus outline only during keyboard navigation.

- Center the Mini transport around Play, with matching Previous and Next buttons and lighter
  shuffle, mark and overflow actions. Keep only the title and artist in the centered track line.
- Use a quieter blue surface, equal header icon spacing and a blue status dot. Keep the live
  wave colour tied to the cover. The demo shows Sign · Aimer at 0:48 of 3:38.

- Restyle Mini as a 360 × 202 dark artwork card with centered track information, two overlapping
  album-coloured wave layers and a 178-high compact setting.
- Add a three-dot popover for repeat, shuffle, restart, appearance, pinning, copy, settings
  and hide. Show speed controls when the current Windows media session supports them.
- Add a local track mark and a shortcut to Windows sound output settings. Persist the mark,
  size, waveform intensity and start-hidden preference in the settings journal.

- Give Mini stronger cover and title hierarchy, a dark layered surface and a centered
  play button. Use a cover-derived accent for the wave, playhead, status dot and play ring.
- Add repeat off/all/one where the active session supports it. Click the right time label
  to switch between duration and remaining time. The selection survives a restart.

- Shrink Mini to 360 × 206 with transparent rounded corners, a text-only header, and a clearer
  album background. Keep pin, settings, hide, transport controls and inset mouse resizing.
- Put the cyan seek track above circular transport controls and animate a smooth wave along played progress.
  The wave pauses with playback and respects Reduce motion.
- Show a selected shuffle control when Windows reports that the current media session supports it.
- Remember Mini's width separately from Artwork and Lyrics. Keep existing preferences and
  expanded-view width when transitioning to the compact build.

### 0.2.0 development preview — 15 November 2026

- Glass appearance based on the owner's reference, native Windows acrylic where available, mint
  controls, pin/gear icons and no routine playback/shortcut footer.
- Album blur reuses the current Windows Spotify artwork, with a selectable Glass background and
  automatic fallback when artwork is missing.
- Matching settings panel with view/background selectors, switches, lyrics actions and shortcut.
- Drag Mini from artwork, text, header or empty glass; controls and seeking remain interactive.
- Mini default and responsive narrow layout; display-bound settings placement and real mouse checks.
- Preserve new preferences after an interrupted settings-journal write without removing old data.

### 0.1.0 initial development preview

- Initial local preview: native floating Spotify widget with Mini, Artwork and Lyrics views.
- Local Windows media integration, album artwork, interpolation, playback controls and seeking.
- Hide/restore, tray menu, shortcut fallback, always-on-top and append-only preference storage.
- Optional LRCLIB lyrics, local LRC/text import, timing adjustment and unavailable/offline states.
- Behavioural tests, offscreen UI checks and read-only live integration probe.

Development package version: `0.2.0`. No tag, public release or deployment has been made.

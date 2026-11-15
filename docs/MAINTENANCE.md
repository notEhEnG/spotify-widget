# Maintenance

- Windows 11, .NET 10, WPF/WinForms tray and public Windows.Media.Control APIs.
- `Cadence.Core` owns clock interpolation, LRC parsing, matching, HTTP lyrics and settings history.
- `MediaBridge` serializes media refreshes through a bounded channel. Manager session changes
  force rebinding even when Spotify restarts with the same application ID. Text is published
  before asynchronous cover loading; previous cover bytes are not kept on a new track.
- The UI dispatcher only updates controls, bounded image decoding and short animations.
  It requests timeline updates at 33 ms (200 ms with reduced motion); this is not a measured
  render frame-rate guarantee. Hidden widgets stop their animation timer.
- `GlassWidgetWindow.xaml` is the active layout; the original XAML remains as a preserved reference.
  Settings are an owned window; the initial Popup approach failed real pointer testing and is not used.
  Settings placement clamps native pixel bounds to the current monitor's work area after layout.
  `NativeGlass` requests documented desktop acrylic on Windows 11 build 22621+, with the tinted
  glass surface as fallback. Album blur shares the decoded session artwork and clears on disconnect.
- Lyrics requests are optional, cancellable, size-limited, strictly matched and cached only in
  memory. 429 cooldowns are honored. A wrong recording should show no lyrics rather than guess.
- Local LRC/text files apply only to the current track. Actual synced lyrics depend on provider coverage.
- `.NET` SDK and NuGet packages in `.tools/` are development-only. Lockfiles are tracked.
- A portable app may be blocked by local execution policies or security software. Builds here are
  unsigned. Code signing and installer distribution have not been prepared.
- Do not delete histories, caches or old builds under the owner's data policy. If storage needs
  trimming, identify the exact targets and let the owner handle it.
- Local tests do not replace multi-day trials, actual Spotify command tests, multi-monitor/DPI
  testing or accessibility review with a screen reader.

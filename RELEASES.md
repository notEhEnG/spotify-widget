# Release procedure

1. Confirm the desired SemVer version with the owner before any release/tag preparation.
2. Update `Directory.Build.props`, native manifest, displayed client User-Agent and changelog
   consistently. A future public LRCLIB client should have a real project/contact URL and
   review the provider's current registration and distribution requirements.
3. Run `scripts/Build.ps1`, inspect PNGs, and perform read-only live integration on a normal desktop.
4. Trial actual playback controls, long listening, reconnects, suspend/resume, mixed-DPI monitors,
   unavailable lyrics and shortcut conflicts. Record observed limits rather than claiming no bugs.
5. Prepare a newly named portable ZIP, hashes and validation notes. Preserve earlier binaries/data.
6. Obtain explicit owner authorization before publishing, pushing or creating a release.

No deployment automation or auto-start registration is included. A Game Bar extension would be
a separate deliverable. Reverting selects an earlier preserved build; do not overwrite preferences.

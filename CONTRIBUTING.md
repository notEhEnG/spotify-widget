# Contributing

Use feature branches. Read the owner's AGENTS.md before filesystem work. Preserve existing
user data and output. Make targeted source edits; put a full rewrite beside its original.

Run core tests, a Release native build, and offscreen UI verification for UI changes. Inspect
the resulting PNGs. Tests must not control the owner's live music. Use `--demo` for playback
fixtures and `--probe` for read-only live integration. Keep personal artwork and track metadata
out of commits. The included fixture artwork and lyrics were made specifically for this app.

Any permission, source-selection, matching, timing, persistence or cancellation change needs
meaningful behavioural checks. Do not replace public Windows APIs with Spotify cookie scraping.
Changes to online lyrics must preserve explicit opt-in and provider backoff.

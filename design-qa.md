# Native player design QA

## Control refinement

| Prior native card | Refined native card |
| --- | --- |
| ![Prior Mini](output/Cadence-player/ui/03-mini.png) | ![Refined Mini](output/Cadence-balanced/ui/03-mini.png) |

The 360 × 202 playing fixture shows Sign · Aimer, 0:48 and 3:38. The main transport axis
passes through the center of Play. Previous and Next use mirrored glyphs and matching discs.
Shuffle, the smaller mark, and the ellipsis have transparent resting surfaces. The header
has equally spaced utilities and a blue dot. The blue backdrop uses local fixture artwork
and the playing wave uses its palette. The connected player continues to use live artwork.
The [minimum-width capture](output/Cadence-balanced/ui/07-mini-narrow.png) and
[compact capture](output/Cadence-balanced/desktop/compact.png) were checked for alignment
and visible actions.

Source visual truth: the three inline reference images supplied with the 18 November request,
plus its written brief. The first image shows the playing card. The second and third show
the open overflow. The reference is visible in the conversation, while the local attachment
contains only the brief. Review is by visual inspection of the corresponding states. A
pixel-difference overlay against the reference was unavailable. This pass evaluates the
distinct Windows adaptation.

## Playing card

![Mini, playing](output/Cadence-player/ui/03-mini.png)

The reference card fills roughly 1,834 × 744 pixels inside its outer backdrop. The native
capture is the widget alone at 360 × 202 logical pixels. The card is intentionally taller
relative to its width to keep targets usable at 300 logical pixels. The play controls and
metadata are compared at their equivalent playing state. The demo uses original local
artwork and track labels. The live app replaces them with the connected session.

| Surface | Reference | Native comparison |
| --- | --- | --- |
| Typography | Bold title and artist in one centered line | Segoe UI with a semibold title, lighter artist and small source label. Long text trims to one line. |
| Spacing | Top utilities, centered track, seek track and bottom actions | Same hierarchy, with 26-pixel corners and room for Windows hide. Previous, play and next are the only transport discs. |
| Colours | Black artwork card and cyan seek treatment | Dark plum-neutral surface. Both wave layers and the white-edged playhead follow the album palette. |
| Artwork | Dark cover behind the whole player | Live cover fills and blurs behind the card. The thumbnail is hidden in Mini. The demo preserves its original art. |
| Labels | Phone, track and artist | “On this PC” or “Demo playback.” The speaker opens Windows Sound and the checkmark marks a track locally. |

The [alternate cover](output/Cadence-player/ui/09-alternate-cover.png) shows a different seek
accent. The [narrow capture](output/Cadence-player/ui/07-mini-narrow.png) and
[compact capture](output/Cadence-player/desktop/compact.png) retain the same element order.
Transparent corners, fitted controls, both wave layers, play/pause and reduced motion
are covered by the [WPF checks](output/Cadence-player/ui/ui-verification.json).

## Menu and interaction

![More options with keyboard highlight](output/Cadence-player/desktop/overflow.png)

The two menu references use a single sheet with playback, appearance and actions. The native
popover uses the same grouping with compact rows, cover-coloured state dots and a Repeat
choices panel. The 336-pixel-wide capture is the 224-logical-pixel popover at 150% Windows
scale. Keyboard focus has a contrasting highlight. Real input verified selection,
outside-click, arrow navigation, Escape focus return and placement within the monitor area.

## Comparison history

- The early native popup lost pointer clicks on Repeat. The owned window replaced that
  implementation and the repeat, position, keyboard and dismissal checks passed on the final build.
- The initial square mark was replaced with a small circular check. The final capture shows
  separate track mark and overflow actions alongside the three transport discs.
- There are no open layout or input blockers for the Windows adaptation. Literal visual identity,
  cast routing and Spotify library saves are outside this adaptation. See
  [verification results](VERIFICATION.md) for the live media limits.

final result: passed

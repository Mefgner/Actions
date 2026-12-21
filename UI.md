# Actions · UI

Actions uses the Graphite 0.1 visual language, a quiet neutral interface with precise spacing, restrained color and responsive feedback. Keep the query anchored over an opaque center. The 4 DIP translucent rim uses a moving highlight and detached shadow. WPF does not blur the desktop.

- **Home.** One horizontal row of up to five compact file chips showing a Windows thumbnail or associated-program icon (with a Graphite badge fallback), filename and time/folder metadata — sized to show two full chips and half of the third when scrolling is possible. Three compact command rows show pinned choices first; installed apps show their Windows icons.
- **Selection.** Repeat a soft gray fill on the microphone, file chips, active text-only category and selected row. Keep an icon-only circular close button at the right edge of the input row, with the Voice pill to its left when voice is available. Give every row the same full-width 44 DIP highlight with a short orange marker and inline return arrow. Reserve the footer for a result preview or key hints.
- **Feedback.** The microphone and Voice label switch to a live waveform during capture. Keep typing responsive and respect reduced motion. Fade clipped files at the edges. Reveal the menu beside the metadata without shifting the name. Keep the extension visible even after moving a file into the query.
- **Themes.** Check [light, dark and system colors](ThemeManager.cs), long Russian labels and keyboard-only use. Keep the shadow off the text layer.

## Measurements

| Element | Value in device-independent pixels |
|---|---|
| Floating shell | 546 wide, 4 rim, 20 outer and 16 inner radius |
| Content | 18 inset, 10 gap, 1 separator |
| Type | 19 input, 14 command, 12 secondary |
| Selection | Edge-to-edge 44 row including the last result, 3 × 14 indicator |
| Footer | 44 high, alternates between the effect of an action and keyboard hints |
| Light / dark | Surface `#FBFBFA` / `#191A1C`, ink `#19191B` / `#F4F4F3` |
| Feedback | Accent `#FE5722` / `#FF703F`, key travel 1–2, brief settling motion |

See [UX](UX.md) for controls and [GraphiteIcons](GraphiteIcons.cs) for command glyphs.

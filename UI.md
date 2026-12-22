# Actions · UI

Actions uses the Graphite 0.1 visual language, a quiet neutral interface with precise spacing, restrained color and responsive feedback. Keep the query anchored over an opaque center. The 4 DIP translucent rim uses a moving highlight and detached shadow. WPF does not blur the desktop.

- **Home.** Three text tabs above one vertical list of up to five rows. The list keeps its height in every section, so the footer stays still.
- **Row.** Artwork, name and one line of detail on the left, the verb on the right. Files show a Windows thumbnail or the icon of their program, with a Graphite badge as fallback. Programs show their own icon, commands a glyph. The extension stays visible when a long name is cut.
- **Card.** An opened file or the volume sits above its actions, with the pin flush right. The chosen row travels to the top. Nothing else moves.
- **Selection.** Fill the selected row edge to edge in soft gray with a short orange marker, a darker verb and a return arrow. Repeat the fill on the active tab and microphone. Keep a circular close button at the right edge of the input row, with the Voice pill to its left when voice is available. Reserve the footer for a result preview or key hints.
- **Feedback.** The microphone and Voice label switch to a live waveform during capture. Keep typing responsive and respect reduced motion.
- **Themes.** Check [light, dark and system colors](ThemeManager.cs), long Russian labels and keyboard-only use. Keep the shadow off the text layer.

## Measurements

| Element | Value in device-independent pixels |
|---|---|
| Floating shell | 546 wide, 4 rim, 20 outer and 16 inner radius |
| Content | 18 inset, 10 gap, 1 separator |
| Type | 19 input, 14 command, 12 secondary |
| Rows | 56 in lists, 46 for the actions of a file. A long list scrolls after 5.5 rows |
| Selection | Edge to edge, 3 × 14 indicator |
| Footer | 44 high, alternates between the effect of an action and keyboard hints |
| Light / dark | Surface `#FBFBFA` / `#191A1C`, ink `#19191B` / `#F4F4F3` |
| Feedback | Accent `#FE5722` / `#FF703F`, key travel 1–2, brief settling motion |

See [UX](UX.md) for controls and [GraphiteIcons](GraphiteIcons.cs) for command glyphs.

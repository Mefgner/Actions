# Actions · UI

**Style.** A single light floating surface above the active window. Large readable typography, soft detached drop shadow, colorful vector icons (`Artwork.xaml`), calm highlight on the selected row, and an explicit action verb + `Enter` keycap on the right showing what will happen.

**Rendering details**
- `DropShadowEffect` lives on an empty backdrop `<Border>` behind `Surface` so WPF never rasterizes text into an effect bitmap.
- `Surface` enables `RenderOptions.ClearTypeHint="Enabled"` alongside `TextOptions.TextFormattingMode="Ideal"` and `TextOptions.TextRenderingMode="ClearType"` for smooth, crisp text.

**Next steps**
- Verify whether it is clear how to summon the palette again after the first command.
- Keep height transitions steady while typing and avoid visual jumps.
- On `volume 35`, test whether switching between query typing and slider adjustment (`Tab`) feels immediately noticeable.

# Actions · UI

**Style.** A crisp floating surface above the active window with clean typography, soft detached drop shadow, colorful 32×32 vector icons ([Artwork.xaml](Artwork.xaml)), calm row highlight, optional muted subtitle (`= 517.5`, URL, search query, local path), and an explicit action verb + `Enter` keycap on the right.

## Implemented Visual Details
- **ClearType & detached shadow:** `DropShadowEffect` lives on an empty sibling `<Border>` behind `Surface` so WPF never rasterizes text into an offscreen effect bitmap. `Surface` enables `RenderOptions.ClearTypeHint="Enabled"` with `TextOptions.TextFormattingMode="Ideal"` and `TextOptions.TextRenderingMode="ClearType"`.
- **Light / Dark / System Auto theme ([ThemeManager.cs](ThemeManager.cs)):** All surfaces, borders, text, keycaps, highlights, and `SettingsWindow` use `DynamicResource` brushes. `System (Auto)` tracks Windows `AppsUseLightTheme` live (including immediately after `Toggle Dark / Light Mode`).
- **Argument adjustment highlight:** Entering slider mode (`Enter` or `Tab`) frames the slider bar in a soft accent card (`ActiveEditorBg` / `ActiveEditorBorder`), hides the query caret, shows `← ±1 → · 0–9`, and flips the row verb to `Apply ↵`.
- **Voice feedback:** A subtle mic button sits beside `Esc` (hidden when voice is not installed) with a live 3px audio level bar directly under the input row while listening.
- **Smooth entrance & copy flash:** 110 ms quadratic ease-out fade-in on `Present()`, and a 300 ms `Copied` verb flash before dismissing clipboard actions.
- **Compact Settings window ([SettingsWindow.xaml](SettingsWindow.xaml)):** Consolidates Shortcut, UI Language, Theme, Search Engine, Start with Windows, Auto-listen, Microphone picker + live `Test Mic` meter, and Whisper Model in one clean dialog.

## Next Steps
- Keep height transitions steady while typing and explore subtle list transitions.
- Evaluate whether a first-run hint is needed so new users immediately remember `Alt + Space`.

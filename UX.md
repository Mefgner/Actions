# Actions · UX

**Goal** — step away from current work for a few seconds, preview what will happen before committing, and return right back to where you left off.

## Core Flow

1. **Invoke.** Press the primary shortcut (default `Alt + Space`) or double-tap one modifier key (default left Alt). Either toggles the palette. Typing works immediately during the 110 ms fade-in. Settings and the tray offer other chords, `Ctrl`, `AltGr` or `Shift` for the double tap, and Off for each. Holding the key, a chord such as `Alt + Tab` or a mouse click cancels the double tap.
2. **Home & recall.** Recent, Frequent and Pinned each hold up to five rows of files, commands and programs. `Tab` or a click switches the section. Typing searches everything, and clearing the query returns to the section. Press `↑` at the first row to recall the last query.
   - Recent mixes new files with what was used here, without replaying arguments. Frequent counts uses. An empty section shows a message and no executable row.
   - Files come from Windows Recent, Downloads, the desktop and Documents. Only names and dates are read. A switch in Settings turns this off.
   - Every row names what `Enter` will do. Right-click or `Shift + F10` opens a menu. Drag a file out to offer a copy to another app.
   - The footer describes the selected action before execution. Its button or `F1` shows the relevant keys instead.
3. **Select.** Up to three commands and programs appear as you type, then up to five files.
   - Commands and programs: English core and all installed `locales/*.json` overlays, typos, keyboard-layout recovery, transliterated names, names with digits, inline math and converters, URLs, local paths and ML intent.
   - Files: every typed word must match the name or extension. Endings, typos, transliteration and the other keyboard layout are forgiven.
   - While the model runs, the last answer or a web search row holds the layout but cannot run until the current query resolves. If nothing matches and the query isn't negated or invalid, a **Web Search** row appears.
4. **Act.**
   - **Direct actions:** `Enter` or a row click runs the action. Copy actions flash **`Copied`** briefly before closing. Switching the theme keeps the palette open, so the next `Enter` switches it back.
   - **A file** opens a card with Copy file, Open file and Show in folder. Typing filters these actions. `Esc`, or `Backspace` on an empty field, returns to the same row and query.
   - **Volume** opens a card with a slider. Moving it with the mouse or arrows (`Shift` ±5) applies at once, and `Enter` closes. Typed digits wait for `Enter`, because `100` passes through `1` and `10`.
   - `louder` or `decrease volume by 20` shows the result as `40 → 50 %`. `Enter` opens the slider card and applies it at once, keeping the palette open; `→` or `Tab` opens the slider first. `volume 35` applies and dismisses immediately on `Enter`.
   - **Pin.** The pin is at the right edge of an opened card. `Ctrl + P` and the row menu pin commands, programs and files from anywhere.
5. **Voice (not in the default build).** [Left out](Project_Log/models.md#2026-12-22--voice-input-left-out-of-the-build) until it is reworked. This describes a build with `-p:Voice=true`. Spoken text fills the input bar and previews the action. **Voice never executes without explicit `Enter`/click.**
   - **Automatic.** With **Auto-listen on open** enabled, opening the bar starts listening and stops after about 0.8 s of silence. Toggle it in the tray or Settings.
   - **Press.** Press `Ctrl + M` or click the Voice pill to start, then press again or use `Enter` to finish. Pauses do not end the recording. It finishes by itself after 30 s.
   - **Hold.** Hold the same key or pill for at least 0.35 s while speaking and release to finish. A press during automatic listening takes over the recording without losing words.
   - Typing or `Esc` cancels any recording.
6. **Return.** Background changes (volume, mute, copy) and `Esc` return focus to the previous window (theme toggle keeps the palette open until closed, then restores focus). Launching apps, folders, links, or Windows Settings hands focus directly to them. Actions stays quietly in the tray (`0 MB` idle ML & Whisper RAM).

See the [interaction decisions](Project_Log/product.md) for rationale and [speech options](ML.md) for installation choices.

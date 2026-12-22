# Actions · UX

**Goal** — step away from current work for a few seconds, preview what will happen before committing, and return right back to where you left off.

## Core Flow

1. **Invoke.** Tap left Alt twice or press the configured shortcut (default `Alt + Space`). Either gesture toggles the palette. Typing works immediately during the 110 ms fade-in. The double tap has its own switch in Settings. Holding Alt or using a chord such as `Alt + Tab` cancels the gesture.
2. **Home & recall.** Pinned commands come first, followed by frequent or recent commands. Hover and click the pin or use `Ctrl + P` on an eligible built-in command. Up to three fit. Press `↑` at the first row to recall your last query.
   - Quick actions becomes Pinned when all three slots are pinned. Recent lists up to three distinct unpinned built-ins with their last use time, without replaying arguments. An empty history shows a message and no executable row. Click a label or use `Ctrl + Tab`. Typing searches globally and clearing the query returns to the selected category.
   - The footer describes the selected action before execution. Use its button or `F1` to see the relevant keys instead.
   - Right-click, hover and click the ellipsis, or press `Shift + F10` on a focused tile for its action menu. Dragging out offers a copy to other apps.
   - On an empty field, browse up to five files with `←` and `→`. Click or press `Enter` to select one. Choose Copy file, Show in folder or Open file. `Esc` backs out one level.
   - Typing hides the shelf immediately. In a selected file's context, typing filters its commands. Use Settings to hide the shelf entirely.
3. **Select.** While the model runs, the last answer or a web search row holds the layout but cannot run. Up to 3 results appear as you type (English core + all installed `locales/*.json` overlays, fuzzy typos, keyboard-layout recovery, installed Start Menu apps, also by a transliterated name or a name with digits, inline math/converters, also after words such as "calculate", URLs, local paths, and ML intent). `↑` `↓` move selection. If no local action or ML intent matches (and the query isn't negated or invalid), a clean **Web Search** fallback row appears. Matching rows update in place. While the model catches up with typing, a retained preview cannot run until the current query resolves.
4. **Adjust & Confirm.**
   - **Direct actions:** `Enter` or row click runs the action. Copy actions (calculator, converters, UUID, clean clipboard) flash **`Copied`** briefly before closing.
   - **Explicit absolute parameters** (`volume 35`): `Enter` applies immediately. Press `Tab` (or `→` at the end of the text, or drag the slider) to tweak first.
   - **Open or relative parameters** (`volume`, `louder`, `добавить громкости`, `decrease volume by 20`): all resolve into the **single `Volume` command** (no separate `Volume Up`/`Down` clutter). `Enter` #1 enters **Argument Adjustment Mode** (slider highlights, verb changes to `Apply ↵`), where `←` `→`, `↑` `↓` (`Shift` ±5), or **direct digit typing (`0–9`, `Backspace`)** adjust the value. `Enter` #2 applies and closes.
5. **Voice (Optional).** Available when offline voice input is installed. Spoken text fills the input bar and previews the action. **Voice never executes without explicit `Enter`/click.**
   - **Automatic.** With **Auto-listen on open** enabled, opening the bar starts listening and stops after about 0.8 s of silence. Toggle it in the tray or Settings.
   - **Press.** Press `Ctrl + M` or click the Voice pill to start, then press again or use `Enter` to finish. Pauses do not end the recording. It finishes by itself after 30 s.
   - **Hold.** Hold the same key or pill for at least 0.35 s while speaking and release to finish. A press during automatic listening takes over the recording without losing words.
   - Typing or `Esc` cancels any recording.
6. **Return.** Background changes (volume, mute, copy, theme toggle) and `Esc` return focus to the previous window. Launching apps, folders, links, or Windows Settings hands focus directly to them. Actions stays quietly in the tray (`0 MB` idle ML & Whisper RAM).

See the [interaction decisions](Project_Log/product.md) for rationale and [speech options](ML.md) for installation choices.

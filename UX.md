# Actions · UX

**Goal** — step away from current work for a few seconds, preview what will happen before committing, and return right back to where you left off.

## Core Flow

1. **Invoke.** `Alt + Space` (configurable in **Settings** or tray: `Alt + Space`, `Ctrl + Space`, `Ctrl + Alt + Space`, with automatic fallback if occupied) opens a clean floating bar with a 110 ms fade-in. Focus is already inside so you can type immediately.
2. **Home & Recall.** On an empty bar, Actions shows your top 3 most frequent/recent actions (**Frecency**, persisted in `%LocalAppData%\Actions\history.json`, defaulting to `Downloads`, `Volume`, `Calculator`). Pressing `↑` on an empty query recalls your last executed command.
3. **Select.** Up to 3 results appear as you type (English core + all installed `locales/*.json` overlays, fuzzy typos, keyboard-layout recovery, installed Start Menu apps, inline math/converters, URLs, local paths, and ML intent). `↑` `↓` move selection. If no local action or ML intent matches (and the query isn't negated or invalid), a clean **Web Search** fallback row appears.
4. **Adjust & Confirm.**
   - **Direct actions:** `Enter` or row click runs the action. Copy actions (calculator, converters, UUID, clean clipboard) flash **`Copied`** briefly before closing.
   - **Explicit absolute parameters** (`volume 35`): `Enter` applies immediately. Press `Tab` (or `→` at the end of the text, or drag the slider) to tweak first.
   - **Open or relative parameters** (`volume`, `louder`, `добавить громкости`, `decrease volume by 20`): all resolve into the **single `Volume` command** (no separate `Volume Up`/`Down` clutter). `Enter` #1 enters **Argument Adjustment Mode** (slider highlights, verb changes to `Apply ↵`), where `←` `→`, `↑` `↓` (`Shift` ±5), or **direct digit typing (`0–9`, `Backspace`)** adjust the value. `Enter` #2 applies and closes.
5. **Voice Auto-Listen (Optional).** When offline Whisper is installed and **Auto-listen on open** is enabled, opening the bar starts listening immediately with a live mic level meter. Typing any character cancels voice capture immediately so keyboard input always wins. Spoken text fills the input bar and previews the action — **voice never executes without explicit `Enter`/click**. Toggle anytime via tray/Settings or `Ctrl + M`.
6. **Return.** Background changes (volume, mute, copy, theme toggle) and `Esc` return focus to the previous window. Launching apps, folders, links, or Windows Settings hands focus directly to them. Actions stays quietly in the tray (`0 MB` idle ML & Whisper RAM).

## Key Product Decisions Recorded
- **English is the built-in core; all other languages are additive overlays (`locales/*.json`).** Removing overlays leaves a 100% functional English app.
- **One `Volume` command for all volume operations** (set, open slider, relative `±`) rather than separate `Volume Up`/`Down` commands.
- **No auto-execution** — preview first, commit explicitly.
- **Voice is optional at install time** (`Base` default, `Small` optional, or `None` for keyboard-only) and never runs in the background while the palette is closed.

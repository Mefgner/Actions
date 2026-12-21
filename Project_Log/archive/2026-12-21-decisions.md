# Actions · Archived decisions before the 2026-12-21 migration

Historical snapshot only. See the [current project log](../README.md) for active decisions and later changes.

A concise record of product, UX, architecture, and ML decisions made while building Actions, so future sessions and contributors share the same context without re-litigating settled choices.

---

## 1. Repository & Language Philosophy
- **Standalone repository:** Actions is developed and released independently at `https://github.com/Mefgner/Actions` (separate from the broader `playing_with_oses` research repo).
- **English-first core, overlays for all other languages:** All C#, XAML, Python, and app documentation are English-first. Other languages (starting with `locales/ru.json`) live exclusively as drop-in JSON overlays in `locales/*.json` providing UI strings, action aliases, search grammar, keyboard-layout maps, and ML `scriptChars`. Removing `locales/` leaves a 100% working English app.
- **AI agent communication rule:** Even though code and docs are English-first, AI coding agents must always reply to the user in the user's chat language (e.g., Russian when the user writes in Russian).
- **Small-model-friendly architecture:** Actions uses a single declarative registry (`ActionCatalog.cs`), zero NuGet dependencies, and strict step-by-step recipes in [ADDING_FEATURES.md](../../ADDING_FEATURES.md) so even small/cheap models (GPT Luna, Gemini Hydrogen/Helium) can safely add features.

## 2. UX & Interaction Decisions
- **Global shortcuts.** Default to both double left Alt and `Alt + Space`. Offer the gesture alone, a chord alone, or both. Gesture-only mode releases the registered chord. Passive Raw Input leaves Alt available to other apps. Chords use `RegisterHotKey` with `Ctrl + Alt + Space` as the first fallback. Keep `Win + Space` for Windows layout switching and avoid low-level keyboard hooks.
- **Single `Volume` command (no separate `Volume Up`/`Down`):** Both absolute (`volume 35`) and relative (`louder`, `добавить громкости`, `decrease volume by 20`) queries resolve to the single `Command.Volume` action with a live target slider preview (`Clamp(current ± delta, 0, 100)`).
- **Two-step argument adjustment:**
  - Open/relative commands (`volume`, `добавить громкости`, `louder`): `Enter` #1 enters **Argument Adjustment Mode** (active highlighted slider card, `← ±1 → · 0–9`, verb flips to `Apply ↵`), where arrows (`Shift` ±5) or direct digits (`0–9`, `Backspace`) change the value; `Enter` #2 applies and closes.
  - Explicit absolute values (`volume 35`): `Enter` applies immediately in one step (`Tab` or `→` at end of query enters adjustment mode).
- **Explicit execution.** Require Enter, a command click or a file menu choice. Copy actions briefly show `Copied` before restoring focus.
- **[Graphite 0.1](../../UI.md).** Keep the interior opaque, file previews colorful and category labels text-only. Use one footer for the selected action's effect or its shortcuts. Keep the active row at a constant height. See [UI](../../UI.md).
- **Home and recall.** Pin commands explicitly. Fill the three available rows by frequency and recency. Keep `↑` for query recall. Selecting a file previews its actions before execution.
- **Theme & rendering:** `System (Auto)` / `Light` / `Dark` via `DynamicResource` brushes (`ThemeManager.cs`). `DropShadowEffect` is detached onto an empty sibling `<Border>` so WPF keeps genuine ClearType (`Ideal` + `ClearType` + `ClearTypeHint="Enabled"`).
- **Settings consolidation:** Unified `SettingsWindow` (Shortcut, UI Language, Theme, Search Engine, Start with Windows, Auto-listen, Microphone picker + live `Test Mic` meter, Whisper Model) instead of overloading the tray menu.

## 3. Search, Zero-Cost Tools & ML Intent
- **Zero-cost instant tools (0 MB extra RAM, < 0.2 ms CPU):** Custom recursive-descent math parser (`InlineTools.cs`, supports `.` and `,` decimals, `450 + 15%`, `20% of 3200`, `sqrt`, unit conversions, hex/dec, `#RRGGBB`, `uuid`), direct URL & local path opener (`WebTools.cs`), configurable Web Search (`? query`, `g/yt/wiki/...` prefixes + clean fallback when local + ML return empty), Start Menu `.lnk` app launcher (`AppIndex.cs`), and quick Windows system actions (`Browser`, `Task Manager`, `Lock PC`, `Clean Clipboard`, `Toggle Dark/Light Mode`).
- **Hybrid Fuzzy + MiniLM Intent (`Search.cs` + `suggest.py`)** combines fuzzy search, layout recovery and intent guards with frozen MiniLM, four attention heads (`models/full_attention_741.npz`) and semantic examples. Locale packs can add examples for existing commands and aliases for installed Start Menu shortcuts.
- **ML RAM reduction (477 → 148 MiB active, 0 MiB idle):** Replaced `tokenizers.compile()` (~290 MiB) with a pure-Python Unigram tokenizer (`vocab.tsv`), pruned ONNX embeddings dynamically to English + installed `locales/*.json` (`pack_model.py`, `max_abs_diff = 0.0`), set `OPENBLAS_NUM_THREADS=1`, disabled ORT arena/mem_pattern, and added 3-minute idle unload in `LocalModel.cs`.

## 4. Offline Voice Input & Installer
- **Auto-listen on open (not 24/7 background listening):** When voice is installed and `Auto-listen` is on, opening Actions starts WinMM capture immediately with a live level bar; the very first keystroke cancels voice so typing always wins. Closing the window releases the mic immediately.
- **Independent speech language:** Auto is the default. Russian and English set Whisper's language for each transcription.
- **Native `whisper.cpp` (`whisper-server.exe`) over `faster-whisper` / `sherpa-onnx`:** Avoids ~120–180 MB Python/FFmpeg/CTranslate2 bloat and ~400–600 MB ONNX Whisper RAM. Unloads after 3 minutes of inactivity (`0 MB` idle RAM).
- **`Base` minimum (dropped `Tiny`):** Live testing showed `ggml-tiny-q5_1` (~31 MB) was unusable on Russian/mixed commands. Installer (`ActionsSetup.exe`) now offers **`Base` (~57 MB, bundled offline default)**, **`Small` (~181 MB, downloaded on demand)**, or **`None` (0 MB, keyboard only)**.
- **Mic sensitivity & diagnostics:** Quiet headsets required low adaptive noise floor (`30..1200` RMS), 512 ms pre-roll, automatic peak normalization to `-3 dBFS` (up to `14×` gain), `-nth 0.80`, explicit microphone selection + `Test Mic` meter in Settings, and `--check-voice` CLI diagnostics.
- **Per-user Windows installer (`Installer/`):** Installs to `%LocalAppData%\Programs\Actions` (no admin rights), creates Start Menu shortcut, registers in Windows Installed Apps (`--uninstall`), and supports background Windows Startup (`--background` via `HKCU\...\Run`).

## 5. Current priority — everyday use
The current features give the user little reason to reopen Actions. Pick one recurring task and follow it from invocation through the result and return to work. Compare it with the usual shortcut or app. The strongest signal is choosing Actions again when the task recurs.

See [open questions](../../OPEN_QUESTIONS.md) for proposals and [experiments](../../EXPERIMENTS.md) for ways to test them.

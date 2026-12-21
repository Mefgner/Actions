# Actions for Windows

[UX — palette behavior](UX.md) · [UI — style & next steps](UI.md) · [Architecture](Architecture.md) · [ML & Speech](ML.md) · [Project log](Project_Log/README.md) · [Feature Guideline](ADDING_FEATURES.md)

First prototype of a command palette for Windows built with WPF (.NET 10 SDK for Windows).

[Product principles](ABSTRACT.md) · [Open questions](OPEN_QUESTIONS.md) · [Experiments](EXPERIMENTS.md)

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Actions.exe
```

**Tap left Alt twice** or press **Alt + Space** to open or hide the palette. Type immediately after opening. **Esc** dismisses Actions and returns focus to your previous window. You can turn off the double tap in **Settings**. Right Alt stays available for AltGr.

Choose **Double left Alt only** in Settings or the tray's **Shortcut** menu to free the chord. Selecting a chord again turns off the gesture until you enable its checkbox. Chords include `Alt + Space`, `Ctrl + Space` and `Ctrl + Alt + Space`. If another app uses the default chord, Actions tries `Ctrl + Alt + Space`. Launching the executable again shows the running instance. Choose **Quit Actions** from the tray to exit.

## Graphite 0.1

Switch between the main list and the three most recent unpinned built-in commands with `Ctrl + Tab`. Press `F1` or use the footer button to alternate between the effect of the selected command and keyboard hints.

With the field empty, use `←` or `→` to pick a file and `Enter` to see its actions. Press `Enter` again to copy it for pasting elsewhere. The shelf shows up to five supported local files from Windows Recent or, if none qualify, the latest files in Downloads. Turn the shelf off in Settings.

Use the pin button or `Ctrl + P` to pin or unpin a built-in command. The three quick slots fill any remaining space with frequent and recent commands. Right-click a file or use its hover menu for quick actions. Drag a file to another app to offer a copy.

## Installation & Windows Startup

Build the per-user Windows installer (`%LocalAppData%\Programs\Actions`, no admin rights required):

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
.\dist\ActionsSetup\ActionsSetup.exe
```

What **Actions Setup** does:
- Installs Actions, all `locales/*.json` overlays, and the compact local ML worker into `%LocalAppData%\Programs\Actions` (fully independent of the source repository).
- Lets you choose **offline multilingual voice input (Whisper)**: **Base (~57 MB, bundled offline default)**, **Small (~181 MB, best Russian & multilingual)**, or **Do not install voice input (0 MB, keyboard only)**, plus an **Auto-listen when Actions opens** toggle (cancels immediately on first keystroke; also toggleable anytime from the tray menu).
- Optionally adds **Start with Windows** (`HKCU\...\Run\Actions` with `--background` so it starts quietly in the tray on login). You can also toggle **Start with Windows** anytime from the system tray menu.
- Optionally creates a **Start Menu** shortcut (`Actions`).
- Registers Actions in **Windows Settings → Apps → Installed apps** for clean one-click uninstall (or run `Actions.exe --uninstall` / click **Uninstall** in `ActionsSetup.exe`).

## Language Model: English Core + Overlays

**English is the built-in primary language** for UI, the action catalog, search grammar, and the base ML vocabulary. Other languages (for example, [locales/ru.json](locales/ru.json)) are optional add-on overlays in `locales/*.json`:

- Switch UI language live from the tray menu (**Language → English / Русский**). Missing translations fall back cleanly to English.
- Search simultaneously understands English and all installed overlays in `locales/*.json` (including keyboard-layout recovery such as QWERTY ↔ ЙЦУКЕН).

## What to Try

- Type `sound` and use `↑` `↓` to pick one of the three results. Press `Enter` or click a row to confirm.
- Type `volume 35` (or relative: `louder`, `добавить громкости`, `decrease volume by 20`). Press `Enter` to enter adjustment mode, tweak with `←` `→` or direct digits `0–9`, then `Enter` to apply.
- Type math or conversions inline: `2 + 2 * 5`, `450 + 15%`, `20% of 3200`, `sqrt(144)`, `120 km to mi`, `2.5 gb to mb`, `0xff`, `#6744EB`, `uuid`. Press `Enter` to copy the answer directly to the clipboard.
- Type a link (`github.com`, `localhost:3000`, `https://...`) or an existing folder path (`%AppData%`, `C:\Windows`) to open it directly.
- Search the web with `? query`, `g query`, `yt query`, `wiki query`, or simply type any free-form query — configure your default search engine (Google, DuckDuckGo, Bing, Perplexity, YouTube, Wikipedia) in **Settings...** from the tray menu (or type `actions settings`).
- Try built-in actions (`browser`, `open downloads`, `calculator`, `notepad`, `task manager`, `lock pc`, `dark mode`, `clean clipboard`, `settings`, `microphone`, `mute sound`) or launch any installed Start Menu app by name.
- Try natural-language phrasing (`show my downloaded files`, `set speaker volume to 45 percent`, `хочу что-нибудь записать`) or voice input (`Alt + Space` auto-listens when installed; press `Ctrl + M` to start and stop, or hold it while speaking).
- Choose **Auto**, **Russian**, or **English** under **Settings → Speech language**. The **UI Language** setting controls the interface.

## Search & Local ML Worker

Instant fuzzy search in C# handles exact/prefix matches, Damerau–Levenshtein typos, multi-token abbreviations, keyboard-layout recovery, and negation guards. When a query has at least 4 characters and no strong lexical match (`Score < 0.88`), a local CPU MiniLM worker ranks intent candidates and merges them with lexical results (`Search.Merge`). Continuous typing updates roughly every 200 ms (or within 80 ms after a pause); stale responses are discarded.

At runtime, Actions runs a background Python 3.14 process ([suggest.py](suggest.py)) over stdio JSON with a compact ONNX copy of MiniLM auto-packed by [pack_model.py](pack_model.py) into `.model/` for English + installed `locales/*.json` scripts, using a lightweight built-in Unigram tokenizer (no heavy Rust `tokenizers` dependency). After 3 minutes of inactivity, the worker unloads automatically (**0 MB idle RAM in the tray**) and warms back up when the palette opens. Trained attention-head weights are included in [models/full_attention_741.npz](models/full_attention_741.npz). To pack the MiniLM encoder on a fresh clone, place `paraphrase-multilingual-MiniLM-L12-v2` (`model_quint8_avx2.onnx` + `tokenizer.json`) in `models/mini/` or point `ACTIONS_MINILM_DIR` to it and run `python -B pack_model.py`. Without Python or local model files, fuzzy search continues working on its own.

## Verification

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check .check | Out-Null
Get-Content .\.check\check.txt
```

This renders window snapshots into `.check/`, verifies English core + language overlays, fuzzy search, selection, and confirmation on stubbed handlers, and tests reading system volume without changing it.

To include live MiniLM CPU integration checks, replace `--check` with `--check-model`.

To run the headless end-to-end user scenario suite (`tests/scenarios.json`) through search, MiniLM, fusion, and relative-volume resolution with a compact `PASS`/`PARTIAL`/`FAIL` report:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-scenarios .check | Out-Null
Get-Content .\.check\scenarios.txt
```

To debug microphone levels, listen to recorded `raw.wav`/`processed.wav`, and inspect raw Whisper JSON output:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-voice .check\voice_debug | Out-Null
Get-Content .\.check\voice_debug\voice.txt
```

After quitting Actions from the tray, you can verify hotkey toggle and window lifecycle with:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-window .check\window.txt
Get-Content .\.check\window.txt
```

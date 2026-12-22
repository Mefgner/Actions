# Actions for Windows

A command palette for Windows 10 and 11. Press **Alt + Space**, type what you need and press Enter: open a file by part of its name, start a program, change the volume, switch the theme or calculate something. Then you are back where you were.

![Actions with frequent commands](images/home.png)

![Setting the volume by typing "volume 35"](images/volume.png)

## Download

**[Download ActionsSetup.exe](https://github.com/Mefgner/Actions/releases)** from the latest release. Nothing else has to be installed, and no administrator rights are needed.

- **Early version.** Expect rough edges. Tell us what you expected and what happened in [Issues](https://github.com/Mefgner/Actions/issues).
- **Windows warning.** The installer is not signed, so Windows may say that it protected your PC. Choose **More info**, then **Run anyway**. Smart App Control can block unsigned programs completely.
- **Voice input.** `ActionsSetup-Voice.exe` adds offline speech recognition. It is experimental and can misunderstand you. Both installers use the same folder, so the one you run last replaces the other.
- **Requirements.** 64-bit Windows 11, or Windows 10 version 1903 or later. So far it has been tried only on Windows 11.
- **Languages.** English and Russian.
- **Privacy.** Search and the language model run on your computer. Actions sends nothing by itself. A web search or a link opens in your browser.

To remove it, use **Windows Settings → Apps → Installed apps**.

## First steps

Tap left **Alt** twice or press **Alt + Space** to open or hide the palette, and type at once. **Esc** closes it and returns to your previous window.

Choose both shortcuts in **Actions Settings** (type `hotkeys` or use the tray). The primary one is a chord: `Alt`, `Ctrl`, `Ctrl + Alt` or `Ctrl + Shift` with `Space`. The other is a double tap of left `Alt`, `Ctrl`, `AltGr` or `Shift`. Either can be off. If another app uses the chord at startup, Actions tries `Ctrl + Alt + Space`. Launching the executable again shows the running instance. Choose **Quit Actions** from the tray to exit.

## The palette

The empty palette shows **Recent**, **Frequent** and **Pinned**. Press `Tab` to switch. Type part of a name to find a file, a program or a command in one list. Each row says what `Enter` will do.

`Enter` on a file opens its card with Copy file, Open file and Show in folder. `Esc` goes back. Files come from Windows Recent, Downloads, the desktop and Documents. Turn file search off in Settings.

Pin a file, program or command with the pin in its card, `Ctrl + P` or the right-click menu. Drag a file to another app to offer a copy. Press `F1` or use the footer button to alternate between the effect of the selected action and keyboard hints.

## Setup

What **Actions Setup** does:
- Installs Actions, all `locales/*.json` overlays, and the compact local ML worker with its own Python into `%LocalAppData%\Programs\Actions` (fully independent of the source repository).
- Offers offline voice input only in a package built with `-WithVoice`, which is written to `dist\ActionsSetup-Voice`. The default app and package [leave it out](Project_Log/models.md#2026-12-22--voice-input-left-out-of-the-build).
- Optionally adds **Start with Windows** (`HKCU\...\Run\Actions` with `--background` so it starts quietly in the tray on login). You can also toggle **Start with Windows** anytime from the system tray menu.
- Optionally creates a **Start Menu** shortcut (`Actions`).
- Registers Actions in **Windows Settings → Apps → Installed apps** for clean one-click uninstall (or run `Actions.exe --uninstall` / click **Uninstall** in `ActionsSetup.exe`).

## Language Model: English Core + Overlays

**English is the built-in primary language** for UI, the action catalog, search grammar, and the base ML vocabulary. Other languages (for example, [locales/ru.json](locales/ru.json)) are optional add-on overlays in `locales/*.json`:

- Switch UI language live from the tray menu (**Language → English / Русский**). Missing translations fall back cleanly to English.
- Search simultaneously understands English and all installed overlays in `locales/*.json` (including keyboard-layout recovery such as QWERTY ↔ ЙЦУКЕН).

## What to Try

- Type part of a filename from Downloads or Documents, press `Enter`, then `Enter` again to copy the file for pasting elsewhere.
- Type `sound` and use `↑` `↓` to pick one of the three results. Press `Enter` or click a row to confirm.
- Type `volume 35` (or relative: `louder`, `добавить громкости`, `decrease volume by 20`). Press `Enter` to apply, or `Tab` to open the slider first. The slider changes the volume as it moves.
- Type math or conversions inline: `2 + 2 * 5`, `450 + 15%`, `20% of 3200`, `sqrt(144)`, `120 km to mi`, `2.5 gb to mb`, `0xff`, `#6744EB`, `uuid`. Words before the formula are fine: `calculate 2+2`. Press `Enter` to copy the answer directly to the clipboard.
- Type a link (`github.com`, `localhost:3000`, `https://...`) or an existing folder path (`%AppData%`, `C:\Windows`) to open it directly.
- Search the web with `? query`, `g query`, `yt query`, `wiki query`, or simply type any free-form query — configure your default search engine (Google, DuckDuckGo, Bing, Perplexity, YouTube, Wikipedia) in **Settings...** from the tray menu (or type `actions settings`).
- Try built-in actions (`browser`, `open downloads`, `calculator`, `notepad`, `task manager`, `lock pc`, `dark mode`, `clean clipboard`, `settings`, `microphone`, `mute sound`) or launch any installed Start Menu app by name.
- Try natural-language phrasing (`show my downloaded files`, `set speaker volume to 45 percent`, `хочу что-нибудь записать`).

## Search & Local ML Worker

Instant fuzzy search in C# handles exact/prefix matches, Damerau–Levenshtein typos, multi-token abbreviations, keyboard-layout recovery, and negation guards. When a query has at least 4 characters and no strong lexical match (`Score < 0.88`), a local CPU MiniLM worker ranks intent candidates and merges them with lexical results (`Search.Merge`). Continuous typing updates roughly every 200 ms (or within 80 ms after a pause); stale responses are discarded.

At runtime, Actions runs a background Python 3.14 process ([suggest.py](suggest.py)) over stdio JSON. It uses a MiniLM fine-tuned for these commands and a small built-in tokenizer, so it needs only `numpy` and `onnxruntime`. After 3 minutes of inactivity, the worker unloads automatically (**0 MB idle RAM in the tray**) and warms back up when the palette opens. The model is not in Git. [Building from source](#build-from-source) explains how to add it. Without Python or model files, fuzzy search continues working on its own.

## Build from source

You need the .NET 10 SDK. The language model also needs Python 3.14.

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Actions.exe
```

This already gives a working palette with fuzzy search. To add the language model, unpack `intent-model.zip` from a [release](https://github.com/Mefgner/Actions/releases) into `.model\intent`, then download the pinned libraries:

```powershell
python prepare_python.py
```

After both steps you can also build the installer. It downloads the .NET runtime from nuget.org and writes `dist\ActionsSetup\ActionsSetup.exe`.

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
```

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

In a build with `-p:Voice=true`, to debug microphone levels, listen to recorded `raw.wav`/`processed.wav`, and inspect raw Whisper JSON output:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-voice .check\voice_debug | Out-Null
Get-Content .\.check\voice_debug\voice.txt
```

After quitting Actions from the tray, you can verify hotkey toggle and window lifecycle with:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-window .check\window.txt
Get-Content .\.check\window.txt
```

## Documentation

- **Product:** [principles](ABSTRACT.md), [palette behavior](UX.md), [visual style](UI.md), [project log](Project_Log/README.md), [open questions](OPEN_QUESTIONS.md) and [experiments](EXPERIMENTS.md).
- **Code:** [architecture](Architecture.md), [module map](MODULES.md), [ML and speech](ML.md) and [adding a feature](ADDING_FEATURES.md).

## Licence

[MIT](LICENSE). The installer includes other components under [their own licences](THIRD-PARTY-NOTICES.md).

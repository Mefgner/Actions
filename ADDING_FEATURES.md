# Actions · Feature & Extension Guideline

This guide is designed so that even small, low-cost AI models (e.g., GPT Luna, Gemini Hydrogen / Helium, Flash-Lite) can safely add actions, languages, and features without breaking UX invariants or scattering edits across files.

> [!IMPORTANT]
> **Agent communication language:** Code, comments, and documentation in `apps/Actions` are **English-first**, **not** your conversation with the user. Always reply to the user in the language they write in (e.g., Russian if the user writes in Russian) — never slip into English in your chat replies just because the files and docs are in English.

**Core language principle:** **English is the built-in core** of the app (UI defaults, action catalog, search grammar, base ML vocabulary). Every other language (`ru`, `uk`, `de`, `pl`, etc.) is an independent overlay in `locales/<lang>.json`.

---

## 1. File Map

| File | Responsibility | Edit when... |
|---|---|---|
| `ActionCatalog.cs` | **Single declarative action registry (English only)** | Almost always — adding/changing any action |
| `locales/<lang>.json` | Language overlays (UI strings, aliases, grammar, keyboard layout, ML `scriptChars`) | Translating a new action or adding a language |
| `Localization.cs` | Loads `locales/*.json`, switches UI language, persists `.settings.json` | Almost never |
| `WindowsActions.cs` | OS execution primitives (Shell, `.exe`, Core Audio) | Only when a new Windows API/COM helper is needed |
| `Artwork.xaml` | 32×32 vector icons (`DrawingImage`) | Only when no existing icon fits |
| `Search.cs` | Fuzzy search, overlay layout recovery, blocking guards, ML fusion | Only when changing search ranking or new argument types |
| `InlineTools.cs` | Zero-dependency math formula parser & unit/hex/color/UUID converters | When adding inline calculators or converters |
| `WebTools.cs` | Search engine presets, URL & local path detection | When adding search engines or URL rules |
| `AppIndex.cs` | Lightweight Start Menu `.lnk` app launcher index | Rarely |
| `SettingsWindow.xaml(.cs)` | Compact settings dialog (shortcut, language, search engine, startup, mic/voice) | When adding user-facing settings |
| `Palette.xaml` | Window layout (English defaults), typography, shadow, slider | Only for visual/layout changes |
| `Palette.xaml.cs` | Keyboard handling, focus restore, debounce, parameter editor | Only for new interaction mechanics |
| `LocalModel.cs` | Python worker lifecycle, warm-up, 3-min idle unload | Rarely — protocol or timeout changes |
| `VoiceCapture.cs` + `LocalWhisper.cs` + `VoiceDiagnostics.cs` | Optional offline Whisper voice input (WinMM capture + `whisper-server.exe` + `--check-voice`) | Only when changing voice UX or ASR runtime |
| `UsageHistory.cs` | Frecency top-3 home ranking & `↑` query recall (`history.json`) | Rarely |
| `ThemeManager.cs` | `System (Auto)` / `Light` / `Dark` dynamic WPF brush palette | When adding themed UI colors |
| `ShortcutPresets.cs` | Global hotkey presets (`Alt+Space`, `Ctrl+Space`, `Ctrl+Alt+Space`) & fallback order | Rarely |
| `StartupManager.cs` | Per-user Windows Startup (`HKCU\...\Run`) and self-uninstall helpers | Rarely |
| `DECISIONS.md` | Settled product, UX, ML, and architecture decisions | Update whenever a major design decision changes |
| `Installer/` + `build-installer.ps1` | Native WPF `ActionsSetup` installer packaging into `dist\ActionsSetup\` | Only when changing install payload or setup UI |
| `suggest.py` | Lightweight CPU MiniLM worker (reads `locales/*.json` automatically) | Enabling a newly supported trained ML command |
| `pack_model.py` | Auto-packs compact ONNX + `vocab.tsv` into `.model/` | Rarely |
| `Checks.cs` | Automated checks (`--check`, `--check-model`, `--check-window`) | **Always** — add tests for every new feature |
| `ScenarioChecks.cs` + `tests/scenarios.json` | Headless end-to-end scenario suite (`--check-scenarios`) | When adding/changing actions, aliases, ranking, or ML flows |

**Do NOT edit** during routine feature tasks: `App.xaml`, `app.manifest`, `Localization.cs`, or `models/full_attention_741.npz`.

---

## 2. Hard Invariants (MUST / MUST NOT)

1. **Reply in the user's language.** Keep code and docs in English, but never switch your chat responses to English when the user communicates in another language.
2. **English core, non-English in `locales/*.json` only.** Never hardcode non-English strings inside `.cs`, `.xaml`, or `.py`.
3. **No auto-execution.** An action runs only on explicit `Enter` or row click.
4. **Max 3 results; clean empty state.** Return at most 3 items. Irrelevant queries and negations (`not ...`, `close ...`, `не ...`) must return an empty list.
5. **Correct focus restoration.**
   - Launches a window/app/folder/settings → `RestoreFocus: false`.
   - Applies a background setting (audio, brightness, clipboard) → `RestoreFocus: true`.
6. **Never attach `Effect` to a container holding text.** In `Palette.xaml`, `DropShadowEffect` must stay on an empty sibling `<Border>` behind `Surface` (`RenderOptions.ClearTypeHint="Enabled"`).
7. **Never block the UI thread.** Any slow work (ML, disk, network) must run asynchronously with `CancellationToken`.
8. **No unrequested dependencies.** Do not add NuGet packages or heavy Python libraries without explicit approval.
9. **Single source of truth.** Never duplicate `switch (item.Id)` blocks across `Palette.xaml.cs`, `Search.cs`, and `WindowsActions.cs` — declare behavior on `ActionSpec` in `ActionCatalog.cs`. For adjustable settings like Volume/Brightness, keep **one** command with `IncreaseAliases`/`DecreaseAliases` and `ModelIncreaseCommand`/`ModelDecreaseCommand` instead of separate Up/Down commands.
10. **Theme-safe UI.** Use `{DynamicResource ...}` brushes from `ThemeManager.cs` instead of hardcoded Light-only colors in `Palette.xaml` and `SettingsWindow.xaml`.
11. **Rare, intentional doc sync.** Do not churn docs on trivial fixes, but whenever a completed task changes a settled decision, user flow, module map, or ML/voice setup, briefly update the matching doc (`DECISIONS.md`, `UX.md`, `UI.md`, `Architecture.md`, `ML.md`, `README.md`) as noted in [AGENTS.md](AGENTS.md).

---

## 3. Recipe A: Add a Simple Action (90% of Tasks)

Example: add **Task Manager** (`Taskmgr.exe`).

### Step 1. Add enum value in `ActionCatalog.cs`
```csharp
internal enum Command
{
    ...,
    Unmute,
    TaskManager
}
```

### Step 2. Add one `ActionSpec` entry (English) to `ActionCatalog.All`
```csharp
        new(
            Id: Command.TaskManager,
            Title: "Task Manager",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["task manager", "taskmgr", "processes"],
            Run: _ => WindowsActions.OpenSystemApp("Taskmgr.exe")),
```

Available helpers in `WindowsActions`:
- `WindowsActions.OpenSystemApp("calc.exe")` — launches from `System32`
- `WindowsActions.OpenShellTarget("ms-settings:display")` — URI, folder, or shell target
- `WindowsActions.OpenDownloads()` — system Downloads folder
- `WindowsActions.SetVolume(int)` / `WindowsActions.SetMute(bool)` — Core Audio

Available icon keys in `Artwork.xaml`:
`Folder`, `Speaker`, `Mute`, `Calc`, `Note`, `Settings`, `Mic`.

### Step 3 (Optional). Add translations/aliases in `locales/*.json`
For example, under `"actions"` in `locales/ru.json`:
```json
    "TaskManager": {
      "title": "Диспетчер задач",
      "kind": "Система",
      "defaultVerb": "Открыть",
      "aliases": ["диспетчер задач", "процессы"]
    }
```
If omitted from a locale file, the action still displays cleanly in English.

### Step 4. Add a check in `Checks.cs`
In the English core block of `Checks.Run`:
```csharp
Check(Search.Find("task manager").First().Id == Command.TaskManager, "en task manager");
```

### Step 5. Build and run verification (Section 8).

---

## 4. Recipe B: Add a 0–100% Parameterized Action

1. Set these fields on `ActionSpec` in `ActionCatalog.cs`:
   - `SupportsPercent: true`
   - `DefaultVerb: "Adjust"`
   - `ParameterVerb: "Apply"`
   - `RestoreFocus: true`
   - `Run: item => ...` (use `item.Percent!.Value`).
2. If the action needs to read its current value (like `ReadVolume`), add an optional `Func<int>? ReadPercent` property on `ActionSpec` instead of hardcoding `if (item.Id == ...)` in `Palette.xaml.cs`.
3. Add checks in `Checks.cs` for valid values (`35`), boundaries (`0`, `100`), and invalid values (`101`, `-1`).

---

## 5. Recipe C: Add a Vector Icon in `Artwork.xaml`

1. Copy the closest `<DrawingImage x:Key="...">` block in `Artwork.xaml`.
2. Keep the transparent `32×32` canvas (`Geometry="M0,0 H32 V32 H0Z"`).
3. Use the shared rounded tile `M10,1 L22,1 Q31,1 31,10 L31,22 Q31,31 22,31 L10,31 Q1,31 1,22 L1,10 Q1,1 10,1Z` with a linear gradient and a crisp white glyph inside.
4. Inspect `.check/*.png` after running `--check`.

---

## 6. Recipe D: Wire an Action to the Local ML Model

Trained labels in `full_attention_741.npz`:
- Objects: `AUDIO`, `BRIGHTNESS`, `BROWSER`, `CALCULATOR`, `DOWNLOADS`, `EDITOR`, `MIC`, `SETTINGS`
- Actions: `OPEN`, `CLOSE`, `MINIMIZE`, `MUTE`, `UNMUTE`, `INCREASE`, `DECREASE`, `SET`

If the desired `ACTION_OBJECT` pair already exists in the trained model (e.g., `OPEN_BROWSER` or `SET_BRIGHTNESS`):
1. Set `ModelCommand: "OPEN_BROWSER"` on its `ActionSpec` in `ActionCatalog.cs`.
2. Add `"OPEN_BROWSER"` to `SUPPORTED` in `suggest.py`.
3. Add positive and negative/rejection tests in `Checks.CheckModel`.

---

## 7. Recipe E: Add a New Language (1 JSON File, 0 Code Changes)

To add e.g. Ukrainian (`uk`), German (`de`), or Polish (`pl`):
1. Copy `locales/ru.json` to `locales/<code>.json` (e.g., `locales/de.json`).
2. Update `"code"` (`"de"`) and `"name"` (`"Deutsch"`).
3. Translate `"ui"` and any `"actions"` entries (partial translations are valid; missing fields fall back to English).
4. Fill `"search"`:
   - `leadingVerbs`, `blockingWords`, `negationWords`, `invalidNumberWords`, `trailingPrepositions`;
   - `charFold` (optional character folding, e.g. `{}` or `{"ß": "ss"}`);
   - `keyboardLayout` (optional — must be exactly 32 chars aligned to QWERTY `qwertyuiop[]asdfghjkl;'zxcvbnm,.`, otherwise `null`);
   - `scriptChars` (extra non-ASCII characters for MiniLM vocab packing, e.g. `"ÄÖÜäöüß"`).
5. Done — the language appears in the tray `Language` menu, joins fuzzy search automatically, and `suggest.py` automatically repacks `.model/mini_runtime.onnx` on next launch.

---

## 8. Mandatory Verification (Definition of Done)

Run from `apps/Actions` in PowerShell:

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Actions.exe --check .check | Out-Null
Get-Content .\.check\check.txt
.\bin\Release\net10.0-windows\Actions.exe --check-model .check | Out-Null
Get-Content .\.check\check.txt
.\bin\Release\net10.0-windows\Actions.exe --check-scenarios .check | Out-Null
Get-Content .\.check\scenarios.txt
```

When no running Actions instance is open in the tray, also run:

```powershell
.\bin\Release\net10.0-windows\Actions.exe --check-window .check\window.txt
Get-Content .\.check\window.txt
```

A task is complete only when:
- `dotnet build -c Release` succeeds with `0 Warning(s)` and `0 Error(s)`.
- `check.txt` reports `OK - ... MiniLM CPU integration OK.`
- All new tests in `Checks.cs` pass.

---

## 9. Prompt Template for Small / Cheap Models

Copy and fill in `<task>`:

> Read `apps/Actions/ADDING_FEATURES.md` and follow its rules and recipes strictly.
> Task: `<one sentence describing what to add>`.
> Keep code and docs English-first (non-English only in `locales/*.json`), **but reply to me in the same language I am writing in**. Do not add dependencies.
> Finish by running `dotnet build -c Release`, `--check`, and `--check-model`, and show the contents of `check.txt`.

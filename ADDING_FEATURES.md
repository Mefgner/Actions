# Actions · Feature & Extension Guideline

This guide keeps additions localized and consistent so contributors and AI agents can safely add actions, languages, and features without breaking UX invariants or scattering edits across files.

**Core language principle:** **English is the built-in core** of the app (UI defaults, action catalog, search grammar, base ML vocabulary). Every other language (`ru`, `uk`, `de`, `pl`, etc.) is an independent overlay in `locales/<lang>.json`.

---

## 1. Where to edit

Look up a module in the generated [module map](MODULES.md), then read the `<remarks>` above its main type. [Architecture](Architecture.md) explains what belongs in `Core/` and what stays in the app.

| Task | Edit |
|---|---|
| Add or change an action | `Core/ActionCatalog.cs`, `locales/*.json` |
| Call a new Windows API from an action | `Core/IDesktop.cs`, `WindowsActions.cs` |
| Add a UI string | `UiStrings` in `Core/Localization.cs`, `locales/*.json` |
| Change matching, ranking or number arguments | `Core/Search.cs` |
| Add a calculator format or converter | `Core/InlineTools.cs` |
| Add a user preference | `Core/UserSettings.cs`, `SettingsWindow.xaml(.cs)` |
| Enable a trained model command | `Core/ActionCatalog.cs`, `suggest.py` |
| Test any feature | `Checks.cs`, and `tests/scenarios.json` for search and model changes |

**Do NOT edit** during routine feature tasks: `App.xaml` or `app.manifest`.

---

## 2. Hard Invariants (MUST / MUST NOT)

1. **Reply in the user's language.** Keep code and docs in English, but never switch your chat responses to English when the user communicates in another language.
2. **English core, non-English in `locales/*.json` only.** Never hardcode non-English strings inside `.cs`, `.xaml`, or `.py`.
3. **No auto-execution.** Require Enter, a row click or a menu choice. The only exception is a harmless value that follows its slider, such as volume. Describe the effect in `ActionSpec.Effect` and localize it via `actions.<id>.effect`.
4. **Max 3 commands and programs, then max 5 files; clean empty state.** Irrelevant queries and negations (`not ...`, `close ...`, `не ...`) must return an empty list.
5. **Correct focus restoration.**
   - Launches a window/app/folder/settings → `RestoreFocus: false`.
   - Applies a background setting (audio, brightness, clipboard) → `RestoreFocus: true`.
6. **Never attach `Effect` to a container holding text.** In `Palette.xaml`, `DropShadowEffect` must stay on an empty sibling `<Border>` behind `Surface` (`RenderOptions.ClearTypeHint="Enabled"`).
7. **Never block the UI thread.** Any slow work (ML, disk, network) must run asynchronously with `CancellationToken`.
8. **No unrequested dependencies.** Do not add NuGet packages or heavy Python libraries without explicit approval.
9. **Single source of truth.** Never duplicate `switch (item.Id)` blocks across `Palette.xaml.cs`, `Search.cs`, and `WindowsActions.cs` — declare behavior on `ActionSpec` in `Core/ActionCatalog.cs`. For adjustable settings like Volume/Brightness, keep **one** command with `IncreaseAliases`/`DecreaseAliases` and `ModelIncreaseCommand`/`ModelDecreaseCommand` instead of separate Up/Down commands.
10. **Theme-safe UI.** Use `{DynamicResource ...}` brushes from `ThemeManager.cs` instead of hardcoded Light-only colors in `Palette.xaml` and `SettingsWindow.xaml`.
11. **Documentation.** Follow the [project log and document ownership rules](AGENTS.md#3-project-log). Record confirmed decisions during discussion. Update the relevant specifications when behavior changes.

---

## 3. Recipe A: Add a Simple Action (90% of Tasks)

Example: add **Task Manager** (`Taskmgr.exe`).

### Step 1. Add enum value in `Core/ActionCatalog.cs`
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
            Run: (os, _) => os.OpenSystemApp("Taskmgr.exe")),
```

`os` is [IDesktop](Core/IDesktop.cs). Its calls include:
- `os.OpenSystemApp("calc.exe")` — launches from `System32`
- `os.OpenShellTarget("ms-settings:display")` — URI, folder, or shell target
- `os.OpenDownloads()` — system Downloads folder
- `os.SetVolume(int)` / `os.SetMute(bool)` — Core Audio

Example icon keys in `GraphiteIcons.cs` include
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

If the object alone is no request ("screen" for Lock PC), set `NeedsVerb: true` on the spec. A query must then contain the first word of some alias, so start every alias with the verb.

### Step 4. Add a check in `Checks.cs`
In the English core block of `Checks.Run`:
```csharp
Check(Search.Find("task manager").First().Id == Command.TaskManager, "en task manager");
```

### Step 5. Build and run verification (Section 8).

---

## 4. Recipe B: Add a 0–100% Parameterized Action

1. Set these fields on `ActionSpec` in `Core/ActionCatalog.cs`:
   - `SupportsPercent: true`
   - `DefaultVerb: "Adjust"`
   - `ParameterVerb: "Apply"`
   - `RestoreFocus: true`
   - `Run: (os, item) => ...` (use `item.Percent!.Value`).
2. If the action needs to read its current value (like `ReadVolume`), add an optional `Func<int>? ReadPercent` property on `ActionSpec` instead of hardcoding `if (item.Id == ...)` in `Palette.xaml.cs`.
3. Add checks in `Checks.cs` for valid values (`35`), boundaries (`0`, `100`), and invalid values (`101`, `-1`).

---

## 5. Recipe C · Add a command icon

1. Reuse an existing glyph or add an `Icon(...)` geometry in `GraphiteIcons.cs` on the same 24-unit grid.
2. Use the key in the action spec. The palette supplies the shared stroke and theme color.
3. Check both themes in the images generated by `--check`.

---

## 6. Recipe D: Wire an Action to the Local ML Model

Trained labels, listed in `.model/intent/labels.json`:
- Objects: `AUDIO`, `BRIGHTNESS`, `BROWSER`, `CALCULATOR`, `DOWNLOADS`, `EDITOR`, `MIC`, `SETTINGS`, `OTHER_OBJ`
- Actions: `OPEN`, `CLOSE`, `MINIMIZE`, `MUTE`, `UNMUTE`, `INCREASE`, `DECREASE`, `SET`, `OTHER_ACT`

If the desired `ACTION_OBJECT` pair already exists in the trained model (e.g., `SET_BRIGHTNESS`; `OPEN_BROWSER` is already wired):
1. Set `ModelCommand: "<ACTION_OBJECT>"` on its `ActionSpec` in `Core/ActionCatalog.cs`.
2. Add `"<ACTION_OBJECT>"` to `SUPPORTED` in `suggest.py`.
3. Add positive and negative/rejection tests in `Checks.CheckModel`.

---

## 7. Recipe E: Add a New Language (1 JSON File, 0 Code Changes)

To add e.g. Ukrainian (`uk`), German (`de`), or Polish (`pl`):
1. Copy `locales/ru.json` to `locales/<code>.json` (e.g., `locales/de.json`).
2. Update `"code"` (`"de"`) and `"name"` (`"Deutsch"`).
3. Translate `"ui"` and any `"actions"` entries (partial translations are valid; missing fields fall back to English).
4. Fill `"search"`:
   - `leadingVerbs`, `blockingWords`, `negationWords`, `invalidNumberWords`, `trailingPrepositions`;
   - `appAliases` (custom app name aliases), `questionPrefixes` (question starters ignored as commands), `semanticExamples` (locale phrasing hints);
   - `formulaPrefixes` (words before a formula, such as "calculate" or "how much is");
   - `transliteration` (optional: one letter of the script to Latin, so users can spell Latin app names in it);
   - `hiddenApps` (optional: parts of shortcut names to skip, such as "uninstall");
   - `charFold` (optional character folding, e.g. `{}` or `{"ß": "ss"}`);
   - `keyboardLayout` (optional — must be exactly 32 chars aligned to QWERTY `qwertyuiop[]asdfghjkl;'zxcvbnm,.`, otherwise `null`).
5. Done — the language appears in the tray `Language` menu, and joins fuzzy search automatically. Natural-language requests in a language other than English or Russian need a [retrained model](ML.md#setting-up-the-model).

---

## 8. Mandatory Verification (Definition of Done)

Run from the repository root in PowerShell:

```powershell
python tools/structure.py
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
- `python tools/structure.py` prints `OK`. It also refreshes [MODULES.md](MODULES.md).
- `dotnet build -c Release` succeeds with `0 Warning(s)` and `0 Error(s)`.
- `check.txt` reports `OK`. (When Python and model files are installed, run `--check-model` and `--check-scenarios` and expect `MiniLM CPU integration OK` and no `FAIL`/`PARTIAL` in `scenarios.txt`.)
- All new tests in `Checks.cs` pass.

---

## 9. Prompt Template for Small / Cheap Models

Copy and fill in `<task>`:

> Read `AGENTS.md` and `ADDING_FEATURES.md` in the Actions repository and follow its rules and recipes strictly.
> Task: `<one sentence describing what to add>`.
> Stay within: `<files or modules>`. If the task needs more, say why before editing them.
> Done when: `<an observable result, agreed before the change>`.
> Keep code and docs English-first (non-English only in `locales/*.json`), **but reply to me in the same language I am writing in**. Do not add dependencies.
> Finish by running `python tools/structure.py`, `dotnet build -c Release`, and `--check` (plus `--check-model` and `--check-scenarios` when model files are installed), and show the contents of `check.txt` and `scenarios.txt`.

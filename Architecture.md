# Actions · Architecture

Actions is a standalone Windows app in C# (.NET 10, zero NuGet dependencies). A Python intent worker runs beside it and unloads after three idle minutes. A build with `-p:Voice=true` adds the native `whisper.cpp` server. **English is the built-in core.** Other languages are overlays in `locales/*.json`.

## Layers

| Layer | Holds | May use |
| --- | --- | --- |
| `Core/` | Search, action catalog, languages, inline tools, usage history, settings | Plain .NET |
| App (repository root) | WPF windows, Windows APIs, voice, model process, checks | Core, WPF, Windows |

Dependencies point from the app to Core. `Core/Actions.Core.csproj` targets plain `net10.0`, so the compiler rejects WPF or a reference to the app. Process, registry and native calls would compile there, so `python tools/structure.py --check` rejects them. It also rejects dependency cycles in either layer.

**Crossing the boundary.** Core asks for effects through [IDesktop](Core/IDesktop.cs), which [WindowsActions](WindowsActions.cs) implements. The app passes in what it discovers, as [StartMenu](StartMenu.cs) does for installed apps. When Core changes something others depend on, it raises an event.

## Finding code

The [module map](MODULES.md) lists every module with its purpose and dependencies. It is generated from the source, so never edit it by hand.

Each module describes itself above its main type. `<summary>` says what it is for. `<remarks>` holds only what the code does not show, such as a hidden order or a costly mistake. Leave it out when there is nothing to warn about. Names in the summary should match the words people use to describe a problem, because agents find files by searching.

## Growing

- Put logic in Core when it can work on plain inputs and outputs. Keep Windows and WPF code thin.
- Split a file when a part has its own purpose and can be tested alone. The structure check prints a note above 800 lines.
- Core stays one project until a second app needs a part of it.

## Outside the C# app

- [suggest.py](suggest.py) serves the fine-tuned intent model from `.model/intent/`, which [prepare_model.py](prepare_model.py) writes. The installer packages both. See [ML](ML.md).
- [Installer/](Installer/ActionsSetup.csproj) and [build-installer.ps1](build-installer.ps1) produce the per-user `ActionsSetup.exe`. The script publishes Actions with its own .NET. Setup targets .NET Framework 4.8, so newer .NET APIs do not compile there.
- Voice input sits in `*.Voice.cs`, `VoiceCapture.cs`, `VoiceDiagnostics.cs` and `LocalWhisper.cs`. `Actions.csproj` leaves them out by default, and partial methods connect them when present.
- Settings, pins and history live in `%LocalAppData%\Actions`.

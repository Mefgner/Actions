# Actions · Architecture

The prototype consists of a C# / WPF desktop app and a local background Python worker running a compact copy of MiniLM on CPU. **English is the built-in core**; all other languages are additive overlays in `locales/*.json`.

1. [App.xaml.cs](App.xaml.cs) registers the global hotkey (`Alt + Space` by default with fallback and tray selector via [ShortcutPresets.cs](ShortcutPresets.cs)), enforces single-instance activation, manages the system tray icon (including live `Shortcut` and `Language` switching and `Start with Windows`), and warms up the local model.
2. [ActionCatalog.cs](ActionCatalog.cs) is the single declarative registry of actions (English core: title, kind, verbs, aliases, icon key, optional ML command mapping, focus-return policy, percent-parameter flag, and execution delegate).
3. [Localization.cs](Localization.cs) loads overlays from `locales/*.json` (such as [locales/ru.json](locales/ru.json)), resolves UI strings with automatic English fallback, persists the selected UI language in `.settings.json`, and feeds all overlay aliases and search grammar into `Search`.
4. [Palette.xaml.cs](Palette.xaml.cs) handles keyboard navigation, debounced refresh, live parameter editing, and asynchronous merging of ML intent predictions without blocking the UI thread. Stale async responses are discarded.
5. [Search.cs](Search.cs) combines instant fuzzy search (exact, prefix, word-prefix, multi-token abbreviations, Damerau–Levenshtein typos, overlay keyboard-layout recovery, negation/blocking guards, and percentage extraction) with ML intent fusion (`Search.Merge`).
6. [LocalModel.cs](LocalModel.cs) talks to [suggest.py](suggest.py) over stdio JSON and automatically unloads the worker after 3 minutes of inactivity (`0 MB` idle tray RAM). [pack_model.py](pack_model.py) builds a compact `.model/mini_runtime.onnx` + `vocab.tsv` + `manifest.json` tailored to English + installed `locales/*.json` scripts.
7. [WindowsActions.cs](WindowsActions.cs) provides clean OS execution primitives: known folders, system executables, `ms-settings:` URIs, and Windows Core Audio (`IAudioEndpointVolume`).

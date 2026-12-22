# Actions · Open questions

These proposals are open. Record confirmed choices immediately in the [project log](Project_Log/README.md) and remove resolved or obsolete entries here.

- **What earns repeat use?** Compare a recurring task with the usual shortcut in the [everyday use trial](EXPERIMENTS.md#everyday-use). Record when the user chooses another tool and why.
- **Should finding things come before running commands?** The user leans towards yes: people press a control for simple switches and type to find files, apps and messages. Commands would stay as a secondary service. The [interaction test](Project_Log/product.md#2026-12-22--question-the-interaction-first) is accepted. Still open is whether file search becomes the main purpose.
- **What is the smallest useful step towards [file sets](Project_Log/product.md#2026-12-22--file-sets-by-description)?** Proposed order: find files by name and drag several at once, then save a named set by hand, then suggest a set from a description. First count how often the user drags files into another app during a week.
- **Which quick actions are worth adding?** Check demand for a brightness slider, tray timers (`timer 5m`, `timer 25m` with a Windows notification) or emptying the Recycle Bin with an item count and size preview. For brightness, check WMI on laptops and DDC/CI via `dxva2.dll` on external monitors. The relative slider and brightness labels already offer a starting point.
- **When do we need a planner?** Find a sequence worth repeating and try [manual composition](EXPERIMENTS.md#composing-actions). Compare [argument extraction and catalog matching](EXPERIMENTS.md#when-to-revisit-the-model) with a [small decoder](EXPERIMENTS.md#planning-with-a-small-decoder) if simpler methods fall short.
- **Would extra computation pay off?** Compare [decoder steps](EXPERIMENTS.md#decoder-test-time-compute) by correct plans and CPU latency before adding delay to everyday requests.
- **Should Actions understand spoken numbers and arithmetic?** “Два плюс два” and “15 процентов от 200” find nothing even when typed. Speech recognition can also write numbers as words, as in “громкость тридцать пять”.
- **How should people obtain the installer?** Consider GitHub Releases for `ActionsSetup.exe` when distribution beyond local builds is needed.

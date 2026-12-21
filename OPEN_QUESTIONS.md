# Actions · Open questions

These proposals are open. Record confirmed choices immediately in the [project log](Project_Log/README.md) and remove resolved or obsolete entries here.

- **What earns repeat use?** Compare a recurring task with the usual shortcut in the [everyday use trial](EXPERIMENTS.md#everyday-use). Record when the user chooses another tool and why.
- **Which quick actions are worth adding?** Check demand for a brightness slider, tray timers (`timer 5m`, `timer 25m` with a Windows notification) or emptying the Recycle Bin with an item count and size preview. For brightness, check WMI on laptops and DDC/CI via `dxva2.dll` on external monitors. The relative slider and brightness labels already offer a starting point.
- **Which model should replace MiniLM, if any?** The [migration scope](Project_Log/models.md#migration-scope) sets the constraints. Granite variants remain experimental. Compare a candidate with the current worker on the same scenarios.
- **When do we need a planner?** Find a sequence worth repeating and try [manual composition](EXPERIMENTS.md#composing-actions). Compare [argument extraction and catalog matching](EXPERIMENTS.md#when-to-revisit-the-model) with a [small decoder](EXPERIMENTS.md#planning-with-a-small-decoder) if simpler methods fall short.
- **Would extra computation pay off?** Compare [decoder steps](EXPERIMENTS.md#decoder-test-time-compute) by correct plans and CPU latency before adding delay to everyday requests.
- **Which control holds to talk, and when does automatic mode stop?** The [three recording modes](Project_Log/product.md#2026-12-22--three-ways-to-record) are accepted. The proposal is `Ctrl + M` and the microphone button for both manual modes: a tap toggles, a hold records until release. Automatic mode can still cut a command at a pause, so compare a longer silence threshold.
- **Should Actions listen to raw or processed audio?** Windows noise suppression may clip quiet consonants, while raw audio keeps background noise and voices. Compare both in quiet, noise and voices with the [voice tools](ADDING_FEATURES.md#voice-comparison). The same report shows whether automatic stop works in noise.
- **Should Actions understand spoken numbers and arithmetic?** “Два плюс два” and “15 процентов от 200” find nothing even when typed. Parakeet writes some Russian numbers as words, so “громкость тридцать пять” may also fail.
- **How should people obtain the installer?** Consider GitHub Releases for `ActionsSetup.exe` when distribution beyond local builds is needed.

# Actions · Current work

Unfinished work only. Follow the [update rules](AGENTS.md#4-current-work). Last updated 2026-12-22.

## Voice engine comparison, paused

- **Paused.** Do not continue until the user [reopens voice work](Project_Log/models.md#2026-12-22--voice-engine-work-paused).
- **Ready.** Hints, recorder, comparison and engine checks work. See the [log](Project_Log/models.md#2026-12-22--voice-comparison-tools). The recorder was tested with silence only, not with speech.
- **To resume.**
  1. Merge `main`, then record phrases with the [voice tools](ADDING_FEATURES.md#voice-comparison) in quiet, noise and with other voices.
  2. Compare engines and raw against processed audio by the suggested action.
  3. Decide with the user on engine, audio and delivery before changing the installer.
- **Smoke set.** `.check/voice-replay` on the user's computer holds seven Telegram voice messages. Do not choose an engine or tune hints from them.

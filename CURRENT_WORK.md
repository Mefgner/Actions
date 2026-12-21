# Actions · Current work

Unfinished work only. Follow the [update rules](AGENTS.md#4-current-work). Last updated 2026-12-22.

## Choose the voice engine

- **Goal.** Find which engine leads to the right action more often. Whisper stays the default. Branch `voice-input`, on top of `graphite-ui`. No installer, reinstall or push until the user decides.
- **Ready.** Hints, recorder, comparison and engine checks work. See the [log](Project_Log/models.md#2026-12-22--voice-comparison-tools). The recorder was tested with silence only, not with speech.
- **Try live.** Press and hold recording with `Ctrl + M` and the Voice pill passed automated checks only.
- **Waiting for the user.** They record 60 phrases into `.check/voice-set`: 40 in quiet, 10 in noise, 10 with other voices.
- **Next.**
  1. Run `--check-voice-set .check/voice-set` and read `comparison.md`. Look for weak first consonants in the current stream.
  2. Decide with the user on engine, raw or processed audio, and automatic stop. See [open questions](OPEN_QUESTIONS.md).
  3. If Parakeet stays, agree on delivery, then update installer and docs.
- **Smoke set.** `.check/voice-replay` holds seven Telegram voice messages. Do not choose an engine or tune hints from them.
- **Limits.** Keep the product on the current audio stream and leave Windows audio settings alone.

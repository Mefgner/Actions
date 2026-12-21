# Search, models and speech

[Project log](README.md) · [Current runtime and measurements](../ML.md)

## 2026-12-22 · Voice engine work paused

**Accepted · Pause.** Stop voice development for now. Optional Whisper input and the three recording modes stay in the app. The unfinished NVIDIA Parakeet engine, phrase recorder and engine comparison stay on the `voice-input` branch. The planned 60 recordings are cancelled.

- **Reason.** The user doubts that local speech recognition is good enough yet, and voice input has to be reliable to be useful. Keyboard use does not depend on it.
- **Evidence.** The engine comparison is unfinished. Seven test clips had weak initial consonants, probably from Windows noise suppression, so they cannot rank engines. In silence 73% of samples from the normal microphone path were zero, against 1% in raw mode.
- **Reopen when** a clearly better small model for mixed Russian and English appears, or the user misses voice input in daily use. Start with raw audio.

## 2026-12-22 · Voice comparison tools

- **Implemented · Vocabulary hints in the app.** Parakeet receives installed app names and file types and uses beam search. With about 70 hints, seven recordings changed only in `bdf` to `PDF` and `zip` to `ZIP`. Sixteen synthetic English phrases did not change. One character unknown to the model made the library ignore the whole list, so the worker removes such characters.
- **Implemented · Comparison by action.** The [voice tools](../ADDING_FEATURES.md#voice-comparison) record a phrase list and compare both engines by the suggested action. Engine switching, closing during recognition, idle unloading and quitting pass automated checks.
- **Finding · Microphone processing.** The user runs noise suppression in Windows, likely Voice Clarity. In a silent room 73% of samples from the current microphone path were zero, against 1% in WASAPI raw mode. Whether raw audio improves recognition is an [open question](../OPEN_QUESTIONS.md).
- **Finding · Smoke set.** On seven Telegram voice messages both engines led to the same actions. Those clips do not decide the engine.

## 2026-12-21 · Voice accuracy first

- **Accepted · Priority.** Voice recognition must be reliable. Modest accuracy is tolerable in the experimental planner but not in voice input, because every later step depends on the transcript.
- **Research · Vocabulary hints.** Seven user recordings, compared outside the app. With hints and beam search, Parakeet corrected `bdf` to `PDF` and kept its other transcripts. Whisper Small gained `PDF` but misheard other words. Qwen3-ASR 0.6B gained `Steam` but misheard a calculator request. No engine produced `ChatGPT` exactly. The sample is too small to choose a default engine.

## 2026-12-21 · Model origin

**Rejected · Russian-developed models.** Exclude them, and models fine-tuned or distilled from them, for every purpose. This is the user's choice on principle, so accuracy or speed does not reopen it. It extends the earlier RuBERT and speech exclusions. Russian-language support is unaffected.

## 2026-12-21 · Voice engine trial

- **Accepted · Optional Parakeet.** Try NVIDIA Parakeet TDT 0.6B v3 beside Whisper in the installed app. Send its transcript through the existing search and intent pipeline. Judge the suggested action on real commands with app names and numeric parameters.
- **Rejected · Russian-developed speech models.** Exclude them from this voice trial.

## Migration scope

Recorded on 2026-12-21.

- **Rejected · RuBERT.** The user confirmed that Actions has moved away from RuBERT. Exclude the family, including `rubert-tiny-turbo` and E20, from migration candidates. Earlier benchmarks remain historical evidence. Revisit only if the user reopens the choice.
- **Accepted · Preserve behavior first.** Keep the existing interaction and supported commands working through the model change. Evaluate familiar requests, parameters and unwanted suggestions before adding functionality. The [scenario suite](../tests/scenarios.json) provides a baseline.

## Milestones

- **2026-12-21 · Research.** Planner experiments outside this repository used Granite in rounds 2 and 3. On 480 locked queries, the best R13 setting ranked the correct plan first for 48% with FP32 and 46% with a 124 MiB quantized encoder. Production selection remains open.
- **2026-12-19 · Implemented.** Added optional offline speech input and installer model selection (`0e5499d`). Replaced Whisper Tiny with Base as the minimum after testing mixed-language speech (`adf9f94`).

## Inherited · Search

- Keep calculation, conversions, web and path handling, installed-app search and common system actions available without inference. Combine fuzzy matches, keyboard layout recovery and intent checks with MiniLM suggestions for less direct requests. Locale packs can supply semantic examples and shortcut aliases.
- Reduce CPU and memory overhead with a compact tokenizer, vocabulary pruning for installed scripts, bounded runtime threads and idle unloading. Keep the measured costs in [ML](../ML.md).

## Inherited · Voice

- Use local `whisper.cpp` as the default engine. [Parakeet](#2026-12-21--voice-engine-trial) remains an optional trial. The native backend reduced packaging and memory costs compared with the Python alternatives tested. Drop Whisper Tiny because Russian and mixed-language recognition failed live tests. Offer Base by default, Small for higher accuracy and a voice-free install.
- Listen on palette opening when enabled. Keep speech language independent of the UI. Provide microphone selection, a live test meter and capture diagnostics for quiet devices. Apply the same idle unloading policy as the intent worker.

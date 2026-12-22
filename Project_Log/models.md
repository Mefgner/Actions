# Search, models and speech

[Project log](README.md) · [Current runtime and measurements](../ML.md)

## 2026-12-22 · Fine-tuned intent model

**Accepted · E18a replaces the frozen MiniLM with four heads.** The user chose the move before any planner work. **Implemented** as E23, the same architecture retrained with 1,150 phrases written for these commands and suitable planner phrases, including typos, negations and requests that only mention an app.

- **Reason.** The original E18a was better on held-out queries but failed three of the 80 scenarios. Adding only commands fixed those and raised false suggestions, so the final set includes hard negatives. Results are in [ML](../ML.md#quality).
- **Consequence.** One model file replaces the encoder and the head weights. Locale packs still supply guard words and examples, but a new language now needs retraining.
- **Verified.** The user tried the build with this model, the search fixes and the Core split live on 2026-12-22 and reported that everything works.
- **Shipping.** Setup 0.3.0 packages E23. An update removes the files of the first model, about 64 MB. The old weights and `pack_model.py` are gone from the repository.

## 2026-12-22 · Voice input left out of the build

**Accepted and implemented.** The default app and Setup contain no voice input. Its code stays, because the user wants to rework it.

- **Consequence.** `-p:Voice=true` brings it back for a build, and `build-installer.ps1 -WithVoice` for a package. Installing a package without voice removes an installed voice folder.
- **Published separately.** The same day the user added `ActionsSetup-Voice.exe` to release 0.4.3, marked experimental.
- **Verified.** Both variants build without warnings and pass `--check`. Microphone recording was not retested.

## 2026-12-22 · Voice engine work paused

**Accepted · Pause.** Stop voice development for now. Optional Whisper input was to stay in the app, which the entry above replaces. The unfinished NVIDIA Parakeet engine, phrase recorder and engine comparison stay on the `voice-input` branch. The planned 60 recordings are cancelled.

- **Reason.** The user doubts that local speech recognition is good enough yet, and voice input has to be reliable to be useful. Keyboard use does not depend on it.
- **Evidence.** The engine comparison is unfinished. Seven test clips had weak initial consonants, probably from Windows noise suppression, so they cannot rank engines. In silence 73% of samples from the normal microphone path were zero, against 1% in raw mode.
- **Reopen when** a clearly better small model for mixed Russian and English appears, or the user misses voice input in daily use. Start with raw audio.

## 2026-12-22 · Names with digits and transliterated names

**Implemented.** Four requests typed by the user found nothing or the wrong command. All four came from search rules, not from the model.

- **Digits.** Search read `3` in `t3` as a level and matched the remaining `t` with `turn up volume`. Names such as `Visual Studio 2022` could not be found by their full name at all. A number is now a level for commands and part of the name for apps. One or two letters joined to a number are never a level, so `v35` no longer sets the volume. `v 35` and `volume35` still do.
- **Transliteration.** Cyrillic spellings of Latin app names match by sound, with the letter map in the locale pack. Explicit `appAliases` stay for names that sound different.
- **Lock PC.** It gained more wordings and now needs its verb. `computer` alone used to offer it.
- **Formulas.** They may follow words such as `calculate`.
- **Verified.** 142 of 142 scenarios pass, 39 of them fail on the previous build. Of 29,219 unrelated phrases with 168 app names, 38 changed their result, and all 38 were reviewed. A single short word can still match the start of a longer name, such as `курс` and `Cursor`. Search takes about 0.4 ms per query there, up from 0.17 ms.

## 2026-12-21 · Model origin

**Rejected · Russian-developed models.** Exclude them, and models fine-tuned or distilled from them, for every purpose. This is the user's choice on principle, so accuracy or speed does not reopen it. It extends the earlier RuBERT and speech exclusions. Russian-language support is unaffected.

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

- Use local `whisper.cpp` as the default engine. The native backend reduced packaging and memory costs compared with the Python alternatives tested. Drop Whisper Tiny because Russian and mixed-language recognition failed live tests. Offer Base by default, Small for higher accuracy and a voice-free install.
- Listen on palette opening when enabled. Keep speech language independent of the UI. Provide microphone selection, a live test meter and capture diagnostics for quiet devices. Apply the same idle unloading policy as the intent worker.

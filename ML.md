# Actions · ML & Speech

**Goal** — understand natural-language intent and voice locally on CPU with minimal RAM, zero idle footprint in the tray, and strict execution safety.

---

## 1. Intent Understanding (Fine-tuned MiniLM)

### Current Runtime Setup
- Instant fuzzy search runs first in C#. When there is no strong lexical match (`Score < 0.88`) and at least 4 characters are typed, [suggest.py](suggest.py) runs model **E23** and returns up to 3 scored candidates.
- **Model.** `paraphrase-multilingual-MiniLM-L12-v2`, fine-tuned end to end. One ONNX pass returns the object, action, intent and negation of a request, plus token states. The vocabulary covers English and Russian. Requests are lowercased first because capital letters changed predictions.
- **Supported ML commands (10):** `OPEN_EDITOR`, `OPEN_CALCULATOR`, `OPEN_BROWSER`, `OPEN_SETTINGS`, `OPEN_DOWNLOADS`, `SET_AUDIO`, `INCREASE_AUDIO`, `DECREASE_AUDIO`, `MUTE_AUDIO`, `UNMUTE_AUDIO`. (`INCREASE_AUDIO` and `DECREASE_AUDIO` map into the single `Command.Volume` with relative `Delta`.)
- **Decision.** A supported command with class confidence of at least 0.70 is suggested. Otherwise the worker compares the request with English examples and `search.semanticExamples` from locale packs. A match needs cosine similarity of at least 0.85 and a lead of at least 0.30 over the next command. Confident unsupported requests, such as closing an app or changing brightness, are rejected before this comparison.
- **Fusion (`Search.Merge`).** A suggestion without a fuzzy match needs confidence of at least 0.80. The worker raises accepted commands to that value. Confirmation of a partial fuzzy hit starts at 0.50.

### Quality
Commands are correct only with the right number. False suggestions are requests for something else that still produced a command.

| Set | Measure | Frozen MiniLM with 4 heads | E23 |
|---|---|---:|---:|
| Development, 324 queries | Correct commands | 94 of 118 | **110 of 118** |
| | Wrong command | 2 | **0** |
| | False suggestions | 16 of 206 | **3 of 206** |
| Held out, 200 queries | Correct commands | 33 of 49 | **47 of 49** |
| | Wrong command | 3 | **0** |
| | False suggestions | 6 of 151 | **3 of 151** |

Thresholds and training data were chosen on the development set. The held-out set was measured for three model versions, so treat its result as slightly optimistic. Both sets come from the same research as the original training data. Known misses include questions about where downloads are and "set volume to zero". "Open browser settings" still suggests Windows settings.

### Setting up the model
The model is not in Git. Unpack `intent-model.zip` from a [release](https://github.com/Mefgner/Actions/releases) into `.model/intent/`. It is available under the [Apache License 2.0](THIRD-PARTY-NOTICES.md#language-model). To prepare a new export instead, run `python -B prepare_model.py <directory>` with a directory that holds `e2e_quint8.onnx`, `labels.json` and `vocab.tsv`. It writes `.model/intent/`, which `build-installer.ps1` packages together with Python, NumPy and ONNX Runtime from [prepare_python.py](prepare_python.py). A source build loads both libraries from there too. `ACTIONS_INTENT_DIR` can point to another prepared directory. Adding a language needs retraining and a new export, not only a locale pack.

### Earlier approaches
1. Five commands and 96 queries in `llama.cpp`. On CPU, `Qwen3.5-0.8B Q8_0` reached 79 of 96 with about 247 ms median latency.
2. A linear classifier on frozen MiniLM reached 84 of 96 with 8 ms.
3. Four attention heads on frozen MiniLM separated object, action, intent and negation for 26 commands. This version shipped until E23.

### Memory Optimization (477 → 148 MiB active, 0 MiB idle)
The initial Python worker consumed **~477 MiB Working Set (~943 MiB Private Commit)**:
- ~290 MiB WS went to the compiled Rust `tokenizers` trie for 250k multilingual tokens;
- ~470 MiB Private Commit was reserved by OpenBLAS default thread buffers;
- ~92 MiB inside the 113 MiB ONNX file was the 50-language embedding table.

Optimizations applied to the first worker and kept for E23:
- Built-in pure-Python SentencePiece Unigram tokenizer reading streamed `vocab.tsv` (0 mismatches across 2,266 benchmark phrases, ~0.12 ms/query).
- A vocabulary reduced to English and Russian (~61 MiB ONNX). E23 is exported that way. The first worker pruned it at run time.
- `OPENBLAS_NUM_THREADS=1`, `OMP_NUM_THREADS=1`, and ONNX Runtime `enable_cpu_mem_arena = False` / `enable_mem_pattern = False`.
- Automatic worker unload after 3 minutes of inactivity in [LocalModel.cs](LocalModel.cs).

Result with E23: **~148 MiB Working Set (~123 MiB Private)** while active, against 153 and 160 MiB before (~2.5 ms median inference on the development laptop) and **0 MiB ML RAM** while idle in the tray.

---

## 2. Offline Voice Input (Native `whisper.cpp`)

**Not in the default build.** Build with `-p:Voice=true` to include it. See the [decision](Project_Log/models.md#2026-12-22--voice-input-left-out-of-the-build).

### Why `whisper.cpp` (and Why `Base` Minimum)
- **Why `whisper.cpp` over `faster-whisper` or `sherpa-onnx` Whisper:** `faster-whisper` pulls Python + CTranslate2 + PyAV/FFmpeg (~120–180 MB dependencies, ~200–500 MB RAM). `sherpa-onnx` Whisper Base INT8 uses ~160–180 MB on disk and ~400–600 MB RAM. Native `whisper-server.exe` + `ggml*.dll` is ~2.5 MB zipped with zero Python/FFmpeg overhead.
- **Why not `SenseVoiceSmall` or `Moonshine` for multilingual RU+EN:** `SenseVoiceSmall` officially supports only `zh/en/ja/ko/yue` (not Russian); `Moonshine` tiny checkpoints are monolingual per language with no Russian checkpoint.
- **Model sizing decision (from live testing):** `ggml-tiny-q5_1` (~31 MB, ~83 MiB WS) performed too poorly on Russian/mixed commands and was dropped. **`ggml-base-q5_1.bin` (~57 MB, bundled offline)** is the minimum/default, **`ggml-small-q5_1.bin` (~181 MB)** is the higher-accuracy option downloaded on demand during install, and **`None` (0 MB)** skips voice entirely.
- **Audio capture fixes:** Quiet USB/headset mics needed low adaptive noise floors (`30..1200` RMS, trigger `max(2.5×, 160)`), 512 ms pre-roll, automatic peak normalization to `-3 dBFS` (up to `14×` gain), `-nth 0.80`, and a `Microphone` picker + `Test Mic` level meter in `SettingsWindow` + `--check-voice` CLI diagnostics.

---

See [model decisions](Project_Log/models.md) for migration constraints and [experiments](EXPERIMENTS.md#when-to-revisit-the-model) for proposed comparisons.

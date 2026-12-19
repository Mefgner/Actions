# Actions · ML & Speech

**Goal** — understand natural-language intent and voice locally on CPU with minimal RAM, zero idle footprint in the tray, and strict execution safety.

---

## 1. Intent Understanding (Frozen MiniLM + Attention Heads)

### Benchmarks & Background
1. Started with 5 commands and 96 RU/EN queries in `llama.cpp`, varying prompts, formats, and CPU vs GPU. On CPU, `Qwen3.5-0.8B Q8_0` reached 79/96 (~247 ms median), `d1-omni` 58, `Hammer` 55.
2. Compared `E5`, `MiniLM`, and `Potion` by cosine similarity to descriptions and examples. A linear classifier on MiniLM trained on 1,000 phrases reached 84/96 with 8 ms CPU median latency.
3. Expanded to 26 compositional commands by separating `object`, `action`, `intent`, and `negation`. On 228 held-out phrases, token-level attention reached 77%, neighbor mixing 74%, and an attention + ridge hybrid 80%. The resulting seed-741 attention weights are tracked in [models/full_attention_741.npz](models/full_attention_741.npz).

### Current Runtime Setup
- Instant fuzzy search runs first in C#. When there is no strong lexical match (`Score < 0.88`) and at least 4 characters are typed, [suggest.py](suggest.py) runs frozen MiniLM + the 4 attention heads and returns up to 3 scored candidates.
- **Supported ML commands (10):** `OPEN_EDITOR`, `OPEN_CALCULATOR`, `OPEN_BROWSER`, `OPEN_SETTINGS`, `OPEN_DOWNLOADS`, `SET_AUDIO`, `INCREASE_AUDIO`, `DECREASE_AUDIO`, `MUTE_AUDIO`, `UNMUTE_AUDIO`. (`INCREASE_AUDIO` and `DECREASE_AUDIO` map into the single `Command.Volume` with relative `Delta`.)
- **Semantic prototype fallback (`semantic_fallback`):** When attention heads are uncertain (`< 0.80`) on elliptical / verbless phrases (`no audio`, `without sound`, `тишина`), `suggest.py` compares the mean-pooled MiniLM embedding against compact **English-only prototypes**. Because MiniLM maps 50+ languages into one shared vector space, English prototypes generalize across languages without hardcoding non-English strings.
- **Fusion (`Search.Merge`):** Standalone ML requires confidence `≥ 0.80`; hybrid confirmation with a partial fuzzy hit activates at `≥ 0.50`. Negations and unsupported actions (`CLOSE_EDITOR`, etc.) are rejected cleanly.

### Memory Optimization (477 → 148 MiB active, 0 MiB idle)
The initial Python worker consumed **~477 MiB Working Set (~943 MiB Private Commit)**:
- ~290 MiB WS went to the compiled Rust `tokenizers` trie for 250k multilingual tokens;
- ~470 MiB Private Commit was reserved by OpenBLAS default thread buffers;
- ~92 MiB inside the 113 MiB ONNX file was the 50-language embedding table.

Optimizations applied:
- Built-in pure-Python SentencePiece Unigram tokenizer reading streamed `vocab.tsv` (0 mismatches across 2,266 benchmark phrases, ~0.12 ms/query).
- Dynamic vocab pruning in [pack_model.py](pack_model.py) keeping English/ASCII base + `scriptChars` declared by installed `locales/*.json` overlays (~61 MiB ONNX with `ru.json`, `max_abs_diff = 0.0` vs the original model across 324 test queries).
- `OPENBLAS_NUM_THREADS=1`, `OMP_NUM_THREADS=1`, and ONNX Runtime `enable_cpu_mem_arena = False` / `enable_mem_pattern = False`.
- Automatic worker unload after 3 minutes of inactivity in [LocalModel.cs](LocalModel.cs).

Result: **~148 MiB Working Set (~159 MiB Private)** while active (~8–10 ms inference) and **0 MiB ML RAM** while idle in the tray.

---

## 2. Offline Voice Input (Native `whisper.cpp`)

### Why `whisper.cpp` (and Why `Base` Minimum)
- **Why `whisper.cpp` over `faster-whisper` or `sherpa-onnx` Whisper:** `faster-whisper` pulls Python + CTranslate2 + PyAV/FFmpeg (~120–180 MB dependencies, ~200–500 MB RAM). `sherpa-onnx` Whisper Base INT8 uses ~160–180 MB on disk and ~400–600 MB RAM. Native `whisper-server.exe` + `ggml*.dll` is ~2.5 MB zipped with zero Python/FFmpeg overhead.
- **Why not `SenseVoiceSmall` or `Moonshine` for multilingual RU+EN:** `SenseVoiceSmall` officially supports only `zh/en/ja/ko/yue` (not Russian); `Moonshine` tiny checkpoints are monolingual per language with no Russian checkpoint.
- **Model sizing decision (from live testing):** `ggml-tiny-q5_1` (~31 MB, ~83 MiB WS) performed too poorly on Russian/mixed commands and was dropped. **`ggml-base-q5_1.bin` (~57 MB, bundled offline)** is the minimum/default, **`ggml-small-q5_1.bin` (~181 MB)** is the higher-accuracy option downloaded on demand during install, and **`None` (0 MB)** skips voice entirely.
- **Audio capture fixes:** Quiet USB/headset mics needed low adaptive noise floors (`30..1200` RMS, trigger `max(2.5×, 160)`), 512 ms pre-roll, automatic peak normalization to `-3 dBFS` (up to `14×` gain), `-nth 0.80`, and a `Microphone` picker + `Test Mic` level meter in `SettingsWindow` + `--check-voice` CLI diagnostics.

---

## 3. Future ML Direction
- **Token-level slot/span extraction** on top of the frozen encoder for parameterized multi-argument commands (e.g., `"compress last 6 photos to 2 MB"`).
- **Zero-shot catalog matching** (bi-encoder/cross-attention between query and `ActionCatalog` descriptions) so new actions work semantically without retraining fixed classes.
- **Two-tier routing:** fast single-pass encoder (~10 ms) handles daily commands and only wakes a generative planner when `intent == MULTI`.

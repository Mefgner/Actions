# Actions · ML

**Goal** — suggest relevant actions quickly on CPU (~10 ms) and leave the list empty whenever nothing fits.

## Benchmarks & Background

1. Started with 5 commands and 96 RU/EN queries in `llama.cpp`, varying prompts, formats, and CPU vs GPU. On CPU, `Qwen3.5-0.8B Q8_0` reached 79/96 (~247 ms median), `d1-omni` 58, `Hammer` 55.
2. Compared `E5`, `MiniLM`, and `Potion` by cosine similarity to descriptions and examples. A linear classifier on MiniLM trained on 1,000 phrases reached 84/96 with 8 ms CPU median latency.
3. Expanded to 26 compositional commands by separating `object`, `action`, `intent`, and `negation`. On 228 held-out phrases, token-level attention reached 77%, neighbor mixing 74%, and an attention + ridge hybrid 80%. The resulting seed-741 attention weights are tracked in [models/full_attention_741.npz](models/full_attention_741.npz).

## Current Runtime Setup

Instant fuzzy search runs first in C# (prefixes, typos, multi-token abbreviations, keyboard-layout swap). When there is no strong lexical match (`Score < 0.88`) and at least 4 characters are typed, [suggest.py](suggest.py) runs frozen MiniLM + the 4 attention heads and returns up to 3 scored candidates. C# merges them via `Search.Merge`:
- Standalone ML suggestions require confidence `≥ 0.80` across all 4 heads.
- Hybrid confirmation/reranking with a partial fuzzy match activates at `≥ 0.50`.
- The user always confirms execution explicitly (`Enter` or click).

## Memory Optimization

The initial Python worker consumed **~477 MiB Working Set (~943 MiB Private Commit)**:
- ~290 MiB WS went to the compiled Rust `tokenizers` trie for 250k multilingual tokens;
- ~470 MiB Private Commit was reserved by OpenBLAS default thread buffers;
- ~92 MiB inside the 113 MiB ONNX file was the 50-language embedding table.

Current runtime optimizations:
- Built-in pure-Python SentencePiece Unigram tokenizer reading streamed `vocab.tsv` (0 mismatches across 2,266 benchmark phrases, ~0.12 ms/query).
- Dynamic vocab pruning in [pack_model.py](pack_model.py) keeping English/ASCII base + `scriptChars` declared by installed `locales/*.json` overlays (~61 MiB ONNX with `ru.json`, `max_abs_diff = 0.0` vs the original model across 324 test queries).
- `OPENBLAS_NUM_THREADS=1`, `OMP_NUM_THREADS=1`, and ONNX Runtime `enable_cpu_mem_arena = False` / `enable_mem_pattern = False`.
- Automatic worker unload after 3 minutes of inactivity in [LocalModel.cs](LocalModel.cs).

Result: **~148 MiB Working Set (~159 MiB Private)** while active (~8–10 ms inference) and **0 MiB ML RAM** while idle in the tray.

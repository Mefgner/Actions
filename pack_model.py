"""Build a compact runtime copy of MiniLM ONNX + vocab for Actions.

English/ASCII is always the base; additional scripts are discovered dynamically
from apps/Actions/locales/*.json overlays (search.scriptChars).
Leaves the original experiment files untouched and writes to apps/Actions/.model/.
"""
import hashlib
import json
import os
from pathlib import Path
import re

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parents[1] if len(HERE.parents) >= 2 else HERE
ENCODERS = REPO_ROOT / "experiments/001-actions/encoders"


def _find_minilm_dir() -> Path:
    env_dir = os.environ.get("ACTIONS_MINILM_DIR")
    if env_dir:
        return Path(env_dir)
    for candidate in (HERE / "models/mini", ENCODERS / "mini"):
        if candidate.exists():
            return candidate
    return HERE / "models/mini"


MINILM_DIR = _find_minilm_dir()
SRC_ONNX = MINILM_DIR / "model_quint8_avx2.onnx"
SRC_TOK = MINILM_DIR / "tokenizer.json"
LOCALES_DIR = HERE / "locales"
OUT_DIR = HERE / ".model"
OUT_ONNX = OUT_DIR / "mini_runtime.onnx"
OUT_VOCAB = OUT_DIR / "vocab.tsv"
OUT_MANIFEST = OUT_DIR / "manifest.json"


def can_pack() -> bool:
    return SRC_ONNX.exists() and SRC_TOK.exists()

BASE_SCRIPT_CHARS = r"▁\x20-\x7e€£°±×÷%"
EMBED_NAME = b"embeddings.word_embeddings.weight_quantized"


def load_locale_packs() -> list[dict]:
    packs: list[dict] = []
    if not LOCALES_DIR.exists():
        return packs
    for path in sorted(LOCALES_DIR.glob("*.json")):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            if isinstance(data, dict) and data.get("code"):
                packs.append(data)
        except (OSError, ValueError):
            continue
    return packs


def locale_signature(packs: list[dict]) -> tuple[str, list[str], str]:
    codes = ["en"]
    extra_scripts: list[str] = []
    for pack in packs:
        code = str(pack.get("code", "")).strip().lower()
        if code and code != "en":
            codes.append(code)
        script = (pack.get("search") or {}).get("scriptChars") or ""
        if script:
            extra_scripts.append(str(script))
    pattern = f"^[{BASE_SCRIPT_CHARS}{''.join(extra_scripts)}]+$"
    sig = hashlib.sha256(json.dumps({"codes": codes, "pattern": pattern}, sort_keys=True).encode("utf-8")).hexdigest()[:16]
    return sig, codes, pattern


def read_varint(buf: bytes, i: int) -> tuple[int, int]:
    shift = 0
    val = 0
    while True:
        b = buf[i]
        i += 1
        val |= (b & 0x7F) << shift
        if not (b & 0x80):
            return val, i
        shift += 7


def encode_varint(val: int) -> bytes:
    out = bytearray()
    while True:
        b = val & 0x7F
        val >>= 7
        if val:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def encode_ld(field_num: int, payload: bytes) -> bytes:
    return encode_varint((field_num << 3) | 2) + encode_varint(len(payload)) + payload


def iter_raw_fields(buf: bytes, start: int, end: int):
    i = start
    while i < end:
        field_start = i
        tag, i = read_varint(buf, i)
        fn, wt = tag >> 3, tag & 7
        if wt == 0:
            val, i = read_varint(buf, i)
            yield fn, wt, val, field_start, i
        elif wt == 2:
            ln, i = read_varint(buf, i)
            yield fn, wt, (i, i + ln), field_start, i + ln
            i += ln
        elif wt == 1:
            yield fn, wt, buf[i:i + 8], field_start, i + 8
            i += 8
        elif wt == 5:
            yield fn, wt, buf[i:i + 4], field_start, i + 4
            i += 4
        else:
            raise ValueError(f"Unsupported protobuf wire type {wt}")


def rewrite_embedding_tensor(buf: bytes, ts: int, te: int, kept_ids: list[int]) -> bytes | None:
    name = b""
    dims: list[int] = []
    raw_span: tuple[int, int] | None = None
    fields = list(iter_raw_fields(buf, ts, te))
    for fn, wt, val, _, _ in fields:
        if fn == 8 and wt == 2:
            name = buf[val[0]:val[1]]
        elif fn == 1 and wt == 0:
            dims.append(val)
        elif fn == 1 and wt == 2:
            p, pe = val
            while p < pe:
                d, p = read_varint(buf, p)
                dims.append(d)
        elif fn == 9 and wt == 2:
            raw_span = val
    if name != EMBED_NAME:
        return None
    if len(dims) != 2 or raw_span is None:
        raise ValueError(f"Unexpected embedding tensor shape: {dims}")
    vocab_rows, width = dims
    raw = memoryview(buf)[raw_span[0]:raw_span[1]]
    if len(raw) != vocab_rows * width:
        raise ValueError(f"Unexpected byte size {len(raw)} for {dims}")

    sliced = bytearray(len(kept_ids) * width)
    for new_idx, old_idx in enumerate(kept_ids):
        dst = new_idx * width
        src = old_idx * width
        sliced[dst:dst + width] = raw[src:src + width]

    out = bytearray()
    dims_written = False
    for fn, wt, val, fs, fe in fields:
        if fn == 1:
            if not dims_written:
                out.extend(encode_varint((1 << 3) | 0) + encode_varint(len(kept_ids)))
                out.extend(encode_varint((1 << 3) | 0) + encode_varint(width))
                dims_written = True
        elif fn == 9 and wt == 2:
            out.extend(encode_ld(9, bytes(sliced)))
        else:
            out.extend(buf[fs:fe])
    return bytes(out)


def is_up_to_date(packs: list[dict] | None = None) -> bool:
    if not (OUT_ONNX.exists() and OUT_VOCAB.exists() and OUT_MANIFEST.exists()):
        return False
    packs = load_locale_packs() if packs is None else packs
    sig, _, _ = locale_signature(packs)
    try:
        manifest = json.loads(OUT_MANIFEST.read_text(encoding="utf-8"))
        return manifest.get("signature") == sig
    except (OSError, ValueError):
        return False


def pack(packs: list[dict] | None = None) -> tuple[Path, Path]:
    if not SRC_ONNX.exists() or not SRC_TOK.exists():
        raise FileNotFoundError("Source MiniLM ONNX/tokenizer not found in experiments/001-actions/encoders/mini")

    packs = load_locale_packs() if packs is None else packs
    sig, codes, pattern = locale_signature(packs)
    allowed = re.compile(pattern)

    tok = json.loads(SRC_TOK.read_text(encoding="utf-8"))
    vocab = tok["model"]["vocab"]
    unk_id = tok["model"]["unk_id"]

    kept_ids: list[int] = []
    compact_vocab: list[tuple[str, float]] = []
    for old_id, (piece, score) in enumerate(vocab):
        if old_id < 4 or allowed.match(piece):
            kept_ids.append(old_id)
            compact_vocab.append((piece, round(float(score), 6)))

    buf = SRC_ONNX.read_bytes()
    model_out = bytearray()
    replaced = False
    for fn, wt, val, fs, fe in iter_raw_fields(buf, 0, len(buf)):
        if fn == 7 and wt == 2:
            graph_out = bytearray()
            for gfn, gwt, gval, gfs, gfe in iter_raw_fields(buf, val[0], val[1]):
                if gfn == 5 and gwt == 2:
                    rewritten = rewrite_embedding_tensor(buf, gval[0], gval[1], kept_ids)
                    if rewritten is not None:
                        graph_out.extend(encode_ld(5, rewritten))
                        replaced = True
                        continue
                graph_out.extend(buf[gfs:gfe])
            model_out.extend(encode_ld(7, bytes(graph_out)))
        else:
            model_out.extend(buf[fs:fe])

    if not replaced:
        raise RuntimeError("Embedding tensor not found in ONNX model")

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    OUT_ONNX.write_bytes(bytes(model_out))
    with OUT_VOCAB.open("w", encoding="utf-8", newline="\n") as f:
        f.write(f"{unk_id}\n")
        for piece, score in compact_vocab:
            f.write(f"{piece}\t{score}\n")
    OUT_MANIFEST.write_text(
        json.dumps({"signature": sig, "languages": codes, "vocab_size": len(kept_ids)}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    return OUT_ONNX, OUT_VOCAB


if __name__ == "__main__":
    onnx_path, vocab_path = pack()
    manifest = json.loads(OUT_MANIFEST.read_text(encoding="utf-8"))
    print(f"Packed {onnx_path.name} ({', '.join(manifest['languages'])}, {manifest['vocab_size']} tokens): {onnx_path.stat().st_size / 1048576:.2f} MiB")
    print(f"Packed {vocab_path.name}: {vocab_path.stat().st_size / 1048576:.2f} MiB")

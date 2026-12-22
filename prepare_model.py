"""Copy the fine-tuned E23 intent model into .model/intent/ for the worker.

Usage: python prepare_model.py <directory with e2e_quint8.onnx, labels.json and vocab.tsv>

The exported graph returns only class logits. The worker also compares a request with example
phrases, so this script exposes the encoder's token states as one more output.
"""
from pathlib import Path
import shutil
import sys

HERE = Path(__file__).resolve().parent
OUT_DIR = HERE / ".model/intent"
STATES = b"/backbone/encoder/layer.11/output/LayerNorm/LayerNormalization_output_0"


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


def expose_states(model: bytes) -> bytes:
    """Append a graph fragment. Protobuf merges repeated fields of a message that occurs twice."""
    if not any(fn == 7 for fn, *_ in iter_raw_fields(model, 0, len(model))) or STATES not in model:
        raise ValueError("The source is not the expected intent model export")
    node = encode_ld(1, STATES) + encode_ld(2, b"token_states") + encode_ld(4, b"Identity")
    float_tensor = encode_varint(1 << 3) + encode_varint(1)
    output = encode_ld(1, b"token_states") + encode_ld(2, encode_ld(1, float_tensor))
    return model + encode_ld(7, encode_ld(1, node) + encode_ld(12, output))


def main() -> None:
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    source = Path(sys.argv[1])
    model = expose_states((source / "e2e_quint8.onnx").read_bytes())
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    (OUT_DIR / "intent.onnx").write_bytes(model)
    for name in ("labels.json", "vocab.tsv"):
        shutil.copyfile(source / name, OUT_DIR / name)
    print(f"Prepared {OUT_DIR} ({len(model) / 1048576:.1f} MiB)")


if __name__ == "__main__":
    main()

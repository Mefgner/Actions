"""Lightweight local MiniLM intent worker (CPU).

English is the built-in base; additional languages (scripts, negation words)
are loaded dynamically from apps/Actions/locales/*.json overlays.
The worker can only suggest ranked commands; it never executes them.
"""
import os

# Prevent OpenBLAS from reserving hundreds of MB of private commit memory.
os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")
os.environ.setdefault("OMP_NUM_THREADS", "1")

import array
import gc
import json
from pathlib import Path
import re
import sys
import unicodedata

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import pack_model

# Support both installed mode (./ml/lib) and dev repo mode (../../experiments/.../lib).
for lib_dir in (HERE / "ml/lib", pack_model.ENCODERS / "lib"):
    if lib_dir.exists():
        sys.path.insert(0, str(lib_dir))

import numpy as np
import onnxruntime as rt

rt.set_default_logger_severity(3)

WEIGHTS_CANDIDATES = (
    pack_model.OUT_DIR / "full_attention_741.npz",
    HERE / "models/full_attention_741.npz",
    pack_model.ENCODERS / "composition/attention/full_attention_741.npz",
)
WEIGHTS_PATH = next((p for p in WEIGHTS_CANDIDATES if p.exists()), WEIGHTS_CANDIDATES[1])

FIELDS = ("obj", "action", "intent", "neg")
SUPPORTED = {
    "OPEN_EDITOR",
    "OPEN_CALCULATOR",
    "OPEN_BROWSER",
    "OPEN_SETTINGS",
    "OPEN_DOWNLOADS",
    "SET_AUDIO",
    "INCREASE_AUDIO",
    "DECREASE_AUDIO",
    "MUTE_AUDIO",
    "UNMUTE_AUDIO",
}

# English core negation/number guards; overlay packs extend these dynamically.
CORE_NEGATIONS = ["not", "never", "cancel", "don't", "don’t"]
CORE_INVALID_NUM_WORDS = ["minus"]
NUMBER = re.compile(r"\d+")

# Standalone suggestions need >= 0.80 in C#; emit >= 0.50 so C# can fuse with fuzzy search.
MIN_EMIT_CONFIDENCE = 0.50


def build_language_rules(packs: list[dict]) -> tuple[re.Pattern, re.Pattern, re.Pattern]:
    negs = list(CORE_NEGATIONS)
    invalids = list(CORE_INVALID_NUM_WORDS)
    questions = ["what is", "what's", "how do", "how to", "why"]
    for pack in packs:
        search = pack.get("search") or {}
        negs.extend(search.get("negationWords") or [])
        invalids.extend(search.get("invalidNumberWords") or [])
        questions.extend(search.get("questionPrefixes") or [])
    neg_alt = "|".join(re.escape(w) for w in sorted(set(negs), key=len, reverse=True) if w)
    inv_alt = "|".join(re.escape(w) for w in sorted(set(invalids), key=len, reverse=True) if w)
    neg_re = re.compile(rf"(?:^|\W)(?:{neg_alt})(?:$|\W)", re.I)
    inv_re = re.compile(rf"(?:[-−]\s*\d|(?:{inv_alt})\s+\d)", re.I)
    question_alt = "|".join(re.escape(w) for w in questions if w)
    return neg_re, inv_re, re.compile(rf"^\s*(?:{question_alt})(?:\W|$)", re.I)


class UnigramTokenizer:
    """Compact pure-Python SentencePiece Unigram tokenizer (saves ~290 MiB vs tokenizers.compile())."""

    __slots__ = ("pieces", "scores", "unk_id", "max_len", "unk_penalty")

    def __init__(self, vocab_path: Path):
        scores = array.array("f")
        pieces: dict[str, int] = {}
        max_len = 1
        min_score = 0.0
        with vocab_path.open("r", encoding="utf-8") as f:
            self.unk_id = int(f.readline().strip())
            for idx, line in enumerate(f):
                piece, score_str = line.rstrip("\n").split("\t", 1)
                sc = float(score_str)
                scores.append(sc)
                if idx >= 4:
                    pieces[piece] = idx
                    if len(piece) > max_len:
                        max_len = len(piece)
                    if sc < min_score:
                        min_score = sc
        self.scores = scores
        self.pieces = pieces
        self.max_len = max_len
        self.unk_penalty = min_score - 10.0

    def encode(self, text: str) -> list[int]:
        text = unicodedata.normalize("NFKC", text)
        ids = [0]  # <s>
        pieces = self.pieces
        scores = self.scores
        max_len = self.max_len
        unk_id = self.unk_id
        unk_penalty = self.unk_penalty

        for word in text.split():
            s = "▁" + word
            n = len(s)
            best = [-1e30] * (n + 1)
            prev = [0] * (n + 1)
            tok = [unk_id] * (n + 1)
            best[0] = 0.0
            for i in range(n):
                bi = best[i]
                matched = False
                limit = n if i + max_len > n else i + max_len
                for j in range(i + 1, limit + 1):
                    idx = pieces.get(s[i:j])
                    if idx is not None:
                        matched = True
                        sc = bi + scores[idx]
                        if sc > best[j]:
                            best[j] = sc
                            prev[j] = i
                            tok[j] = idx
                if not matched:
                    sc = bi + unk_penalty
                    if sc > best[i + 1]:
                        best[i + 1] = sc
                        prev[i + 1] = i
                        tok[i + 1] = unk_id
            out: list[int] = []
            pos = n
            while pos > 0:
                out.append(tok[pos])
                pos = prev[pos]
            out.reverse()
            for t in out:
                if t == unk_id and ids[-1] == unk_id:
                    continue
                ids.append(t)
        ids.append(2)  # </s>
        return ids


def softmax(x: np.ndarray, axis: int) -> np.ndarray:
    e = np.exp(x - x.max(axis=axis, keepdims=True))
    return e / e.sum(axis=axis, keepdims=True)


def load_heads(path: Path):
    with np.load(path, allow_pickle=False) as d:
        labels = json.loads(str(d["labels"]))
        params = {k: d[k] for k in ("q", "w", "b", "out", "bias") if k in d.files}
    counts = [len(labels[k]) for k in FIELDS]
    return params, labels, counts


def forward_attention(params, states: np.ndarray, counts: list[int]) -> np.ndarray:
    scores = states @ params["q"]
    weights = softmax(scores, 1)
    pooled = (weights.transpose(0, 2, 1) @ states).transpose(1, 0, 2)
    length = np.sqrt(np.sum(pooled * pooled, axis=2, keepdims=True) + 1e-10)
    features = (pooled / length) * np.float32(384.0 ** 0.5)
    hidden = np.maximum(features @ params["w"] + params["b"], 0)
    logits = hidden @ params["out"] + params["bias"]
    for i, c in enumerate(counts):
        logits[i, :, c:] = -np.inf
    return softmax(logits[:, 0, :], 1)


def parse_percent(cmd: str, text: str) -> tuple[bool, int | None]:
    numbers = NUMBER.findall(text)
    op = cmd.split("_", 1)[0]
    if not numbers:
        return (False, None) if op == "SET" else (True, None)
    if op not in ("SET", "INCREASE", "DECREASE") or len(numbers) != 1 or INVALID_NUM.search(text):
        return False, None
    n = int(numbers[0])
    if op == "SET":
        return (True, n) if 0 <= n <= 100 else (False, None)
    return (True, n) if 1 <= n <= 100 else (False, None)


packs = pack_model.load_locale_packs()
NEGATIVE, INVALID_NUM, QUESTION = build_language_rules(packs)
if not pack_model.is_up_to_date(packs) and pack_model.can_pack():
    pack_model.pack(packs)

tokenizer = UnigramTokenizer(pack_model.OUT_VOCAB)
params, labels, counts = load_heads(WEIGHTS_PATH)

opt = rt.SessionOptions()
opt.intra_op_num_threads = 4
opt.inter_op_num_threads = 1
opt.enable_cpu_mem_arena = False
opt.enable_mem_pattern = False
session = rt.InferenceSession(str(pack_model.OUT_ONNX), opt, providers=["CPUExecutionProvider"])
gc.collect()

# English examples plus optional localized examples, embedded once per worker.
# MiniLM maps 50+ languages into the same vector space, so English prototypes generalize across languages.
SEMANTIC_PROTOTYPES: dict[str, tuple[str, ...]] = {
    "INCREASE_AUDIO": ("turn up volume", "increase volume", "make it louder", "raise sound level", "more volume"),
    "DECREASE_AUDIO": ("turn down volume", "decrease volume", "make it quieter", "lower sound level", "less volume"),
    "MUTE_AUDIO": ("mute audio", "turn off sound", "no audio", "no sound", "without sound", "silence computer", "quiet"),
    "UNMUTE_AUDIO": ("unmute audio", "turn on sound", "restore sound", "enable audio"),
    "OPEN_DOWNLOADS": ("open downloads folder", "show downloaded files", "check what I downloaded"),
    "OPEN_EDITOR": ("open notepad", "write a quick note", "text editor"),
    "OPEN_CALCULATOR": ("open calculator", "calculate numbers", "do math", "add two numbers", "I need to calculate something"),
    "OPEN_BROWSER": ("open web browser", "launch browser", "open internet"),
    "OPEN_SETTINGS": ("open windows settings", "system preferences"),
}

REQ_IDX = labels["intent"].index("REQUEST")
NEG0_IDX = labels["neg"].index("0")


def encode_states(text: str) -> np.ndarray:
    ids = np.asarray(tokenizer.encode(text), dtype=np.int64)[None, :]
    mask = np.ones_like(ids)
    tids = np.zeros_like(ids)
    return session.run(None, {"input_ids": ids, "attention_mask": mask, "token_type_ids": tids})[0][0]


def mean_unit(states: np.ndarray) -> np.ndarray:
    vec = states.mean(axis=0)
    return vec / max(float(np.linalg.norm(vec)), 1e-10)


for pack in packs:
    examples = (pack.get("search") or {}).get("semanticExamples") or {}
    if not isinstance(examples, dict):
        continue
    for cmd in SEMANTIC_PROTOTYPES:
        phrases = examples.get(cmd)
        if isinstance(phrases, list):
            SEMANTIC_PROTOTYPES[cmd] += tuple(p for p in phrases if isinstance(p, str) and p.strip())

PROTO_VECTORS: dict[str, np.ndarray] = {
    cmd: np.stack([mean_unit(encode_states(p)) for p in phrases])
    for cmd, phrases in SEMANTIC_PROTOTYPES.items()
}


def semantic_fallback(states: np.ndarray, text: str) -> list[dict]:
    # Never match parameterized numeric queries via prototype similarity alone.
    if NUMBER.search(text):
        return []
    vec = mean_unit(states)
    ranked = sorted(
        ((cmd, float((mat @ vec).max())) for cmd, mat in PROTO_VECTORS.items()),
        key=lambda x: x[1],
        reverse=True,
    )
    best_cmd, best_sim = ranked[0]
    second_sim = ranked[1][1] if len(ranked) > 1 else 0.0
    margin = best_sim - second_sim
    # Generic request wording can resemble a math request even with a large margin.
    if best_cmd == "OPEN_CALCULATOR" and (best_sim < 0.81 or margin < 0.10):
        return []
    # Require strong semantic similarity AND clear separation from competing commands.
    if (best_sim >= 0.78 and margin >= 0.06) or (best_sim >= 0.73 and margin >= 0.18):
        conf = min(0.95, max(0.80, best_sim))
        return [{"Command": best_cmd, "Percent": None, "Confidence": round(conf, 4)}]
    return []


def suggest(text: str) -> list[dict]:
    if not text.strip() or NEGATIVE.search(text) or QUESTION.match(text):
        return []
    out = encode_states(text)
    content = out[1:-1] if len(out) > 2 else out[:1]
    probs = forward_attention(params, content[None, :, :], counts)

    p_obj, p_act, p_intent, p_neg = probs[0], probs[1], probs[2], probs[3]
    p_req = float(p_intent[REQ_IDX])
    p_not_neg = float(p_neg[NEG0_IDX])
    gate = min(p_req, p_not_neg)

    # Reject non-request intents (questions, irrelevant chitchat, multi-step).
    if int(p_intent.argmax()) != REQ_IDX or p_req < MIN_EMIT_CONFIDENCE:
        return []

    # Reject unsupported actions predicted with clear confidence (e.g. CLOSE_EDITOR, SET_BRIGHTNESS).
    top_cmd = f"{labels['action'][int(p_act.argmax())]}_{labels['obj'][int(p_obj.argmax())]}"
    top_pair_conf = min(float(p_act.max()), float(p_obj.max()))
    if top_cmd not in SUPPORTED and top_pair_conf >= 0.65:
        # Arithmetic verbs sometimes predict INCREASE_CALCULATOR, SET_MIC, etc.
        # Only recover a strong calculator match, never a system change.
        if gate >= MIN_EMIT_CONFIDENCE and not top_cmd.startswith(("CLOSE_", "MINIMIZE_")):
            match = semantic_fallback(out, text)
            if match and match[0]["Command"] == "OPEN_CALCULATOR":
                return match
        return []

    candidates: list[dict] = []
    if int(p_neg.argmax()) == NEG0_IDX and gate >= MIN_EMIT_CONFIDENCE:
        for ai, act in enumerate(labels["action"]):
            pa = float(p_act[ai])
            if pa < 0.15:
                continue
            for oi, obj in enumerate(labels["obj"]):
                po = float(p_obj[oi])
                if po < 0.15:
                    continue
                cmd = f"{act}_{obj}"
                if cmd not in SUPPORTED:
                    continue
                conf = min(gate, pa, po)
                if conf < MIN_EMIT_CONFIDENCE:
                    continue
                ok, percent = parse_percent(cmd, text)
                if not ok:
                    continue
                candidates.append({
                    "Command": cmd,
                    "Percent": percent,
                    "Confidence": round(conf, 4),
                })

    candidates.sort(key=lambda c: c["Confidence"], reverse=True)
    if not candidates or candidates[0]["Confidence"] < 0.80:
        # Elliptical phrases like "no audio", "without sound", "тишина" can confuse the binary neg head
        # while still mapping tightly to MUTE_AUDIO in MiniLM's shared multilingual embedding space.
        sem = semantic_fallback(out, text)
        if sem:
            return sem

    return candidates[:3]


if __name__ == "__main__":
    for line in sys.stdin:
        try:
            result = suggest(json.loads(line))
        except (ValueError, IndexError, TypeError):
            result = []
        print(json.dumps(result), flush=True)

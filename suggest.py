"""Lightweight local intent worker (CPU).

Runs E23, a MiniLM fine-tuned for Actions, which returns the object, action, intent and negation of
a request in one pass. Negation words, question prefixes and example phrases come from English
defaults and locales/*.json overlays. The worker only suggests ranked commands; it never executes them.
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

# Support both installed mode (./ml/lib) and dev repo mode (../../experiments/.../lib).
for lib_dir in (HERE / "ml/lib", HERE.parent.parent / "experiments/001-actions/encoders/lib"):
    if lib_dir.exists():
        sys.path.insert(0, str(lib_dir))

import numpy as np
import onnxruntime as rt

rt.set_default_logger_severity(3)

MODEL_DIR = Path(os.environ.get("ACTIONS_INTENT_DIR") or HERE / ".model/intent")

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
STANDALONE_CONFIDENCE = 0.80

# Tuned on the 324 development queries, not on the locked test. See ML.md.
CLASS_CONFIDENCE = 0.70
EXAMPLE_SIMILARITY = 0.85
EXAMPLE_MARGIN = 0.30
CLOSE_REJECT_CONFIDENCE = 0.65
UNSUPPORTED_REJECT_CONFIDENCE = 0.80


def load_locale_packs() -> list[dict]:
    packs: list[dict] = []
    for path in sorted((HERE / "locales").glob("*.json")):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            if isinstance(data, dict) and data.get("code"):
                packs.append(data)
        except (OSError, ValueError):
            continue
    return packs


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
            self.unk_id = int(f.readline().split("\t")[0])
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


def softmax(x: np.ndarray) -> np.ndarray:
    e = np.exp(x - x.max())
    return e / e.sum()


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


packs = load_locale_packs()
NEGATIVE, INVALID_NUM, QUESTION = build_language_rules(packs)

tokenizer = UnigramTokenizer(MODEL_DIR / "vocab.tsv")
labels = json.loads((MODEL_DIR / "labels.json").read_text(encoding="utf-8"))

opt = rt.SessionOptions()
opt.intra_op_num_threads = 4
opt.inter_op_num_threads = 1
opt.enable_cpu_mem_arena = False
opt.enable_mem_pattern = False
session = rt.InferenceSession(str(MODEL_DIR / "intent.onnx"), opt, providers=["CPUExecutionProvider"])
gc.collect()

# English examples plus optional localized examples, embedded once per worker.
# The encoder is multilingual, so English examples also cover Russian requests.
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
OUTPUTS = [f"{field}_logits" for field in FIELDS] + ["token_states"]


def encode(text: str) -> tuple[list[np.ndarray], np.ndarray]:
    """Return class probabilities in FIELDS order and the token states."""
    # Training phrases are almost all lowercase, and a capital letter changes the tokens.
    ids = np.asarray(tokenizer.encode(text.lower()), dtype=np.int64)[None, :]
    *logits, states = session.run(
        OUTPUTS, {"input_ids": ids, "attention_mask": np.ones_like(ids), "token_type_ids": np.zeros_like(ids)}
    )
    return [softmax(x[0]) for x in logits], states[0]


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
    cmd: np.stack([mean_unit(encode(p)[1]) for p in phrases])
    for cmd, phrases in SEMANTIC_PROTOTYPES.items()
}


def match_examples(states: np.ndarray, text: str) -> list[dict]:
    """Match a request without numbers to the example phrases of one command."""
    if NUMBER.search(text):
        return []
    vec = mean_unit(states)
    ranked = sorted(((float((mat @ vec).max()), cmd) for cmd, mat in PROTO_VECTORS.items()), reverse=True)
    (best, cmd), (second, _) = ranked[:2]
    if best < EXAMPLE_SIMILARITY or best - second < EXAMPLE_MARGIN:
        return []
    return [{"Command": cmd, "Percent": None, "Confidence": round(min(0.95, best), 4)}]


def suggest(text: str) -> list[dict]:
    if not text.strip() or NEGATIVE.search(text) or QUESTION.match(text):
        return []
    (p_obj, p_act, p_intent, p_neg), states = encode(text)
    p_request = float(p_intent[REQ_IDX])
    if int(p_intent.argmax()) != REQ_IDX or p_request < MIN_EMIT_CONFIDENCE or int(p_neg.argmax()) != NEG0_IDX:
        return []
    gate = min(p_request, float(p_neg[NEG0_IDX]))

    candidates: list[dict] = []
    for action, pa in zip(labels["action"], p_act):
        for obj, po in zip(labels["obj"], p_obj):
            cmd = f"{action}_{obj}"
            confidence = min(gate, float(pa), float(po))
            if cmd not in SUPPORTED or confidence < MIN_EMIT_CONFIDENCE:
                continue
            ok, percent = parse_percent(cmd, text)
            if ok:
                candidates.append({"Command": cmd, "Percent": percent, "Confidence": round(confidence, 4)})
    candidates.sort(key=lambda c: c["Confidence"], reverse=True)
    if candidates and candidates[0]["Confidence"] >= CLASS_CONFIDENCE:
        # C# shows a suggestion without a fuzzy match only from STANDALONE_CONFIDENCE.
        candidates[0]["Confidence"] = max(STANDALONE_CONFIDENCE, candidates[0]["Confidence"])
        return candidates[:3]

    # A confident unsupported request, such as closing an app or setting brightness, must not match examples.
    action = labels["action"][int(p_act.argmax())]
    confidence = min(float(p_act.max()), float(p_obj.max()))
    limit = CLOSE_REJECT_CONFIDENCE if action in ("CLOSE", "MINIMIZE") else UNSUPPORTED_REJECT_CONFIDENCE
    if not candidates and confidence >= limit:
        return []
    return match_examples(states, text) or candidates[:3]


if __name__ == "__main__":
    for line in sys.stdin:
        try:
            result = suggest(json.loads(line))
        except (ValueError, IndexError, TypeError):
            result = []
        print(json.dumps(result), flush=True)

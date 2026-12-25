"""Train and pack the two-stage calibrated WAC5 multilingual OTP model.

Zero external ML runtime dependencies beyond numpy + scipy (reads safetensors
and Unigram tokenizer.json directly). Reads only training files:
  - model/train.tsv
  - model/delivery.tsv
  - model/roles.tsv
  - model/desktop-negatives.tsv
  - model/gate-positives.tsv

Never reads evaluation/holdout/provider/desktop-noise files.

Output binary format ("WAC5"):
  48-bit bucketed FNV hash (65,536 buckets, delta-coded sorted uint32 suffixes),
  uint8 unigram cost, and 9 symmetric per-column int8 projections:
    0=spanLeft, 1=spanRight, 2=spanClause, 3=spanOuter,
    4=delivery,
    5=refLeft, 6=refRight, 7=refClause,
    8=docGate (Stage A whole-document OTP delivery gate)
"""
import argparse
import functools
import gzip
import hashlib
import json
import math
import re
import struct
import unicodedata
from pathlib import Path

import numpy as np
from scipy.optimize import minimize

ROOT = Path(__file__).resolve().parent
TEACHER = "minishlab/potion-multilingual-128M@73908c3438cf03b6a01bcb9611d62b23d0726f08"
FILES = {
    "model.safetensors": "14b5eb39cb4ce5666da8ad1f3dc6be4346e9b2d601c073302fa0a31bf7943397",
    "tokenizer.json": "19f1909063da3cfe3bd83a782381f040dccea475f4816de11116444a73e1b6a1",
}
BOUNDARY = frozenset("\n.!?;,。！？；，؟।॥።")
MARKS = re.compile(r"{[vn]}")
SPACE = "\u2581"


def fnv64(piece: str) -> int:
    h = 14695981039346656037
    for b in piece.encode("utf-8"):
        h = ((h ^ b) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return h


def load_safetensors_embeddings(path: Path) -> np.ndarray:
    with path.open("rb") as f:
        header_len = struct.unpack("<Q", f.read(8))[0]
        header = json.loads(f.read(header_len).decode("utf-8"))
        info = header["embeddings"]
        if info["dtype"] != "F32":
            raise ValueError(f"Unexpected dtype: {info['dtype']}")
        start, end = info["data_offsets"]
        f.seek(8 + header_len + start)
        data = f.read(end - start)
    arr = np.frombuffer(data, dtype="<f4").reshape(info["shape"]).copy()
    return arr


def build_unigram_tokenizer(vocab):
    """Exact Unigram DP matching LexicalModel.cs SegmentWord."""
    table = {}
    space_cost = 2000
    for idx, (text, score) in enumerate(vocab):
        if text == SPACE:
            space_cost = int(round(-score * 512))
        core = text[1:] if text.startswith(SPACE) else text
        if not core or len(text) > 64:
            continue
        if not all(unicodedata.category(ch)[0] in "LM" for ch in core):
            continue
        table[text] = (idx, int(round(-score * 512)))

    @functools.lru_cache(maxsize=65536)
    def encode_word(word: str):
        s = SPACE + word.lower()
        n = len(s)
        if n > 257:
            s = s[:257]
            n = len(s)
        best = [1 << 30] * (n + 1)
        best[0] = 0
        frm = [0] * (n + 1)
        tok = [-1] * (n + 1)
        for i in range(n):
            bi = best[i]
            limit = min(n, i + 64)
            for j in range(i + 1, limit + 1):
                hit = table.get(s[i:j])
                if hit is None:
                    if j != i + 1:
                        continue
                    sc = bi + (space_cost if i == 0 else 20000)
                    tid = -1
                else:
                    tid, c = hit
                    sc = bi + c
                if sc < best[j]:
                    best[j] = sc
                    frm[j] = i
                    tok[j] = tid
        out = []
        j = n
        while j > 0:
            if tok[j] >= 0:
                out.append(tok[j])
            j = frm[j]
        out.reverse()
        return tuple(out)

    return encode_word, table, space_cost


def words(s: str):
    start = None
    for i, ch in enumerate(s + " "):
        if unicodedata.category(ch)[0] in "LM":
            if start is None:
                start = i
        elif start is not None:
            yield s[start:i]
            start = None


def fit_logistic(X: np.ndarray, y: np.ndarray, sample_weight: np.ndarray = None,
                 C: float = 1.0, balanced: bool = False):
    """L2-regularized logistic regression with intercept via L-BFGS-B."""
    X = X.astype(np.float64, copy=False)
    y = y.astype(np.float64, copy=False)
    n, d = X.shape
    w = np.ones(n, dtype=np.float64) if sample_weight is None else sample_weight.astype(np.float64).copy()
    if balanced:
        pos = y == 1.0
        neg = ~pos
        wp = w[pos].sum()
        wn = w[neg].sum()
        if wp > 0 and wn > 0:
            total = wp + wn
            w[pos] *= 0.5 * total / wp
            w[neg] *= 0.5 * total / wn
    reg = 1.0 / max(C, 1e-8)

    def loss_and_grad(params):
        coef = params[:-1]
        b = params[-1]
        z = np.clip(X @ coef + b, -30.0, 30.0)
        # log(1 + exp(z)) - y*z
        loss_vec = np.logaddexp(0.0, z) - y * z
        loss = float(np.dot(w, loss_vec) + 0.5 * reg * np.dot(coef, coef))
        p = 1.0 / (1.0 + np.exp(-z))
        diff = w * (p - y)
        grad = np.empty(d + 1, dtype=np.float64)
        grad[:-1] = X.T @ diff + reg * coef
        grad[-1] = float(diff.sum())
        return loss, grad

    x0 = np.zeros(d + 1, dtype=np.float64)
    res = minimize(loss_and_grad, x0, jac=True, method="L-BFGS-B", options={"maxiter": 600, "ftol": 1e-10})
    return res.x[:-1].astype(np.float32), float(res.x[-1])


def pool(weights: np.ndarray, ids):
    if not ids:
        return np.zeros(weights.shape[1], dtype=np.float32)
    return weights[list(ids)].sum(axis=0) / math.sqrt(len(ids) + 2)


def load_tsv_pairs(path: Path, stop_marker: str = None):
    rows = []
    for line in path.read_text("utf8").splitlines():
        if stop_marker and line.startswith(stop_marker):
            break
        if not line or line.startswith("#"):
            continue
        a, b = line.split("\t", 1)
        rows.append((a, b.replace(r"\n", "\n")))
    return rows


def write_wac5(dst: Path, h: np.ndarray, c: np.ndarray, w_real: np.ndarray,
               space_cost: int, biases: tuple):
    order = np.argsort(h, kind="stable")
    h = h[order]
    c = c[order]
    w_real = w_real[order].astype(np.float32)
    n = len(h)
    ncols = w_real.shape[1]
    assert ncols == 9

    h48 = h >> 16
    if np.any(h48[1:] == h48[:-1]):
        raise ValueError("48-bit hash collision detected")
    buckets = (h >> 48).astype(np.uint32)
    counts = np.bincount(buckets, minlength=65536)
    if int(counts.max()) > 255:
        raise ValueError(f"Bucket overflow: {counts.max()}")
    suf32 = ((h >> 16) & 0xFFFFFFFF).astype(np.uint32)
    delta32 = suf32.copy()
    same = buckets[1:] == buckets[:-1]
    delta32[1:][same] = suf32[1:][same] - suf32[:-1][same]

    c_min = int(c.min())
    c_max = int(c.max())
    c_step = np.float32(max(c_max - c_min, 1) / 255.0)
    cq = np.clip(np.rint((c - c_min) / c_step), 0, 255).astype(np.uint8)

    col_scales = np.empty(ncols, dtype=np.float32)
    q8 = np.empty((ncols, n), dtype=np.int8)
    w_hat = np.empty_like(w_real)
    for k in range(ncols):
        cap = float(np.percentile(np.abs(w_real[:, k]), 99.95))
        s = max(cap / 127.0, 1e-8)
        col_scales[k] = np.float32(s)
        q8[k] = np.clip(np.rint(w_real[:, k] / s), -127, 127).astype(np.int8)
        w_hat[:, k] = q8[k].astype(np.float32) * col_scales[k]

    err = w_real - w_hat
    rel_rmse = float(np.sqrt(np.mean(err ** 2)) / max(float(np.sqrt(np.mean(w_real ** 2))), 1e-8))
    cos = [float((w_real[:, k] * w_hat[:, k]).sum() / (np.linalg.norm(w_real[:, k]) * np.linalg.norm(w_hat[:, k]))) for k in range(ncols)]

    # Header: magic(4) + n(4) + space_cost(2) + c_min(2) + c_step(4) + 4 biases(16) + 9 scales(36)
    out = bytearray()
    out += struct.pack("<4sIHHf4f9f", b"WAC5", n, int(space_cost), c_min, float(c_step),
                       *[float(b) for b in biases], *col_scales.tolist())
    out += counts.astype(np.uint8).tobytes()
    for shift in (24, 16, 8, 0):
        out += ((delta32 >> shift) & 0xFF).astype(np.uint8).tobytes()
    out += cq.tobytes()
    for k in range(ncols):
        out += q8[k].tobytes()

    dst.parent.mkdir(parents=True, exist_ok=True)
    with dst.open("wb") as f:
        with gzip.GzipFile(filename="", mode="wb", fileobj=f, compresslevel=9, mtime=0) as z:
            z.write(out)

    digest = hashlib.sha256(dst.read_bytes()).hexdigest()
    print(f"WAC5 {n} subwords; 9 heads; raw={len(out):,} bytes; gz={dst.stat().st_size:,} bytes; "
          f"relRMSE={rel_rmse:.5f}; minCos={min(cos):.5f}; meanCos={np.mean(cos):.5f}; SHA-256={digest}")


def build(args):
    for name, digest in FILES.items():
        h = hashlib.sha256((args.source / name).read_bytes()).hexdigest()
        if h != digest:
            raise ValueError(f"Digest mismatch for {name}: {h}")
    print("Verified pinned upstream SHA-256 digests.")

    vocab = json.loads((args.source / "tokenizer.json").read_text("utf8"))["model"]["vocab"]
    weights = load_safetensors_embeddings(args.source / "model.safetensors")
    # Per-subword norm clipping matches WAC3/WAC4.
    weights *= np.minimum(1.0, 14.0 / np.maximum(0.001, np.linalg.norm(weights, axis=1)))[:, None]
    encode_word, table, space_cost = build_unigram_tokenizer(vocab)

    def pieces(text: str):
        return [i for word in words(MARKS.sub(" ", text)) for i in encode_word(word)]

    original = load_tsv_pairs(ROOT / "train.tsv")
    roles = load_tsv_pairs(ROOT / "roles.tsv")
    delivery_rows = load_tsv_pairs(ROOT / "delivery.tsv")
    desktop_negs = load_tsv_pairs(ROOT / "desktop-negatives.tsv")

    pos_docs = [t for _, t in original if "{v}" in t and "{n}" not in t]
    neg_docs = [t for _, t in original if "{n}" in t and "{v}" not in t]
    # Keep Stage B Span head clean (same supervision as WAC4): desktop noise
    # filtering is Stage A docGate's job, so generic auth words stay uncorrupted.
    span_docs = [(t, 1.0) for _, t in original]
    for i, p in enumerate(pos_docs):
        for k in range(3):
            n = neg_docs[(i * 7 + k * 13) % len(neg_docs)]
            span_docs.append((p + "\n" + n, 0.25))
            span_docs.append((n + "; " + p, 0.25))

    breaker = "[" + re.escape("".join(sorted(BOUNDARY))) + "]"
    xs, ys, sw = [], [], []
    for text, importance in span_docs:
        for mark in MARKS.finditer(text):
            a, b = mark.span()
            left = max((j + 1 for j in range(a) if text[j] in BOUNDARY), default=0)
            right = next((j for j in range(b, len(text)) if text[j] in BOUNDARY), len(text))
            pre, post = pieces(text[left:a]), pieces(text[b:right])
            if not pre and not post:
                pre = next((ids for c in reversed(re.split(breaker, text[:left])) if (ids := pieces(c))), [])
                post = next((ids for c in re.split(breaker, text[right:]) if (ids := pieces(c))), [])
            groups = (pre[-12:], post[:12], pre[-20:] + post[:20], (pieces(text[:left]) + pieces(text[right:]))[:48])
            xs.append(np.concatenate([pool(weights, g) for g in groups]))
            ys.append(1.0 if mark[0] == "{v}" else 0.0)
            sw.append(importance)
    X_span = np.stack(xs)
    y_span = np.array(ys)
    w_span = np.array(sw)
    span_coef, span_bias = fit_logistic(X_span, y_span, sample_weight=w_span, C=0.8)
    span_pred = (X_span @ span_coef + span_bias) >= 0
    print(f"Span head: {len(y_span)} spans (pos={int(y_span.sum())}, neg={int((1-y_span).sum())}), train acc={(span_pred==y_span).mean():.4f}, bias={span_bias:.4f}")

    # Delivery head (col 4)
    dx, dy = [], []
    for label, phrase in delivery_rows:
        if label not in ("use", "other"):
            raise ValueError(label)
        dx.append(pool(weights, pieces(phrase)[:24]))
        dy.append(1.0 if label == "use" else 0.0)
    X_del = np.stack(dx)
    y_del = np.array(dy)
    del_coef, del_bias = fit_logistic(X_del, y_del, C=1.0, balanced=True)
    print(f"Delivery head: {len(y_del)} phrases, train acc={(((X_del @ del_coef + del_bias)>=0)==y_del).mean():.4f}, bias={del_bias:.4f}")

    # Reference role head (cols 5..7) — augmented with flattened layouts, auth headings, AND desktop negatives!
    headings = {
        "en": "Account security notification", "ja": "ログイン認証についてのお知らせ",
        "zh": "账户登录验证通知", "fr": "Notification de sécurité du compte",
        "de": "Sicherheitshinweis zur Anmeldung", "es": "Aviso de seguridad de acceso",
        "ar": "إشعار أمان تسجيل الدخول", "tr": "Hesap giriş güvenliği bildirimi",
        "ru": "Уведомление о безопасности входа", "hi": "खाते की सुरक्षा सूचना",
        "ko": "계정 보안 알림",
    }
    # Reference role head (cols 5..7) — keep clean (original + roles, matching WAC4)
    # so desktop noise never pushes real OTP labels into the reference class.
    role_sources = original + roles
    role_examples = [(t, 1.0) for _, t in role_sources]
    for lang, text in role_sources:
        flat = text.replace("\n", " ")
        if flat != text:
            role_examples.append((flat, 0.5))
        role_examples.append((headings.get(lang, headings["en"]) + " " + flat, 0.4))

    rx, ry, rw = [], [], []
    for text, importance in role_examples:
        for mark in MARKS.finditer(text):
            a, b = mark.span()
            left = max((j + 1 for j in range(a) if text[j] in BOUNDARY), default=0)
            right = next((j for j in range(b, len(text)) if text[j] in BOUNDARY), len(text))
            pre, post = pieces(text[left:a]), pieces(text[b:right])
            groups = (pre[-4:], post[:4], pre[-20:] + post[:20])
            rx.append(np.concatenate([pool(weights, g) for g in groups]))
            ry.append(1.0 if mark[0] == "{n}" else 0.0)
            rw.append(importance)
    X_role = np.stack(rx)
    y_role = np.array(ry)
    w_role = np.array(rw)
    role_coef, role_bias = fit_logistic(X_role, y_role, sample_weight=w_role, C=0.8, balanced=True)
    print(f"Role head: {len(y_role)} spans (ref={int(y_role.sum())}), train acc={(((X_role @ role_coef + role_bias)>=0)==y_role).mean():.4f}, bias={role_bias:.4f}")

    # Stage A — Document OTP delivery gate (col 8).
    # Learns P(this entire notification delivers a usable OTP | document subwords)
    # under realistic desktop negative pressure (dev, CI, IM, sys, commerce, status).
    roles_for_gate = load_tsv_pairs(ROOT / "roles.tsv", stop_marker="# This head detects a *named reference*")
    gate_pos = load_tsv_pairs(ROOT / "gate-positives.tsv")
    gx, gy, gw, gg, g_is_desk = [], [], [], [], []
    gid = 0

    def add_gate(doc_gid: int, text: str, is_pos: bool, importance: float, is_desk: bool = False):
        ids = pieces(text)[:64]
        if len(ids) < 2:
            return
        gx.append(pool(weights, ids))
        gy.append(1.0 if is_pos else 0.0)
        gw.append(importance)
        gg.append(doc_gid)
        g_is_desk.append(is_desk)

    for _, t in original:
        has_v = "{v}" in t
        add_gate(gid, t, has_v, 1.0)
        flat = t.replace("\n", " ")
        if flat != t:
            add_gate(gid, flat, has_v, 0.5)
        gid += 1
    for _, t in gate_pos:
        add_gate(gid, t, True, 1.2)
        flat = t.replace("\n", " ")
        if flat != t:
            add_gate(gid, flat, True, 0.6)
        gid += 1
    for _, t in roles_for_gate:
        has_v = "{v}" in t
        add_gate(gid, t, has_v, 0.9)
        flat = t.replace("\n", " ")
        if flat != t:
            add_gate(gid, flat, has_v, 0.45)
        gid += 1
    for label, phrase in delivery_rows:
        add_gate(gid, phrase, label == "use", 0.7)
        gid += 1
    for _, t in desktop_negs:
        add_gate(gid, t, False, 1.0, is_desk=True)
        flat = t.replace("\n", " ")
        if flat != t:
            add_gate(gid, flat, False, 0.5, is_desk=True)
        gid += 1

    X_gate = np.stack(gx)
    y_gate = np.array(gy)
    w_gate = np.array(gw)
    gids = np.array(gg)
    is_desk = np.array(g_is_desk)
    gate_C = 0.05
    # Grouped 5-fold CV diagnostic (original + flattened variants stay together).
    uniq = np.unique(gids)
    rng = np.random.default_rng(17)
    folds = np.array_split(rng.permutation(uniq), 5)
    oof = np.zeros(len(y_gate))
    for f in range(5):
        va_set = set(folds[f].tolist())
        va = np.array([g in va_set for g in gids])
        tr = ~va
        c_f, b_f = fit_logistic(X_gate[tr], y_gate[tr], sample_weight=w_gate[tr], C=gate_C, balanced=True)
        oof[va] = X_gate[va] @ c_f + b_f
    pos_s = oof[y_gate == 1.0]
    neg_s = oof[y_gate == 0.0]
    desk_s = oof[is_desk]
    auc = float((pos_s[:, None] > neg_s[None, :]).mean() + 0.5 * (pos_s[:, None] == neg_s[None, :]).mean())
    d_auc = float((pos_s[:, None] > desk_s[None, :]).mean() + 0.5 * (pos_s[:, None] == desk_s[None, :]).mean())
    print(f"Gate grouped 5-fold OOF (C={gate_C}, balanced=True): AUC={auc:.4f}, deskAUC={d_auc:.4f}")
    for thr in (-0.8, -0.6, -0.4, -0.2, 0.0, 0.2, 0.4):
        print(f"  thr={thr:+.1f}: Rec={(pos_s>=thr).mean():.3f}  allFPR={(neg_s>=thr).mean():.3f}  deskFPR={(desk_s>=thr).mean():.3f}")

    gate_coef, gate_bias = fit_logistic(X_gate, y_gate, sample_weight=w_gate, C=gate_C, balanced=True)
    print(f"Gate head: {len(y_gate)} docs (pos={int(y_gate.sum())}, neg={int((1-y_gate).sum())}), bias={gate_bias:.4f}")
    # Print most extreme single-token weights to sanity-check for sender/channel shortcuts.
    probe_words = ["email", "mail", "code", "verification", "verify", "otp", "commit", "build", "hash", "error", "order", "invoice", "discount", "coupon", "room", "password", "login", "sign"]
    scored = []
    for pw in probe_words:
        ids = encode_word(pw)
        if ids:
            scored.append((pw, float((weights[list(ids)] @ gate_coef).mean())))
    print("  Gate token sanity:", "  ".join(f"{k}={v:+.2f}" for k, v in sorted(scored, key=lambda kv: -kv[1])))

    # Project all valid subwords into 9-column table
    records = sorted((fnv64(text), idx, cost) for text, (idx, cost) in table.items())
    if any(a[0] == b[0] for a, b in zip(records, records[1:])):
        raise ValueError("Vocabulary 64-bit hash collision")

    hashes = np.array([r[0] for r in records], dtype="<u8")
    idxs = np.array([r[1] for r in records], dtype=np.int64)
    costs = np.array([r[2] for r in records], dtype="<u2")

    proj_span = weights[idxs] @ span_coef.reshape(4, -1).T
    proj_del = weights[idxs] @ del_coef[:, None]
    proj_role = weights[idxs] @ role_coef.reshape(3, -1).T
    proj_gate = weights[idxs] @ gate_coef[:, None]
    w_real = np.hstack([proj_span, proj_del, proj_role, proj_gate]).astype(np.float32)

    write_wac5(args.output, hashes, costs, w_real, space_cost, (span_bias, del_bias, role_bias, gate_bias))
    print(f"Teacher: {TEACHER}")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--source", type=Path, required=True, help="directory with pinned model.safetensors and tokenizer.json")
    p.add_argument("--output", type=Path, default=ROOT / "context.bin.gz")
    build(p.parse_args())

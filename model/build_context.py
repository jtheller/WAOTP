"""Build the local, position-dependent OTP ranker from frozen multilingual vectors.
External weights are build inputs only. No evaluation files, inboxes, or codes are read."""
import argparse
import functools
import gzip
import hashlib
import json
import math
import os
from pathlib import Path
import re
import struct
import unicodedata

os.environ["OPENBLAS_NUM_THREADS"] = "1"
import numpy as np
from safetensors import safe_open
from sklearn.linear_model import LogisticRegression
from tokenizers import Tokenizer

ROOT = Path(__file__).resolve().parent
TEACHER = "minishlab/potion-multilingual-128M@73908c3438cf03b6a01bcb9611d62b23d0726f08"
FILES = {"model.safetensors": "14b5eb39cb4ce5666da8ad1f3dc6be4346e9b2d601c073302fa0a31bf7943397",
         "tokenizer.json": "19f1909063da3cfe3bd83a782381f040dccea475f4816de11116444a73e1b6a1"}
BOUNDARY = frozenset("\n.!?;,。！？；，؟।॥።")
MARKS = re.compile(r"{[vn]}")
VIEWS = 4
# Position features share a single frozen embedding space. A view ends at the
# candidate or sentence boundary; a separate view gives the subject/next clause.
def views(before, after, rest):
    return (before[-12:], after[:12], (before[-20:]+after[:20]), rest[:48])

def words(s):
    start = None
    for i, ch in enumerate(s + " "):
        if unicodedata.category(ch)[0] in "LM":
            if start is None: start = i
        elif start is not None:
            yield s[start:i]; start = None

def fnv(piece):
    h = 14695981039346656037
    for v in piece.encode("utf-8"):
        h = ((h ^ v) * 1099511628211) & 0xffffffffffffffff
    return h

def build(args):
    for name, digest in FILES.items():
        with (args.source / name).open("rb") as f:
            if hashlib.file_digest(f, "sha256").hexdigest() != digest: raise ValueError(name)
    path = args.source / "tokenizer.json"
    tokenizer = Tokenizer.from_file(str(path))
    vocab = json.loads(path.read_text("utf8"))["model"]["vocab"]
    with safe_open(str(args.source / "model.safetensors"), framework="np") as f:
        weights = f.get_tensor("embeddings")
    # Per-subword clipping keeps a rare spelling from drowning out a phrase.
    weights *= np.minimum(1, 14 / np.maximum(0.001, np.linalg.norm(weights, axis=1)))[:, None]
    @functools.lru_cache(None)
    def tokens(word):
        return tuple(i for i in tokenizer.encode(word.lower()).ids if i > 1 and vocab[i][0] != "▁")
    def pieces(text):
        return [i for word in words(MARKS.sub(" ", text)) for i in tokens(word)]
    pos, neg, original = [], [], []
    for row in (ROOT / "train.tsv").read_text("utf8").splitlines():
        if not row or row.startswith("#"): continue
        lang, text = row.split("\t"); text = text.replace(r"\n", "\n")
        original.append((lang,text))
        if "{v}" in text and "{n}" not in text: pos.append(text)
        if "{n}" in text and "{v}" not in text: neg.append(text)
    docs = [t for lang,t in original]
    # Swap clause order and swap values. Labels follow the actual candidate,
    # not the language, sender, number, or first/last position in the document.
    for i,p in enumerate(pos):
        for k in range(3):
            n = neg[(i*7+k*13) % len(neg)]
            docs += [p+"\n"+n, n+"; "+p]
    xs, ys, sample_weights = [], [], []
    for i,text in enumerate(docs):
        marks = list(MARKS.finditer(text))
        for mark in marks:
            a,b=mark.span()
            left=max((j+1 for j in range(a) if text[j] in BOUNDARY),default=0)
            right=next((j for j in range(b,len(text)) if text[j] in BOUNDARY),len(text))
            pre, post = pieces(text[left:a]), pieces(text[b:right])
            if not pre and not post:
                # A code on its own line usually belongs to the label immediately
                # above/below it, not to the opening salutation of a long email.
                breaker = "[" + re.escape("".join(sorted(BOUNDARY))) + "]"
                pre = next((ids for c in reversed(re.split(breaker,text[:left])) if (ids:=pieces(c))), [])
                post = next((ids for c in re.split(breaker,text[right:]) if (ids:=pieces(c))), [])
            groups=views(pre,post,pieces(text[:left])+pieces(text[right:]))
            row=[weights[g].sum(axis=0)/math.sqrt(len(g)+2) if g else np.zeros(256) for g in groups]
            xs.append(np.concatenate(row)); ys.append(mark[0]=="{v}")
            sample_weights.append(1 if i<len(original) else .22)
    model=LogisticRegression(C=0.8,random_state=17,max_iter=1500,tol=1e-8)
    model.fit(np.stack(xs),ys,sample_weight=sample_weights)
    projected=weights @ model.coef_.reshape(VIEWS,-1).astype(np.float32).T
    scales=np.maximum(1e-8,np.abs(projected).max(axis=0)/32760).astype("<f4")
    quant=np.rint(projected/scales).astype("<i2")
    # Runtime indexes UTF-8 FNV keys only; validate that the frozen vocabulary
    # has no collisions. Keep pieces a lexical run can actually produce.
    records=[]
    for idx,(text,score) in enumerate(vocab):
        core=text.removeprefix("▁")
        if not core or len(text)>64 or not all(unicodedata.category(ch)[0] in "LM" for ch in core): continue
        records.append((fnv(text),idx,int(round(-score*512))))
    records.sort()
    if any(a[0]==b[0] for a,b in zip(records,records[1:])): raise ValueError("Vocabulary hash collision")
    # Independently predict whether the clause *after* a displayed value asks
    # the reader to use that value. Its input has no subject, sender or code.
    examples, labels = [], []
    for row in (ROOT / "delivery.tsv").read_text("utf8").splitlines():
        if not row or row.startswith("#"): continue
        label, phrase = row.split("\t")
        if label not in ("use", "other"): raise ValueError(label)
        ids = pieces(phrase)[:24]
        examples.append(weights[ids].sum(axis=0)/math.sqrt(len(ids)+2))
        labels.append(label == "use")
    delivery = LogisticRegression(C=1,random_state=17,max_iter=1500,tol=1e-8,class_weight="balanced")
    delivery.fit(np.stack(examples),labels)
    direction = weights @ delivery.coef_[0].astype(np.float32)
    scale = np.float32(max(1e-8,np.abs(direction).max()/32760))
    extra = np.rint(direction/scale).astype("<i2")
    # A separate, local role reader can reject a named account, device or
    # reference without moving the original multilingual extraction boundary.
    # It gets no document-level authentication words and never proposes a code.
    rx, ry, rw = [], [], []
    role_docs = original + [tuple(row.split("\t")) for row in (ROOT / "roles.tsv").read_text("utf8").splitlines()
                            if row and not row.startswith("#")]
    # A notification can flatten a heading into the first body sentence. Vary
    # that heading independently of the candidate's role so "authentication"
    # elsewhere is not learned as evidence that every number is a credential.
    headings={"en":"Account security notification", "ja":"ログイン認証についてのお知らせ",
              "zh":"账户登录验证通知", "fr":"Notification de sécurité du compte",
              "de":"Sicherheitshinweis zur Anmeldung", "es":"Aviso de seguridad de acceso",
              "ar":"إشعار أمان تسجيل الدخول", "tr":"Hesap giriş güvenliği bildirimi",
              "ru":"Уведомление о безопасности входа", "hi":"खाते की सुरक्षा सूचना"}
    examples=[(text,1.0) for lang,text in role_docs]
    for lang,text in role_docs:
        flat=text.replace(r"\n"," ")
        if flat!=text:examples.append((flat,0.5))
        examples.append((headings.get(lang,headings["en"])+" "+flat,0.5))
    for text,importance in examples:
        text = text.replace(r"\n", "\n")
        for mark in MARKS.finditer(text):
            a,b = mark.span()
            left=max((j+1 for j in range(a) if text[j] in BOUNDARY),default=0)
            right=next((j for j in range(b,len(text)) if text[j] in BOUNDARY),len(text))
            pre,post = pieces(text[left:a]),pieces(text[b:right])
            groups=(pre[-4:],post[:4],pre[-20:]+post[:20])
            rx.append(np.concatenate([weights[g].sum(axis=0)/math.sqrt(len(g)+2) if g else np.zeros(256) for g in groups]))
            ry.append(mark[0]=="{n}")
            rw.append(importance)
    reference=LogisticRegression(C=0.8,random_state=17,max_iter=1500,tol=1e-8,class_weight="balanced")
    reference.fit(np.stack(rx),ry,sample_weight=rw)
    role_weights=weights @ reference.coef_.reshape(3,-1).astype(np.float32).T
    role_scales=np.maximum(1e-8,np.abs(role_weights).max(axis=0)/32760).astype("<f4")
    role_quant=np.rint(role_weights/role_scales).astype("<i2")
    out=bytearray(struct.pack("<4sIf4fff",b"WAC3",len(records),model.intercept_[0],*scales,delivery.intercept_[0],scale))
    out+=struct.pack("<f3f",reference.intercept_[0],*role_scales)
    # Keep the standalone metaspace for tokenization cost; it has no semantic vote.
    space=vocab.index(next(v for v in vocab if v[0]=="▁"))
    out+=struct.pack("<H",round(-vocab[space][1]*512))
    for h,idx,cost in records: out+=struct.pack("<QH",h,cost)+quant[idx].tobytes()+extra[idx].tobytes()+role_quant[idx].tobytes()
    with args.output.open("wb") as f:
        with gzip.GzipFile(filename="",mode="wb",fileobj=f,compresslevel=9,mtime=0) as z: z.write(out)
    print(TEACHER,len(original),"original training messages;",len(records),"subwords;",len(xs),"labelled spans;",
          args.output.stat().st_size,"bytes; SHA-256",hashlib.sha256(args.output.read_bytes()).hexdigest())

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--source",type=Path,required=True,help="directory with both pinned upstream files")
    p.add_argument("--output",type=Path,default=ROOT/"context.bin.gz")
    build(p.parse_args())

"""Convert a WAC3 context.bin.gz into compact deterministic WAC4 format.

Format: 48-bit bucketed hash (65,536 buckets + delta-coded sorted uint32 suffix,
zero collisions across all 485,619 subwords), uint8 quantized unigram cost, and
symmetric per-column int8 quantized projection weights (clip 99.95%, planar on
disk for gzip efficiency, interleaved in RAM for cache-friendly lookup).

Cuts disk size from ~11.7 MB to ~5.5 MB (-53%) and resident RAM from ~20.7 MB
to ~6.6 MB (-68%) with ~0.9998 minimum cosine similarity across all 8 heads.
"""
import argparse
import gzip
import hashlib
import struct
from pathlib import Path

import numpy as np


def pack(src: Path, dst: Path):
    raw = gzip.open(src, "rb").read()
    magic, n, bias = struct.unpack_from("<4sIf", raw, 0)
    if magic != b"WAC3":
        raise ValueError(f"Expected WAC3 input, got {magic!r}")
    scales = np.array(struct.unpack_from("<4f", raw, 12), dtype=np.float32)
    dbias, dscale, rbias = struct.unpack_from("<fff", raw, 28)
    rscales = np.array(struct.unpack_from("<3f", raw, 40), dtype=np.float32)
    space_cost, = struct.unpack_from("<H", raw, 52)

    dt = np.dtype([("h", "<u8"), ("c", "<u2"), ("w", "<i2", 8)])
    arr = np.frombuffer(raw, dtype=dt, offset=54, count=n)
    order = np.argsort(arr["h"], kind="stable")
    h = arr["h"][order]
    c = arr["c"][order]
    w = arr["w"][order].astype(np.float32)

    # Fold original per-head scales into int8 column scales directly.
    old_col_scales = np.array(
        [scales[0], scales[1], scales[2], scales[3], dscale, rscales[0], rscales[1], rscales[2]],
        dtype=np.float32,
    )
    w_real = w * old_col_scales[None, :]

    write_wac4(dst, h, c, w_real, space_cost, bias, dbias, rbias)


def write_wac4(dst: Path, h: np.ndarray, c: np.ndarray, w_real: np.ndarray,
               space_cost: int, bias: float, dbias: float, rbias: float):
    order = np.argsort(h, kind="stable")
    h = h[order]
    c = c[order]
    w_real = w_real[order].astype(np.float32)
    n = len(h)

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

    col_scales = np.empty(8, dtype=np.float32)
    q8 = np.empty((8, n), dtype=np.int8)
    w_hat = np.empty_like(w_real)
    for k in range(8):
        cap = float(np.percentile(np.abs(w_real[:, k]), 99.95))
        s = max(cap / 127.0, 1e-8)
        col_scales[k] = np.float32(s)
        q8[k] = np.clip(np.rint(w_real[:, k] / s), -127, 127).astype(np.int8)
        w_hat[:, k] = q8[k].astype(np.float32) * col_scales[k]

    err = w_real - w_hat
    rel_rmse = float(np.sqrt(np.mean(err ** 2)) / max(float(np.sqrt(np.mean(w_real ** 2))), 1e-8))
    cos = [float((w_real[:, k] * w_hat[:, k]).sum() / (np.linalg.norm(w_real[:, k]) * np.linalg.norm(w_hat[:, k]))) for k in range(8)]

    out = bytearray()
    out += struct.pack("<4sIHHf", b"WAC4", n, int(space_cost), c_min, float(c_step))
    out += struct.pack("<fff8f", float(bias), float(dbias), float(rbias), *col_scales.tolist())
    out += counts.astype(np.uint8).tobytes()
    for shift in (24, 16, 8, 0):
        out += ((delta32 >> shift) & 0xFF).astype(np.uint8).tobytes()
    out += cq.tobytes()
    for k in range(8):
        out += q8[k].tobytes()

    dst.parent.mkdir(parents=True, exist_ok=True)
    with dst.open("wb") as f:
        with gzip.GzipFile(filename="", mode="wb", fileobj=f, compresslevel=9, mtime=0) as z:
            z.write(out)

    digest = hashlib.sha256(dst.read_bytes()).hexdigest()
    print(f"WAC4 {n} subwords; raw={len(out):,} bytes; gz={dst.stat().st_size:,} bytes; "
          f"relRMSE={rel_rmse:.5f}; minCos={min(cos):.5f}; meanCos={np.mean(cos):.5f}; SHA-256={digest}")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--input", type=Path, required=True)
    p.add_argument("--output", type=Path, required=True)
    args = p.parse_args()
    pack(args.input, args.output)

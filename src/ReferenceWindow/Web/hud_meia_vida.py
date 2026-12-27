"""Measure HUD states on the local 30 Hz AlphaYellow cut, without audio or a game client."""

import argparse
import csv
import hashlib
import json
import os
from collections import Counter
from pathlib import Path
from tempfile import TemporaryDirectory

for flag in ("OMP_NUM_THREADS", "MKL_NUM_THREADS", "OPENBLAS_NUM_THREADS"):
    os.environ[flag] = "1"

import cv2
import numpy as np
from scipy.ndimage import median_filter, uniform_filter1d

cv2.setNumThreads(1)
RATE = 30
CUT = "fd21533c576dac6c36fde2994793c3965def7705c73d7bbfbef9badec365ac7b"


def digest(path):
    h = hashlib.sha256()
    with path.open("rb") as fp:
        for piece in iter(lambda: fp.read(2**20), b""):
            h.update(piece)
    return h.hexdigest()


def decode(path, cache):
    cap = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG, [cv2.CAP_PROP_N_THREADS, 2])
    if (
        not cap.isOpened()
        or cap.get(3) != 640
        or cap.get(4) != 360
        or cap.get(5) != 30
        or cap.get(7) != 108000
    ):
        raise ValueError("Esperado referencia.mp4 640x360/30 com 108000 quadros")
    data = np.lib.format.open_memmap(
        cache, mode="w+", shape=(108000, 14, 145, 2), dtype=np.uint8
    )
    for i in range(len(data)):
        ok, im = cap.read()
        if not ok:
            raise ValueError(f"Video incompleto no quadro {i}")
        roi = np.hstack((im[345:359, 2:42], im[345:359, 126:166], im[345:359, 575:640]))
        cc = cv2.cvtColor(roi, cv2.COLOR_BGR2YCrCb)
        data[i, :, :, 0] = cc[:, :, 0]
        data[i, :, :, 1] = cc[:, :, 2]
    data.flush()
    cap.release()
    return data


# HUD coordinates are measured in the concatenated bottom bands at y=345.
# Position in thirds of a pixel. Each cell covers 20 source pixels at 1920x1080.
CELLS = [36, 56, 76, 166, 186, 206, 272, 292, 334, 354, 374, 352, 372]


def glyphs(path):
    blob = Path(path).read_bytes()
    if blob[:4] != b"IDSP" or len(blob) != 33598:
        raise ValueError("Expected Steam 70 sprites/640hud7.spr")
    strip = np.frombuffer(blob[830:], np.uint8).reshape(128, 256)
    return np.stack([strip[:24, i * 24 : i * 24 + 20] for i in range(10)])


def highpass(y):
    n, h, w = y.shape
    return y - cv2.GaussianBlur(y.reshape(n * h, w), (5, 5), 1.28).reshape(y.shape)


def normalize(v):
    return v / np.maximum(np.linalg.norm(v, axis=1, keepdims=True), 1e-6)


def patterns(digits, shift):
    template = np.zeros((10, 42, 39), np.float32)
    template[:, 9:33, 9 + shift : 29 + shift] = digits
    return normalize(
        highpass(template.reshape(10, 14, 3, 13, 3).mean((2, 4)))[
            :, 2:12, 3:10
        ].reshape(10, -1)
    )


def features(data):
    # The chroma cue helps when a bright moving texture crosses the HUD.
    for i in range(0, len(data), 1200):
        section = data[i : i + 1200].astype("f")
        b = highpass(section[:, :, :, 0] - 0.38 * section[:, :, :, 1])
        yield (
            i,
            np.stack(
                [b[:, 2:12, x // 3 : x // 3 + 7].reshape(len(b), -1) for x in CELLS], 1
            ),
        )


def ocr(data, digits):
    raw = np.empty((len(data), len(CELLS), 11), np.float32)
    base = [patterns(digits, x) for x in range(3)]
    # Refine each template with high-quality examples in the same capture.
    sums = np.zeros((3, 10, 70))
    counts = np.zeros((3, 10))
    for i, f in features(data):
        for j, x in enumerate(CELLS):
            u = normalize(f[:, j])
            scores = u @ base[x % 3].T
            top = scores.argmax(1)
            good = scores.max(1) > 0.77
            np.add.at(sums[x % 3], top[good], u[good])
            np.add.at(counts[x % 3], top[good], 1)
    ref = [
        normalize(t + 1.9 * s / np.maximum(c[:, None], 150))
        for t, s, c in zip(base, sums, counts)
    ]
    for i, f in features(data):
        for j, x in enumerate(CELLS):
            v = f[:, j]
            d = np.linalg.norm(v, axis=1)
            raw[i : i + len(v), j, :10] = v @ ref[x % 3].T / np.maximum(48, d[:, None])
            raw[i : i + len(v), j, 10] = d
    return raw


def icons(data):
    # Calibrated on distinct silhouettes at bottom right in the same video.
    refs = []
    for anchors in [
        [1200, 1350, 1440, 1870, 3040, 3599],
        [1993, 2225, 2370, 2600, 2760],
        [1432, 1915, 2159, 2904, 2915, 2968, 3046, 3092, 3273, 3279],
    ]:
        crops = np.vstack([data[t * 30 : t * 30 + 6, :, :, :] for t in anchors])
        b = highpass(crops[:, :, :, 0].astype("f"))[:, 1:12, 132:140].reshape(
            len(crops), -1
        )
        refs.append(normalize(b).mean(0))
    refs = normalize(np.array(refs))
    ret = []
    for i in range(0, len(data), 1200):
        f = data[i : i + 1200, :, :, 0].astype("f")
        b = highpass(f)[:, 1:12, 132:140].reshape(len(f), -1)
        ret.append(b @ refs.T / np.maximum(35, np.linalg.norm(b, axis=1)[:, None]))
    return np.vstack(ret)


def runs(x):
    edges = np.flatnonzero(x[1:] != x[:-1]) + 1
    return zip([0, *edges], [*edges, len(x)])


CROWBAR = "weapon_crowbar"
PISTOL = "weapon_9mmhandgun"
MP5 = "weapon_9mmAR"
SHOTGUN = "weapon_shotgun"
GRENADE = "weapon_handgrenade"
WEAPONS = ["", PISTOL, SHOTGUN, GRENADE, MP5, CROWBAR]


def weapon_ids(z, ico):

    clip = z[:, 7, :10].max(1)
    reserve = z[:, 10, :10].max(1)
    gren = z[:, 12, :10].max(1)
    x = uniform_filter1d(ico, 7, axis=0)
    w = np.where(
        (x.max(1) > 0.41) & ((clip > 0.44) | (reserve > 0.42) | (gren > 0.46)),
        x.argmax(1) + 1,
        0,
    )
    both = (clip > 0.57) & (reserve > 0.53)
    w = np.where(both & ((w == 0) | (w == 3)), np.where(x[:, 0] > x[:, 1], 1, 2), w)
    w = median_filter(w.astype(np.int8), size=9)
    for s, e in list(runs(w)):
        if e - s < 15 and s > 0:
            w[s:e] = w[s - 1]
    # The MP5 appears in this chapter. Confirmed pistol returns are handled by review().
    for s, e in runs(w.copy()):
        if w[s] == 1 and s >= 3030 * 30:
            w[s:e] = 4
    # First visible crowbar at frame 34066, no number printed for this weapon.
    w[(np.arange(len(w)) >= 34066) & (w == 0)] = 5
    return w


def read_number(score, columns, limit, cost=1.0, drop=False):
    # Viterbi decoding with a constant cost per change. No forced ammo losses.
    # A separate missing-data check below removes unsupported stretches.
    n = len(score)
    logits = np.zeros((n, limit + 1), np.float32)
    digits = []
    for col in columns:
        d = score[:, col, :10]
        conf = np.column_stack([d, np.full(n, 0.5, dtype="f")])
        digits.append(conf)
    for num in range(limit + 1):
        for k, d in zip(str(num).rjust(len(columns), " "), digits):
            logits[:, num] += d[:, 10 if k == " " else int(k)]
    # Cap a misleading bright background's contribution.
    logits -= logits.max(1)[:, None]
    np.maximum(logits, -0.53, out=logits)
    prev = np.arange(limit + 1, dtype=np.int16)
    back = np.empty(logits.shape, np.int16)
    prob = logits[0].copy()
    for frame in range(1, n):
        best = prob.argmax()
        switch = prob[best] - cost
        back[frame] = np.where(prob < switch, best, prev)
        now = np.maximum(prob, switch)
        if drop:
            shot = prob[1:] - 0.25
            back[frame, :-1] = np.where(now[:-1] < shot, prev[1:], back[frame, :-1])
            np.maximum(now[:-1], shot, out=now[:-1])
        prob = now + logits[frame]
    result = np.empty(n, np.int16)
    result[-1] = prob.argmax()
    for t in range(n - 1, 0, -1):
        result[t - 1] = back[t, result[t]]
    # Minimum evidence across all printed digits, without a reward for leading blanks.
    q = np.ones(n, dtype="f")
    frame = np.arange(n)
    for j, d in enumerate(reversed(digits)):
        ix = result // (10**j) % 10
        printed = (result >= 10**j) if j else np.ones(n, bool)
        match = d[frame, ix]
        q = np.minimum(
            q, np.where(printed, match, np.minimum(1, 1.22 - d[:, :10].max(1)))
        )
    q += logits[frame, result] * 0.35
    # No inferred strings across sustained gaps or states with no supporting sample.
    for s, e in runs(q < 0.44):
        if q[s] < 0.44 and e - s >= 12:
            result[s:e] = -1
    for s, e in list(runs(result)):
        if result[s] >= 0 and (q[s:e].max() < 0.54 or e - s < 2):
            result[s:e] = -1
    return result, q


def refine_counter(z, columns, values, quality):
    # Small changes in health or armor can be shorter than the smoothing window.
    # Require three matching frames and explicit evidence for each leading blank.
    raw = z[:, columns, :10]
    score = raw.max(2)
    candidate = np.where(score > 0.5, raw.argmax(2), 0) @ np.array([100, 10, 1])
    printed = candidate[:, None] >= np.array([100, 10, 0])
    certain = (
        np.where(printed, score > 0.73, score < 0.36).all(1)
        & (values >= 0)
        & (candidate <= 100)
        & (np.abs(values - candidate) <= 4)
    )
    strong = np.where(certain, candidate, -1)
    for s, e in runs(strong):
        if strong[s] < 0 or e - s < 3:
            continue
        corrected = np.where(printed[s:e], score[s:e], 1.22 - score[s:e]).min(1)
        quality[s:e] = np.where(values[s:e] == strong[s], quality[s:e], corrected)
        values[s:e] = strong[s]


def read_all(z, ico):
    w = weapon_ids(z, ico)
    hp, qh = read_number(z, [0, 1, 2], 100, 0.76)
    ar, qa = read_number(z, [3, 4, 5], 100, 0.88)
    refine_counter(z, [0, 1, 2], hp, qh)
    refine_counter(z, [3, 4, 5], ar, qa)
    clip = np.full(len(z), -1, np.int16)
    reserve = clip.copy()
    qc = np.zeros(len(z), "f")
    qr = qc.copy()
    for s, e in runs(w):
        wid = w[s]
        if wid in (0, 5):
            continue
        if wid == 3:
            reserve[s:e], qr[s:e] = read_number(z[s:e], [11, 12], 10, 0.9)
            continue
        clip[s:e], qc[s:e] = read_number(
            z[s:e], [6, 7], {1: 17, 2: 8, 4: 50}[wid], 0.87, True
        )
        reserve[s:e], qr[s:e] = read_number(
            z[s:e], [8, 9, 10], 250 if wid != 2 else 125, 1.29
        )
    return np.array([hp, ar, clip, reserve, w]).T, np.clip(
        np.array([qh, qa, qc, qr]).T, 0, 0.99
    )


def review(states):
    # These annotations refer to the specific SHA-256-verified cut only.
    hp, armor, clip, reserve, w = states.T
    # At 2082 s the background hides the digits. The pistol remains visible.
    w[62459:62487] = 1
    clip[62459:62503] = -1
    reserve[62459:62503] = -1
    # Both guns use the same 9 mm icon. Viewmodel and 50/17/50 confirm a short swap.
    if np.median(clip[95096:95122]) == 17:
        w[95092:95128] = 1
    # Bright textures cover a leading digit. Do not infer a loss of 10/50/90
    # followed immediately by recovery. Suppress the reading, don't replace it.
    for values in (hp, armor, clip, reserve):
        for s, e in list(runs(values)):
            if not s or e == len(values) or e - s > 96 or not 0 <= values[s] < 10:
                continue
            before, after = values[s - 1], values[e]
            if values is hp or values is armor:
                if after >= 25 and (before >= 25 or before < 0):
                    values[s:e] = -1
            elif (
                before == after
                and before >= 10
                and w[s - 1] == w[s] == w[e]
                and before % 10 == values[s]
            ):
                values[s:e] = -1
    return states


def stamp(frame):
    return round(frame / RATE, 6)


def intervals(states, quality, ico):
    # Index into the exact source frames rather than accumulating fractional seconds.
    edges = np.flatnonzero(np.any(states[1:] != states[:-1], 1)) + 1
    for s, e in zip([0, *edges], [*edges, len(states)]):
        hp, ar, c, r, idx = map(int, states[s])
        numbers = hp, ar, c, r
        conf = [
            float(np.median(quality[s:e, i])) for i, v in enumerate(numbers) if v >= 0
        ]
        if idx == 5:
            conf.append(0.67)
        if idx in (1, 2, 3, 4):
            conf.append(
                float(
                    np.clip(np.median(ico[s:e, 0 if idx == 4 else idx - 1]), 0.3, 0.96)
                )
            )
        score = round(min(conf, default=0), 3)
        yield [
            stamp(s),
            stamp(e),
            hp if hp >= 0 else "",
            ar if ar >= 0 else "",
            WEAPONS[idx],
            c if c >= 0 else "",
            r if r >= 0 else "",
            score,
        ]


def events(states, quality):
    _, _, _, reserve, w = states.T
    rows = []
    for s, e in runs(w):
        idx = w[s]
        if not idx:
            continue
        weapon = WEAPONS[idx]
        # The change in display is observable. The time the player pressed a key isn't.
        q = 0.66 if 5 in (idx, w[s - 1]) else 0.9
        rows.append(
            [stamp(s), stamp(s + 1), "switch", weapon, WEAPONS[w[s - 1]], weapon, 1, q]
        )
        if idx == 5:
            continue
        field = 3 if idx == 3 else 2
        ammo = states[:, field]
        last = None
        for a, b in runs(ammo[s:e]):
            a += s
            b += s
            value = int(ammo[a])
            if value < 0:
                continue
            if last is not None and a - last <= 3:
                prev = int(ammo[last])
                change = value - prev
                q = min(
                    np.max(quality[max(s, last - 1) : last + 1, field]),
                    np.max(quality[a : min(b, a + 2), field]),
                    0.95,
                )
                if a - last > 1:
                    q = min(q, 0.64)

                def emit(
                    kind,
                    count,
                    confidence,
                    timing=(last + 1, a + 1),
                    change_info=(weapon, prev, value),
                ):
                    rows.append(
                        [
                            stamp(timing[0]),
                            stamp(timing[1]),
                            kind,
                            *change_info,
                            count,
                            round(float(confidence), 3),
                        ]
                    )

                if change < 0 and (-change == 1 or (-change == 2 and idx in (2, 4))):
                    emit("fire", -change, q)
                elif change > 0 and idx != 3:
                    # The reserve can refresh on a different frame from the magazine.
                    left = reserve[max(s, last - 5) : last + 1]
                    right = reserve[a : min(e, a + 6)]
                    transferred = (
                        int(left.max()) - int(right[right >= 0].min())
                        if np.any(right >= 0)
                        else -1
                    )
                    # Reload and fire can share the first displayed frame of a replenished MP5.
                    simultaneous = (
                        idx == 4 and transferred == change + 1 and value == 49
                    )
                    if transferred == change or simultaneous:
                        emit(
                            "reload",
                            transferred,
                            q if not simultaneous else min(q, 0.73),
                        )
                        if simultaneous:
                            emit("fire", 1, min(q, 0.68))
                    elif value in (8, 17, 50) and idx in (1, 2, 4):
                        emit("reload", change, min(q, 0.52))
            last = b - 1
    return rows


def write_csv(path, header, rows):
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(header.split(","))
        writer.writerows(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("video", type=Path)
    parser.add_argument("sprite", type=Path, help="valve/sprites/640hud7.spr")
    parser.add_argument(
        "--scratch",
        type=Path,
        required=True,
        help="Existing private Sweet Storage lease",
    )
    args = parser.parse_args()
    if digest(args.video) != CUT:
        raise ValueError("A calibracao manual requer o corte original de uma hora.")
    directory = args.video.parent / "hud"
    directory.mkdir(exist_ok=True)
    with TemporaryDirectory(dir=args.scratch) as work:
        pixels = decode(args.video, Path(work) / "roi.npy")
        try:
            z = ocr(pixels, glyphs(args.sprite))
            ico = icons(pixels)
        finally:
            del pixels
    states, quality = read_all(z, ico)
    review(states)
    intervals_out = list(intervals(states, quality, ico))
    events_out = events(states, quality)
    write_csv(
        directory / "intervalos.csv",
        "start,end,hp,armor,weapon,clip,reserve,confidence",
        intervals_out,
    )
    write_csv(
        directory / "eventos.csv",
        "start,end,type,weapon,before,after,count,confidence",
        events_out,
    )
    hp, armor, clip, reserve, w = states.T
    first = int(np.flatnonzero(hp >= 0)[0])
    coverage = {}
    for field, v, mask in [
        ("hp", hp, np.arange(len(hp)) >= first),
        ("armor", armor, np.arange(len(hp)) >= first),
        ("clip", clip, np.isin(w, [1, 2, 4])),
        ("reserve", reserve, np.isin(w, [1, 2, 3, 4])),
    ]:
        coverage[field] = {
            "frames": int(mask.sum()),
            "unknown": int(np.sum(mask & (v < 0))),
        }
    summary = {
        "source": args.video.name,
        "sha256": CUT,
        "rate": RATE,
        "source_offset": 10,
        "first_hud_frame": first,
        "frames": len(w),
        "intervals": len(intervals_out),
        "event_rows": dict(Counter(row[2] for row in events_out)),
        "coverage": coverage,
    }
    (directory / "resumo.json").write_text(
        json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(json.dumps(summary))


if __name__ == "__main__":
    main()

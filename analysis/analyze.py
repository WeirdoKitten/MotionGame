# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy"]
# ///
"""Replay and analysis of the One Euro experiment recordings (proposal III.7).

    uv run analysis/analyze.py <folder with the research CSVs> --out <results folder>

For every participant (file <participant>_rekaman-berskrip_*.csv) and every arm bone it replays the raw bone
directions through every filter and every setting of the parameter grid (same input for every filter), then
  * jitter J (Eq. III.5): RMS angle to the segment's mean direction on the still segments, first 2 s left out;
  * added lag (Eq. III.6): the shift (-100..600 ms, 5 ms steps, linear interpolation) with the highest normalised
    correlation between the filtered and the raw direction, on each swing segment; a filter's lag is the largest of
    the three swings;
  * amplitude shown on the swings (RMS spread of the filtered direction / of the raw one).
Per lag budget (75, 100, 125 ms) each filter's setting is chosen leave-one-participant-out: for each participant
the setting with the least mean jitter over the others whose mean lag over the others stays within the budget.
Then D = J_base - J_filter per participant, the reduction in percent (median, min, max, Eq. III.7) and the exact
one-sided Wilcoxon signed-rank test. Extra tables: per orientation, per bone, k = 0.5/1/2 and calibration from the
T-pose vs per orientation.

Outputs in --out: summary.md (the tables), grid_results.csv (every participant x setting), selected.csv (the
leave-one-out choices) and quality.csv (missing data per segment).
"""
import argparse
import csv
import glob
import math
import os
import sys
from collections import Counter, defaultdict

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import motionfilters as mf  # noqa: E402

BONES = {
    "l_upper_arm": ("l_shoulder", "l_elbow"), "l_forearm": ("l_elbow", "l_wrist"),
    "r_upper_arm": ("r_shoulder", "r_elbow"), "r_forearm": ("r_elbow", "r_wrist"),
}
JOINTS = ("l_shoulder", "r_shoulder", "l_elbow", "r_elbow", "l_wrist", "r_wrist")
STILL = ("diam1", "diam2")
SWINGS = ("ayunA_tegak", "ayunA_datar", "ayunB_datar")
ORIENTATIONS = (0, 45, 80)
TRIM = 2.0            # seconds left out at the start of every segment (III.3.4)
MISSING_LIMIT = 0.10  # a bone-segment with more missing samples than this is left out (III.3.4)
MIN_BONE = 0.02       # PoseAvatar3D.TryBone: bone vectors shorter than 2 cm are not used
BUDGETS = (0.075, 0.100, 0.125)
TAUS = np.round(np.arange(-0.100, 0.6001, 0.005), 3)
FMINS = (0.01, 0.02, 0.05, 0.1, 0.2, 0.4, 0.8, 1.6, 3.2)
BETAS = (0.25, 0.5, 1.0, 2.0, 4.0, 8.0, 16.0)
KS = (0.5, 1.0, 2.0)
GAMMAS = (0.0, 0.25, 0.5, 0.75, 1.0)  # lunak; 0 is exactly seragam (k = 1), so tuned lunak is never worse than it
LAMBDAS = (0.0, 0.25, 0.5, 0.75, 1.0)  # ambang, with base gamma 0 or 1: contains seragam and berarah (k = 1)
QUICK_FMINS, QUICK_BETAS, QUICK_KS, QUICK_GAMMAS, QUICK_LAMBDAS = (0.1, 0.4, 1.6), (1.0, 4.0, 16.0), (1.0,), (0.0, 0.5), (0.0, 0.5)
FAMILY_LABEL = {"mentah": "Mentah", "asli": "One Euro asli", "singgung": "One Euro singgung",
                "seragam": "One Euro seragam", "berarah": "One Euro berarah", "lunak": "One Euro berarah lunak",
                "ambang": "One Euro ambang lunak"}
COMPARISONS = (("seragam", "asli"), ("berarah", "asli"), ("berarah", "seragam"), ("singgung", "asli"),
               ("lunak", "asli"), ("lunak", "seragam"), ("ambang", "asli"), ("ambang", "seragam"), ("ambang", "berarah"))
PRIOR = mf.BoneNoise(np.diag([2 * 0.008 ** 2, 2 * 0.008 ** 2, 2 * 0.02 ** 2]), 0.25, calibrated=False)


# ----------------------------------------------------------------------------------------------- loading

class Session:
    pass


def _parse_calibration(text):
    """'l_upper_arm=xx xy xz yy yz zz L=0.28 n=60; l_forearm=...' -> {bone: BoneNoise}."""
    out = {}
    for part in text.split(";"):
        part = part.strip()
        if "=" not in part:
            continue
        name, rest = part.split("=", 1)
        fields = rest.split()
        try:
            six = [float(x) for x in fields[:6]]
            length = float(next(f for f in fields if f.startswith("L=")).split("=")[1])
        except (ValueError, StopIteration):
            continue
        out[name.strip()] = mf.BoneNoise.from_six(six, length)
    return out


def load_session(path):
    s = Session()
    s.path = path
    s.participant = None
    s.order = None
    s.conditions = ""
    s.model = ""
    s.live_filter = ""
    s.calibration = {}
    s.camera_fps = []
    header = None
    rows = []
    with open(path, newline="", encoding="utf-8") as f:
        for line in f:
            if line.startswith("#"):
                body = line[1:].strip()
                if body.startswith("participant="):
                    s.participant = body.split("=", 1)[1]
                elif body.startswith("conditions:"):
                    s.conditions = body.split(":", 1)[1].strip()
                elif body.startswith("model="):
                    for kv in body.split(";"):
                        k, _, v = kv.strip().partition("=")
                        if k == "model":
                            s.model = v
                        elif k == "filter":
                            s.live_filter = v
                elif body.startswith("event "):
                    ev = body.split(" ", 2)[2] if body.count(" ") >= 2 else ""
                    if ev.startswith("calibration_sigma "):
                        s.calibration = _parse_calibration(ev[len("calibration_sigma "):])
                    elif ev.startswith("orientation_order="):
                        s.order = [int(x) for x in ev.split("=", 1)[1].split(",") if x.strip()]
                    elif ev.startswith("rates "):
                        for kv in ev.split()[1:]:
                            if kv.startswith("camera_fps="):
                                s.camera_fps.append(float(kv.split("=")[1]))
                continue
            if header is None:
                header = next(csv.reader([line]))
                continue
            rows.append(next(csv.reader([line])))
    if header is None:
        raise ValueError(f"{path}: no table")
    col = {name: i for i, name in enumerate(header)}

    def num(r, name):
        v = r[col[name]] if name in col and col[name] < len(r) else ""
        return float(v) if v != "" else math.nan

    n = len(rows)
    s.t = np.array([num(r, "t") for r in rows])
    s.segment = [r[col["segment"]] for r in rows]
    s.found = np.array([r[col["found"]] == "1" for r in rows])
    s.world = np.array([r[col["has_world"]] == "1" for r in rows])
    s.filter_ms = np.array([num(r, "filter_ms") for r in rows]) if "filter_ms" in col else np.full(n, math.nan)
    s.pos, s.seen = {}, {}
    for j in JOINTS:
        s.pos[j] = np.array([[num(r, f"{j}_wx"), num(r, f"{j}_wy"), num(r, f"{j}_wz")] for r in rows]).reshape(n, 3)
        s.seen[j] = np.array([(r[col[f"{j}_seen"]] == "1") if f"{j}_seen" in col else False for r in rows])
    if s.participant is None:
        s.participant = os.path.basename(path).split("_")[0]
    return s


def bone_vectors(s, bone):
    """Bone vector per row (None when the bone cannot be built), as PoseAvatar3D.TryBone."""
    a, b = BONES[bone]
    out = []
    for i in range(len(s.t)):
        if not (s.found[i] and s.world[i] and s.seen[a][i] and s.seen[b][i]):
            out.append(None)
            continue
        d = s.pos[b][i] - s.pos[a][i]
        out.append(d if np.all(np.isfinite(d)) and d @ d > MIN_BONE ** 2 else None)
    return out


def segments(s):
    """{segment label: array of row indices}, in time order."""
    out = defaultdict(list)
    for i, name in enumerate(s.segment):
        out[name].append(i)
    return {k: np.array(v) for k, v in out.items()}


def orientation_of(label):
    if label.startswith("o") and "_" in label:
        try:
            return int(label[1:label.index("_")])
        except ValueError:
            return None
    return None


# ----------------------------------------------------------------------------------------------- measures

def jitter(dirs):
    """Eq. III.5: RMS angle (deg) to the normalised mean direction; dirs (g, m, 3)."""
    mean = dirs.mean(axis=1)
    mean /= np.linalg.norm(mean, axis=1, keepdims=True)
    cos = np.clip(np.einsum("gmc,gc->gm", dirs, mean), -1.0, 1.0)
    return np.degrees(np.sqrt(np.mean(np.arccos(cos) ** 2, axis=1)))


def added_lag(times, raw, filt):
    """Eq. III.6 for every setting at once. raw (m, 3), filt (g, m, 3) on the same rows. Returns lag (s) and the
    amplitude ratio (RMS spread of filt / of raw, no shift)."""
    g = filt.shape[0]
    best = np.full(g, -np.inf)
    lag = np.full(g, np.nan)
    fc_all = filt - filt.mean(axis=1, keepdims=True)
    rc_all = raw - raw.mean(axis=0)
    amp = np.sqrt(np.einsum("gmc,gmc->g", fc_all, fc_all) / max(np.sum(rc_all * rc_all), 1e-30))
    for tau in TAUS:
        src = times - tau
        mask = (src >= times[0]) & (src <= times[-1])
        if mask.sum() < 10:
            continue
        r = np.stack([np.interp(src[mask], times, raw[:, c]) for c in range(3)], axis=1)
        f = filt[:, mask]
        fc = f - f.mean(axis=1, keepdims=True)
        rc = r - r.mean(axis=0)
        den = np.sqrt(np.einsum("gmc,gmc->g", fc, fc) * np.sum(rc * rc))
        corr = np.einsum("gmc,mc->g", fc, rc) / np.where(den > 0, den, np.inf)
        better = corr > best
        best[better] = corr[better]
        lag[better] = tau
    return lag, amp


def wilcoxon_greater(d):
    """Exact one-sided Wilcoxon signed-rank test, H1: median(d) > 0. Zeros are dropped, ties get average ranks.
    Returns (W+, p, n)."""
    d = [x for x in d if np.isfinite(x) and abs(x) > 1e-12]
    n = len(d)
    if n == 0:
        return math.nan, math.nan, 0
    order = sorted(range(n), key=lambda i: abs(d[i]))
    ranks = [0.0] * n
    i = 0
    while i < n:
        j = i
        while j + 1 < n and abs(abs(d[order[j + 1]]) - abs(d[order[i]])) < 1e-12:
            j += 1
        for q in range(i, j + 1):
            ranks[order[q]] = (i + j) / 2 + 1
        i = j + 1
    w = sum(r for r, x in zip(ranks, d) if x > 0)
    # Distribution of the positive rank sum over all 2^n sign patterns (ranks doubled to stay integer).
    r2 = [int(round(2 * r)) for r in ranks]
    dist = Counter({0: 1})
    for r in r2:
        nxt = Counter()
        for s_, c in dist.items():
            nxt[s_] += c
            nxt[s_ + r] += c
        dist = nxt
    target = int(round(2 * w))
    p = sum(c for s_, c in dist.items() if s_ >= target) / 2 ** n
    return w, p, n


# ----------------------------------------------------------------------------------------------- replay

def settings_for(family, fmins, betas, ks, gammas=GAMMAS, lambdas=LAMBDAS):
    """Settings are (fmin, beta, k, gamma, lambda). lunak runs at k = 1 over the gammas, ambang at k = 1 over
    gamma {0, 1} x the lambdas; berarah has gamma = lambda = 1."""
    if family == "mentah":
        return [(0.0, 0.0, 0.0, 0.0, 0.0)]
    if family in ("asli", "singgung"):
        return [(f, b, 0.0, 0.0, 0.0) for f in fmins for b in betas]
    if family == "lunak":
        return [(f, b, 1.0, g, 0.0) for g in gammas for f in fmins for b in betas]
    if family == "ambang":
        return [(f, b, 1.0, g, lam) for g in (0.0, 1.0) for lam in lambdas for f in fmins for b in betas]
    d = 1.0 if family == "berarah" else 0.0
    return [(f, b, k, d, d) for k in ks for f in fmins for b in betas]


def calibrations(s, bone, vectors, segs):
    """T-pose noise (from the file, else recomputed from the mapping still part, else the prior) and a per-row list
    using each orientation's first still segment (for the calibration sensitivity check)."""
    tpose = s.calibration.get(bone)
    if tpose is None and "mapping_diam" in segs:
        got = mf.still_covariance([vectors[i] for i in segs["mapping_diam"]])
        if got:
            tpose = mf.BoneNoise(got[0], got[1])
    if tpose is None:
        tpose = PRIOR
    per_orient = {}
    for deg in ORIENTATIONS:
        lab = f"o{deg}_diam1"
        if lab in segs:
            got = mf.still_covariance([vectors[i] for i in segs[lab]])
            if got:
                per_orient[deg] = mf.BoneNoise(got[0], got[1])
    rows = []
    current = tpose
    for i, lab in enumerate(s.segment):
        deg = orientation_of(lab)
        if deg is not None:
            current = per_orient.get(deg, tpose)
        rows.append(current)
    return tpose, rows


def analyse_bone(s, bone, grid, quality):
    """Returns {(calib, family, setting): {deg: {"J": [...], "J2": [...], swing: (lag, amp)}}} for one bone."""
    vectors = bone_vectors(s, bone)
    segs = segments(s)
    tpose, per_row = calibrations(s, bone, vectors, segs)
    idx = np.where(s.found)[0]  # rows where the model found the body (the app holds the last pose otherwise)
    times = s.t[idx]
    vec = [vectors[i] for i in idx]
    world = s.world[idx]
    pos_of = {row: k for k, row in enumerate(idx)}
    raw_dirs = np.array([v / np.linalg.norm(v) if v is not None else [np.nan] * 3 for v in vec])

    # Which rows of each segment are measured (after the trim, bone seen) and whether the segment is usable.
    usable = {}
    for lab, rows in segs.items():
        deg = orientation_of(lab)
        kind = lab.split("_", 1)[1] if deg is not None else None
        if kind not in STILL + SWINGS:
            continue
        missing = np.mean([vectors[i] is None for i in rows])
        quality.append((s.participant, bone, lab, len(rows), round(float(missing), 3)))
        if missing > MISSING_LIMIT:
            continue
        t0 = s.t[rows[0]]
        keep = [pos_of[i] for i in rows if s.t[i] >= t0 + TRIM and i in pos_of and vectors[i] is not None]
        if len(keep) >= 10:
            usable[lab] = (deg, kind, np.array(keep))

    out = {}

    def measure(keys, dirs):
        res = {key: defaultdict(dict) for key in keys}
        for lab, (deg, kind, keep) in usable.items():
            if kind in STILL:
                j = jitter(dirs[:, keep])
                for g, key in enumerate(keys):
                    res[key][deg].setdefault("J", []).append(j[g])
                    if kind == "diam2":
                        res[key][deg]["J2"] = [j[g]]
            else:
                lag, amp = added_lag(times[keep], raw_dirs[keep], dirs[:, keep])
                for g, key in enumerate(keys):
                    res[key][deg][kind] = (lag[g], amp[g])
        out.update(res)

    # Raw and the original One Euro run on their own; every tangent-plane setting (both calibrations) in one pass.
    for fam in ("mentah", "asli"):
        if fam in grid["families"]:
            sets = settings_for(fam, grid["fmins"], grid["betas"], grid["ks"], grid["gammas"], grid["lambdas"])
            measure([("tpose", fam, st) for st in sets], mf.replay_grid(fam, sets, times, vec, tpose, world))
    keys, multi = [], []
    for calib, source in (("tpose", 0), ("orientasi", 1)):
        for fam in mf.SPHERE_FAMILIES:
            if fam not in grid["families"] or (calib == "orientasi" and fam == "singgung"):
                continue
            for st in settings_for(fam, grid["fmins"], grid["betas"], grid["ks"] if calib == "tpose" else (1.0,),
                                   grid["gammas"], grid["lambdas"]):
                keys.append((calib, fam, st))
                multi.append((st[0], st[1], 0.0 if fam == "singgung" else st[2], st[3], st[4], source))
    if keys:
        measure(keys, mf.replay_sphere_multi(multi, times, vec, [tpose, [per_row[i] for i in idx]], world))
    return out


# ----------------------------------------------------------------------------------------------- aggregation

def nanmean(xs):
    xs = [x for x in xs if x is not None and np.isfinite(x)]
    return float(np.mean(xs)) if xs else math.nan


def summarise(per_bone):
    """per_bone: {bone: {deg: {...}}} of one participant and one setting -> participant-level numbers."""
    out = {"J_deg": {}, "J2_deg": {}, "lag_deg": {}, "swing_lag": defaultdict(list), "swing_amp": defaultdict(list),
           "J_bone": {}}
    for deg in ORIENTATIONS:
        js, j2s = [], []
        swing_lag = {}
        for bone, by_deg in per_bone.items():
            d = by_deg.get(deg, {})
            js += d.get("J", [])
            j2s += d.get("J2", [])
            for sw in SWINGS:
                if sw in d:
                    swing_lag.setdefault(sw, []).append(d[sw][0])
                    out["swing_amp"][sw].append(d[sw][1])
        out["J_deg"][deg] = nanmean(js)
        out["J2_deg"][deg] = nanmean(j2s)
        lags = [nanmean(v) for v in swing_lag.values()]
        out["lag_deg"][deg] = max(lags) if lags else math.nan
        for sw, v in swing_lag.items():
            out["swing_lag"][sw].append(nanmean(v))
    for bone, by_deg in per_bone.items():
        out["J_bone"][bone] = nanmean([x for deg in ORIENTATIONS for x in by_deg.get(deg, {}).get("J", [])])
    out["J"] = nanmean(list(out["J_deg"].values()))
    out["J2"] = nanmean(list(out["J2_deg"].values()))
    out["lag"] = nanmean(list(out["lag_deg"].values()))
    out["lags"] = {sw: nanmean(v) for sw, v in out["swing_lag"].items()}
    out["amps"] = {sw: nanmean(v) for sw, v in out["swing_amp"].items()}
    return out


def choose(table, participants, key, budget):
    """Leave-one-participant-out choice. table: {setting: {participant: summary}}. Returns {participant: setting}."""
    chosen = {}
    for p in participants:
        others = [q for q in participants if q != p] or [p]
        best, best_j = None, math.inf
        for st, by_p in table.items():
            if any(q not in by_p for q in others + [p]):
                continue
            lag = nanmean([by_p[q]["lag"] for q in others])
            j = nanmean([by_p[q][key] for q in others])
            if np.isfinite(lag) and lag <= budget + 1e-9 and np.isfinite(j) and j < best_j:
                best, best_j = st, j
        chosen[p] = best
    return chosen


def fmt(x, digits=2):
    return "-" if x is None or not np.isfinite(x) else f"{x:.{digits}f}".replace(".", ",")


def median_range(xs, digits=1):
    xs = [x for x in xs if np.isfinite(x)]
    if not xs:
        return "-"
    return f"{fmt(float(np.median(xs)), digits)} [{fmt(min(xs), digits)}; {fmt(max(xs), digits)}]"


# ----------------------------------------------------------------------------------------------- main

def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("data", help="folder with the research CSV files")
    ap.add_argument("--out", default="results", help="output folder (default: results)")
    ap.add_argument("--primary", default="seragam", choices=("seragam", "berarah", "lunak", "ambang"),
                    help="filter of the main hypothesis, tested against One Euro asli (default: berarah)")
    ap.add_argument("--quick", action="store_true", help="small parameter grid (for a fast check)")
    args = ap.parse_args(argv)

    files = sorted(glob.glob(os.path.join(args.data, "*_rekaman-berskrip_*.csv")))
    if not files:
        sys.exit(f"No *_rekaman-berskrip_*.csv in {args.data}")
    sessions = {}
    for path in files:
        s = load_session(path)
        # One session per participant: the one with the most rows (a complete run beats an aborted one).
        if s.participant not in sessions or len(s.t) > len(sessions[s.participant].t):
            sessions[s.participant] = s
    participants = sorted(sessions)
    grid = {"families": ("mentah", "asli", "singgung", "seragam", "berarah", "lunak", "ambang"),
            "fmins": QUICK_FMINS if args.quick else FMINS, "betas": QUICK_BETAS if args.quick else BETAS,
            "ks": QUICK_KS if args.quick else KS, "gammas": QUICK_GAMMAS if args.quick else GAMMAS,
            "lambdas": QUICK_LAMBDAS if args.quick else LAMBDAS}
    os.makedirs(args.out, exist_ok=True)

    quality = []
    table = defaultdict(dict)  # (calib, family, setting) -> participant -> summary
    for p in participants:
        s = sessions[p]
        by_key = defaultdict(dict)
        for bone in BONES:
            for key, val in analyse_bone(s, bone, grid, quality).items():
                by_key[key][bone] = val
        for key, per_bone in by_key.items():
            table[key][p] = summarise(per_bone)
        print(f"{p}: {len(s.t)} rows replayed", file=sys.stderr)

    # grid_results.csv
    with open(os.path.join(args.out, "grid_results.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["participant", "calibration", "family", "fmin", "beta", "k", "gamma", "lambda", "J", "J_diam2", "lag_s"]
                   + [f"lag_{sw}_s" for sw in SWINGS] + [f"amp_{sw}" for sw in SWINGS] + [f"J_o{d}" for d in ORIENTATIONS])
        for (calib, fam, st), by_p in sorted(table.items()):
            for p, sm in sorted(by_p.items()):
                w.writerow([p, calib, fam, *st, sm["J"], sm["J2"], sm["lag"]] + [sm["lags"].get(sw, "") for sw in SWINGS]
                           + [sm["amps"].get(sw, "") for sw in SWINGS] + [sm["J_deg"][d] for d in ORIENTATIONS])
    with open(os.path.join(args.out, "quality.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["participant", "bone", "segment", "rows", "missing_share"])
        w.writerows(quality)

    def family_table(calib, fam, k=None):
        return {st: by_p for (c, f_, st), by_p in table.items() if c == calib and f_ == fam and (k is None or st[2] == k)}

    md = ["# Hasil analisis eksperimen One Euro", ""]
    md.append(f"Peserta: {len(participants)} ({', '.join(participants)}). Kisi: fmin {list(grid['fmins'])}, "
              f"beta {list(grid['betas'])}, k {list(grid['ks'])}, gamma (berarah lunak) {list(grid['gammas'])}, lambda (ambang lunak, dengan gamma 0 atau 1) {list(grid['lambdas'])}. Pemilihan setelan: leave-one-participant-out"
              + (" (hanya satu peserta: dipilih pada peserta itu sendiri)." if len(participants) == 1 else "."))
    md.append("")
    md.append("## Data")
    md.append("")
    md.append("| Peserta | File | Urutan orientasi | Kondisi | Kamera (fps) | Model | Filter live (ms) | Segmen dibuang (>10% hilang) |")
    md.append("|---|---|---|---|---|---|---|---|")
    dropped = defaultdict(list)
    for p_, bone, lab, _, miss in quality:
        if miss > MISSING_LIMIT:
            dropped[p_].append(f"{lab}/{bone}")
    for p in participants:
        s = sessions[p]
        fps = fmt(float(np.mean(s.camera_fps)), 1) if s.camera_fps else "-"
        live = fmt(float(np.nanmean(s.filter_ms)), 3) + f" ({s.live_filter})" if np.any(np.isfinite(s.filter_ms)) else "-"
        md.append(f"| {p} | {os.path.basename(s.path)} | {s.order or '-'} | {s.conditions or '-'} | {fps} | {s.model or '-'} | "
                  f"{live} | {', '.join(dropped[p]) or '-'} |")
    md.append("")

    selected_rows = []
    main_families = ("mentah", "asli", "singgung", "seragam", "berarah", "lunak", "ambang")
    for budget in BUDGETS:
        ms = int(round(budget * 1000))
        picks, values = {}, {}
        for fam in main_families:
            t_ = family_table("tpose", fam, None if fam in ("mentah", "asli", "singgung") else 1.0)
            picks[fam] = choose(t_, participants, "J", budget) if fam != "mentah" else {p: (0.0, 0.0, 0.0, 0.0, 0.0) for p in participants}
            values[fam] = {p: (t_[picks[fam][p]][p] if picks[fam][p] is not None else None) for p in participants}
            for p in participants:
                st = picks[fam][p]
                sm = values[fam][p]
                selected_rows.append([ms, p, fam, "tpose"] + (list(st) if st else ["", "", "", "", ""])
                                     + ([sm["J"], sm["lag"]] if sm else ["", ""]))
        md.append(f"## Batas lag {ms} ms")
        md.append("")
        md.append("Jitter saat diam (derajat), median peserta, dengan setelan terpilih.")
        md.append("")
        md.append("| Orientasi | " + " | ".join(FAMILY_LABEL[f] for f in main_families) + " |")
        md.append("|---|" + "---|" * len(main_families))
        for deg in ORIENTATIONS + ("rata-rata",):
            cells = []
            for fam in main_families:
                xs = [values[fam][p]["J_deg"][deg] if deg != "rata-rata" else values[fam][p]["J"]
                      for p in participants if values[fam][p] is not None]
                xs = [x for x in xs if np.isfinite(x)]
                cells.append(fmt(float(np.median(xs))) if xs else "-")
            md.append(f"| {deg if deg == 'rata-rata' else str(deg) + '°'} | " + " | ".join(cells) + " |")
        md.append("")
        md.append("| Perbandingan | Median D (°) | Penurunan % median [min; maks] | W+ | p satu sisi | n |")
        md.append("|---|---|---|---|---|---|")
        for x, base in COMPARISONS:
            d, pct = [], []
            for p in participants:
                a, b = values[base][p], values[x][p]
                if a is None or b is None or not (np.isfinite(a["J"]) and np.isfinite(b["J"])):
                    continue
                d.append(a["J"] - b["J"])
                pct.append(100 * (a["J"] - b["J"]) / a["J"])
            w, pv, n = wilcoxon_greater(d)
            star = " **(utama)**" if (x, base) == (args.primary, "asli") else ""
            md.append(f"| {FAMILY_LABEL[x]} vs {FAMILY_LABEL[base]}{star} | {fmt(float(np.median(d))) if d else '-'} | "
                      f"{median_range(pct)} | {fmt(w, 1)} | {fmt(pv, 4)} | {n} |")
        md.append("")
        md.append("| Filter | Setelan terbanyak (fmin, beta; gamma untuk berarah lunak; gamma, lambda untuk ambang lunak) | Lag A tegak / A datar / B datar (ms, median) | Amplitudo A tegak / A datar (%) |")
        md.append("|---|---|---|---|")
        for fam in main_families[1:]:
            sts = [picks[fam][p] for p in participants if picks[fam][p] is not None]
            extra = {"lunak": lambda st: (st[3],), "ambang": lambda st: (st[3], st[4])}.get(fam, lambda st: ())
            common = Counter((st[0], st[1]) + extra(st) for st in sts).most_common(1)
            lag_cells = []
            for sw in SWINGS:
                xs = [values[fam][p]["lags"].get(sw, math.nan) * 1000 for p in participants if values[fam][p] is not None]
                xs = [x for x in xs if np.isfinite(x)]
                lag_cells.append(fmt(float(np.median(xs)), 0) if xs else "-")
            amp_cells = []
            for sw in SWINGS[:2]:
                xs = [values[fam][p]["amps"].get(sw, math.nan) * 100 for p in participants if values[fam][p] is not None]
                xs = [x for x in xs if np.isfinite(x)]
                amp_cells.append(fmt(float(np.median(xs)), 0) if xs else "-")
            md.append(f"| {FAMILY_LABEL[fam]} | {common[0][0] if common else 'tidak ada yang lolos'} | {' / '.join(lag_cells)} | {' / '.join(amp_cells)} |")
        md.append("")

        if budget == BUDGETS[-1]:
            md.append(f"### Per tulang ({ms} ms, deskriptif)")
            md.append("")
            md.append("| Tulang | Seragam vs asli (% median) | Berarah vs asli (% median) | Berarah vs seragam (% median) |")
            md.append("|---|---|---|---|")
            for bone in BONES:
                cells = []
                for x, base in COMPARISONS[:3]:
                    pct = []
                    for p in participants:
                        a, b = values[base][p], values[x][p]
                        if a is None or b is None:
                            continue
                        ja, jb = a["J_bone"].get(bone, math.nan), b["J_bone"].get(bone, math.nan)
                        if np.isfinite(ja) and np.isfinite(jb) and ja > 0:
                            pct.append(100 * (ja - jb) / ja)
                    cells.append(median_range(pct))
                md.append(f"| {bone} | " + " | ".join(cells) + " |")
            md.append("")

    # Sensitivity: k
    md.append("## Sensitivitas konstanta k (deskriptif)")
    md.append("")
    md.append("Jitter rata-rata (median peserta, derajat) dan penurunan terhadap One Euro asli.")
    md.append("")
    md.append("| Batas | Filter | k = 0,5 | k = 1 | k = 2 |")
    md.append("|---|---|---|---|---|")
    for budget in BUDGETS:
        base_t = family_table("tpose", "asli")
        base_pick = choose(base_t, participants, "J", budget)
        base_j = {p: base_t[base_pick[p]][p]["J"] for p in participants if base_pick[p] is not None}
        for fam in ("seragam", "berarah"):
            cells = []
            for k in (0.5, 1.0, 2.0):
                t_ = family_table("tpose", fam, k)
                if not t_:
                    cells.append("-")
                    continue
                pick = choose(t_, participants, "J", budget)
                js = {p: t_[pick[p]][p]["J"] for p in participants if pick[p] is not None}
                pct = [100 * (base_j[p] - js[p]) / base_j[p] for p in js if p in base_j]
                cells.append(f"{fmt(float(np.median(list(js.values()))))} ({median_range(pct, 0)}%)" if js else "-")
            md.append(f"| {int(round(budget * 1000))} ms | {FAMILY_LABEL[fam]} | " + " | ".join(cells) + " |")
    md.append("")

    # Sensitivity: calibration source (jitter on the second still segment only, since the first one calibrates)
    md.append("## Sensitivitas sumber kalibrasi (deskriptif)")
    md.append("")
    md.append("Jitter pada segmen diam kedua saja (segmen diam pertama dipakai untuk kalibrasi per orientasi), median peserta.")
    md.append("")
    md.append("| Batas | Filter | Kalibrasi pose T | Kalibrasi per orientasi |")
    md.append("|---|---|---|---|")
    for budget in BUDGETS:
        for fam in ("seragam", "berarah", "lunak", "ambang"):
            cells = []
            for calib in ("tpose", "orientasi"):
                t_ = family_table(calib, fam, 1.0)
                pick = choose(t_, participants, "J2", budget)
                js = [t_[pick[p]][p]["J2"] for p in participants if pick[p] is not None]
                js = [x for x in js if np.isfinite(x)]
                cells.append(fmt(float(np.median(js))) if js else "-")
            md.append(f"| {int(round(budget * 1000))} ms | {FAMILY_LABEL[fam]} | " + " | ".join(cells) + " |")
    md.append("")
    md.append("Catatan: waktu komputasi hanya terukur untuk filter yang aktif saat perekaman (kolom filter_ms); "
              "filter lain dihitung ulang di komputer, jadi waktunya tidak mewakili ponsel.")

    with open(os.path.join(args.out, "selected.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["budget_ms", "participant", "family", "calibration", "fmin", "beta", "k", "gamma", "lambda", "J", "lag_s"])
        w.writerows(selected_rows)
    with open(os.path.join(args.out, "summary.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(md) + "\n")
    print(f"Written to {args.out}/summary.md", file=sys.stderr)


if __name__ == "__main__":
    main()

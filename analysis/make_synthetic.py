# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy"]
# ///
"""Writes fake recording sessions in the app's CSV format, to try analyze.py before real data exists.

    uv run analysis/make_synthetic.py <folder> [--participants 8] [--seconds-scale 1.0]

Each participant follows the app's protocol (RecordingSession: T-pose mapping, then per orientation a positioning
step, still, swing A up-down, swing A horizontal, swing B horizontal, still again, rests between orientations; the
orientation order turns with the participant number). Landmark noise: 4 mm across and up and 10 mm in depth, scaled
per participant, partly shared between neighbouring joints and slightly correlated in time; now and then the model
finds nobody. The participant follows the guide a little late and with their own amplitude. Only the columns the
analysis reads are written.
"""
import argparse
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import motionfilters as mf  # noqa: E402

ORDERS = [[0, 45, 80], [45, 80, 0], [80, 0, 45], [0, 80, 45], [80, 45, 0], [45, 0, 80]]
JOINTS = ("l_shoulder", "r_shoulder", "l_elbow", "r_elbow", "l_wrist", "r_wrist")
BONE_NAMES = ("l_upper_arm", "l_forearm", "r_upper_arm", "r_forearm")
UPPER, FORE = 0.28, 0.24
DT = 0.08


def base(deg, side):
    # side -1 = left arm (points to -x), +1 = right arm.
    a = math.radians(deg)
    return np.array([side * math.cos(a), 0.0, -math.sin(a)])


def horiz(deg, side):
    # The horizontal direction the arm turns toward (forward at 0 deg), mirrored for the right arm.
    a = math.radians(deg)
    return np.array([-side * math.sin(a), 0.0, -math.cos(a)])


def turn(deg, side, angle, vertical):
    a = math.radians(angle)
    other = np.array([0.0, 1.0, 0.0]) if vertical else horiz(deg, side)
    return math.cos(a) * base(deg, side) + math.sin(a) * other


def script(order, scale):
    """[(label, seconds, kind, deg, amp, freq, vertical, from_side)] with the 3 s transitions in between."""
    steps = [("mapping", 3, "tpose", 0, 0, 0, False, False), ("mapping_diam", 5, "tpose", 0, 0, 0, False, False),
             ("hitung_mundur", 3.5, "tpose", 0, 0, 0, False, False)]
    for i, deg in enumerate(order):
        o = f"o{deg}"
        if i > 0:
            steps += [("transisi", 3, "down", deg, 0, 0, False, False), ("istirahat", 30, "down", deg, 0, 0, False, False)]
        steps += [("transisi", 3, "down", deg, 0, 0, False, False), (f"{o}_posisi", 10, "move", deg, 0, 0, False, False)]
        steps += [("transisi", 3, "hold", deg, 0, 0, False, False), (f"{o}_diam1", 10, "hold", deg, 0, 0, False, False)]
        steps += [("transisi", 3, "hold", deg, 0, 0, False, False), (f"{o}_ayunA_tegak", 10, "swing", deg, 40, 0.5, True, False)]
        steps += [("transisi", 3, "hold", deg, 0, 0, False, False), (f"{o}_ayunA_datar", 10, "swing", deg, 40, 0.5, False, deg == 0)]
        steps += [("transisi", 3, "hold", deg, 0, 0, False, False), (f"{o}_ayunB_datar", 20, "swing", deg, 20, 0.1, False, deg == 0)]
        steps += [("transisi", 3, "hold", deg, 0, 0, False, False), (f"{o}_diam2", 10, "hold", deg, 0, 0, False, False)]
    return [(lab, sec * scale if not lab.startswith("mapping") else sec, kind, deg, amp, freq, vert, fs)
            for lab, sec, kind, deg, amp, freq, vert, fs in steps]


def write_participant(folder, number, rng, scale):
    order = ORDERS[(number - 1) % 6]
    noise_scale = rng.uniform(0.8, 1.3)
    delay = rng.uniform(0.12, 0.25)
    gain = rng.uniform(0.85, 1.1)
    rho_joint, rho_time = 0.3, 0.3
    sig = np.array([0.004, 0.004, 0.010]) * noise_scale
    shoulders = {"l": np.array([-0.17, 0.45, 0.0]), "r": np.array([0.17, 0.45, 0.0])}
    prev_noise = {j: np.zeros(3) for j in JOINTS}
    rows, events = [], []
    t = 0.0
    frame = 0
    last_dirs = {"l": base(0, -1), "r": base(0, 1)}
    mapping_vectors = {b: [] for b in BONE_NAMES}
    for lab, seconds, kind, deg, amp, freq, vert, from_side in script(order, scale):
        start = t
        if lab.startswith("o") and "_" in lab:
            extra = f" amp_deg={amp} freq_hz={freq} plane={'tegak' if vert else 'datar'} guide={'-cos' if from_side else 'sin'}" if kind == "swing" else ""
            events.append((t, f"step_start {lab}{extra}"))
        begin_dirs = dict(last_dirs)
        while t < start + seconds - 1e-9:
            t += DT + rng.normal(0, 0.004)
            tau = t - start
            dirs = {}
            for side_name, side in (("l", -1), ("r", 1)):
                if kind == "tpose":
                    d = base(0, side)
                elif kind == "down":
                    d = np.array([0.15 * side, -1.0, 0.0])
                elif kind == "move":
                    target = base(deg, side)
                    w = min(1.0, tau / 3.0)
                    d = (1 - w) * begin_dirs[side_name] + w * target
                elif kind == "hold":
                    d = base(deg, side)
                else:
                    tt = max(0.0, tau - delay)
                    wt = 2 * math.pi * freq * tt
                    ang = gain * (amp - amp * math.cos(wt) if from_side else amp * math.sin(wt))
                    d = turn(deg, side, ang, vert)
                d = d / np.linalg.norm(d)
                # Physiological sway of the arm: small, slow, the same for the whole arm.
                d = d + np.array([0.004 * math.sin(1.3 * t + number), 0.004 * math.sin(0.9 * t + 2 * number), 0.0])
                dirs[side_name] = d / np.linalg.norm(d)
            last_dirs = dirs
            found = rng.random() > 0.02
            true = {}
            for side_name in ("l", "r"):
                sh = shoulders[side_name]
                true[f"{side_name}_shoulder"] = sh
                true[f"{side_name}_elbow"] = sh + dirs[side_name] * UPPER
                true[f"{side_name}_wrist"] = sh + dirs[side_name] * (UPPER + FORE)
            shared = rng.normal(0, 1, 3) * sig
            pos = {}
            for j in JOINTS:
                fresh = math.sqrt(rho_joint) * shared + math.sqrt(1 - rho_joint) * rng.normal(0, 1, 3) * sig
                n = rho_time * prev_noise[j] + math.sqrt(1 - rho_time ** 2) * fresh
                prev_noise[j] = n
                pos[j] = true[j] + n
            rows.append((frame, t, lab, found, pos))
            frame += 1
            if lab == "mapping_diam":
                for b, (a, c) in zip(BONE_NAMES, (("l_shoulder", "l_elbow"), ("l_elbow", "l_wrist"), ("r_shoulder", "r_elbow"), ("r_elbow", "r_wrist"))):
                    mapping_vectors[b].append(pos[c] - pos[a] if found else None)
        if lab.startswith("o") and "_" in lab:
            events.append((t, f"step_end {lab}"))
        if lab == "mapping_diam":
            parts = []
            for b in BONE_NAMES:
                got = mf.still_covariance(mapping_vectors[b])
                if got:
                    s, length, count = got
                    six = [s[0, 0], s[0, 1], s[0, 2], s[1, 1], s[1, 2], s[2, 2]]
                    parts.append(f"{b}=" + " ".join(f"{v:.3e}" for v in six) + f" L={length:.4f} n={count}")
            events.append((t, "still_calibration_done (synthetic)"))
            events.append((t, "calibration_sigma " + "; ".join(parts)))
            events.append((t, "orientation_order=" + ",".join(str(d) for d in order)))
    path = os.path.join(folder, f"P{number:02d}_rekaman-berskrip_20270101-1{number:05d}.csv")
    cols = ["frame", "t", "segment", "found", "has_world", "infer_ms", "filter_ms"]
    for j in JOINTS:
        cols += [f"{j}_wx", f"{j}_wy", f"{j}_wz", f"{j}_seen"]
    with open(path, "w", encoding="utf-8") as f:
        f.write("# motion_game_landmarks v1\n")
        f.write(f"# participant=P{number:02d}\n# session=rekaman_berskrip\n")
        f.write("# model=BlazePose Full; filter=OneEuroUniform; character=Kid; avatar=3D; pose_interval_s=0.08\n")
        f.write(f"# conditions: distance_m=2.2; lux={280 + number}\n")
        f.write("# synthetic=1 (make_synthetic.py)\n")
        ev = sorted(events)
        e = 0
        f.write(",".join(cols) + "\n")
        for frame, t, lab, found, pos in rows:
            while e < len(ev) and ev[e][0] <= t:
                f.write(f"# event t={ev[e][0]:.4f} {ev[e][1]}\n")
                e += 1
            line = [str(frame), f"{t:.4f}", lab, "1" if found else "0", "1" if found else "0", "18.0", "0.0100" if found else ""]
            for j in JOINTS:
                if found:
                    line += [f"{pos[j][0]:.5f}", f"{pos[j][1]:.5f}", f"{pos[j][2]:.5f}", "1"]
                else:
                    line += ["", "", "", ""]
            f.write(",".join(line) + "\n")
        for tt, text in ev[e:]:
            f.write(f"# event t={tt:.4f} {text}\n")
    return path


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("folder")
    ap.add_argument("--participants", type=int, default=8)
    ap.add_argument("--seconds-scale", type=float, default=1.0, help="shorten every step (tests)")
    ap.add_argument("--seed", type=int, default=1)
    args = ap.parse_args(argv)
    os.makedirs(args.folder, exist_ok=True)
    rng = np.random.default_rng(args.seed)
    for n in range(1, args.participants + 1):
        print(write_participant(args.folder, n, rng, args.seconds_scale), file=sys.stderr)


if __name__ == "__main__":
    main()

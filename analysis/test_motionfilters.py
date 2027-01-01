# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy"]
# ///
"""Checks of the Python replay. Run: uv run --with numpy python -m unittest discover -s analysis -v"""
import csv
import math
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import analyze  # noqa: E402
import make_synthetic  # noqa: E402
import motionfilters as mf  # noqa: E402

FIXTURE = os.path.join(HERE, "fixtures", "filter_reference.csv")


def load_fixture():
    with open(FIXTURE, encoding="utf-8") as f:
        first = f.readline()
        parts = first.split()
        six = [float(x) for x in parts[2:8]]
        length = float(parts[9])
        rows = list(csv.DictReader(f))
    noise = mf.BoneNoise.from_six(six, length)
    runs = {}
    for r in rows:
        key = (r["family"], float(r["fmin"]), float(r["beta"]), float(r["k"]), float(r.get("g", 0)))
        runs.setdefault(key, []).append(r)
    return noise, runs


class FixtureTests(unittest.TestCase):
    """The Python filters give the same directions as the C# ones (fixture written by the Unity test
    ReplayReference_WritesFilterOutputsForPython)."""

    def test_scalar_filters_match_csharp(self):
        noise, runs = load_fixture()
        self.assertEqual(len(runs), 11)
        for (family, fmin, beta, k, g), rows in runs.items():
            flt = mf.make_filter(family, fmin, beta, k, g, g)  # g is gamma for lunak, lambda for ambang
            worst = 0.0
            for i, r in enumerate(rows):
                z = np.array([float(r["zx"]), float(r["zy"]), float(r["zz"])])
                t, dt = float(r["t"]), float(r["dt"])
                if family == "asli":
                    o = flt.step(z, t, dt, noise, noise.length)
                elif i == 0:
                    flt.reset(z)
                    o = flt.d
                else:
                    o = flt.step(z, t, dt, noise, noise.length)
                ref = np.array([float(r["ox"]), float(r["oy"]), float(r["oz"])])
                worst = max(worst, math.degrees(math.acos(min(1.0, float(o @ ref) / np.linalg.norm(o) / np.linalg.norm(ref)))))
            self.assertLess(worst, 0.01, f"{family} fmin={fmin} beta={beta} k={k} g={g}: worst {worst:.5f} deg")

    def test_grid_filters_match_scalar(self):
        noise, runs = load_fixture()
        for family in ("asli", "singgung", "seragam", "berarah", "lunak", "ambang"):
            keys = [key for key in runs if key[0] == family]
            rows = runs[keys[0]]
            times = [float(r["t"]) for r in rows]
            vecs = [np.array([float(r["zx"]), float(r["zy"]), float(r["zz"])]) * 0.24 for r in rows]
            # (fmin, beta, k, gamma, lambda); the fixture's g is gamma for lunak and lambda for ambang.
            settings = [(key[1], key[2], key[3], key[4] if family == "lunak" else 0.0, key[4]) for key in keys]
            settings += [(0.3, 3.0, 1.0, 0.3, 0.6), (0.3, 3.0, 1.0, 1.0, 0.25)]
            grid = mf.replay_grid(family, settings, times, vecs, noise)
            for g, st in enumerate(settings):
                single = mf.replay(family, st[0], st[1], st[2], times, vecs, noise, gamma=st[3], lam=st[4],
                                   base_gamma=mf.sphere_gamma(family, st) if family == "ambang" else None)
                self.assertLess(np.nanmax(np.abs(grid[g] - single)), 1e-9, f"{family} {st}")


class MultiPassTests(unittest.TestCase):
    def test_one_pass_equals_separate_families(self):
        """replay_sphere_multi (used by analyze.py) == replay_grid per family, incl. a per-row noise list."""
        rng = np.random.default_rng(3)
        n = 200
        times = list(np.cumsum(rng.uniform(0.06, 0.1, n)))
        base = np.array([0.0, -1.0, 0.2])
        vecs = []
        for i, t in enumerate(times):
            v = base + [0.3 * math.sin(2 * t), 0.0, 0.1 * math.cos(t)] + rng.normal(0, 0.03, 3)
            vecs.append(None if i in (50, 51, 52, 120) else v * 0.25)
        a = mf.BoneNoise.from_six([2e-5, 1e-6, 2e-6, 1.8e-5, 1e-6, 1e-4], 0.25)
        b = mf.BoneNoise.from_six([4e-5, 0, 0, 1e-5, 0, 3e-5], 0.24)
        rows = [a if i < 100 else b for i in range(n)]
        multi, expect = [], []
        for src, noise in ((0, a), (1, rows)):
            for fam in ("singgung", "seragam", "berarah", "lunak", "ambang"):
                sets = [(0.4, 8.0, 1.0, 0.5, 0.5), (1.6, 1.0, 0.5, 0.0, 0.75), (0.2, 16.0, 1.0, 1.0, 0.25)]
                ref = mf.replay_grid(fam, sets, times, vecs, noise)
                for g, st in enumerate(sets):
                    multi.append((st[0], st[1], 0.0 if fam == "singgung" else st[2], mf.sphere_gamma(fam, st),
                                  mf.sphere_lambda(fam, st), src))
                    expect.append(ref[g])
        got = mf.replay_sphere_multi(multi, times, vecs, [a, rows])
        for g in range(len(multi)):
            self.assertLess(np.nanmax(np.abs(got[g] - expect[g])), 1e-12, str(multi[g]))


class MeasureTests(unittest.TestCase):
    def test_wilcoxon_exact(self):
        w, p, n = analyze.wilcoxon_greater([0.3, 0.1, 0.2, 0.5, 0.4, 0.6, 0.7, 0.8])
        self.assertEqual(n, 8)
        self.assertAlmostEqual(w, 36.0)
        self.assertAlmostEqual(p, 1 / 256)
        _, p_half, _ = analyze.wilcoxon_greater([1, -2, 3, -4])
        self.assertAlmostEqual(p_half, 0.6875)  # W+ = 4 of 10; P(W+ >= 4) = 11/16
        self.assertTrue(math.isnan(analyze.wilcoxon_greater([0, 0])[1]))

    def test_lag_finds_a_known_delay(self):
        t = np.arange(0, 10, 0.08)
        raw = np.stack([np.cos(np.radians(30 * np.sin(2 * np.pi * 0.5 * t))), np.sin(np.radians(30 * np.sin(2 * np.pi * 0.5 * t))), 0 * t], axis=1)
        late = np.stack([np.cos(np.radians(30 * np.sin(2 * np.pi * 0.5 * (t - 0.1)))), np.sin(np.radians(30 * np.sin(2 * np.pi * 0.5 * (t - 0.1)))), 0 * t], axis=1)
        lag, amp = analyze.added_lag(t, raw, np.stack([raw, late]))
        self.assertAlmostEqual(lag[0], 0.0, places=6)
        self.assertAlmostEqual(lag[1], 0.1, delta=0.006)
        self.assertAlmostEqual(amp[1], 1.0, delta=0.05)

    def test_jitter_is_rms_angle_to_the_mean(self):
        a = np.radians(1.0)
        dirs = np.array([[[math.cos(a), math.sin(a), 0], [math.cos(a), -math.sin(a), 0]]])
        self.assertAlmostEqual(analyze.jitter(dirs)[0], 1.0, places=6)


class EndToEndTests(unittest.TestCase):
    def test_synthetic_sessions_analyse(self):
        with tempfile.TemporaryDirectory() as tmp:
            data, out = os.path.join(tmp, "data"), os.path.join(tmp, "out")
            make_synthetic.main([data, "--participants", "3", "--seconds-scale", "0.6"])
            analyze.main([data, "--out", out, "--quick"])
            with open(os.path.join(out, "summary.md"), encoding="utf-8") as f:
                summary = f.read()
            self.assertIn("## Batas lag 125 ms", summary)
            self.assertIn("One Euro ambang lunak vs One Euro asli **(utama)**", summary)
            self.assertIn("One Euro berarah lunak vs One Euro seragam", summary)
            self.assertIn("One Euro ambang lunak vs One Euro berarah", summary)
            with open(os.path.join(out, "selected.csv")) as f:
                sel = list(csv.DictReader(f))
            self.assertTrue(sel)
            for r in sel:
                if r["family"] != "mentah" and r["lag_s"]:
                    # The leave-one-out choice keeps the others' mean within the budget; one participant can be a bit over.
                    self.assertLess(float(r["lag_s"]), float(r["budget_ms"]) / 1000 + 0.1)
            with open(os.path.join(out, "grid_results.csv")) as f:
                grid = list(csv.DictReader(f))
            raw = [float(r["J"]) for r in grid if r["family"] == "mentah"]
            euro = [float(r["J"]) for r in grid if r["family"] == "asli"]
            self.assertTrue(raw and euro)
            self.assertLess(min(euro), min(raw), "some One Euro setting is quieter than raw")
            lag_raw = [float(r["lag_s"]) for r in grid if r["family"] == "mentah"]
            self.assertTrue(all(abs(x) < 1e-9 for x in lag_raw), "raw has no added lag")


if __name__ == "__main__":
    unittest.main()

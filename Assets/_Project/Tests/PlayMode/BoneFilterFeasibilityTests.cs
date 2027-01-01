using System.Collections.Generic;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace FamilyAdventure.PlayTests
{
    // Feasibility study of the One Euro variants on synthetic data (replaces the proposal's Table III.4). The filters
    // get the forearm direction straight at 12.5 Hz, like the proposal's measuring point (filter output, before the
    // rig), without the avatar or 60 FPS drawing, so many seeds, scenarios and parameters fit in a minute or two.
    //
    // Noise per landmark and axis: 4 mm across and up, 10 mm in depth, white in time; "correlated" shares a part
    // between elbow and wrist (correlation 0.6). Orientation = angle of the forearm out of the image plane (0 =
    // sideways, 80 = almost toward the camera). Segments as in the proposal: still, swing A (+-40 deg, 0.5 Hz)
    // up-down and horizontal, swing B (+-20 deg, 0.1 Hz) horizontal; at 0 deg the horizontal swings go forward from
    // the side (0-80 and 0-40 deg). Noise is calibrated from a 5 s T-pose (StillCalibrator, as in the app).
    //
    // Every filter is tuned on the same grid; for each lag budget the setting with the least still jitter whose added
    // lag (largest of the three swings, phase fit against the true swing) is within the budget wins. The table goes
    // to the log and to bone_filter_feasibility.txt. Asserts only check the numbers are sane.
    public class BoneFilterFeasibilityTests
    {
        const float Dt = .08f, ForearmLength = .24f;
        const float SigmaXY = .004f, SigmaZ = .010f;
        const int Seeds = 20;
        static readonly float[] Budgets = { .075f, .1f, .125f };
        static readonly float[] Fmins = { .01f, .02f, .05f, .1f, .2f, .4f, .8f, 1.6f, 3.2f };
        static readonly float[] Betas = { .25f, .5f, 1f, 2f, 4f, 8f, 16f };

        enum Family { Raw, Original, Tangent, Uniform, Directional, Soft, SoftThreshold }
        static string Name(Family f, float k) => f switch
        {
            Family.Raw => "Mentah",
            Family.Original => "One Euro asli",
            Family.Tangent => "One Euro singgung",
            Family.Uniform => "One Euro seragam" + (k != 1f ? $" k={k:0.#}" : ""),
            Family.Directional => "One Euro berarah" + (k != 1f ? $" k={k:0.#}" : ""),
            _ => "One Euro lunak",
        };
        static string SoftName(float g) => string.Format(System.Globalization.CultureInfo.InvariantCulture, "One Euro lunak g={0}", g);

        // One filter setting, fed one direction sample at a time.
        sealed class Filter
        {
            readonly Family family; readonly float fmin, beta, k, g, lam; readonly BoneNoise noise;
            readonly OneEuroFilter[] euro = new OneEuroFilter[3];
            readonly DirectionalOneEuro sphere = new DirectionalOneEuro();
            bool started; float t;
            public Filter(Family family, float fmin, float beta, float k, BoneNoise noise, float g = 0, float lam = 0)
            {
                this.family = family; this.fmin = fmin; this.beta = beta; this.k = k; this.g = g; this.lam = lam; this.noise = noise;
                for (int c = 0; c < 3; c++) euro[c] = new OneEuroFilter(fmin, beta, 1f);
            }
            public Vector3 Step(Vector3 z)
            {
                t += Dt;
                switch (family)
                {
                    case Family.Raw: return z;
                    case Family.Original:
                        var f = new Vector3(euro[0].Filter(z.x, t), euro[1].Filter(z.y, t), euro[2].Filter(z.z, t));
                        return f.sqrMagnitude > 1e-6f ? f.normalized : z;
                    default:
                        if (!started) { sphere.Reset(z); started = true; return sphere.D; }
                        if (family == Family.SoftThreshold) sphere.Update(z, Dt, noise, noise.Length, fmin, beta, k, g, lam, 0);
                        else if (family == Family.Soft) sphere.Update(z, Dt, noise, noise.Length, fmin, beta, k, g, true);
                        else sphere.Update(z, Dt, noise, noise.Length, fmin, beta, family == Family.Tangent ? 0 : k, family == Family.Directional);
                        return sphere.D;
                }
            }
        }

        struct Scenario { public int orientation; public float rho; public string Label => $"{orientation} deg, " + (rho > 0 ? $"berkorelasi {rho:0.0}" : "tidak berkorelasi"); }

        System.Random rng;
        int seedFrom = 1, seedTo = Seeds; // which seeds Still and Swing average over
        float Gauss()
        {
            double u = 1 - rng.NextDouble(), v = rng.NextDouble();
            return (float)(System.Math.Sqrt(-2 * System.Math.Log(u)) * System.Math.Cos(2 * System.Math.PI * v));
        }
        Vector3 Noise3() => new Vector3(Gauss() * SigmaXY, Gauss() * SigmaXY, Gauss() * SigmaZ);

        // Forearm vector (wrist - elbow) with noise on both ends; a share rho of the noise is common to both ends.
        Vector3 Noisy(Vector3 dir, float rho)
        {
            Vector3 common = Noise3(), a = Noise3(), b = Noise3();
            float s = Mathf.Sqrt(rho), r = Mathf.Sqrt(1 - rho);
            Vector3 elbow = s * common + r * a, wrist = dir * ForearmLength + s * common + r * b;
            return wrist - elbow;
        }

        // Base direction at an orientation, the unit "up" and the horizontal direction it turns toward.
        static Vector3 Base(int deg) => new Vector3(-Mathf.Cos(deg * Mathf.Deg2Rad), 0f, -Mathf.Sin(deg * Mathf.Deg2Rad));
        static Vector3 Side(int deg) => new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0f, -Mathf.Cos(deg * Mathf.Deg2Rad));
        static Vector3 Turn(int deg, float angle, bool vertical)
        {
            float a = angle * Mathf.Deg2Rad;
            return Mathf.Cos(a) * Base(deg) + Mathf.Sin(a) * (vertical ? Vector3.up : Side(deg));
        }
        static float AngleOf(int deg, Vector3 d, bool vertical) =>
            Mathf.Atan2(Vector3.Dot(d, vertical ? Vector3.up : Side(deg)), Vector3.Dot(d, Base(deg))) * Mathf.Rad2Deg;

        BoneNoise Calibrate(float rho)
        {
            var cal = new StillCalibrator(1); var noise = new[] { new BoneNoise() };
            cal.Begin();
            for (int i = 0; i < 63; i++) cal.Add(0, Noisy(Base(0), rho));
            cal.Finish(noise, 25);
            return noise[0];
        }

        // RMS angle to the true still direction over 10 s after 2 s to settle.
        float Still(Scenario s, Family f, float fmin, float beta, float k, float g = 0, float lam = 0)
        {
            double sq = 0; int n = 0; Vector3 truth = Base(s.orientation);
            for (int seed = seedFrom; seed <= seedTo; seed++)
            {
                rng = new System.Random(seed * 7919 + s.orientation * 31 + (int)(s.rho * 10));
                var filter = new Filter(f, fmin, beta, k, Calibrate(s.rho), g, lam);
                for (int i = 0; i < 150; i++)
                {
                    Vector3 o = filter.Step(Noisy(truth, s.rho).normalized);
                    if (i < 25) continue;
                    float e = Vector3.Angle(o, truth); sq += e * e; n++;
                }
            }
            return Mathf.Sqrt((float)(sq / n));
        }

        // Least-squares fit y = a sin(wt) + b cos(wt) + c; returns the phase (rad) and amplitude.
        static void Fit(List<float> y, float w, int first, out double phase, out double amp)
        {
            double ss = 0, sc = 0, cc = 0, s1 = 0, c1 = 0, n = 0, ys = 0, yc = 0, y1 = 0;
            for (int i = first; i < y.Count; i++)
            {
                double t = (i + 1) * Dt, sn = System.Math.Sin(w * t), cs = System.Math.Cos(w * t);
                ss += sn * sn; sc += sn * cs; cc += cs * cs; s1 += sn; c1 += cs; n++; ys += y[i] * sn; yc += y[i] * cs; y1 += y[i];
            }
            var A = new double[3, 4] { { ss, sc, s1, ys }, { sc, cc, c1, yc }, { s1, c1, n, y1 } };
            for (int i = 0; i < 3; i++)
            {
                int p = i; for (int r = i + 1; r < 3; r++) if (System.Math.Abs(A[r, i]) > System.Math.Abs(A[p, i])) p = r;
                for (int q = 0; q < 4; q++) { var tmp = A[i, q]; A[i, q] = A[p, q]; A[p, q] = tmp; }
                for (int r = 0; r < 3; r++) if (r != i) { double m = A[r, i] / A[i, i]; for (int q = 0; q < 4; q++) A[r, q] -= m * A[i, q]; }
            }
            double a = A[0, 3] / A[0, 0], b = A[1, 3] / A[1, 1];
            phase = System.Math.Atan2(b, a); amp = System.Math.Sqrt(a * a + b * b);
        }

        // Swing: added lag (s) of the filter behind the true swing and the amplitude shown (share of the true one).
        void Swing(Scenario s, Family f, float fmin, float beta, float k, float g, float lam, float amp, float freq, int cycles, bool vertical, out float lag, out float gain)
        {
            float w = 2 * Mathf.PI * freq;
            int settle = Mathf.RoundToInt(1f / freq / Dt), total = settle + Mathf.RoundToInt(cycles / freq / Dt);
            // At 0 deg the horizontal swings go forward from the side: centre amp, starting at 0.
            bool fromSide = !vertical && s.orientation == 0;
            double sumLag = 0, sumGain = 0;
            for (int seed = seedFrom; seed <= seedTo; seed++)
            {
                rng = new System.Random(seed * 104729 + s.orientation * 17 + (vertical ? 3 : 5) + (int)(freq * 100) + (int)(s.rho * 10));
                var filter = new Filter(f, fmin, beta, k, Calibrate(s.rho), g, lam);
                var truth = new List<float>(); var shown = new List<float>();
                for (int i = 0; i < total; i++)
                {
                    float t = (i + 1) * Dt;
                    float angle = fromSide ? amp - amp * Mathf.Cos(w * t) : amp * Mathf.Sin(w * t);
                    Vector3 o = filter.Step(Noisy(Turn(s.orientation, angle, vertical), s.rho).normalized);
                    truth.Add(angle); shown.Add(AngleOf(s.orientation, o, vertical));
                }
                Fit(truth, w, settle, out double pt, out double at);
                Fit(shown, w, settle, out double po, out double ao);
                double d = pt - po; while (d > System.Math.PI) d -= 2 * System.Math.PI; while (d < -System.Math.PI) d += 2 * System.Math.PI;
                sumLag += d / w; sumGain += ao / at;
            }
            int count = seedTo - seedFrom + 1;
            lag = (float)(sumLag / count); gain = (float)(sumGain / count);
        }

        struct Result
        {
            public Family family; public float fmin, beta, k, g, lam, jitter, lagUp, lagSide, lagSlow, gainUp, gainSide;
            public float Lag => Mathf.Max(lagUp, Mathf.Max(lagSide, lagSlow));
        }

        Result Measure(Scenario s, Family f, float fmin, float beta, float k, float g = 0, float lam = 0)
        {
            var r = new Result { family = f, fmin = fmin, beta = beta, k = k, g = g, lam = lam, jitter = Still(s, f, fmin, beta, k, g, lam) };
            Swing(s, f, fmin, beta, k, g, lam, 40f, .5f, 3, true, out r.lagUp, out r.gainUp);
            Swing(s, f, fmin, beta, k, g, lam, 40f, .5f, 3, false, out r.lagSide, out r.gainSide);
            Swing(s, f, fmin, beta, k, g, lam, 20f, .1f, 2, false, out r.lagSlow, out _);
            return r;
        }

        [Test, Timeout(3600000)] public void OneEuroVariants_FeasibilityTable()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var scenarios = new List<Scenario>();
            foreach (float rho in new[] { 0f, .6f }) foreach (int deg in new[] { 0, 45, 80 }) scenarios.Add(new Scenario { orientation = deg, rho = rho });
            var families = new List<(Family f, float k)>
            {
                (Family.Original, 1f), (Family.Tangent, 0f), (Family.Uniform, 1f), (Family.Directional, 1f),
                (Family.Uniform, .5f), (Family.Uniform, 2f), (Family.Directional, .5f), (Family.Directional, 2f),
            };
            var main = new[] { Name(Family.Original, 1), Name(Family.Tangent, 0), Name(Family.Uniform, 1), Name(Family.Directional, 1) };
            var summary = new List<string>
            {
                "Studi kelayakan sintetis: lengan bawah, noise 4 mm mendatar/tegak dan 10 mm kedalaman per titik, 12,5 Hz, " + Seeds + " seed.",
                "Lag tambahan = terbesar dari ayunan A tegak, A datar, B datar (fit fase terhadap ayunan sebenarnya). Jitter = RMS saat diam (deg).",
                "",
            };
            var grid = new List<string> { "", "SEMUA SETELAN: skenario | filter | fmin | beta | jitter | lag A tegak / A datar / B datar (ms) | amplitudo A tegak / datar" };
            var sanity = new List<string>();
            foreach (var s in scenarios)
            {
                var raw = Measure(s, Family.Raw, 0, 0, 0);
                var results = new List<Result>();
                foreach (var (f, k) in families)
                    foreach (float fmin in Fmins)
                        foreach (float beta in Betas)
                        {
                            var r = Measure(s, f, fmin, beta, k);
                            results.Add(r);
                            grid.Add(string.Format(inv, "{0} | {1} | {2} | {3} | {4:0.00} | {5:0} / {6:0} / {7:0} | {8:0}% / {9:0}%", s.Label, Name(f, k), fmin, beta,
                                r.jitter, r.lagUp * 1000, r.lagSide * 1000, r.lagSlow * 1000, r.gainUp * 100, r.gainSide * 100));
                        }
                summary.Add($"== {s.Label} == mentah: jitter {raw.jitter.ToString("0.00", inv)} deg, lag mentah {raw.Lag * 1000:0} ms");
                foreach (float budget in Budgets)
                {
                    var best = new Dictionary<string, Result>();
                    foreach (var (f, k) in families)
                    {
                        var ok = results.Where(r => r.family == f && r.k == k && r.Lag <= budget).ToList();
                        if (ok.Count > 0) best[Name(f, k)] = ok.OrderBy(r => r.jitter).First();
                    }
                    string Cell(string name) => best.TryGetValue(name, out var r) ? r.jitter.ToString("0.00", inv) : "-";
                    string asli = Cell(main[0]);
                    var line = $"  batas {budget * 1000:0} ms | asli {asli} | singgung {Cell(main[1])} | seragam {Cell(main[2])} | berarah {Cell(main[3])}";
                    if (best.TryGetValue(main[0], out var a) && best.TryGetValue(main[3], out var d))
                        line += $" | berarah vs asli {100f * (1f - d.jitter / a.jitter):0}%";
                    if (best.TryGetValue(main[2], out var u) && best.TryGetValue(main[3], out var d2))
                        line += $" | berarah vs seragam {100f * (1f - d2.jitter / u.jitter):0}%";
                    line += $" | k=0,5: seragam {Cell(Name(Family.Uniform, .5f))} berarah {Cell(Name(Family.Directional, .5f))}";
                    line += $" | k=2: seragam {Cell(Name(Family.Uniform, 2f))} berarah {Cell(Name(Family.Directional, 2f))}";
                    summary.Add(line);
                    foreach (var name in main)
                        if (best.TryGetValue(name, out var r))
                            summary.Add(string.Format(inv, "      {0,-18} fmin {1} beta {2} | lag {3:0}/{4:0}/{5:0} ms | amplitudo {6:0}%/{7:0}%",
                                name, r.fmin, r.beta, r.lagUp * 1000, r.lagSide * 1000, r.lagSlow * 1000, r.gainUp * 100, r.gainSide * 100));
                    if (best.TryGetValue(main[0], out var b) && b.jitter >= raw.jitter) sanity.Add($"{s.Label} {budget}: asli not quieter than raw");
                }
                summary.Add("");
            }
            var text = string.Join("\n", summary.Concat(grid));
            Debug.Log(text);
            File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_feasibility.txt"), text);
            Assert.That(sanity, Is.Empty, string.Join("\n", sanity));
        }

        // The soft directional variant: f_i = fmin (s_mean/s_i)^g + beta max(0, |w_i| - k s_mean/dt), k = 1. g = 0 is
        // exactly the uniform filter; "lunak (g disetel)" picks g from {0, .25, .5, .75, 1} together with fmin and
        // beta, so on the same data it can never be noisier than uniform. Writes bone_filter_soft.txt.
        static readonly float[] Gammas = { 0f, .25f, .5f, .75f, 1f };

        [Test, Timeout(3600000)] public void SoftDirectional_FeasibilityTable()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var scenarios = new List<Scenario>();
            foreach (float rho in new[] { 0f, .6f }) foreach (int deg in new[] { 0, 45, 80 }) scenarios.Add(new Scenario { orientation = deg, rho = rho });
            var lines = new List<string>
            {
                "Studi kelayakan varian berarah lunak (noise 4/4/10 mm, 12,5 Hz, " + Seeds + " seed). Jitter saat diam (deg), setelan terbaik dalam batas lag.",
                "lunak g=x: fmin (s_rata/s_i)^x, ambang kecepatan memakai s_rata. g=0 sama dengan seragam. 'lunak disetel' memilih g bersama fmin dan beta.",
                "",
            };
            var grid = new List<string> { "", "SEMUA SETELAN: skenario | filter | fmin | beta | g | jitter | lag A tegak / A datar / B datar (ms)" };
            var sanity = new List<string>();
            foreach (var s in scenarios)
            {
                var results = new List<(string name, Result r)>();
                void Add(string name, Family f, float fmin, float beta, float g)
                {
                    var r = Measure(s, f, fmin, beta, 1f, g);
                    results.Add((name, r));
                    grid.Add(string.Format(inv, "{0} | {1} | {2} | {3} | {4} | {5:0.00} | {6:0} / {7:0} / {8:0}", s.Label, name, fmin, beta, g,
                        r.jitter, r.lagUp * 1000, r.lagSide * 1000, r.lagSlow * 1000));
                }
                foreach (float fmin in Fmins)
                    foreach (float beta in Betas)
                    {
                        Add(Name(Family.Original, 1), Family.Original, fmin, beta, 0);
                        Add(Name(Family.Directional, 1), Family.Directional, fmin, beta, 0);
                        foreach (float g in Gammas) Add(g == 0 ? Name(Family.Uniform, 1) : SoftName(g), g == 0 ? Family.Uniform : Family.Soft, fmin, beta, g);
                    }
                lines.Add($"== {s.Label} ==");
                foreach (float budget in Budgets)
                {
                    Result? Best(System.Func<string, bool> which)
                    {
                        var ok = results.Where(x => which(x.name) && x.r.Lag <= budget).Select(x => x.r).ToList();
                        return ok.Count > 0 ? ok.OrderBy(r => r.jitter).First() : (Result?)null;
                    }
                    string Cell(Result? r) => r.HasValue ? r.Value.jitter.ToString("0.00", inv) : "-";
                    var asli = Best(n => n == Name(Family.Original, 1));
                    var uni = Best(n => n == Name(Family.Uniform, 1));
                    var dir = Best(n => n == Name(Family.Directional, 1));
                    var tuned = Best(n => n == Name(Family.Uniform, 1) || n.StartsWith("One Euro lunak"));
                    var line = $"  batas {budget * 1000:0} ms | asli {Cell(asli)} | seragam {Cell(uni)} | berarah {Cell(dir)}";
                    foreach (float g in Gammas.Skip(1)) line += string.Format(inv, " | g={0} {1}", g, Cell(Best(n => n == SoftName(g))));
                    line += $" | lunak disetel {Cell(tuned)}";
                    if (tuned.HasValue) line += string.Format(inv, " (g={0}, fmin {1}, beta {2})", tuned.Value.g, tuned.Value.fmin, tuned.Value.beta);
                    if (tuned.HasValue && uni.HasValue) line += $" | vs seragam {100f * (1f - tuned.Value.jitter / uni.Value.jitter):0}%";
                    if (tuned.HasValue && asli.HasValue) line += $" | vs asli {100f * (1f - tuned.Value.jitter / asli.Value.jitter):0}%";
                    lines.Add(line);
                    if (tuned.HasValue && uni.HasValue && tuned.Value.jitter > uni.Value.jitter + 1e-6f) sanity.Add($"{s.Label} {budget}: tuned soft noisier than uniform");
                }
                lines.Add("");
            }
            var text = string.Join("\n", lines.Concat(grid));
            Debug.Log(text);
            File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_soft.txt"), text);
            Assert.That(sanity, Is.Empty, string.Join("\n", sanity));
        }

        // The soft threshold variant: speed threshold s_mean (s_i/s_mean)^lambda per axis, base cutoff with gamma 0
        // (as uniform) or 1 (as directional). gamma 0 / lambda 0 is uniform and gamma 1 / lambda 1 is directional, so
        // "ambang disetel" (lambda in {0, .25, .5, .75, 1} x gamma in {0, 1}, with fmin and beta) contains both.
        // Writes bone_filter_soft_threshold.txt.
        static readonly float[] Lambdas = { 0f, .25f, .5f, .75f, 1f };

        [Test, Timeout(3600000)] public void SoftThreshold_FeasibilityTable()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var scenarios = new List<Scenario>();
            foreach (float rho in new[] { 0f, .6f }) foreach (int deg in new[] { 0, 45, 80 }) scenarios.Add(new Scenario { orientation = deg, rho = rho });
            var lines = new List<string>
            {
                "Studi kelayakan varian ambang lunak (noise 4/4/10 mm, 12,5 Hz, " + Seeds + " seed). Jitter saat diam (deg), setelan terbaik dalam batas lag.",
                "L=x: ambang kecepatan s_rata (s_i/s_rata)^x, batas dasar seperti seragam (g=0). L=0 = seragam; g=1, L=1 = berarah.",
                "'ambang disetel' memilih L dari {0..1} dan g dari {0, 1} bersama fmin dan beta.",
                "",
            };
            var grid = new List<string> { "", "SEMUA SETELAN: skenario | g | L | fmin | beta | jitter | lag A tegak / A datar / B datar (ms)" };
            var sanity = new List<string>();
            foreach (var s in scenarios)
            {
                var results = new List<(string name, Result r)>();
                foreach (float fmin in Fmins)
                    foreach (float beta in Betas)
                    {
                        results.Add(("asli", Measure(s, Family.Original, fmin, beta, 1f)));
                        foreach (float g in new[] { 0f, 1f })
                            foreach (float lam in Lambdas)
                            {
                                var r = Measure(s, Family.SoftThreshold, fmin, beta, 1f, g, lam);
                                results.Add((string.Format(inv, "g={0} L={1}", g, lam), r));
                                grid.Add(string.Format(inv, "{0} | {1} | {2} | {3} | {4} | {5:0.00} | {6:0} / {7:0} / {8:0}", s.Label, g, lam, fmin, beta,
                                    r.jitter, r.lagUp * 1000, r.lagSide * 1000, r.lagSlow * 1000));
                            }
                    }
                lines.Add($"== {s.Label} ==");
                foreach (float budget in Budgets)
                {
                    Result? Best(System.Func<string, bool> which)
                    {
                        var ok = results.Where(x => which(x.name) && x.r.Lag <= budget).Select(x => x.r).ToList();
                        return ok.Count > 0 ? ok.OrderBy(r => r.jitter).First() : (Result?)null;
                    }
                    string Cell(Result? r) => r.HasValue ? r.Value.jitter.ToString("0.00", inv) : "-";
                    var asli = Best(n => n == "asli");
                    var uni = Best(n => n == "g=0 L=0");
                    var dir = Best(n => n == "g=1 L=1");
                    var tuned = Best(n => n != "asli");
                    var line = $"  batas {budget * 1000:0} ms | asli {Cell(asli)} | seragam {Cell(uni)} | berarah {Cell(dir)}";
                    foreach (float lam in Lambdas.Skip(1).Take(3)) line += string.Format(inv, " | L={0} {1}", lam, Cell(Best(n => n == string.Format(inv, "g=0 L={0}", lam))));
                    line += $" | ambang disetel {Cell(tuned)}";
                    if (tuned.HasValue) line += string.Format(inv, " (g={0}, L={1}, fmin {2}, beta {3})", tuned.Value.g, tuned.Value.lam, tuned.Value.fmin, tuned.Value.beta);
                    if (tuned.HasValue && uni.HasValue) line += $" | vs seragam {100f * (1f - tuned.Value.jitter / uni.Value.jitter):0}%";
                    if (tuned.HasValue && asli.HasValue) line += $" | vs asli {100f * (1f - tuned.Value.jitter / asli.Value.jitter):0}%";
                    lines.Add(line);
                    if (tuned.HasValue && uni.HasValue && tuned.Value.jitter > uni.Value.jitter + 1e-6f) sanity.Add($"{s.Label} {budget}: tuned noisier than uniform");
                    if (tuned.HasValue && dir.HasValue && tuned.Value.jitter > dir.Value.jitter + 1e-6f) sanity.Add($"{s.Label} {budget}: tuned noisier than directional");
                }
                lines.Add("");
            }
            var text = string.Join("\n", lines.Concat(grid));
            Debug.Log(text);
            File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_soft_threshold.txt"), text);
            Assert.That(sanity, Is.Empty, string.Join("\n", sanity));
        }

        // Fair comparison: every filter's setting is chosen on seeds 1-10 and judged on seeds 11-20, so a filter with
        // more settings to pick from (ambang lunak) gains nothing from the choice itself. Filters: asli, seragam,
        // berarah and ambang lunak (lambda {0..1} x gamma {0, 1}; seragam = g0 L0 and berarah = g1 L1 exactly).
        // Reports the judged jitter and lag per scenario and budget, plus the mean over the six scenarios with the
        // spread over the judging seeds. Writes bone_filter_fair.txt.
        [Test, Timeout(3600000)] public void FairComparison_ChosenOnHalfJudgedOnOtherHalf()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var scenarios = new List<Scenario>();
            foreach (float rho in new[] { 0f, .6f }) foreach (int deg in new[] { 0, 45, 80 }) scenarios.Add(new Scenario { orientation = deg, rho = rho });
            string[] names = { "asli", "seragam", "berarah", "ambang lunak" };
            bool Member(string name, Family f, float g, float lam) => name switch
            {
                "asli" => f == Family.Original,
                "seragam" => f == Family.SoftThreshold && g == 0 && lam == 0,
                "berarah" => f == Family.SoftThreshold && g == 1 && lam == 1,
                _ => f == Family.SoftThreshold,
            };
            var lines = new List<string>
            {
                "Perbandingan adil: setelan dipilih pada seed 1-10, dinilai pada seed 11-20 (noise 4/4/10 mm, 12,5 Hz).",
                "Jitter saat diam (deg) dan lag tambahan (ms) pada seed penilaian. '-' = tidak ada setelan yang lolos batas lag saat pemilihan.",
                "",
            };
            // budget -> filter -> per-scenario judged jitter
            var judged = new Dictionary<float, Dictionary<string, List<float>>>();
            var perSeed = new Dictionary<float, Dictionary<string, List<float>>>(); // mean over scenarios, per judging seed
            foreach (float b in Budgets)
            {
                judged[b] = names.ToDictionary(n => n, n => new List<float>());
                perSeed[b] = names.ToDictionary(n => n, n => Enumerable.Repeat(0f, 10).ToList());
            }
            foreach (var s in scenarios)
            {
                seedFrom = 1; seedTo = 10;
                var results = new List<Result>();
                foreach (float fmin in Fmins)
                    foreach (float beta in Betas)
                    {
                        results.Add(Measure(s, Family.Original, fmin, beta, 1f));
                        foreach (float g in new[] { 0f, 1f })
                            foreach (float lam in Lambdas)
                                results.Add(Measure(s, Family.SoftThreshold, fmin, beta, 1f, g, lam));
                    }
                lines.Add($"== {s.Label} ==");
                foreach (float budget in Budgets)
                {
                    var line = $"  batas {budget * 1000:0} ms";
                    foreach (var name in names)
                    {
                        var ok = results.Where(r => Member(name, r.family, r.g, r.lam) && r.Lag <= budget).OrderBy(r => r.jitter).ToList();
                        if (ok.Count == 0) { line += $" | {name} -"; judged[budget][name].Add(float.NaN); continue; }
                        var pick = ok[0];
                        seedFrom = 11; seedTo = 20;
                        var test = Measure(s, pick.family, pick.fmin, pick.beta, 1f, pick.g, pick.lam);
                        for (int seed = 11; seed <= 20; seed++)
                        {
                            seedFrom = seedTo = seed;
                            perSeed[budget][name][seed - 11] += Still(s, pick.family, pick.fmin, pick.beta, 1f, pick.g, pick.lam) / scenarios.Count;
                        }
                        seedFrom = 1; seedTo = 10;
                        judged[budget][name].Add(test.jitter);
                        line += string.Format(inv, " | {0} {1:0.00} ({2:0} ms", name, test.jitter, test.Lag * 1000);
                        if (name == "ambang lunak") line += string.Format(inv, ", g={0} L={1}", pick.g, pick.lam);
                        line += ")";
                    }
                    lines.Add(line);
                }
                lines.Add("");
            }
            lines.Add("RATA-RATA 6 SKENARIO (jitter deg; [min; maks] rata-rata per seed penilaian) dan penurunan terhadap asli / seragam:");
            var sanity = new List<string>();
            foreach (float budget in Budgets)
            {
                var line = $"  batas {budget * 1000:0} ms";
                var mean = new Dictionary<string, float>();
                foreach (var name in names)
                {
                    var xs = judged[budget][name];
                    if (xs.Any(float.IsNaN)) { line += $" | {name} - (tidak lolos di semua skenario)"; continue; }
                    mean[name] = xs.Average();
                    var seeds = perSeed[budget][name];
                    line += string.Format(inv, " | {0} {1:0.00} [{2:0.00}; {3:0.00}]", name, mean[name], seeds.Min(), seeds.Max());
                }
                foreach (var name in new[] { "seragam", "berarah", "ambang lunak" })
                {
                    if (!mean.ContainsKey(name)) continue;
                    if (mean.ContainsKey("asli")) line += string.Format(inv, " | {0} vs asli {1:0}%", name, 100f * (1f - mean[name] / mean["asli"]));
                    if (name != "seragam" && mean.ContainsKey("seragam")) line += string.Format(inv, " | {0} vs seragam {1:0}%", name, 100f * (1f - mean[name] / mean["seragam"]));
                    // Seeds where the filter beats seragam (paired by judging seed).
                    if (name != "seragam" && mean.ContainsKey("seragam"))
                        line += $" ({Enumerable.Range(0, 10).Count(i => perSeed[budget][name][i] < perSeed[budget]["seragam"][i])}/10 seed lebih halus)";
                }
                lines.Add(line);
                if (mean.ContainsKey("asli") && mean.ContainsKey("seragam") && !(mean["seragam"] > 0)) sanity.Add("bad numbers");
            }
            seedFrom = 1; seedTo = Seeds;
            var text = string.Join("\n", lines);
            Debug.Log(text);
            File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_fair.txt"), text);
            Assert.That(sanity, Is.Empty);
        }
    }
}

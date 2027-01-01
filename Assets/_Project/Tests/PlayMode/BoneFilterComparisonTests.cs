using System.Collections;
using System.Collections.Generic;
using System.IO;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FamilyAdventure.PlayTests
{
    // Side-by-side jitter and latency of the bone filter modes on the same synthetic input, measured at the filter
    // output (boneOut, what the research CSV records; not for One Euro 2D, which has none) and on the drawn arms
    // (final skeleton points, every mode). Poses arrive at 12.5 Hz and are drawn at 60 FPS, like on the device.
    // The numbers are logged as a table; the asserts only check that every filter is quieter than raw.
    public class BoneFilterComparisonTests
    {
        const float Dt = 1 / 60f;
        const int FramesPerSample = 5; // 60 FPS / 12.5 Hz

        static readonly Vector3 LShoulder = new Vector3(-.17f, .45f, 0), RShoulder = new Vector3(.17f, .45f, 0);
        static readonly Vector3 LElbow = new Vector3(-.43f, .45f, 0);
        static readonly Vector3 RElbow = new Vector3(.3f, .25f, 0), RWrist = new Vector3(.38f, .05f, 0);
        static readonly Vector3 LHip = new Vector3(-.1f, 0, 0), RHip = new Vector3(.1f, 0, 0);
        static readonly Vector3 LKnee = new Vector3(-.12f, -.42f, 0), RKnee = new Vector3(.12f, -.42f, 0);
        static readonly Vector3 LAnkle = new Vector3(-.12f, -.82f, 0), RAnkle = new Vector3(.12f, -.82f, 0);
        const float ForearmLen = .24f;

        // Left forearm pointing out sideways, rotated up by `deg` (or forward, toward the camera, when swingDepth is set:
        // that plane moves the bone along the depth axis, where the noise is largest).
        static bool swingDepth;
        static Vector3 Fore(float deg) => swingDepth
            ? new Vector3(-Mathf.Cos(deg * Mathf.Deg2Rad), 0f, -Mathf.Sin(deg * Mathf.Deg2Rad))
            : new Vector3(-Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad), 0f);

        PoseResult pose;
        PoseAvatar3D avatar;
        GameObject canvasGo;
        System.Random rng;
        float commonZ;
        float aspect = 16f / 9f;

        float N(float sigma)
        {
            double u = 1 - rng.NextDouble(), v = rng.NextDouble();
            return sigma * (float)(System.Math.Sqrt(-2 * System.Math.Log(u)) * System.Math.Cos(2 * System.Math.PI * v));
        }

        // Noise model: 1 cm across and 1 cm in depth per landmark, a 1.5 cm depth shift shared by the whole body,
        // and 0.3% screen noise. noise = 0 gives the clean pose. The tuning test switches to the proposal's
        // feasibility noise (4 mm across, 10 mm in depth, nothing shared), where the noise differs per direction.
        float sigmaXY = .01f, sigmaZ = .01f, sigmaCommonZ = .015f;
        void Set(PoseJoint j, Vector3 world, float noise)
        {
            if (noise > 0f) world += new Vector3(N(sigmaXY * noise), N(sigmaXY * noise), N(sigmaZ * noise) + commonZ);
            // Same scale on both screen axes (corrected for the canvas aspect), so 2D directions match the 3D ones.
            pose.joints[(int)j] = new Vector2(.5f + world.x * .4f / aspect + (noise > 0f ? N(.003f * noise) : 0f), .45f + world.y * .4f + (noise > 0f ? N(.003f * noise) : 0f));
            pose.jointSeen[(int)j] = true;
            pose.world[(int)j] = world;
        }

        void Fill(float foreDeg, float noise)
        {
            pose.Clear(); pose.found = true; pose.hasWorld = true;
            commonZ = noise > 0f && sigmaCommonZ > 0f ? N(sigmaCommonZ * noise) : 0f;
            Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f), noise);
            Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0), noise); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0), noise);
            Set(PoseJoint.LeftShoulder, LShoulder, noise); Set(PoseJoint.RightShoulder, RShoulder, noise);
            Set(PoseJoint.LeftElbow, LElbow, noise); Set(PoseJoint.LeftWrist, LElbow + Fore(foreDeg) * ForearmLen, noise);
            Set(PoseJoint.RightElbow, RElbow, noise); Set(PoseJoint.RightWrist, RWrist, noise);
            Set(PoseJoint.LeftHip, LHip, noise); Set(PoseJoint.RightHip, RHip, noise);
            Set(PoseJoint.LeftKnee, LKnee, noise); Set(PoseJoint.RightKnee, RKnee, noise);
            Set(PoseJoint.LeftAnkle, LAnkle, noise); Set(PoseJoint.RightAnkle, RAnkle, noise);
            pose.hips = pose.joints[(int)PoseJoint.LeftHip] * .5f + pose.joints[(int)PoseJoint.RightHip] * .5f;
        }

        // True direction of the eight limb bones in the clean pose.
        static Vector3[] TrueLimbs(float foreDeg) => new[]
        {
            (LElbow - LShoulder).normalized, Fore(foreDeg), (RElbow - RShoulder).normalized, (RWrist - RElbow).normalized,
            (LKnee - LHip).normalized, (LAnkle - LKnee).normalized, (RKnee - RHip).normalized, (RAnkle - RKnee).normalized,
        };

        // avg = Avg + Batas settings {window s, boundary deg, hold s, glide s}; legacy = the first 100-frame version.
        struct Mode { public string name; public BoneFilterMode filter; public bool calibrate; public float[] avg; public bool legacy; }

        static readonly Mode[] AvgVersions =
        {
            new Mode { name = "Avg lama (100 frame)", filter = BoneFilterMode.AvgBoundary, avg = new[] { .25f, 4.6f, .15f, .08f }, legacy = true },
            new Mode { name = "Avg sangat ringan", filter = BoneFilterMode.AvgBoundary, avg = new[] { .10f, 2f, .05f, .04f } },
            new Mode { name = "Avg ringan", filter = BoneFilterMode.AvgBoundary, avg = new[] { .15f, 3f, .10f, .06f } },
            new Mode { name = "Avg sedang (bawaan)", filter = BoneFilterMode.AvgBoundary, avg = new[] { .25f, 4.5f, .15f, .08f } },
            new Mode { name = "Avg kuat", filter = BoneFilterMode.AvgBoundary, avg = new[] { .50f, 6f, .20f, .12f } },
            new Mode { name = "Avg sangat kuat", filter = BoneFilterMode.AvgBoundary, avg = new[] { 1f, 8f, .30f, .20f } },
        };

        static readonly Mode[] Modes =
        {
            new Mode { name = "Tanpa filter", filter = BoneFilterMode.Raw },
            new Mode { name = "One Euro 2D (lama)", filter = BoneFilterMode.OneEuro2D },
            new Mode { name = "One Euro", filter = BoneFilterMode.OneEuro },
            new Mode { name = "Kalman S2 (prior)", filter = BoneFilterMode.KalmanS2 },
            new Mode { name = "Kalman S2 (kalibrasi)", filter = BoneFilterMode.KalmanS2, calibrate = true },
            new Mode { name = "Kalman S2 adaptif", filter = BoneFilterMode.KalmanSpeed, calibrate = true },
            new Mode { name = "Kalman S2 + Euro", filter = BoneFilterMode.KalmanEuro, calibrate = true },
        };

        float t;

        // Reset the avatar for a mode: prior noise, or a 5 s still calibration with the same noise model.
        void Prepare(Mode m, int seed)
        {
            PoseAvatar3D.Filter = m.filter;
            AvgBoundarySettings.LegacyFrameWindow = m.legacy;
            if (m.avg != null) AvgBoundarySettings.Set(m.avg[0], m.avg[1], m.avg[2], m.avg[3], persist: false);
            for (int b = 0; b < PoseAvatar3D.BoneCount; b++) avatar.Noise(b).SetPrior();
            avatar.ResetTracking();
            rng = new System.Random(seed);
            t = .1f;
            if (!m.calibrate) return;
            avatar.BeginStillCalibration();
            for (int s = 0; s < 63; s++)
            {
                Fill(0f, 1f); t += .08f;
                for (int f = 0; f < FramesPerSample; f++) avatar.ApplyPose(pose, t, Dt);
                avatar.AddStillSample(pose, t);
            }
            avatar.EndStillCalibration();
        }

        static bool HasOutput(Mode m) => m.filter != BoneFilterMode.OneEuro2D;

        // Still pose with noise. Output: RMS angle to the true direction and mean angular speed over the 8 limb bones.
        // Drawn: the same over the 4 arm bones, against the direction drawn for the clean pose (legs are planted and
        // held the same way in every mode, which would hide the differences).
        void Still(Mode m, out float rmsOut, out float speedOut, out float rmsDrawn, out float speedDrawn)
        {
            double sqOut = 0, sqDrawn = 0, pathOut = 0, pathDrawn = 0; int nOut = 0, nDrawn = 0; float seconds = 0f;
            var truth = TrueLimbs(0f);
            for (int seed = 1; seed <= 5; seed++)
            {
                Prepare(m, seed);
                Fill(0f, 0f);
                for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
                var clean = new Vector3[4];
                for (int b = 0; b < 4; b++) clean[b] = avatar.DrawnLimbDirection(b);
                var prevOut = new Vector3[8]; var prevDrawn = new Vector3[4];
                for (int f = 0; f < 60 * 6; f++)
                {
                    if (f % FramesPerSample == 0) { Fill(0f, 1f); t += .08f; }
                    avatar.ApplyPose(pose, t, Dt);
                    if (f >= 60 * 3)
                    {
                        bool step = f > 60 * 3;
                        if (HasOutput(m))
                            for (int b = 0; b < 8; b++)
                            {
                                Vector3 o = avatar.BoneOutput(b);
                                float e = Vector3.Angle(o, truth[b]); sqOut += e * e; nOut++;
                                if (step) pathOut += Vector3.Angle(o, prevOut[b]);
                            }
                        for (int b = 0; b < 4; b++)
                        {
                            Vector3 d = avatar.DrawnLimbDirection(b);
                            float e = Vector3.Angle(d, clean[b]); sqDrawn += e * e; nDrawn++;
                            if (step) pathDrawn += Vector3.Angle(d, prevDrawn[b]);
                        }
                        if (step) seconds += Dt;
                    }
                    for (int b = 0; b < 8; b++) prevOut[b] = avatar.BoneOutput(b);
                    for (int b = 0; b < 4; b++) prevDrawn[b] = avatar.DrawnLimbDirection(b);
                }
            }
            rmsOut = nOut > 0 ? Mathf.Sqrt((float)(sqOut / nOut)) : -1f; rmsDrawn = Mathf.Sqrt((float)(sqDrawn / nDrawn));
            speedOut = nOut > 0 ? (float)(pathOut / 8 / seconds) : -1f; speedDrawn = (float)(pathDrawn / 4 / seconds);
        }

        // Clean forearm step of `step` degrees: time until 50% and 90% of the way, at the output and drawn.
        void Step(Mode m, float step, out float out50, out float out90, out float drawn50, out float drawn90)
        {
            Prepare(m, 1);
            Fill(0f, 0f);
            for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
            Fill(step, 0f);
            Vector3 goal = Fore(step);
            out50 = out90 = drawn50 = drawn90 = -1f;
            for (int f = 0; f < 60 * 4; f++)
            {
                if (f % FramesPerSample == 0) t += .08f;
                avatar.ApplyPose(pose, t, Dt);
                float time = (f + 1) * Dt;
                float eo = HasOutput(m) ? Vector3.Angle(avatar.BoneOutput(PoseAvatar3D.BoneLForearm), goal) : float.MaxValue, ed = Vector3.Angle(avatar.DrawnLimbDirection(PoseAvatar3D.BoneLForearm), goal);
                if (out50 < 0f && eo <= step * .5f) out50 = time;
                if (out90 < 0f && eo <= step * .1f) out90 = time;
                if (drawn50 < 0f && ed <= step * .5f) drawn50 = time;
                if (drawn90 < 0f && ed <= step * .1f) drawn90 = time;
            }
        }

        // Clean forearm turning steadily at `speed` deg/s: lag in seconds = angle behind / speed (last 0.5 s).
        void Ramp(Mode m, float speed, out float lagOut, out float lagDrawn)
        {
            Prepare(m, 1);
            Fill(0f, 0f);
            for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
            double behindOut = 0, behindDrawn = 0; int n = 0;
            float deg = 0f;
            for (int f = 0; f < 90; f++) // 1.5 s, 0 -> 135 deg at 90 deg/s
            {
                if (f % FramesPerSample == 0) { deg = f * Dt * speed; Fill(deg, 0f); t += .08f; }
                avatar.ApplyPose(pose, t, Dt);
                if (f >= 60)
                {
                    float now = (f + 1) * Dt * speed; // where the arm really is now
                    behindOut += Vector3.Angle(avatar.BoneOutput(PoseAvatar3D.BoneLForearm), Fore(now));
                    behindDrawn += Vector3.Angle(avatar.DrawnLimbDirection(PoseAvatar3D.BoneLForearm), Fore(now));
                    n++;
                }
            }
            lagOut = HasOutput(m) ? (float)(behindOut / n) / speed : -1f; lagDrawn = (float)(behindDrawn / n) / speed;
        }

        // Signed angle of the left forearm in the xy plane, in degrees (0 = out sideways, + = up).
        static float ForeAngle(Vector3 d) => Mathf.Atan2(swingDepth ? -d.z : d.y, -d.x) * Mathf.Rad2Deg;

        // Still arms with noise: RMS angle (deg) of boneOut to the true direction over the 4 arm bones, 5 seeds.
        float StillArms(Mode m)
        {
            double sq = 0; int n = 0;
            var truth = TrueLimbs(0f);
            for (int seed = 1; seed <= 5; seed++)
            {
                Prepare(m, seed);
                for (int f = 0; f < 60 * 8; f++)
                {
                    if (f % FramesPerSample == 0) { Fill(0f, 1f); t += .08f; }
                    avatar.ApplyPose(pose, t, Dt);
                    if (f < 60 * 2) continue;
                    for (int b = 0; b < 4; b++) { float e = Vector3.Angle(avatar.BoneOutput(b), truth[b]); sq += e * e; n++; }
                }
            }
            return Mathf.Sqrt((float)(sq / n));
        }

        // Noisy forearm swinging amp*sin(2 pi f t) (deg). Fits out = a sin + b cos + c over whole cycles after the first:
        // lag (s) = phase delay / (2 pi f), gain = fitted amplitude / amp. 5 seeds averaged.
        void Swing(Mode m, float amp, float freq, int cycles, bool depth, out float lag, out float gain)
        {
            swingDepth = depth;
            try { SwingInPlane(m, amp, freq, cycles, out lag, out gain); }
            finally { swingDepth = false; }
        }

        void SwingInPlane(Mode m, float amp, float freq, int cycles, out float lag, out float gain)
        {
            double sumLag = 0, sumGain = 0;
            float period = 1f / freq, w = 2f * Mathf.PI * freq;
            int settle = Mathf.RoundToInt(period * 60), frames = settle + Mathf.RoundToInt(cycles * period * 60);
            for (int seed = 1; seed <= 5; seed++)
            {
                Prepare(m, 200 + seed);
                for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) { Fill(0f, 1f); t += .08f; } avatar.ApplyPose(pose, t, Dt); }
                double ss = 0, sc = 0, s1 = 0, cc = 0, s1c = 0, s1s = 0, sy = 0, sys = 0, syc = 0; int n = 0;
                for (int f = 0; f < frames; f++)
                {
                    if (f % FramesPerSample == 0) { Fill(amp * Mathf.Sin(w * f * Dt), 1f); t += .08f; }
                    avatar.ApplyPose(pose, t, Dt);
                    if (f < settle) continue;
                    double time = (f + 1) * Dt, sn = System.Math.Sin(w * time), cs = System.Math.Cos(w * time);
                    double y = ForeAngle(avatar.BoneOutput(PoseAvatar3D.BoneLForearm));
                    ss += sn * sn; sc += sn * cs; cc += cs * cs; s1s += sn; s1c += cs; s1 += 1; sy += y; sys += y * sn; syc += y * cs; n++;
                }
                // Least squares for [a b c] on [sin cos 1].
                var A = new double[3, 4] { { ss, sc, s1s, sys }, { sc, cc, s1c, syc }, { s1s, s1c, s1, sy } };
                for (int i = 0; i < 3; i++)
                {
                    int piv = i; for (int r = i + 1; r < 3; r++) if (System.Math.Abs(A[r, i]) > System.Math.Abs(A[piv, i])) piv = r;
                    for (int k = 0; k < 4; k++) { var tmp = A[i, k]; A[i, k] = A[piv, k]; A[piv, k] = tmp; }
                    for (int r = 0; r < 3; r++) if (r != i) { double fct = A[r, i] / A[i, i]; for (int k = 0; k < 4; k++) A[r, k] -= fct * A[i, k]; }
                }
                double a = A[0, 3] / A[0, 0], b = A[1, 3] / A[1, 1];
                sumLag += System.Math.Atan2(-b, a) / w; sumGain += System.Math.Sqrt(a * a + b * b) / amp;
            }
            lag = (float)(sumLag / 5); gain = (float)(sumGain / 5);
        }

        // Clean forearm turning at 90 deg/s from 0 to 45 deg, then stopping: largest overshoot past 45 deg (deg).
        float StopOvershoot(Mode m)
        {
            Prepare(m, 1);
            Fill(0f, 0f);
            for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
            float worst = 0f;
            for (int f = 0; f < 30 + 120; f++)
            {
                if (f % FramesPerSample == 0) { Fill(Mathf.Min(45f, f * Dt * 90f), 0f); t += .08f; }
                avatar.ApplyPose(pose, t, Dt);
                worst = Mathf.Max(worst, ForeAngle(avatar.BoneOutput(PoseAvatar3D.BoneLForearm)) - 45f);
            }
            return worst;
        }

        struct Candidate { public string family, label; public Mode mode; public System.Action apply; }
        // lagA = swing A up-down (image plane), lagD = swing A forward (depth), lagB = swing B forward (depth), like the
        // proposal's A tegak / A datar / B datar at 0 deg. The budget applies to the largest of the three.
        struct Result { public Candidate c; public float jitter, lagA, lagD, lagB, gainA, gainD, over; public float Added => Mathf.Max(lagA, Mathf.Max(lagD, lagB)); }

        // Fair comparison: every filter is tuned on a parameter grid, and for each lag budget the setting with the
        // least still jitter whose added lag (vs raw, on swings A and B like the proposal's, the larger one) stays within
        // the budget wins. A steady ramp is not used: Kalman's constant-velocity model follows it with no lag at all.
        // Measured at boneOut (before the rig) on the 4 arm bones. Full grid and the winners go to the log and to
        // bone_filter_tuned.txt.
        [UnityTest, Timeout(1800000)] public IEnumerator BoneFilters_TunedAtEqualLag()
        {
            var previous = PoseAvatar3D.Filter;
            float euroMin = PoseAvatar3D.BoneEuroMinCutoff, euroBeta = PoseAvatar3D.BoneEuroBeta;
            float casMin = PoseAvatar3D.CascadeEuroMinCutoff, casBeta = PoseAvatar3D.CascadeEuroBeta;
            double kq = SphereKalman.DefaultProcessNoise, sq = PoseAvatar3D.SpeedQBase;
            float sMin = PoseAvatar3D.SphereEuroMinCutoff, sBeta = PoseAvatar3D.SphereEuroBeta, sK = PoseAvatar3D.SphereEuroK;
            System.Action restore = () =>
            {
                PoseAvatar3D.BoneEuroMinCutoff = euroMin; PoseAvatar3D.BoneEuroBeta = euroBeta;
                PoseAvatar3D.CascadeEuroMinCutoff = casMin; PoseAvatar3D.CascadeEuroBeta = casBeta;
                SphereKalman.DefaultProcessNoise = kq; PoseAvatar3D.SpeedQBase = sq;
                PoseAvatar3D.SphereEuroMinCutoff = sMin; PoseAvatar3D.SphereEuroBeta = sBeta; PoseAvatar3D.SphereEuroK = sK;
            };
            sigmaXY = .004f; sigmaZ = .010f; sigmaCommonZ = 0f;
            PoseAvatar3D.LagCapSeconds = 0f;
            canvasGo = new GameObject("TuneCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid);
            pose = new PoseResult();
            var rows = new List<string>();
            try
            {
                yield return null;
                var rect = ((RectTransform)canvasGo.transform).rect;
                if (rect.height > 1f) aspect = rect.width / rect.height;

                var raw = new Mode { filter = BoneFilterMode.Raw };
                float rawJitter = StillArms(raw);
                Swing(raw, 40f, .5f, 2, false, out float rawA, out float rawGainA);
                Swing(raw, 40f, .5f, 2, true, out float rawD, out _);
                Swing(raw, 20f, .1f, 1, true, out float rawB, out _);
                rows.Add("Noise: 4 mm mendatar/tegak, 10 mm kedalaman per titik, tidak berkorelasi (studi kelayakan proposal)");
                rows.Add($"Tanpa filter: jitter {rawJitter:0.00} deg; lag mentah A tegak {rawA * 1000f:0} ms, A datar {rawD * 1000f:0} ms, B datar {rawB * 1000f:0} ms; amplitudo A {rawGainA * 100f:0}%");
                rows.Add("(A = +-40 deg 0,5 Hz; B = +-20 deg 0,1 Hz; tegak = naik-turun di bidang gambar; datar = ke depan, searah kedalaman (noise terbesar);");
                rows.Add(" lag tambahan = lag filter - lag mentah, batas berlaku untuk yang terbesar dari ketiganya; amplitudo = ayunan A yang tampil; kebablasan = lewat target saat lengan berhenti)");

                var list = new List<Candidate>();
                var euroMode = new Mode { filter = BoneFilterMode.OneEuro };
                foreach (float fmin in new[] { .05f, .1f, .2f, .4f, .8f, 1.6f, 3.2f })
                    foreach (float beta in new[] { .25f, .5f, 1f, 2f, 4f, 8f, 16f })
                    {
                        float a = fmin, b = beta;
                        list.Add(new Candidate { family = "One Euro", label = $"fmin {a:0.##} beta {b:0.##}", mode = euroMode,
                            apply = () => { PoseAvatar3D.BoneEuroMinCutoff = a; PoseAvatar3D.BoneEuroBeta = b; } });
                    }
                foreach (var (fam, filt) in new[] { ("One Euro singgung", BoneFilterMode.OneEuroTangent), ("One Euro seragam", BoneFilterMode.OneEuroUniform), ("One Euro berarah", BoneFilterMode.OneEuroDirectional) })
                {
                    var sm = new Mode { filter = filt, calibrate = true };
                    foreach (float fmin in new[] { .05f, .1f, .2f, .4f, .8f, 1.6f, 3.2f })
                        foreach (float beta in new[] { .25f, .5f, 1f, 2f, 4f, 8f, 16f })
                        {
                            float a = fmin, b = beta;
                            list.Add(new Candidate { family = fam, label = $"fmin {a:0.##} beta {b:0.##}", mode = sm,
                                apply = () => { PoseAvatar3D.SphereEuroMinCutoff = a; PoseAvatar3D.SphereEuroBeta = b; } });
                        }
                }
                var kalMode = new Mode { filter = BoneFilterMode.KalmanS2, calibrate = true };
                foreach (double q in new[] { .001, .003, .01, .03, .1, .3, 1, 3, 10, 30, 100 })
                {
                    double a = q;
                    list.Add(new Candidate { family = "Kalman S2", label = $"q {a:0.###}", mode = kalMode, apply = () => SphereKalman.DefaultProcessNoise = a });
                }
                var speedMode = new Mode { filter = BoneFilterMode.KalmanSpeed, calibrate = true };
                foreach (double q in new[] { .0003, .001, .003, .01, .03, .1, .3, 1 })
                {
                    double a = q;
                    list.Add(new Candidate { family = "Kalman adaptif", label = $"qbase {a:0.####}", mode = speedMode, apply = () => PoseAvatar3D.SpeedQBase = a });
                }
                var casMode = new Mode { filter = BoneFilterMode.KalmanEuro, calibrate = true };
                foreach (double q in new[] { .1, .3, 1, 3, 10, 30 })
                    foreach (float fmin in new[] { .2f, .5f, 1.2f, 3f })
                        foreach (float beta in new[] { .5f, 2f, 8f })
                        {
                            double a = q; float b = fmin, c = beta;
                            list.Add(new Candidate { family = "Kalman + Euro", label = $"q {a:0.#} fmin {b:0.#} beta {c:0.#}", mode = casMode,
                                apply = () => { SphereKalman.DefaultProcessNoise = a; PoseAvatar3D.CascadeEuroMinCutoff = b; PoseAvatar3D.CascadeEuroBeta = c; } });
                        }

                var results = new List<Result>();
                rows.Add("");
                rows.Add("SEMUA SETELAN: keluarga | parameter | jitter diam (deg) | lag tambahan A tegak / A datar / B datar (ms) | amplitudo A tegak / datar | kebablasan (deg)");
                foreach (var c in list)
                {
                    restore(); c.apply();
                    var r = new Result { c = c, jitter = StillArms(c.mode) };
                    Swing(c.mode, 40f, .5f, 2, false, out float la, out float ga);
                    Swing(c.mode, 40f, .5f, 2, true, out float ld, out float gd);
                    Swing(c.mode, 20f, .1f, 1, true, out float lb, out _);
                    r.lagA = la - rawA; r.lagD = ld - rawD; r.lagB = lb - rawB; r.gainA = ga; r.gainD = gd; r.over = StopOvershoot(c.mode);
                    results.Add(r);
                    rows.Add($"{c.family,-17} | {c.label,-26} | {r.jitter,5:0.00} | {r.lagA * 1000f,5:0} / {r.lagD * 1000f,5:0} / {r.lagB * 1000f,5:0} | {r.gainA * 100f,4:0}% / {r.gainD * 100f,4:0}% | {r.over,5:0.0}");
                    yield return null;
                }

                var summary = new List<string> { "", "TERBAIK PER BATAS LAG (jitter terkecil dengan lag tambahan <= batas):" };
                foreach (float budget in new[] { .075f, .1f, .125f })
                {
                    summary.Add($"-- batas {budget * 1000f:0} ms --");
                    foreach (var fam in new[] { "One Euro", "One Euro singgung", "One Euro seragam", "One Euro berarah", "Kalman S2", "Kalman adaptif", "Kalman + Euro" })
                    {
                        Result? best = null;
                        foreach (var r in results)
                            if (r.c.family == fam && r.Added <= budget && (best == null || r.jitter < best.Value.jitter)) best = r;
                        summary.Add(best == null
                            ? $"{fam,-17} | tidak ada setelan yang lolos"
                            : $"{fam,-17} | {best.Value.c.label,-26} | jitter {best.Value.jitter:0.00} deg ({100f * (1f - best.Value.jitter / rawJitter):0}% di bawah mentah) | lag +{best.Value.lagA * 1000f:0} / +{best.Value.lagD * 1000f:0} / +{best.Value.lagB * 1000f:0} ms | amplitudo {best.Value.gainA * 100f:0}% / {best.Value.gainD * 100f:0}% | kebablasan {best.Value.over:0.0} deg");
                    }
                }
                rows.InsertRange(1, summary);
                Debug.Log("Bone filters tuned at equal lag (4 arm bones, boneOut, 12.5 Hz, 5 seeds):\n" + string.Join("\n", rows));
                File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_tuned.txt"), string.Join("\n", rows));
            }
            finally
            {
                restore();
                sigmaXY = sigmaZ = .01f; sigmaCommonZ = .015f;
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }

        [UnityTest] public IEnumerator BoneFilters_JitterAndLatencyTable()
        {
            var previous = PoseAvatar3D.Filter;
            AvgBoundarySettings.ResetDefaults(persist: false); // the default Avg + Batas numbers, not the saved ones
            canvasGo = new GameObject("CompareCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid);
            pose = new PoseResult();
            var rows = new List<string>();
            var rms = new Dictionary<string, float>();
            try
            {
                yield return null;
                var rect = ((RectTransform)canvasGo.transform).rect;
                if (rect.height > 1f) aspect = rect.width / rect.height;
                // Check of the screen mapping: the clean forearm drawn by the 2D path must match the true direction.
                PoseAvatar3D.Filter = BoneFilterMode.OneEuro2D; avatar.ResetTracking(); t = .1f; rng = new System.Random(1);
                Fill(0f, 0f);
                for (int f = 0; f < 120; f++) { if (f % FramesPerSample == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
                rows.Add($"aspect {aspect:0.000}; bias 2D lengan bawah bersih {Vector3.Angle(avatar.DrawnLimbDirection(PoseAvatar3D.BoneLForearm), Fore(0f)):0.0} deg");
                string header = "Mode                  | DIAM: RMS keluaran / tergambar (deg) | getar keluaran / tergambar (deg/s) | LOMPAT 20deg t50/t90 keluaran -> tergambar (s) | LOMPAT 70deg t90 keluaran -> tergambar (s) | PUTAR 90deg/s lag keluaran / tergambar (s)";
                rows.Add("(keluaran = boneOut, 8 tulang tungkai; tergambar = titik kerangka lengan; -1 = tidak ada keluaran / tidak sampai)");
                var all = new List<Mode>(Modes); all.AddRange(AvgVersions);
                foreach (float cap in new[] { 0f, .125f, .075f })
                {
                    PoseAvatar3D.LagCapSeconds = cap;
                    rows.Add("");
                    rows.Add(cap <= 0f ? "== TANPA BATAS LAG ==" : $"== LAG DIBATASI {cap * 1000f:0} ms (di belakang sampel pose terbaru, + 1 sigma noise) ==");
                    rows.Add(header);
                    foreach (var m in all)
                    {
                        // Raw has no lag to cap; One Euro 2D has no 3D bones, so the cap does not apply to it.
                        if (cap > 0f && (m.filter == BoneFilterMode.Raw || m.filter == BoneFilterMode.OneEuro2D)) continue;
                        Still(m, out float ro, out float so, out float rd, out float sd);
                        Step(m, 20f, out float a50, out float a90, out float b50, out float b90);
                        Step(m, 70f, out _, out float c90, out _, out float d90);
                        Ramp(m, 90f, out float lo, out float ld);
                        if (cap <= 0f) rms[m.name] = rd;
                        rows.Add($"{m.name,-21} | {ro,5:0.00} / {rd,5:0.00} | {so,6:0.0} / {sd,6:0.0} | {a50:0.000}/{a90:0.000} -> {b50:0.000}/{b90:0.000} | {c90:0.000} -> {d90:0.000} | {lo:0.000} / {ld:0.000}");
                        yield return null;
                    }
                }
                PoseAvatar3D.LagCapSeconds = 0f;
                Debug.Log("Bone filter comparison (8 limb bones, 5 seeds, 12.5 Hz poses drawn at 60 FPS):\n" + string.Join("\n", rows));
                File.WriteAllText(Path.Combine(Application.temporaryCachePath, "bone_filter_comparison.txt"), string.Join("\n", rows));
                foreach (var m in all)
                    if (m.filter != BoneFilterMode.Raw)
                        Assert.That(rms[m.name], Is.LessThan(rms["Tanpa filter"]), $"{m.name} is quieter than raw (drawn arms)\n" + string.Join("\n", rows));
            }
            finally
            {
                PoseAvatar3D.LagCapSeconds = 0f;
                AvgBoundarySettings.Reload();
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }
    }
}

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

        // Left forearm pointing out sideways, rotated up by `deg`.
        static Vector3 Fore(float deg) => new Vector3(-Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad), 0f);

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
        // and 0.3% screen noise. noise = 0 gives the clean pose.
        void Set(PoseJoint j, Vector3 world, float noise)
        {
            if (noise > 0f) world += new Vector3(N(.01f * noise), N(.01f * noise), N(.01f * noise) + commonZ);
            // Same scale on both screen axes (corrected for the canvas aspect), so 2D directions match the 3D ones.
            pose.joints[(int)j] = new Vector2(.5f + world.x * .4f / aspect + (noise > 0f ? N(.003f * noise) : 0f), .45f + world.y * .4f + (noise > 0f ? N(.003f * noise) : 0f));
            pose.jointSeen[(int)j] = true;
            pose.world[(int)j] = world;
        }

        void Fill(float foreDeg, float noise)
        {
            pose.Clear(); pose.found = true; pose.hasWorld = true;
            commonZ = noise > 0f ? N(.015f * noise) : 0f;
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

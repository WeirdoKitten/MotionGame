using System.Collections;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace FamilyAdventure.PlayTests
{
    // Unit tests for the uncertainty-aware bone filter (K1 calibration, K2 propagation, K3 Kalman on S^2).
    public sealed class BoneFilterTests
    {
        // Depth noise 2.5x the image-plane noise, like the prior and like monocular pose in the literature.
        static readonly double[] TrueSigma = { .008, .008, .02 };

        sealed class Gauss
        {
            readonly System.Random rng;
            public Gauss(int seed) { rng = new System.Random(seed); }
            public double Next()
            {
                double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
                return System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2);
            }
            public Vector3 Noise(double[] sigma) => new Vector3((float)(sigma[0] * Next()), (float)(sigma[1] * Next()), (float)(sigma[2] * Next()));
        }

        static BoneNoise NoiseOf(double[] pointSigma)
        {
            var n = new BoneNoise();
            System.Array.Clear(n.SigmaDelta, 0, 9);
            for (int i = 0; i < 3; i++) n.SigmaDelta[i, i] = 2 * pointSigma[i] * pointSigma[i];
            return n;
        }

        static float AngleRad(Vector3 a, Vector3 b) => Mathf.Acos(Mathf.Clamp(Vector3.Dot(a.normalized, b.normalized), -1f, 1f));

        [Test] public void Eigen3_FindsEigenvaluesOfRotatedMatrix()
        {
            // R diag(1,4,9) R^T for a rotation R; eigenvalues must come back as 1, 4, 9.
            var r = Matrix4x4.Rotate(Quaternion.Euler(30, 50, 70));
            double[] e = { 1, 4, 9 };
            var m = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) m[i, j] += r[i, k] * e[k] * r[j, k];
            BoneNoise.Eigen3(m, out double a, out double b, out double c);
            var got = new[] { a, b, c }; System.Array.Sort(got);
            Assert.That(got[0], Is.EqualTo(1).Within(1e-4)); Assert.That(got[1], Is.EqualTo(4).Within(1e-4)); Assert.That(got[2], Is.EqualTo(9).Within(1e-4));
        }

        [Test] public void K2_TangentCovarianceMatchesMonteCarlo()
        {
            var g = new Gauss(1);
            Vector3 d0 = new Vector3(.3f, -.9f, .3f).normalized;
            const float L = .26f;
            var noise = NoiseOf(TrueSigma);
            var kf = new SphereKalman(); kf.Reset(d0);
            noise.Tangent(kf.E1, kf.E2, L, out double r11, out double r12, out double r22);

            const int N = 20000;
            double s11 = 0, s12 = 0, s22 = 0;
            for (int i = 0; i < N; i++)
            {
                Vector3 delta = d0 * L + g.Noise(TrueSigma) - g.Noise(TrueSigma); // child noise - parent noise
                Vector3 d = delta.normalized;
                // Log map at d0, in the same basis.
                float c = Mathf.Clamp(Vector3.Dot(d0, d), -1f, 1f);
                Vector3 t = d - c * d0;
                Vector3 nu = t.magnitude > 1e-7f ? t.normalized * Mathf.Acos(c) : Vector3.zero;
                double a = Vector3.Dot(nu, kf.E1), b = Vector3.Dot(nu, kf.E2);
                s11 += a * a; s12 += a * b; s22 += b * b;
            }
            s11 /= N; s12 /= N; s22 /= N;
            Assert.That(s11, Is.EqualTo(r11).Within(r11 * .1), "tangent variance e1");
            Assert.That(s22, Is.EqualTo(r22).Within(r22 * .1), "tangent variance e2");
            Assert.That(s12, Is.EqualTo(r12).Within(System.Math.Sqrt(r11 * r22) * .05), "tangent covariance");
        }

        [Test] public void K1_StillCalibrationRecoversDirectionalNoiseDespiteSway()
        {
            var g = new Gauss(2);
            var cal = new StillCalibrator(1);
            cal.Begin();
            Vector3 bone = new Vector3(.05f, -.25f, .02f);
            // 5 s at 12.5 Hz, with slow 2 cm body sway that must not count as jitter.
            for (int i = 0; i < 63; i++)
            {
                float t = i * .08f;
                Vector3 sway = new Vector3(.02f * Mathf.Sin(t * 1.3f), 0f, .02f * Mathf.Sin(t * .9f));
                cal.Add(0, bone + sway + g.Noise(TrueSigma) + g.Noise(TrueSigma));
            }
            var noise = new[] { new BoneNoise() };
            Assert.That(cal.Finish(noise, 25), Is.EqualTo(1));
            Assert.That(noise[0].Calibrated, Is.True);
            double sx = System.Math.Sqrt(noise[0].SigmaDelta[0, 0]), sz = System.Math.Sqrt(noise[0].SigmaDelta[2, 2]);
            double expectX = System.Math.Sqrt(2) * TrueSigma[0], expectZ = System.Math.Sqrt(2) * TrueSigma[2];
            Assert.That(sx, Is.EqualTo(expectX).Within(expectX * .3), "x noise");
            Assert.That(sz, Is.EqualTo(expectZ).Within(expectZ * .3), "z noise");
            Assert.That(noise[0].EigenRatio(), Is.GreaterThan(3), "noise is directional");
            Assert.That(noise[0].Length, Is.EqualTo(bone.magnitude).Within(.02f));
        }

        [Test] public void K1_TooFewSamplesKeepsPrior()
        {
            var cal = new StillCalibrator(1); cal.Begin();
            for (int i = 0; i < 5; i++) cal.Add(0, new Vector3(0, -.25f, 0));
            var noise = new[] { new BoneNoise() };
            Assert.That(cal.Finish(noise, 25), Is.EqualTo(0));
            Assert.That(noise[0].Calibrated, Is.False);
            Assert.That(noise[0].SigmaDelta[2, 2], Is.EqualTo(2 * BoneNoise.PriorSigmaZ * BoneNoise.PriorSigmaZ).Within(1e-12));
        }

        // Runs a filter over noisy measurements of a (possibly moving) direction; returns mean frame-to-frame
        // angle change (jitter) and mean error, both in degrees.
        static void Run(System.Func<int, Vector3> truth, BoneNoise modelNoise, int seed, out double rawJitter, out double jitter, out double rawErr, out double err, int steps = 400)
        {
            var g = new Gauss(seed);
            const float L = .26f, dt = .08f;
            var kf = new SphereKalman();
            Vector3 prevZ = Vector3.zero, prevD = Vector3.zero;
            rawJitter = jitter = rawErr = err = 0; int n = 0;
            for (int i = 0; i < steps; i++)
            {
                Vector3 d0 = truth(i);
                Vector3 z = (d0 * L + g.Noise(TrueSigma) + g.Noise(TrueSigma)).normalized;
                if (!kf.Initialized) kf.Reset(z);
                else kf.Predict(dt);
                modelNoise.Tangent(kf.E1, kf.E2, L, out double r11, out double r12, out double r22);
                kf.Update(z, r11, r12, r22);
                if (i >= 50)
                {
                    rawJitter += AngleRad(z, prevZ) * Mathf.Rad2Deg; jitter += AngleRad(kf.D, prevD) * Mathf.Rad2Deg;
                    rawErr += AngleRad(z, d0) * Mathf.Rad2Deg; err += AngleRad(kf.D, d0) * Mathf.Rad2Deg; n++;
                }
                prevZ = z; prevD = kf.D;
            }
            rawJitter /= n; jitter /= n; rawErr /= n; err /= n;
        }

        [Test] public void K3_StillBoneJitterDropsWellBelowRaw()
        {
            Vector3 d0 = new Vector3(.2f, -.95f, .15f).normalized;
            Run(_ => d0, NoiseOf(TrueSigma), 3, out double rawJ, out double j, out double rawE, out double e);
            Assert.That(j, Is.LessThan(rawJ * .4), $"jitter raw {rawJ:0.00} deg, filtered {j:0.00} deg");
            Assert.That(e, Is.LessThan(rawE), $"error raw {rawE:0.00} deg, filtered {e:0.00} deg");
        }

        [Test] public void K3_FollowsAMovingArmWithSmallError()
        {
            // Arm swinging +-60 deg at ~0.5 Hz in the image plane, tilting slightly in depth.
            Vector3 Truth(int i)
            {
                float t = i * .08f, a = Mathf.Sin(t * Mathf.PI) * 60f * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(a), -Mathf.Cos(a), .2f).normalized;
            }
            Run(Truth, NoiseOf(TrueSigma), 4, out double rawJ, out double j, out double rawE, out double e);
            Assert.That(e, Is.LessThan(8), $"mean error while moving {e:0.0} deg (raw {rawE:0.0})");
        }

        [Test] public void K3_DirectionalNoiseModelBeatsScalarNoiseOnSameData()
        {
            // Same measurements, two noise models: the true directional one vs one scalar of the same total variance.
            Vector3 Truth(int i)
            {
                float t = i * .08f, a = Mathf.Sin(t * 2f) * 45f * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(a), -Mathf.Cos(a), .1f).normalized;
            }
            double mean = (TrueSigma[0] * TrueSigma[0] + TrueSigma[1] * TrueSigma[1] + TrueSigma[2] * TrueSigma[2]) / 3;
            double s = System.Math.Sqrt(mean);
            double dirErr = 0, scalarErr = 0;
            for (int seed = 10; seed < 20; seed++)
            {
                Run(Truth, NoiseOf(TrueSigma), seed, out _, out _, out _, out double e1, 600);
                Run(Truth, NoiseOf(new[] { s, s, s }), seed, out _, out _, out _, out double e2, 600);
                dirErr += e1; scalarErr += e2;
            }
            Assert.That(dirErr, Is.LessThan(scalarErr), $"directional {dirErr / 10:0.00} deg vs scalar {scalarErr / 10:0.00} deg");
        }

        [Test] public void K3_SoftGateIgnoresASingleOutlierButFollowsARealJump()
        {
            var kf = new SphereKalman();
            Vector3 d0 = Vector3.down;
            var noise = NoiseOf(TrueSigma);
            kf.Reset(d0);
            for (int i = 0; i < 30; i++) { kf.Predict(.08f); noise.Tangent(kf.E1, kf.E2, .26f, out var a, out var b, out var c); kf.Update(d0, a, b, c); }

            Vector3 jumped = Quaternion.Euler(0, 0, 70) * d0;
            kf.Predict(.08f); noise.Tangent(kf.E1, kf.E2, .26f, out var r11, out var r12, out var r22);
            Assert.That(kf.Update(jumped, r11, r12, r22), Is.False, "one wild sample is down-weighted");
            Assert.That(AngleRad(kf.D, d0) * Mathf.Rad2Deg, Is.LessThan(4f));

            for (int i = 0; i < 4; i++)
            {
                kf.Predict(.08f); noise.Tangent(kf.E1, kf.E2, .26f, out r11, out r12, out r22);
                kf.Update(jumped, r11, r12, r22);
            }
            Assert.That(AngleRad(kf.D, jumped) * Mathf.Rad2Deg, Is.LessThan(5f), "a jump that persists is followed");
        }

        [UnityTest] public IEnumerator Avatar3D_StandsOnTheFloor()
        {
            var previous = PoseAvatar3D.Filter;
            PoseAvatar3D.Filter = BoneFilterMode.OneEuro;
            var canvasGo = new GameObject("FloorCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            try
            {
                var pose = new PoseResult();
                void Set(PoseJoint j, Vector3 world) { pose.joints[(int)j] = new Vector2(.5f + world.x * .3f, .45f + world.y * .4f); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world; }
                void Fill(float lift, Vector3 leftKnee, Vector3 leftAnkle, bool legs, float jitter = 0f)
                {
                    var up = new Vector3(0, lift, 0);
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f) + up); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0) + up); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0) + up);
                    Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0) + up); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0) + up);
                    Set(PoseJoint.LeftElbow, new Vector3(-.2f, .2f, 0) + up); Set(PoseJoint.LeftWrist, new Vector3(-.22f, -.03f, 0) + up);
                    Set(PoseJoint.RightElbow, new Vector3(.2f, .2f, 0) + up); Set(PoseJoint.RightWrist, new Vector3(.22f, -.03f, 0) + up);
                    Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0) + up); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0) + up);
                    if (legs)
                    {
                        Set(PoseJoint.LeftKnee, leftKnee + up); Set(PoseJoint.RightKnee, new Vector3(.1f, -.42f, 0) + up);
                        var shake = new Vector3(jitter, jitter, 0);
                        Set(PoseJoint.LeftAnkle, leftAnkle + up + shake); Set(PoseJoint.RightAnkle, new Vector3(.1f, -.82f, 0) + up - shake);
                    }
                    pose.hips = new Vector2(.5f, .45f + lift * .4f);
                }
                float t = .1f;
                IEnumerator Run(float seconds) { for (float e = 0; e < seconds; e += .08f) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; } }

                Fill(0, new Vector3(-.1f, -.42f, 0), new Vector3(-.1f, -.82f, 0), true);
                yield return Run(1f);
                Assert.That(avatar.HasFloor, Is.True);
                Assert.That(Mathf.Abs(avatar.SoleGap), Is.LessThan(.02f), "standing: soles on the floor");
                Assert.That(avatar.FootPlanted(-1) && avatar.FootPlanted(1), Is.True, "resting feet are planted");

                // Ankle landmarks shaking by about 1 cm: planted feet stay put.
                Vector3 restL = avatar.AnklePoint(-1), restR = avatar.AnklePoint(1);
                float legLen = (avatar.AnklePoint(1) - avatar.HipPoint(1)).magnitude;
                float drift = 0f;
                for (int k = 0; k < 16; k++)
                {
                    Fill(0, new Vector3(-.1f, -.42f, 0), new Vector3(-.1f, -.82f, 0), true, k % 2 == 0 ? .012f : -.012f);
                    t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null;
                    drift = Mathf.Max(drift, (avatar.AnklePoint(-1) - restL).magnitude, (avatar.AnklePoint(1) - restR).magnitude);
                }
                Assert.That(drift / legLen, Is.LessThan(.02f), "no shaking feet on the floor");
                for (int side = -1; side <= 1; side += 2)
                    Assert.That(Vector3.Angle(avatar.KneePoint(side) - avatar.HipPoint(side), avatar.AnklePoint(side) - avatar.KneePoint(side)),
                        Is.LessThan(5f), "a standing planted leg is straight, not wobbly");

                // Elbow landmarks shaking a little: the drawn elbows (relative to the shoulder) hold still.
                Vector3 elbowL = avatar.ElbowPoint(-1), elbowR = avatar.ElbowPoint(1);
                float elbowDrift = 0f;
                for (int k = 0; k < 16; k++)
                {
                    Fill(0, new Vector3(-.1f, -.42f, 0), new Vector3(-.1f, -.82f, 0), true);
                    var shake = new Vector2(k % 2 == 0 ? .006f : -.006f, k % 3 == 0 ? .006f : -.006f);
                    pose.joints[(int)PoseJoint.LeftElbow] += shake; pose.joints[(int)PoseJoint.RightElbow] -= shake;
                    t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null;
                    elbowDrift = Mathf.Max(elbowDrift, (avatar.ElbowPoint(-1) - elbowL).magnitude, (avatar.ElbowPoint(1) - elbowR).magnitude);
                }
                Assert.That(elbowDrift / legLen, Is.LessThan(.01f), "no shaking elbows");

                // A real small step (the right ankle moves and stays there): the foot glides to the new spot.
                Fill(0, new Vector3(-.1f, -.42f, 0), new Vector3(-.1f, -.82f, 0), true);
                Set(PoseJoint.RightKnee, new Vector3(.15f, -.42f, 0)); Set(PoseJoint.RightAnkle, new Vector3(.2f, -.82f, 0));
                yield return Run(1.2f);
                Assert.That(avatar.AnklePoint(1).x - restR.x, Is.GreaterThan(.05f * legLen), "a planted foot still follows a real step");
                Assert.That(Mathf.Abs(avatar.SoleGap), Is.LessThan(.02f), "and stays on the floor");

                // One foot up (knee raised out to the side so the 2D One Euro path sees it): the other one still stands.
                Fill(0, new Vector3(-.35f, -.1f, -.1f), new Vector3(-.35f, -.4f, 0f), true);
                yield return Run(1f);
                Assert.That(Mathf.Abs(avatar.SoleGap), Is.LessThan(.02f), "the supporting foot stays planted");
                Assert.That(avatar.AnklePoint(-1).y, Is.GreaterThan(avatar.AnklePoint(1).y + .05f), "the lifted foot is up");

                // Legs lost while the tracked body drifts up: legs stand straight down and are pulled back to the floor.
                Fill(.08f, Vector3.zero, Vector3.zero, false);
                yield return Run(1.6f);
                Assert.That(Mathf.Abs(avatar.SoleGap), Is.LessThan(.03f), "no hovering when the legs are not seen");
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 leg = avatar.AnklePoint(side) - avatar.HipPoint(side);
                    Assert.That(Vector3.Angle(leg, Vector3.down), Is.LessThan(6f), "unseen leg hangs straight, not bent");
                }

                // Close to the camera: hips at the frame edge are guesses, so the body hangs from the shoulders.
                Fill(-1.06f, Vector3.zero, Vector3.zero, false);
                yield return Run(1f);
                Assert.That(avatar.HipTrust, Is.LessThan(.05f), "hips at the frame edge are not trusted");
                Vector3 hipMid = (avatar.HipPoint(-1) + avatar.HipPoint(1)) * .5f;
                Assert.That(float.IsNaN(hipMid.x), Is.False);
            }
            finally { PoseAvatar3D.Filter = previous; Object.Destroy(canvasGo); }
            yield return null;
        }

        [UnityTest] public IEnumerator Avatar3D_RawModeFollowsEachSampleUnsmoothed()
        {
            var previous = PoseAvatar3D.Filter;
            PoseAvatar3D.Filter = BoneFilterMode.Raw;
            var canvasGo = new GameObject("RawCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            try
            {
                var pose = new PoseResult();
                void Set(PoseJoint j, Vector3 world) { pose.joints[(int)j] = new Vector2(.5f + world.x * .3f, .45f + world.y * .4f); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world; }
                void Fill(Vector3 leftWrist)
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f)); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0)); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0));
                    Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0));
                    Set(PoseJoint.LeftElbow, new Vector3(-.43f, .45f, 0)); Set(PoseJoint.LeftWrist, leftWrist);
                    Set(PoseJoint.RightElbow, new Vector3(.2f, .2f, 0)); Set(PoseJoint.RightWrist, new Vector3(.22f, -.03f, 0));
                    Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0));
                    Set(PoseJoint.LeftKnee, new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, new Vector3(.1f, -.42f, 0));
                    Set(PoseJoint.LeftAnkle, new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, new Vector3(.1f, -.82f, 0));
                    pose.hips = new Vector2(.5f, .45f);
                }
                float t = .1f;
                Fill(new Vector3(-.67f, .45f, 0));
                for (int i = 0; i < 5; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }
                // One sample with the forearm pointing up: the raw bone jumps there at once (a filter would lag).
                Fill(new Vector3(-.43f, .69f, 0));
                t += .08f; avatar.ApplyPose(pose, t, 1 / 60f);
                Assert.That(avatar.BoneLive(PoseAvatar3D.BoneLForearm), Is.True);
                Assert.That(AngleRad(avatar.BoneDirection(PoseAvatar3D.BoneLForearm), Vector3.up) * Mathf.Rad2Deg, Is.LessThan(1f));
            }
            finally { PoseAvatar3D.Filter = previous; Object.Destroy(canvasGo); }
            yield return null;
        }

        [UnityTest] public IEnumerator Avatar3D_UsesKalmanBoneDirectionsFromWorldLandmarks()
        {
            var previous = PoseAvatar3D.Filter;
            PoseAvatar3D.Filter = BoneFilterMode.KalmanS2;
            var canvasGo = new GameObject("BoneFilterCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            try
            {
                var pose = new PoseResult();
                void Set(PoseJoint j, float x, float y, Vector3 world)
                {
                    pose.joints[(int)j] = new Vector2(x, y); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world;
                }
                void Fill()
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    Set(PoseJoint.Nose, .5f, .78f, new Vector3(0, .62f, -.08f));
                    Set(PoseJoint.LeftEar, .46f, .79f, new Vector3(-.07f, .64f, 0)); Set(PoseJoint.RightEar, .54f, .79f, new Vector3(.07f, .64f, 0));
                    Set(PoseJoint.LeftShoulder, .43f, .65f, new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, .57f, .65f, new Vector3(.17f, .45f, 0));
                    // Screen says the arms hang down, but the world landmarks say the left arm points straight out sideways.
                    Set(PoseJoint.LeftElbow, .39f, .52f, new Vector3(-.43f, .45f, 0)); Set(PoseJoint.LeftWrist, .37f, .40f, new Vector3(-.67f, .45f, 0));
                    Set(PoseJoint.RightElbow, .61f, .52f, new Vector3(.2f, .2f, 0)); Set(PoseJoint.RightWrist, .63f, .40f, new Vector3(.22f, -.03f, 0));
                    Set(PoseJoint.LeftHip, .45f, .45f, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, .55f, .45f, new Vector3(.1f, 0, 0));
                    Set(PoseJoint.LeftKnee, .45f, .28f, new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, .55f, .28f, new Vector3(.1f, -.42f, 0));
                    Set(PoseJoint.LeftAnkle, .45f, .12f, new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, .55f, .12f, new Vector3(.1f, -.82f, 0));
                    pose.hips = new Vector2(.5f, .45f);
                }
                Fill();
                float t = .1f;
                for (int i = 0; i < 40; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }

                Assert.That(avatar.BoneLive(PoseAvatar3D.BoneLUpperArm), Is.True);
                Assert.That(AngleRad(avatar.BoneDirection(PoseAvatar3D.BoneLUpperArm), Vector3.left) * Mathf.Rad2Deg, Is.LessThan(5f));
                float headToTorso = Mathf.Abs(avatar.HeadPosition.y - avatar.TorsoPosition.y);
                Assert.That(avatar.LeftHandPosition.x, Is.LessThan(avatar.HeadPosition.x - headToTorso * .8f), "left hand drawn out to the side");
                Assert.That(Mathf.Abs(avatar.LeftHandPosition.y - avatar.TorsoPosition.y), Is.LessThan(headToTorso * 1.5f));

                // Still calibration measures noise from the world landmarks.
                avatar.BeginStillCalibration();
                var g = new Gauss(5);
                for (int i = 0; i < 40; i++)
                {
                    Fill();
                    for (int j = 0; j < PoseResult.JointCount; j++) pose.world[j] += g.Noise(TrueSigma);
                    t += .08f; avatar.AddStillSample(pose, t);
                }
                avatar.EndStillCalibration();
                Assert.That(avatar.Noise(PoseAvatar3D.BoneLUpperArm).Calibrated, Is.True);
                Assert.That(avatar.Noise(PoseAvatar3D.BoneLUpperArm).EigenRatio(), Is.GreaterThan(2));

                // One Euro mode uses the same 3D bone directions (only the filter differs); no world landmarks
                // (MoveNet) falls back to the screen path.
                PoseAvatar3D.Filter = BoneFilterMode.OneEuro;
                for (int k = 0; k < 10; k++) { Fill(); t += .08f; avatar.ApplyPose(pose, t, .08f); }
                Assert.That(avatar.BoneLive(PoseAvatar3D.BoneLUpperArm), Is.True);
                Assert.That(AngleRad(avatar.BoneOutput(PoseAvatar3D.BoneLUpperArm), Vector3.left) * Mathf.Rad2Deg, Is.LessThan(8f));
                Fill(); pose.hasWorld = false; t += .08f; avatar.ApplyPose(pose, t, .08f);
                Assert.That(avatar.BoneLive(PoseAvatar3D.BoneLUpperArm), Is.False);
            }
            finally
            {
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }

        [UnityTest] public IEnumerator Avatar3D_TorsoAndHeadUseFilteredVirtualBones()
        {
            var previous = PoseAvatar3D.Filter;
            PoseAvatar3D.Filter = BoneFilterMode.KalmanS2;
            var canvasGo = new GameObject("TorsoFilterCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            try
            {
                var pose = new PoseResult();
                // yawDeg turns the shoulders and ears around the vertical axis; earBack puts the ears behind the
                // shoulders, like a real person standing straight (a rest offset calibration must remove).
                void Fill(float yawDeg, float earBack)
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    var turn = Quaternion.AngleAxis(yawDeg, Vector3.up);
                    void Set(PoseJoint j, float x, float y, Vector3 world)
                    {
                        pose.joints[(int)j] = new Vector2(x, y); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world;
                    }
                    Set(PoseJoint.Nose, .5f, .78f, turn * new Vector3(0, .62f, -.08f));
                    Set(PoseJoint.LeftEar, .46f, .79f, turn * new Vector3(-.07f, .64f, earBack)); Set(PoseJoint.RightEar, .54f, .79f, turn * new Vector3(.07f, .64f, earBack));
                    Set(PoseJoint.LeftShoulder, .43f, .65f, turn * new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, .57f, .65f, turn * new Vector3(.17f, .45f, 0));
                    Set(PoseJoint.LeftElbow, .39f, .52f, new Vector3(-.2f, .2f, 0)); Set(PoseJoint.LeftWrist, .37f, .40f, new Vector3(-.22f, -.03f, 0));
                    Set(PoseJoint.RightElbow, .61f, .52f, new Vector3(.2f, .2f, 0)); Set(PoseJoint.RightWrist, .63f, .40f, new Vector3(.22f, -.03f, 0));
                    Set(PoseJoint.LeftHip, .45f, .45f, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, .55f, .45f, new Vector3(.1f, 0, 0));
                    Set(PoseJoint.LeftKnee, .45f, .28f, new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, .55f, .28f, new Vector3(.1f, -.42f, 0));
                    Set(PoseJoint.LeftAnkle, .45f, .12f, new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, .55f, .12f, new Vector3(.1f, -.82f, 0));
                    pose.hips = new Vector2(.5f, .45f);
                }

                // Still phase with ears 6 cm behind the shoulders: after calibration head and torso stand straight.
                float t = .1f;
                Fill(0f, .06f);
                avatar.BeginStillCalibration();
                for (int i = 0; i < 40; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); avatar.AddStillSample(pose, t); yield return null; }
                avatar.EndStillCalibration();
                for (int i = 0; i < 10; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }
                Assert.That(avatar.BoneLive(PoseAvatar3D.BoneTorsoUp) && avatar.BoneLive(PoseAvatar3D.BoneNeck), Is.True);
                Assert.That(Quaternion.Angle(avatar.TorsoRotation, Quaternion.identity), Is.LessThan(3f), "torso upright, facing camera");
                Assert.That(Quaternion.Angle(avatar.HeadRotation, avatar.TorsoRotation), Is.LessThan(3f), "rest offset of the head removed");

                // Turn the body 30 deg: the drawn torso's right axis follows the shoulder line, the head turns with it.
                Fill(30f, .06f);
                for (int i = 0; i < 40; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }
                Vector3 shoulderLine = (pose.world[(int)PoseJoint.RightShoulder] - pose.world[(int)PoseJoint.LeftShoulder]).normalized;
                Assert.That(Vector3.Angle(avatar.TorsoRotation * Vector3.right, shoulderLine), Is.LessThan(5f), "torso turns with the shoulders");
                Assert.That(Quaternion.Angle(avatar.HeadRotation, avatar.TorsoRotation), Is.LessThan(5f), "head turns with the body");

                // Turn only the head 25 deg further.
                var turnHead = Quaternion.AngleAxis(55f, Vector3.up);
                pose.world[(int)PoseJoint.LeftEar] = turnHead * new Vector3(-.07f, .64f, .06f);
                pose.world[(int)PoseJoint.RightEar] = turnHead * new Vector3(.07f, .64f, .06f);
                for (int i = 0; i < 40; i++) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }
                float headTurn = Quaternion.Angle(avatar.HeadRotation, avatar.TorsoRotation);
                Assert.That(headTurn, Is.InRange(18f, 32f), $"head turned {headTurn:0.0} deg relative to the torso");
            }
            finally
            {
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }

        [Test] public void WindowBoundary_HoldsStillOnJitterAndGlidesAfterBoundaryHold()
        {
            var f = new WindowBoundaryFilter(windowSize: 100, deadzone: .005f, boundary: .02f, holdTime: .15f, glideTime: .08f);
            Vector3 rest = new Vector3(.5f, .5f, 0f);
            Assert.That(f.FilterPoint(rest, 1 / 60f), Is.EqualTo(rest));

            // Small jitter (a few mm): rolling average stays inside deadzone/boundary, held position never moves.
            for (int i = 0; i < 120; i++)
            {
                float j = i % 2 == 0 ? .004f : -.004f;
                Vector3 got = f.FilterPoint(rest + new Vector3(j, -j, 0f), 1 / 60f);
                Assert.That(Vector3.Distance(got, rest), Is.LessThan(1e-6f), "held position stays locked under jitter");
            }
            Assert.That(f.Count, Is.EqualTo(100));
            Assert.That(f.IsMoving, Is.False);

            // Real move outside the boundary: stays locked during hold time, then glides smoothly (never snaps in 1 tick).
            Vector3 target = rest + new Vector3(.12f, 0f, 0f);
            Vector3 afterOneTick = f.FilterPoint(target, 1 / 60f);
            Assert.That(Vector3.Distance(afterOneTick, rest), Is.LessThan(.05f), "does not jump instantly on one tick");

            bool startedMoving = false;
            for (int i = 0; i < 200; i++)
            {
                f.FilterPoint(target, 1 / 60f);
                if (f.IsMoving) startedMoving = true;
            }
            Assert.That(startedMoving, Is.True, "begins gliding once average leaves boundary");
            Assert.That(Vector3.Distance(f.Held, target), Is.LessThan(.01f), "arrives at target smoothly");
        }

        [Test] public void WindowBoundary_DirectionHoldsOnNoiseAndFollowsTurn()
        {
            var f = new WindowBoundaryFilter(windowSize: 100, deadzone: .02f, boundary: .07f, holdTime: .15f, glideTime: .08f);
            Vector3 down = Vector3.down;
            Assert.That(AngleRad(f.FilterDirection(down, 1 / 60f), down), Is.LessThan(1e-5f));

            // Small angular noise (~1 deg): direction stays locked completely.
            for (int i = 0; i < 120; i++)
            {
                Vector3 noisy = Quaternion.Euler(i % 2 == 0 ? 1.5f : -1.5f, 0f, i % 3 == 0 ? 1f : -1f) * down;
                Vector3 got = f.FilterDirection(noisy, 1 / 60f);
                Assert.That(AngleRad(got, down), Is.LessThan(1e-5f), "bone direction stays locked under small noise");
            }

            // Real turn to the left: glides there smoothly.
            Vector3 left = Vector3.left;
            for (int i = 0; i < 220; i++) f.FilterDirection(left, 1 / 60f);
            Assert.That(AngleRad(f.Held, left) * Mathf.Rad2Deg, Is.LessThan(5f), "bone direction follows a real turn");
        }

        [Test] public void WindowBoundary_TimeWindowCountsOnlyFreshSamples()
        {
            // The same 12.5 Hz pose stream, drawn at 30 and at 120 FPS, gives the same window and the same lag.
            float Half(int fps)
            {
                var f = new WindowBoundaryFilter(100, deadzone: .02f, boundary: .07f, holdTime: .15f, glideTime: .08f) { WindowSeconds = .25f };
                float dt = 1f / fps, t = 0f, next = 0f, poseT = .08f;
                Vector3 sample = Vector3.down;
                f.FilterDirection(sample, 0f);
                Vector3 up = Quaternion.Euler(0, 0, 40f) * Vector3.down;
                for (int i = 0; i < fps * 3; i++)
                {
                    t += dt;
                    bool fresh = t >= next;
                    if (fresh) { next += poseT; if (t > .5f) sample = up; }
                    f.FilterDirection(sample, dt, fresh);
                    if (t > .5f && AngleRad(f.Held, Vector3.down) * Mathf.Rad2Deg >= 20f) return t - .5f;
                }
                return 99f;
            }
            float slow = Half(30), fast = Half(120);
            Assert.That(slow, Is.LessThan(.5f), "a 40 deg move is half way within half a second");
            Assert.That(Mathf.Abs(slow - fast), Is.LessThan(.1f), $"30 FPS {slow:0.000} s vs 120 FPS {fast:0.000} s");

            // Repeated (not fresh) ticks never enter the window: 3 fresh samples stay 3 entries.
            var g = new WindowBoundaryFilter(100) { WindowSeconds = 1f };
            g.FilterPoint(Vector3.zero, 0f);
            for (int i = 0; i < 20; i++) g.FilterPoint(Vector3.one, .01f, i % 10 == 0);
            Assert.That(g.Count, Is.EqualTo(3));
            // Old samples leave the window after WindowSeconds, the newest always stays.
            for (int i = 0; i < 200; i++) g.FilterPoint(Vector3.one, .01f, false);
            Assert.That(g.Count, Is.EqualTo(1));
            Assert.That(g.Average, Is.EqualTo(Vector3.one));
        }

        [UnityTest] public IEnumerator Avatar3D_AvgBoundaryModeLocksJitterAndGlidesOnMove()
        {
            var previous = PoseAvatar3D.Filter;
            AvgBoundarySettings.ResetDefaults(persist: false);
            PoseAvatar3D.Filter = BoneFilterMode.AvgBoundary;
            var canvasGo = new GameObject("AvgBoundaryCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            try
            {
                var pose = new PoseResult();
                void Set(PoseJoint j, Vector3 world) { pose.joints[(int)j] = new Vector2(.5f + world.x * .3f, .45f + world.y * .4f); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world; }
                void Fill(Vector3 leftWrist, float noise = 0f)
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    Vector3 n = new Vector3(noise, -noise, noise);
                    Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f) + n); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0) + n); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0) + n);
                    Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0));
                    Set(PoseJoint.LeftElbow, new Vector3(-.43f, .45f, 0) + n); Set(PoseJoint.LeftWrist, leftWrist + n);
                    Set(PoseJoint.RightElbow, new Vector3(.2f, .2f, 0) + n); Set(PoseJoint.RightWrist, new Vector3(.22f, -.03f, 0) + n);
                    Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0));
                    Set(PoseJoint.LeftKnee, new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, new Vector3(.1f, -.42f, 0));
                    Set(PoseJoint.LeftAnkle, new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, new Vector3(.1f, -.82f, 0));
                    pose.hips = new Vector2(.5f, .45f);
                }

                float t = .1f;
                Fill(new Vector3(-.67f, .45f, 0));
                for (int i = 0; i < 10; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }
                Vector3 restDir = avatar.BoneDirection(PoseAvatar3D.BoneLForearm);
                Quaternion restHead = avatar.HeadRotation;

                // Small jitter while standing still: forearm and head remain locked.
                for (int i = 0; i < 60; i++)
                {
                    Fill(new Vector3(-.67f, .45f, 0), i % 2 == 0 ? .004f : -.004f);
                    t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null;
                }
                Assert.That(AngleRad(avatar.BoneDirection(PoseAvatar3D.BoneLForearm), restDir) * Mathf.Rad2Deg, Is.LessThan(.5f), "forearm locked under jitter");
                Assert.That(Quaternion.Angle(avatar.HeadRotation, restHead), Is.LessThan(.5f), "head locked under jitter");

                // Real forearm lift: glides up over time instead of snapping on one frame.
                Fill(new Vector3(-.43f, .69f, 0));
                t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f);
                Assert.That(AngleRad(avatar.BoneDirection(PoseAvatar3D.BoneLForearm), Vector3.up) * Mathf.Rad2Deg, Is.GreaterThan(45f), "does not snap on first frame");
                for (int i = 0; i < 180; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); }
                Assert.That(AngleRad(avatar.BoneDirection(PoseAvatar3D.BoneLForearm), Vector3.up) * Mathf.Rad2Deg, Is.LessThan(10f), "glides to new forearm pose");
            }
            finally
            {
                AvgBoundarySettings.Reload();
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }
    
        // Noise whose tangent sigmas at the direction +x are sigmaZ (deg) along E1 = -z and sigmaY (deg) along E2 = +y.
        static BoneNoise PlaneNoise(float sigmaZDeg, float sigmaYDeg, float length = .25f)
        {
            var n = new BoneNoise();
            System.Array.Clear(n.SigmaDelta, 0, 9);
            double sz = sigmaZDeg * Mathf.Deg2Rad * length, sy = sigmaYDeg * Mathf.Deg2Rad * length;
            n.SigmaDelta[0, 0] = 1e-6; n.SigmaDelta[1, 1] = sy * sy; n.SigmaDelta[2, 2] = sz * sz;
            n.Length = length; n.Calibrated = true; n.Samples = 100;
            return n;
        }

        // The worked example of the proposal (Lampiran 3): sigma1 = 2.29 deg, sigma2 = 0.92 deg, fmin 0.2 Hz, dt 0.08 s.
        [Test] public void DirectionalOneEuro_MatchesTheProposalsWorkedExample()
        {
            var f = new DirectionalOneEuro();
            f.Reset(Vector3.right);
            Assert.That(Vector3.Angle(f.E1, Vector3.back), Is.LessThan(1e-3f));
            f.Update(Vector3.right, .08, PlaneNoise(2.29f, .92f), .25f, .2, 2, 1, directional: true);
            Assert.That(f.Sigma1 * Mathf.Rad2Deg, Is.EqualTo(2.29).Within(1e-3));
            Assert.That(f.Sigma2 * Mathf.Rad2Deg, Is.EqualTo(.92).Within(1e-3));
            // Still: only the min cutoff, scaled by sigma_mean / sigma_i (0.15 and 0.38 Hz in the table).
            Assert.That(f.Cutoff1, Is.EqualTo(.2 * 1.74514 / 2.29).Within(1e-3));
            Assert.That(f.Cutoff2, Is.EqualTo(.2 * 1.74514 / .92).Within(1e-3));
            Assert.That(DirectionalOneEuro.Alpha(f.Cutoff1, .08), Is.EqualTo(.07).Within(.005));
            Assert.That(DirectionalOneEuro.Alpha(f.Cutoff2, .08), Is.EqualTo(.16).Within(.005));
            // Uniform uses sigma_mean on both axes, so both get fmin.
            var u = new DirectionalOneEuro(); u.Reset(Vector3.right);
            u.Update(Vector3.right, .08, PlaneNoise(2.29f, .92f), .25f, .2, 2, 1, directional: false);
            Assert.That(u.Cutoff1, Is.EqualTo(.2).Within(1e-6)); Assert.That(u.Cutoff2, Is.EqualTo(.2).Within(1e-6));
        }

        // Tangent mode with beta = 0 is a first-order low-pass on the sphere: one sample moves alpha(fmin) of the way.
        [Test] public void DirectionalOneEuro_TangentModeIsALowPassOnTheSphere()
        {
            var f = new DirectionalOneEuro();
            f.Reset(Vector3.right);
            Vector3 target = Quaternion.AngleAxis(10f, Vector3.up) * Vector3.right;
            f.Update(target, .08, PlaneNoise(2f, 1f), .25f, 1, 0, 0, directional: false);
            Assert.That(Vector3.Angle(Vector3.right, f.D), Is.EqualTo(10f * (float)DirectionalOneEuro.Alpha(1, .08)).Within(.01f));
            Assert.That(Vector3.Angle(f.D, target) + Vector3.Angle(Vector3.right, f.D), Is.EqualTo(10f).Within(.01f), "moves along the great circle");
            Assert.That(Vector3.Dot(f.E1, f.D), Is.EqualTo(0f).Within(1e-5f)); Assert.That(Vector3.Dot(f.E2, f.D), Is.EqualTo(0f).Within(1e-5f));
        }

        // With the same noise in every direction, directional and uniform are the same filter.
        [Test] public void DirectionalOneEuro_EqualsUniformWhenNoiseIsTheSameEverywhere()
        {
            var noise = PlaneNoise(1.5f, 1.5f);
            noise.SigmaDelta[0, 0] = noise.SigmaDelta[1, 1]; // the same along the bone too, so every tangent plane sees it
            var d = new DirectionalOneEuro(); var u = new DirectionalOneEuro();
            var rng = new System.Random(4);
            float N() => (float)(rng.NextDouble() - .5) * .06f;
            d.Reset(Vector3.right); u.Reset(Vector3.right);
            for (int i = 0; i < 200; i++)
            {
                Vector3 z = (Quaternion.AngleAxis(30f * Mathf.Sin(i * .05f), Vector3.up) * Vector3.right + new Vector3(N(), N(), N())).normalized;
                d.Update(z, .08, noise, .25f, .5, 2, 1, directional: true);
                u.Update(z, .08, noise, .25f, .5, 2, 1, directional: false);
                Assert.That(Vector3.Angle(d.D, u.D), Is.LessThan(1e-3f), "sample " + i);
            }
        }

        // Below the noise threshold the shakier direction follows more slowly than the steady one; uniform treats both alike.
        [Test] public void DirectionalOneEuro_DampsTheShakierDirectionHarder()
        {
            var noise = PlaneNoise(2.29f, .92f);
            float Covered(Vector3 axis, bool directional)
            {
                var f = new DirectionalOneEuro(); f.Reset(Vector3.right);
                Vector3 target = Quaternion.AngleAxis(1f, axis) * Vector3.right;
                for (int i = 0; i < 5; i++) f.Update(target, .08, noise, .25f, .2, 2, 1, directional);
                return Vector3.Angle(Vector3.right, f.D);
            }
            // Rotating about +y moves the direction along z (the shaky axis); about +z moves it along y (the steady one).
            float shaky = Covered(Vector3.up, true), steady = Covered(Vector3.forward, true);
            Assert.That(steady, Is.GreaterThan(shaky * 1.5f), $"steady {steady:0.000} deg vs shaky {shaky:0.000} deg after 5 samples");
            Assert.That(Covered(Vector3.up, false), Is.EqualTo(Covered(Vector3.forward, false)).Within(1e-3f));
        }

        // Soft directional: g = 0 is the uniform filter, g = 0.5 splits the base cutoff by the square root of the noise
        // ratio, and the speed threshold uses sigma_mean on both axes.
        [Test] public void SoftDirectional_SpansUniformToDirectional()
        {
            var noise = PlaneNoise(2.29f, .92f);
            var soft = new DirectionalOneEuro(); soft.Reset(Vector3.right);
            soft.Update(Vector3.right, .08, noise, .25f, .2, 2, 1, .5, true);
            Assert.That(soft.Cutoff1, Is.EqualTo(.2 * System.Math.Sqrt(1.74514 / 2.29)).Within(1e-3));
            Assert.That(soft.Cutoff2, Is.EqualTo(.2 * System.Math.Sqrt(1.74514 / .92)).Within(1e-3));
            var rng = new System.Random(8);
            float N() => (float)(rng.NextDouble() - .5) * .08f;
            var u = new DirectionalOneEuro(); var g0 = new DirectionalOneEuro(); var d = new DirectionalOneEuro(); var g1 = new DirectionalOneEuro();
            foreach (var f in new[] { u, g0, d, g1 }) f.Reset(Vector3.right);
            for (int i = 0; i < 150; i++)
            {
                Vector3 z = (Quaternion.AngleAxis(40f * Mathf.Sin(i * .07f), Vector3.up) * Vector3.right + new Vector3(N(), N(), N())).normalized;
                u.Update(z, .08, noise, .25f, .4, 8, 1, directional: false);
                g0.Update(z, .08, noise, .25f, .4, 8, 1, 0, true);
                d.Update(z, .08, noise, .25f, .4, 8, 1, directional: true);
                g1.Update(z, .08, noise, .25f, .4, 8, 1, 1, false);
                Assert.That(g0.D, Is.EqualTo(u.D), "g = 0 is uniform, sample " + i);
                Assert.That(g1.D, Is.EqualTo(d.D), "g = 1 with per-axis threshold is directional, sample " + i);
            }
        }

        // Soft threshold: lambda 0 / 1 give the mean / per-axis threshold exactly; lambda 0.5 sits between them, so a
        // rate along the shaky axis that clears the mean threshold but not the per-axis one opens the cutoff partly.
        [Test] public void SoftThreshold_SpansMeanToPerAxisThreshold()
        {
            var noise = PlaneNoise(2.29f, .92f);
            var rng = new System.Random(9);
            float N() => (float)(rng.NextDouble() - .5) * .08f;
            var a = new DirectionalOneEuro(); var b = new DirectionalOneEuro(); var c = new DirectionalOneEuro(); var d = new DirectionalOneEuro();
            foreach (var f in new[] { a, b, c, d }) f.Reset(Vector3.right);
            for (int i = 0; i < 150; i++)
            {
                Vector3 z = (Quaternion.AngleAxis(40f * Mathf.Sin(i * .07f), Vector3.up) * Vector3.right + new Vector3(N(), N(), N())).normalized;
                a.Update(z, .08, noise, .25f, .4, 8, 1, 0, true); b.Update(z, .08, noise, .25f, .4, 8, 1, 0, 0, 0);
                c.Update(z, .08, noise, .25f, .4, 8, 1, 1, false); d.Update(z, .08, noise, .25f, .4, 8, 1, 1, 1, 0);
                Assert.That(b.D, Is.EqualTo(a.D), "lambda 0, sample " + i);
                Assert.That(d.D, Is.EqualTo(c.D), "lambda 1, sample " + i);
            }
            // Constant rate along z (the shaky axis): 1.6 deg per 0.08 s step, i.e. 0.35 rad/s.
            double Cut(double lambda)
            {
                var f = new DirectionalOneEuro(); f.Reset(Vector3.right);
                for (int i = 1; i <= 30; i++) f.Update(Quaternion.AngleAxis(i * 1.6f, Vector3.up) * Vector3.right, .08, noise, .25f, .2, 2, 1, 0, lambda, 0);
                return f.Cutoff1;
            }
            double mean = Cut(0), half = Cut(.5), axis = Cut(1);
            Assert.That(mean, Is.GreaterThan(half)); Assert.That(half, Is.GreaterThan(axis));
        }

        // A fast move opens the cutoff (beta term), and a held target is reached.
        [Test] public void DirectionalOneEuro_FollowsAFastMoveAndSettles()
        {
            var noise = PlaneNoise(2.29f, .92f);
            var f = new DirectionalOneEuro(); f.Reset(Vector3.right);
            for (int i = 1; i <= 8; i++) f.Update(Quaternion.AngleAxis(i * 8f, Vector3.up) * Vector3.right, .08, noise, .25f, .8, 2, 1, true);
            Assert.That(f.Cutoff1, Is.GreaterThan(.8 * 3), "moving at 100 deg/s lifts the cutoff well above fmin");
            Vector3 goal = Quaternion.AngleAxis(64f, Vector3.up) * Vector3.right;
            for (int i = 0; i < 60; i++) f.Update(goal, .08, noise, .25f, .8, 2, 1, true);
            Assert.That(Vector3.Angle(f.D, goal), Is.LessThan(.5f));
        }

        // Reference outputs for the Python replay (analysis/test_motionfilters.py): a fixed noisy swing fed to every
        // One Euro variant with two settings (column g: gamma for lunak, lambda for ambang). Written to
        // <temporaryCachePath>/filter_reference.csv; the copy in
        // analysis/fixtures must match it (regenerate and copy after changing a filter).
        [Test] public void ReplayReference_WritesFilterOutputsForPython()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var noise = new BoneNoise();
            System.Array.Clear(noise.SigmaDelta, 0, 9);
            noise.SigmaDelta[0, 0] = 2.1e-5; noise.SigmaDelta[1, 1] = 1.9e-5; noise.SigmaDelta[2, 2] = 1.1e-4;
            noise.SigmaDelta[0, 1] = noise.SigmaDelta[1, 0] = 3e-6; noise.SigmaDelta[0, 2] = noise.SigmaDelta[2, 0] = -8e-6;
            noise.SigmaDelta[1, 2] = noise.SigmaDelta[2, 1] = 5e-6;
            noise.Length = .24f; noise.Calibrated = true; noise.Samples = 60;
            var rng = new System.Random(11);
            float G() { double u = 1 - rng.NextDouble(), v = rng.NextDouble(); return (float)(System.Math.Sqrt(-2 * System.Math.Log(u)) * System.Math.Cos(2 * System.Math.PI * v)); }
            var zs = new Vector3[240]; var dts = new float[240];
            for (int i = 0; i < zs.Length; i++)
            {
                dts[i] = i % 37 == 5 ? .16f : .08f; // now and then a missed sample
                float a = 35f * Mathf.Sin(i * .09f), e = 20f * Mathf.Sin(i * .031f);
                Vector3 d = Quaternion.Euler(e, a, 0f) * new Vector3(-1f, 0f, 0f);
                zs[i] = (d * .24f + new Vector3(G() * .004f, G() * .004f, G() * .01f)).normalized;
            }
            var sb = new System.Text.StringBuilder();
            sb.Append("# sigma ").Append(string.Join(" ", new[] { noise.SigmaDelta[0, 0], noise.SigmaDelta[0, 1], noise.SigmaDelta[0, 2], noise.SigmaDelta[1, 1], noise.SigmaDelta[1, 2], noise.SigmaDelta[2, 2] }.Select(v => v.ToString("R", inv))))
              .Append(" L ").Append(noise.Length.ToString("R", inv)).Append('\n');
            sb.Append("family,fmin,beta,k,g,i,t,dt,zx,zy,zz,ox,oy,oz\n");
            foreach (var (family, fmin, beta, k, g) in new[] { ("asli", .8f, 2f, 0f, 0f), ("asli", .1f, 8f, 0f, 0f), ("singgung", .4f, 4f, 0f, 0f), ("seragam", .4f, 8f, 1f, 0f),
                ("seragam", 1.6f, 1f, .5f, 0f), ("berarah", .4f, 8f, 1f, 1f), ("berarah", .2f, 16f, 2f, 1f), ("lunak", .4f, 8f, 1f, .5f), ("lunak", .2f, 4f, 1f, .75f), ("ambang", .4f, 8f, 1f, .5f), ("ambang", .2f, 16f, 1f, .25f) })
            {
                var euro = new[] { new OneEuroFilter(fmin, beta, 1f), new OneEuroFilter(fmin, beta, 1f), new OneEuroFilter(fmin, beta, 1f) };
                var sphere = new DirectionalOneEuro();
                float t = 0f;
                for (int i = 0; i < zs.Length; i++)
                {
                    t += dts[i];
                    Vector3 z = zs[i], o;
                    if (family == "asli")
                    {
                        var f = new Vector3(euro[0].Filter(z.x, t), euro[1].Filter(z.y, t), euro[2].Filter(z.z, t));
                        o = f.sqrMagnitude > 1e-6f ? f.normalized : z;
                    }
                    else
                    {
                        if (i == 0) sphere.Reset(z);
                        else if (family == "lunak") sphere.Update(z, dts[i], noise, noise.Length, fmin, beta, k, g, true);
                        else if (family == "ambang") sphere.Update(z, dts[i], noise, noise.Length, fmin, beta, k, 0, g, 0);
                        else sphere.Update(z, dts[i], noise, noise.Length, fmin, beta, family == "singgung" ? 0 : k, family == "berarah");
                        o = sphere.D;
                    }
                    sb.Append(family).Append(',').Append(fmin.ToString("R", inv)).Append(',').Append(beta.ToString("R", inv)).Append(',').Append(k.ToString("R", inv))
                      .Append(',').Append(g.ToString("R", inv)).Append(',').Append(i).Append(',').Append(t.ToString("R", inv)).Append(',').Append(dts[i].ToString("R", inv))
                      .Append(',').Append(z.x.ToString("R", inv)).Append(',').Append(z.y.ToString("R", inv)).Append(',').Append(z.z.ToString("R", inv))
                      .Append(',').Append(o.x.ToString("R", inv)).Append(',').Append(o.y.ToString("R", inv)).Append(',').Append(o.z.ToString("R", inv)).Append('\n');
                }
            }
            string path = System.IO.Path.Combine(Application.temporaryCachePath, "filter_reference.csv");
            System.IO.File.WriteAllText(path, sb.ToString());
            Assert.That(System.IO.File.Exists(path));
        }
}
}

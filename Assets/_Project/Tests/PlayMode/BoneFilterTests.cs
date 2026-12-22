using System.Linq;
using System.Collections;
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
                Assert.That(Quaternion.Angle(avatar.HeadRotation, avatar.TorsoRotation), Is.LessThan(5f), "head turns with the body; display vs filter (deg): " + string.Join(", ", new[] { 8, 9, 10, 11 }.Select(k => $"{k}: {Vector3.Angle(avatar.BoneDirection(k), avatar.BoneOutput(k)):0.0}")));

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

        [UnityTest] public IEnumerator Avatar3D_AvgBoundaryModeLocksJitterAndGlidesOnMove()
        {
            var previous = PoseAvatar3D.Filter;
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
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }
        // A child standing still with realistic landmark noise: 1 cm across and 1 cm in depth per landmark, plus a
        // 1.5 cm depth shift shared by the whole body (monocular depth error is mostly body-wide), plus screen noise;
        // sampled at 12.5 Hz and drawn at 60 FPS (4 s to settle onto the floor, then 3 s measured): the drawn hands,
        // knees, torso and head must not
        // shake (at least 10-20x less than raw), for every filter mode and both characters. Raw mode (no filter, no
        // still-locks) is the control that shows the same noise does shake the character.
        [UnityTest] public IEnumerator Avatar3D_StillPoseDoesNotShake()
        {
            var previous = PoseAvatar3D.Filter;
            var canvasGo = new GameObject("StillCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid); // these tests use the kid's limits, not the saved choice
            var report = new System.Text.StringBuilder();
            try
            {
                var pose = new PoseResult();
                var rng = new System.Random(7);
                float commonZ = 0f;
                float N(float sigma) { double u = 1 - rng.NextDouble(), v = rng.NextDouble(); return sigma * (float)(System.Math.Sqrt(-2 * System.Math.Log(u)) * System.Math.Cos(2 * System.Math.PI * v)); }
                void Set(PoseJoint j, Vector3 world, bool noisy)
                {
                    if (noisy) world += new Vector3(N(.01f), N(.01f), N(.01f) + commonZ);
                    pose.joints[(int)j] = new Vector2(.5f + world.x * .3f + (noisy ? N(.003f) : 0f), .45f + world.y * .4f + (noisy ? N(.003f) : 0f));
                    pose.jointSeen[(int)j] = true; pose.world[(int)j] = world;
                }
                void Fill(bool noisy)
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    commonZ = noisy ? N(.015f) : 0f;
                    Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f), noisy); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0), noisy); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0), noisy);
                    Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0), noisy); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0), noisy);
                    Set(PoseJoint.LeftElbow, new Vector3(-.3f, .25f, 0), noisy); Set(PoseJoint.LeftWrist, new Vector3(-.38f, .05f, 0), noisy);
                    Set(PoseJoint.RightElbow, new Vector3(.3f, .25f, 0), noisy); Set(PoseJoint.RightWrist, new Vector3(.38f, .05f, 0), noisy);
                    Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0), noisy); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0), noisy);
                    Set(PoseJoint.LeftKnee, new Vector3(-.12f, -.42f, 0), noisy); Set(PoseJoint.RightKnee, new Vector3(.12f, -.42f, 0), noisy);
                    Set(PoseJoint.LeftAnkle, new Vector3(-.12f, -.82f, 0), noisy); Set(PoseJoint.RightAnkle, new Vector3(.12f, -.82f, 0), noisy);
                    pose.hips = pose.joints[(int)PoseJoint.LeftHip] * .5f + pose.joints[(int)PoseJoint.RightHip] * .5f;
                }

                // Shake = path length per second of each drawn part (canvas pixels for hands, head and torso; stage
                // units for knees, relative to the leg; degrees for the torso and head rotations).
                float[] Measure(BoneFilterMode mode, AvatarCharacter character)
                {
                    PoseAvatar3D.Filter = mode;
                    avatar.SetCharacter(character);
                    avatar.ResetTracking();
                    float t = .1f;
                    var path = new float[6];
                    Vector2 lh = default, rh = default, head = default, torso = default; Vector3 lk = default, rk = default;
                    Quaternion hr = default, tr = default;
                    float scale = 1f, legLen = 1f;
                    const float Dt = 1 / 60f;
                    int frames = 0;
                    for (int f = 0; f < 60 * 7; f++)
                    {
                        if (f % 5 == 0) { Fill(true); t += .08f; }
                        avatar.ApplyPose(pose, t, Dt);
                        if (f == 60 * 4)
                        {
                            scale = Mathf.Max(1f, Mathf.Abs(avatar.HeadPosition.y - avatar.TorsoPosition.y));
                            legLen = Mathf.Max(1e-3f, (avatar.AnklePoint(1) - avatar.HipPoint(1)).magnitude);
                        }
                        if (f > 60 * 4)
                        {
                            path[0] += (avatar.LeftHandPosition - lh).magnitude + (avatar.RightHandPosition - rh).magnitude;
                            path[1] += ((avatar.KneePoint(-1) - lk).magnitude + (avatar.KneePoint(1) - rk).magnitude) / legLen;
                            path[2] += (avatar.HeadPosition - head).magnitude + (avatar.TorsoPosition - torso).magnitude;
                            path[3] += Quaternion.Angle(avatar.HeadRotation, hr);
                            path[4] += Quaternion.Angle(avatar.TorsoRotation, tr);
                            frames++;
                        }
                        lh = avatar.LeftHandPosition; rh = avatar.RightHandPosition; head = avatar.HeadPosition; torso = avatar.TorsoPosition;
                        lk = avatar.KneePoint(-1); rk = avatar.KneePoint(1); hr = avatar.HeadRotation; tr = avatar.TorsoRotation;
                    }
                    float seconds = frames * Dt;
                    path[0] /= scale * seconds; path[1] /= seconds; path[2] /= scale * seconds; path[3] /= seconds; path[4] /= seconds;
                    report.AppendLine($"{mode,-12} {character,-6} hands {path[0]:F3}/s knees {path[1]:F3}/s head+torso {path[2]:F3}/s headRot {path[3]:F2} deg/s torsoRot {path[4]:F2} deg/s");
                    return path;
                }

                yield return null;
                foreach (var character in new[] { AvatarCharacter.Kid, AvatarCharacter.Chibi })
                {
                    float[] raw = Measure(BoneFilterMode.Raw, character);
                    foreach (var mode in new[] { BoneFilterMode.KalmanS2, BoneFilterMode.OneEuro, BoneFilterMode.AvgBoundary })
                    {
                        float[] p = Measure(mode, character);
                        string who = $"{mode} / {character}";
                        // Noise this heavy cannot be hidden completely without making the character slow (the
                        // still-locks may add at most 0.1 s, see Avatar3D_StillLocksAddLittleLag), so the drawn parts
                        // must move at least 10x less than raw, and the torso and head rotations at least 20x less.
                        Assert.That(p[0], Is.LessThan(raw[0] * .1f), $"{who}: hands shake\n{report}");
                        Assert.That(p[1], Is.LessThan(raw[1] * .1f), $"{who}: knees shake\n{report}");
                        Assert.That(p[2], Is.LessThan(raw[2] * .1f), $"{who}: head/torso shake\n{report}");
                        Assert.That(p[3], Is.LessThan(raw[3] * .05f), $"{who}: head rotation shakes\n{report}");
                        Assert.That(p[4], Is.LessThan(raw[4] * .05f), $"{who}: torso rotation shakes\n{report}");
                    }
                    Assert.That(raw[0], Is.GreaterThan(.1f), $"control: the noise does shake the raw {character} hands\n{report}");
                    Assert.That(raw[3], Is.GreaterThan(5f), $"control: the noise does shake the raw {character} head\n{report}");
                }
                Debug.Log("Still pose shake:\n" + report);
            }
            finally
            {
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }
        // The still-locks must not make the character sluggish: after a real forearm move (small 20 deg and large
        // 70 deg) the drawn forearm reaches 90% of the way at most 0.1 s after the filter output does.
        [UnityTest] public IEnumerator Avatar3D_StillLocksAddLittleLag()
        {
            var previous = PoseAvatar3D.Filter;
            var canvasGo = new GameObject("LagCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var avatar = PoseAvatar3D.Create(canvasGo.transform);
            avatar.SetCharacter(AvatarCharacter.Kid);
            var report = new System.Text.StringBuilder();
            try
            {
                var pose = new PoseResult();
                void Set(PoseJoint j, Vector3 world) { pose.joints[(int)j] = new Vector2(.5f + world.x * .3f, .45f + world.y * .4f); pose.jointSeen[(int)j] = true; pose.world[(int)j] = world; }
                Vector3 elbow = new Vector3(-.43f, .45f, 0);
                Vector3 Fore(float deg) => new Vector3(-Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad), 0f);
                void Fill(float deg)
                {
                    pose.Clear(); pose.found = true; pose.hasWorld = true;
                    Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f)); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0)); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0));
                    Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0));
                    Set(PoseJoint.LeftElbow, elbow); Set(PoseJoint.LeftWrist, elbow + Fore(deg) * .24f);
                    Set(PoseJoint.RightElbow, new Vector3(.2f, .2f, 0)); Set(PoseJoint.RightWrist, new Vector3(.22f, -.03f, 0));
                    Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0));
                    Set(PoseJoint.LeftKnee, new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, new Vector3(.1f, -.42f, 0));
                    Set(PoseJoint.LeftAnkle, new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, new Vector3(.1f, -.82f, 0));
                    pose.hips = new Vector2(.5f, .45f);
                }
                yield return null;
                foreach (var mode in new[] { BoneFilterMode.KalmanS2, BoneFilterMode.OneEuro })
                {
                    foreach (float step in new[] { 20f, 70f })
                    {
                        PoseAvatar3D.Filter = mode;
                        avatar.ResetTracking();
                        float t = .1f;
                        const float Dt = 1 / 60f;
                        Fill(0f);
                        for (int f = 0; f < 120; f++) { if (f % 5 == 0) t += .08f; avatar.ApplyPose(pose, t, Dt); }
                        Fill(step);
                        Vector3 goal = Fore(step);
                        float drawn = -1f, filtered = -1f;
                        for (int f = 0; f < 120 && drawn < 0f; f++)
                        {
                            if (f % 5 == 0) t += .08f;
                            avatar.ApplyPose(pose, t, Dt);
                            float time = (f + 1) * Dt;
                            if (filtered < 0f && Vector3.Angle(avatar.BoneOutput(PoseAvatar3D.BoneLForearm), goal) < step * .1f) filtered = time;
                            if (drawn < 0f && Vector3.Angle(avatar.BoneDirection(PoseAvatar3D.BoneLForearm), goal) < step * .1f) drawn = time;
                        }
                        report.AppendLine($"{mode,-9} {step,3:0} deg: filter {filtered:0.000} s, drawn {drawn:0.000} s");
                        Assert.That(drawn, Is.GreaterThan(0f), $"{mode} {step} deg: drawn forearm never arrives\n{report}");
                        Assert.That(drawn - filtered, Is.LessThanOrEqualTo(.101f), $"{mode} {step} deg: still-locks add lag\n{report}");
                    }
                }
                Debug.Log("Still-lock lag:\n" + report);
            }
            finally
            {
                PoseAvatar3D.Filter = previous;
                Object.Destroy(canvasGo);
            }
            yield return null;
        }
    }
}

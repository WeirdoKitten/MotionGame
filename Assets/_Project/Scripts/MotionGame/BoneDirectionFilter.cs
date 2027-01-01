using UnityEngine;
namespace FamilyAdventure.Presentation
{
    // How the 3D avatar smooths its limbs. OneEuro = the original per-joint One Euro filter on screen points.
    // KalmanS2 = uncertainty-aware bone filter: BlazePose world landmarks -> bone direction on the unit sphere,
    // filtered by SphereKalman with direction-dependent noise from BoneNoise (needs world landmarks).
    // Raw = no filter: each bone points exactly where the latest world landmarks say (for demos and eyeballing noise).
    // AvgBoundary = rolling N-tick average + deadzone + per-joint boundary (position & time) + smooth glide animation.
    // New values go at the end so stored enum values keep their meaning.
    // OneEuro: One Euro on the 3D bone direction. OneEuro2D: the original path before 3D bones (One Euro on the 2D
    // screen joints, limbs drawn from them with depth guesses; no bone output). KalmanEuro: Kalman S² followed by One
    // Euro (cascade). KalmanSpeed: Kalman S² whose process noise also follows the bone's estimated angular speed.
    // OneEuro = the original One Euro per x/y/z component, normalised. The three tangent-plane One Euro modes are the
    // thesis steps (proposal III.4): OneEuroTangent works on the direction change itself, OneEuroUniform adds the
    // noise threshold k*sigma/dt, OneEuroDirectional also damps the shakier direction harder.
    public enum BoneFilterMode { OneEuro, KalmanS2, Raw, AvgBoundary, OneEuro2D, KalmanEuro, KalmanSpeed, OneEuroTangent, OneEuroUniform, OneEuroDirectional, OneEuroSoft, OneEuroSoftThreshold }

    // K1 + K2: noise of one bone. SigmaDelta is the 3x3 covariance (m^2) of the bone vector
    // delta = child - parent, which already equals Sa + Sb - Sab - Sba (cross-covariance included).
    // One Euro on the sphere (proposal Lampiran 2). Per new pose sample, in a tangent basis B = [e1 e2] at the
    // filtered direction u that is parallel-transported with u:
    //   1. nu = B^T Log_u(z)                               direction change to the new sample (rad)
    //   2. R = B^T Sigma B / L^2 (K2), eigen: sigma1 >= sigma2 (rad), axes a1, a2
    //   3. omega <- omega + alpha(1 Hz) (nu/dt - omega);   omega_i = a_i^T omega (rad/s)
    //   4. f_i = fmin * sigma_mean / sigma_i + beta * max(0, |omega_i| - k sigma_i / dt),
    //      sigma_mean = sqrt((sigma1^2 + sigma2^2) / 2)
    //   5. x_i = alpha(f_i) * a_i^T nu
    //   6. u <- Exp_u(B (x1 a1 + x2 a2)), basis rotated along.
    // Uniform: sigma1 = sigma2 = sigma_mean in step 4. Tangent (ablation): uniform with k = 0, so f = fmin + beta |omega_i|.
    public sealed class DirectionalOneEuro
    {
        public const double DerivativeCutoff = 1; // Hz, as in the original One Euro
        public Vector3 D { get; private set; } = Vector3.down;
        public Vector3 E1 { get; private set; } = Vector3.right;
        public Vector3 E2 { get; private set; } = Vector3.forward;
        public bool Initialized { get; private set; }
        // Last step's numbers (for tests and logs): sigmas (rad) used in step 4 and the two cutoffs (Hz).
        public double Sigma1 { get; private set; }
        public double Sigma2 { get; private set; }
        public double Cutoff1 { get; private set; }
        public double Cutoff2 { get; private set; }
        double w1, w2; // smoothed rate in the (E1, E2) basis, rad/s

        public void Reset(Vector3 d)
        {
            D = d.normalized;
            Vector3 helper = Mathf.Abs(D.y) < .9f ? Vector3.up : Vector3.right;
            E1 = Vector3.Cross(helper, D).normalized;
            E2 = Vector3.Cross(D, E1);
            w1 = w2 = 0; Initialized = true;
        }

        public static double Alpha(double cutoff, double dt)
        {
            double tau = 1.0 / (2.0 * System.Math.PI * System.Math.Max(cutoff, 1e-6));
            return 1.0 / (1.0 + tau / dt);
        }

        // Largest eigenvalue l1, smallest l2 and the unit eigenvector (c, s) of l1 for [[a b] [b d]].
        public static void Eigen2(double a, double b, double d, out double l1, out double l2, out double c, out double s)
        {
            double mean = .5 * (a + d), rad = System.Math.Sqrt(.25 * (a - d) * (a - d) + b * b);
            l1 = mean + rad; l2 = System.Math.Max(0, mean - rad);
            // (Nearly) the same noise in every direction: the eigen axes are arbitrary and rounding alone would spin
            // them, which changes how the rate splits over the two per-axis thresholds. Keep the basis axes then.
            if (rad <= 1e-6 * System.Math.Abs(mean)) { c = 1; s = 0; }
            else if (System.Math.Abs(b) > 1e-18) { c = l1 - d; s = b; double n = System.Math.Sqrt(c * c + s * s); c /= n; s /= n; }
            else if (a >= d) { c = 1; s = 0; }
            else { c = 0; s = 1; }
        }

        // Tangent vector at D pointing to z with length = angle (rad).
        public static Vector3 Log(Vector3 u, Vector3 z)
        {
            float cos = Mathf.Clamp(Vector3.Dot(u, z), -1f, 1f);
            Vector3 perp = z - cos * u;
            float m = perp.magnitude;
            return m < 1e-7f ? Vector3.zero : perp * (Mathf.Acos(cos) / m);
        }

        // One new sample z (unit) taken dt seconds after the last. k = 0 with directional = false gives the tangent mode.
        public void Update(Vector3 z, double dt, BoneNoise noise, float length, double fmin, double beta, double k, bool directional)
            => Update(z, dt, noise, length, fmin, beta, k, directional ? 1 : 0, !directional);

        // General form. Per eigen axis i: f_i = fmin (s_mean / s_i)^gamma + beta max(0, |w_i| - k s_thr / dt), with
        // s_thr = s_mean when meanThreshold, else s_i. gamma 0 + meanThreshold = uniform; gamma 1 without = directional.
        // In between ("soft"): the base cutoff is split by only part of the noise ratio, and real movement along the
        // noisy (depth) axis is noticed as early as along the quiet one.
        public void Update(Vector3 z, double dt, BoneNoise noise, float length, double fmin, double beta, double k, double gamma, bool meanThreshold)
            => Update(z, dt, noise, length, fmin, beta, k, gamma, meanThreshold ? 0 : 1, 0);

        // Most general form: the speed threshold per axis is s_thr,i = s_mean (s_i / s_mean)^lambda, so lambda 0 uses
        // s_mean (uniform) and lambda 1 uses s_i (directional). The last argument only tells the overloads apart.
        public void Update(Vector3 z, double dt, BoneNoise noise, float length, double fmin, double beta, double k, double gamma, double lambda, int _)
        {
            if (!Initialized) { Reset(z); return; }
            if (dt <= 0) return;
            Vector3 log = Log(D, z);
            double n1 = Vector3.Dot(log, E1), n2 = Vector3.Dot(log, E2);
            noise.Tangent(E1, E2, length, out double r11, out double r12, out double r22);
            Eigen2(r11, r12, r22, out double l1, out double l2, out double c, out double s);
            double mean = System.Math.Sqrt(.5 * (l1 + l2));
            mean = System.Math.Max(mean, 1e-6);
            double s1 = System.Math.Max(System.Math.Sqrt(l1), 1e-6), s2 = System.Math.Max(System.Math.Sqrt(l2), 1e-6);
            double t1 = lambda == 0 ? mean : lambda == 1 ? s1 : mean * System.Math.Pow(s1 / mean, lambda);
            double t2 = lambda == 0 ? mean : lambda == 1 ? s2 : mean * System.Math.Pow(s2 / mean, lambda);
            double g1 = gamma == 0 ? 1 : gamma == 1 ? mean / s1 : System.Math.Pow(mean / s1, gamma);
            double g2 = gamma == 0 ? 1 : gamma == 1 ? mean / s2 : System.Math.Pow(mean / s2, gamma);
            double ad = Alpha(DerivativeCutoff, dt);
            w1 += ad * (n1 / dt - w1); w2 += ad * (n2 / dt - w2);
            // Rate and change on the eigen axes a1 = (c, s), a2 = (-s, c).
            double o1 = c * w1 + s * w2, o2 = -s * w1 + c * w2;
            double v1 = c * n1 + s * n2, v2 = -s * n1 + c * n2;
            double f1 = fmin * g1 + beta * System.Math.Max(0, System.Math.Abs(o1) - k * t1 / dt);
            double f2 = fmin * g2 + beta * System.Math.Max(0, System.Math.Abs(o2) - k * t2 / dt);
            double x1 = Alpha(f1, dt) * v1, x2 = Alpha(f2, dt) * v2;
            Sigma1 = gamma == 0 && lambda == 0 ? mean : s1; Sigma2 = gamma == 0 && lambda == 0 ? mean : s2; Cutoff1 = f1; Cutoff2 = f2;
            double b1 = c * x1 - s * x2, b2 = s * x1 + c * x2;
            Move((float)b1 * E1 + (float)b2 * E2);
        }

        // Exp map: rotate D (and the basis, i.e. parallel transport) by the tangent vector w.
        void Move(Vector3 w)
        {
            float angle = w.magnitude;
            if (angle < 1e-9f) return;
            Vector3 axis = Vector3.Cross(D, w / angle);
            if (axis.sqrMagnitude < 1e-12f) return;
            var rot = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, axis.normalized);
            D = (rot * D).normalized;
            Vector3 e1 = rot * E1;
            E1 = (e1 - Vector3.Dot(e1, D) * D).normalized;
            E2 = Vector3.Cross(D, E1);
        }
    }

    public sealed class BoneNoise
    {
        // Prior until a still calibration is available: depth noise ~2.5x the image-plane noise, as reported for
        // monocular 3D pose (Wehrbein et al. 2021: 42.4 mm z vs ~18 mm x/y).
        public const double PriorSigmaXY = .008, PriorSigmaZ = .02;
        // Floor so a very still calibration never makes the filter overconfident (3 mm per axis).
        public const double FloorVariance = 9e-6;

        public readonly double[,] SigmaDelta = new double[3, 3];
        public float Length = .25f;
        public bool Calibrated;
        public int Samples;

        public BoneNoise() { SetPrior(); }

        public void SetPrior()
        {
            System.Array.Clear(SigmaDelta, 0, 9);
            SigmaDelta[0, 0] = SigmaDelta[1, 1] = 2 * PriorSigmaXY * PriorSigmaXY;
            SigmaDelta[2, 2] = 2 * PriorSigmaZ * PriorSigmaZ;
            Calibrated = false; Samples = 0;
        }

        // K2: first-order propagation to the bone direction d = delta/|delta|. The Jacobian is (I - d d^T)/L, so in
        // a tangent basis E = [e1 e2] (both orthogonal to d) the 2x2 covariance is E^T SigmaDelta E / L^2.
        public void Tangent(Vector3 e1, Vector3 e2, float length, out double r11, out double r12, out double r22)
        {
            double l2 = Mathf.Max(length, .03f); l2 *= l2;
            r11 = Quad(e1, e1) / l2; r12 = Quad(e1, e2) / l2; r22 = Quad(e2, e2) / l2;
        }

        double Quad(Vector3 a, Vector3 b)
        {
            double s = 0;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) s += a[i] * SigmaDelta[i, j] * b[j];
            return s;
        }

        // Largest / smallest eigenvalue of SigmaDelta (1 = same noise in every direction).
        public double EigenRatio()
        {
            Eigen3(SigmaDelta, out double a, out double b, out double c);
            double max = System.Math.Max(a, System.Math.Max(b, c)), min = System.Math.Min(a, System.Math.Min(b, c));
            return min > 0 ? max / min : double.PositiveInfinity;
        }

        // Eigenvalues of a symmetric 3x3 matrix (cyclic Jacobi).
        public static void Eigen3(double[,] m, out double e0, out double e1, out double e2)
        {
            var a = (double[,])m.Clone();
            for (int sweep = 0; sweep < 30; sweep++)
            {
                double off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
                if (off < 1e-30) break;
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (System.Math.Abs(a[p, q]) < 1e-30) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = System.Math.Sign(theta) / (System.Math.Abs(theta) + System.Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / System.Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < 3; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk;
                        }
                    }
            }
            e0 = a[0, 0]; e1 = a[1, 1]; e2 = a[2, 2];
        }
    }

    // K1: measures SigmaDelta per bone while the child stands still (the game's 5 s calibration). Uses
    // frame-to-frame differences, Cov(delta_t - delta_{t-1}) / 2, so slow body sway is not counted as jitter.
    public sealed class StillCalibrator
    {
        readonly double[][,] sum;
        readonly int[] count;
        readonly Vector3[] last;
        readonly bool[] hasLast;
        readonly double[] lengthSum;
        readonly int[] lengthCount;

        public StillCalibrator(int bones)
        {
            sum = new double[bones][,];
            for (int i = 0; i < bones; i++) sum[i] = new double[3, 3];
            count = new int[bones]; last = new Vector3[bones]; hasLast = new bool[bones];
            lengthSum = new double[bones]; lengthCount = new int[bones];
        }

        public int Count(int bone) => count[bone];

        public void Begin()
        {
            for (int i = 0; i < count.Length; i++)
            {
                System.Array.Clear(sum[i], 0, 9);
                count[i] = 0; hasLast[i] = false; lengthSum[i] = 0; lengthCount[i] = 0;
            }
        }

        // A frame where the bone was not seen breaks the difference chain.
        public void Miss(int bone) => hasLast[bone] = false;

        public void Add(int bone, Vector3 delta)
        {
            lengthSum[bone] += delta.magnitude; lengthCount[bone]++;
            if (hasLast[bone])
            {
                Vector3 d = delta - last[bone];
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) sum[bone][i, j] += (double)d[i] * d[j];
                count[bone]++;
            }
            last[bone] = delta; hasLast[bone] = true;
        }

        // Writes the calibrated covariance into noise[bone] when enough differences were collected; otherwise the
        // bone keeps its prior. Returns how many bones were calibrated.
        public int Finish(BoneNoise[] noise, int minSamples)
        {
            int done = 0;
            for (int b = 0; b < noise.Length; b++)
            {
                if (lengthCount[b] > 0) noise[b].Length = (float)(lengthSum[b] / lengthCount[b]);
                if (count[b] < minSamples) continue;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        noise[b].SigmaDelta[i, j] = sum[b][i, j] / (2.0 * count[b]) + (i == j ? BoneNoise.FloorVariance : 0);
                noise[b].Calibrated = true; noise[b].Samples = count[b];
                done++;
            }
            return done;
        }
    }

    // K3: error-state Kalman filter for a unit direction d on the sphere S^2 with a constant angular-velocity
    // model. The 4D error state is [tangent rotation (2), angular velocity (2)] in a local basis e1, e2 that is
    // parallel-transported with d, so Exp/Log have closed forms and no quaternion is treated as four free numbers.
    public sealed class SphereKalman
    {
        // Process noise: white angular acceleration density (rad^2/s^3) while still. It is raised adaptively (up to
        // MaxProcessScale x) when the smoothed NIS shows the bone is moving more than the model expects, so a still
        // bone is smoothed hard and a moving one stays responsive. Initial values, to be tuned on recordings.
        public static double DefaultProcessNoise = .3;
        public static double MaxProcessScale = 200;
        // Soft gate (chi^2, 2 dof, 99%): above it the sample is not dropped but its R is inflated by NIS / Gate, so a
        // single wild sample barely moves the bone while a real fast movement is still followed.
        public const double Gate = 9.21;
        const double MaxSpeed = 25;            // rad/s

        public Vector3 D { get; private set; } = Vector3.down;
        public Vector3 E1 { get; private set; } = Vector3.right;
        public Vector3 E2 { get; private set; } = Vector3.forward;
        public bool Initialized { get; private set; }
        public double LastNis { get; private set; }
        public double SmoothedNis { get; private set; } = 2;
        public double ProcessScale => System.Math.Min(MaxProcessScale, System.Math.Max(1, SmoothedNis * SmoothedNis / 4));
        public Vector3 Velocity => (float)v1 * E1 + (float)v2 * E2;

        double v1, v2;
        readonly double[,] P = new double[4, 4];

        public void Reset(Vector3 d, double r11 = 1e-3, double r12 = 0, double r22 = 1e-3)
        {
            D = d.normalized;
            Vector3 helper = Mathf.Abs(D.y) < .9f ? Vector3.up : Vector3.right;
            E1 = Vector3.Cross(helper, D).normalized;
            E2 = Vector3.Cross(D, E1);
            v1 = v2 = 0;
            System.Array.Clear(P, 0, 16);
            P[0, 0] = r11; P[0, 1] = P[1, 0] = r12; P[1, 1] = r22;
            P[2, 2] = P[3, 3] = 4; // (2 rad/s)^2
            Initialized = true; LastNis = 0; SmoothedNis = 2;
        }

        // Rotates d (and the basis, i.e. parallel transport) along the geodesic given by tangent vector w.
        void Move(Vector3 w)
        {
            float angle = w.magnitude;
            if (angle < 1e-7f) return;
            Vector3 axis = Vector3.Cross(D, w / angle);
            if (axis.sqrMagnitude < 1e-12f) return;
            Quaternion r = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, axis.normalized);
            Vector3 d = (r * D).normalized;
            Vector3 e1 = r * E1;
            e1 = (e1 - Vector3.Dot(e1, d) * d).normalized;
            D = d; E1 = e1; E2 = Vector3.Cross(d, e1);
        }

        public void Predict(float dt, double q = -1)
        {
            if (!Initialized || dt <= 0) return;
            if (q < 0) q = DefaultProcessNoise * ProcessScale;
            dt = Mathf.Min(dt, .5f);
            Move(Velocity * dt);
            // P = F P F^T + Q, F = [[I, dt I], [0, I]].
            double t = dt;
            for (int k = 0; k < 2; k++)
            {
                // Rows/cols k (angle) and k+2 (velocity) for each axis; the axes stay coupled only through P.
                for (int j = 0; j < 4; j++) P[k, j] += t * P[k + 2, j];
                for (int i = 0; i < 4; i++) P[i, k] += t * P[i, k + 2];
            }
            double q11 = q * t * t * t / 3, q12 = q * t * t / 2, q22 = q * t;
            for (int k = 0; k < 2; k++)
            {
                P[k, k] += q11; P[k, k + 2] += q12; P[k + 2, k] += q12; P[k + 2, k + 2] += q22;
            }
        }

        // Measurement z (unit direction) with 2x2 tangent covariance R. Returns false if the sample was down-weighted
        // as an outlier by the soft gate.
        public bool Update(Vector3 z, double r11, double r12, double r22)
        {
            z = z.normalized;
            if (!Initialized) { Reset(z, r11, r12, r22); return true; }
            // Innovation = Log_d(z) in the local basis.
            float c = Mathf.Clamp(Vector3.Dot(D, z), -1f, 1f);
            Vector3 t = z - c * D;
            float tm = t.magnitude;
            Vector3 nu = tm > 1e-7f ? t / tm * Mathf.Acos(c) : Vector3.zero;
            double n1 = Vector3.Dot(nu, E1), n2 = Vector3.Dot(nu, E2);

            double s11 = P[0, 0] + r11, s12 = P[0, 1] + r12, s22 = P[1, 1] + r22;
            double det = s11 * s22 - s12 * s12;
            if (det <= 1e-18) { Reset(z, r11, r12, r22); return true; }
            double i11 = s22 / det, i12 = -s12 / det, i22 = s11 / det;
            LastNis = n1 * (i11 * n1 + i12 * n2) + n2 * (i12 * n1 + i22 * n2);
            SmoothedNis = .6 * SmoothedNis + .4 * System.Math.Min(LastNis, 30);
            bool inlier = LastNis <= Gate;
            if (!inlier)
            {
                double inflate = LastNis / Gate;
                r11 *= inflate; r12 *= inflate; r22 *= inflate;
                s11 = P[0, 0] + r11; s12 = P[0, 1] + r12; s22 = P[1, 1] + r22;
                det = s11 * s22 - s12 * s12;
                i11 = s22 / det; i12 = -s12 / det; i22 = s11 / det;
            }

            // K = P H^T S^-1 (4x2), H = [I 0].
            var K = new double[4, 2];
            for (int i = 0; i < 4; i++)
            {
                K[i, 0] = P[i, 0] * i11 + P[i, 1] * i12;
                K[i, 1] = P[i, 0] * i12 + P[i, 1] * i22;
            }
            double d0 = K[0, 0] * n1 + K[0, 1] * n2, d1 = K[1, 0] * n1 + K[1, 1] * n2;
            double d2 = K[2, 0] * n1 + K[2, 1] * n2, d3 = K[3, 0] * n1 + K[3, 1] * n2;

            // Joseph form: P = (I - K H) P (I - K H)^T + K R K^T.
            var A = new double[4, 4];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    A[i, j] = (i == j ? 1 : 0) - (j < 2 ? K[i, j] : 0);
            var AP = new double[4, 4];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 4; k++) s += A[i, k] * P[k, j];
                    AP[i, j] = s;
                }
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 4; k++) s += AP[i, k] * A[j, k];
                    s += K[i, 0] * (r11 * K[j, 0] + r12 * K[j, 1]) + K[i, 1] * (r12 * K[j, 0] + r22 * K[j, 1]);
                    P[i, j] = s;
                }
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                    P[i, j] = P[j, i] = .5 * (P[i, j] + P[j, i]);

            // Apply the correction: velocity in the current basis, then move d (transporting the basis).
            v1 += d2; v2 += d3;
            double speed = System.Math.Sqrt(v1 * v1 + v2 * v2);
            if (speed > MaxSpeed) { v1 *= MaxSpeed / speed; v2 *= MaxSpeed / speed; }
            Move((float)d0 * E1 + (float)d1 * E2);
            return inlier;
        }
    }

    // Rolling N-tick average with deadzone, position+time boundary, and smooth glide animation.
    // Works for both 3D unit directions on S^2 (FilterDirection) and 3D joint positions (FilterPoint).
    // Avg + Batas settings, changed on the researcher panel and saved on the device. The window is in seconds of pose
    // samples, so it means the same on every phone whatever its frame rate. Version goes up on every change, so the
    // avatar knows to copy the values into its filters.
    public static class AvgBoundarySettings
    {
        public const float DefaultWindowSeconds = .25f, DefaultBoundaryDeg = 4.5f, DefaultHoldTime = .15f, DefaultGlideTime = .08f;
        public const float MinWindow = .05f, MaxWindow = 2f, MinBoundary = 1f, MaxBoundary = 15f, MaxHold = .6f, MinGlide = .02f, MaxGlide = .4f;
        static bool loaded;
        static float window, boundary, hold, glide;
        public static int Version { get; private set; } = 1;
        // The first version (for the comparison test only, not saved): 100 render frames, every frame pushed.
        static bool legacy;
        public static bool LegacyFrameWindow { get => legacy; set { if (legacy != value) { legacy = value; Version++; } } }

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            window = Mathf.Clamp(PlayerPrefs.GetFloat("avg.window", DefaultWindowSeconds), MinWindow, MaxWindow);
            boundary = Mathf.Clamp(PlayerPrefs.GetFloat("avg.boundary", DefaultBoundaryDeg), MinBoundary, MaxBoundary);
            hold = Mathf.Clamp(PlayerPrefs.GetFloat("avg.hold", DefaultHoldTime), 0f, MaxHold);
            glide = Mathf.Clamp(PlayerPrefs.GetFloat("avg.glide", DefaultGlideTime), MinGlide, MaxGlide);
        }
        public static float WindowSeconds { get { Load(); return window; } }
        public static float BoundaryDeg { get { Load(); return boundary; } }
        public static float HoldTime { get { Load(); return hold; } }
        public static float GlideTime { get { Load(); return glide; } }

        // persist false changes the values for this run only (tests use it, so they never touch the saved choice).
        public static void Set(float windowSeconds, float boundaryDeg, float holdTime, float glideTime, bool persist = true)
        {
            loaded = true;
            window = Mathf.Clamp(windowSeconds, MinWindow, MaxWindow);
            boundary = Mathf.Clamp(boundaryDeg, MinBoundary, MaxBoundary);
            hold = Mathf.Clamp(holdTime, 0f, MaxHold);
            glide = Mathf.Clamp(glideTime, MinGlide, MaxGlide);
            Version++;
            if (!persist) return;
            PlayerPrefs.SetFloat("avg.window", window); PlayerPrefs.SetFloat("avg.boundary", boundary);
            PlayerPrefs.SetFloat("avg.hold", hold); PlayerPrefs.SetFloat("avg.glide", glide);
            PlayerPrefs.Save();
        }
        // Drops values set with persist false and reads the saved ones again.
        public static void Reload() { loaded = false; legacy = false; Version++; }
        public static void ResetDefaults(bool persist = true) => Set(DefaultWindowSeconds, DefaultBoundaryDeg, DefaultHoldTime, DefaultGlideTime, persist);
        public static string Describe(System.Globalization.CultureInfo c) =>
            "window_s=" + WindowSeconds.ToString("0.###", c) + "; boundary_deg=" + BoundaryDeg.ToString("0.###", c)
            + "; hold_s=" + HoldTime.ToString("0.###", c) + "; glide_s=" + GlideTime.ToString("0.###", c);
    }

    // Rolling average + boundary + hold + glide. Two window kinds:
    // - WindowSeconds > 0: the average covers the pose samples of the last WindowSeconds. Only fresh samples are
    //   pushed (fresh = false on render ticks that repeat the last pose), so the window does not depend on the FPS.
    // - WindowSeconds <= 0: the last WindowSize calls, whatever their timing (the original rule).
    public sealed class WindowBoundaryFilter
    {
        public static int DefaultWindowSize = 100;
        public float WindowSeconds;

        public readonly int WindowSize;
        public float Deadzone;        // Ignore tiny deltas below this (radians for directions, units for points).
        public float Boundary;        // Must leave this boundary for HoldTime seconds before moving.
        public float HoldTime;        // Time (s) target must stay outside Boundary before moving begins.
        public float GlideTime;       // Exponential smoothing time constant (s) while animating to the new target.
        public float BreakawayFactor; // Jump > Boundary * BreakawayFactor starts gliding immediately.

        readonly Vector3[] buffer;
        readonly float[] times;
        int head, count;
        Vector3 sum;
        float clock;

        public bool Initialized { get; private set; }
        public bool IsMoving { get; private set; }
        public float OutsideTime { get; private set; }
        public int Count => count;
        public Vector3 Average { get; private set; }
        public Vector3 Held { get; private set; }

        public WindowBoundaryFilter(int windowSize = -1, float deadzone = .005f, float boundary = .02f,
            float holdTime = .15f, float glideTime = .08f, float breakawayFactor = 3f)
        {
            WindowSize = Mathf.Max(1, windowSize > 0 ? windowSize : DefaultWindowSize);
            Deadzone = Mathf.Max(0f, deadzone);
            Boundary = Mathf.Max(Deadzone, boundary);
            HoldTime = Mathf.Max(0f, holdTime);
            GlideTime = Mathf.Max(.001f, glideTime);
            BreakawayFactor = Mathf.Max(1.5f, breakawayFactor);
            buffer = new Vector3[WindowSize];
            times = new float[WindowSize];
        }

        public void Reset()
        {
            head = count = 0;
            sum = Vector3.zero;
            clock = 0f;
            Initialized = false;
            IsMoving = false;
            OutsideTime = 0f;
            Average = Vector3.zero;
            Held = Vector3.zero;
        }

        void Push(Vector3 sample)
        {
            if (count == WindowSize) sum -= buffer[head];
            else count++;
            buffer[head] = sample;
            times[head] = clock;
            sum += sample;
            head = (head + 1) % WindowSize;
            Average = sum / count;
        }

        // Time window: drop samples older than WindowSeconds, always keeping the newest one.
        void Expire()
        {
            if (WindowSeconds <= 0f) return;
            bool dropped = false;
            while (count > 1)
            {
                int oldest = (head - count + WindowSize) % WindowSize;
                if (clock - times[oldest] <= WindowSeconds + 1e-5f) break;
                sum -= buffer[oldest];
                count--;
                dropped = true;
            }
            if (dropped) Average = sum / count;
        }

        void Advance(Vector3 sample, float dt, bool fresh)
        {
            clock += Mathf.Max(0f, dt);
            if (fresh) Push(sample);
            Expire();
        }

        // Filter a 3D unit direction on S^2. Distance/deadzone/boundary are in radians; movement uses Slerp.
        public Vector3 FilterDirection(Vector3 sample, float dt, bool fresh = true)
        {
            if (sample.sqrMagnitude < 1e-8f) return Initialized ? Held : Vector3.down;
            Vector3 z = sample.normalized;
            if (!Initialized)
            {
                Initialized = true;
                Push(z);
                Average = z;
                Held = z;
                return Held;
            }
            Advance(z, dt, fresh);
            Vector3 target = Average.sqrMagnitude > 1e-8f ? Average.normalized : z;
            float angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(Held, target), -1f, 1f));

            if (IsMoving)
            {
                float alpha = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / GlideTime);
                Held = Vector3.Slerp(Held, target, alpha).normalized;
                float remaining = Mathf.Acos(Mathf.Clamp(Vector3.Dot(Held, target), -1f, 1f));
                if (remaining <= Mathf.Max(Deadzone, Boundary * .2f))
                {
                    IsMoving = false;
                    OutsideTime = 0f;
                }
            }
            else if (angle <= Deadzone)
            {
                OutsideTime = 0f;
            }
            else if (angle > Boundary * BreakawayFactor)
            {
                IsMoving = true;
                OutsideTime = 0f;
            }
            else if (angle > Boundary)
            {
                OutsideTime += Mathf.Max(0f, dt);
                if (OutsideTime >= HoldTime)
                {
                    IsMoving = true;
                    OutsideTime = 0f;
                }
            }
            else
            {
                OutsideTime = 0f;
            }
            return Held;
        }

        // Filter a 3D/2D position. Distance/deadzone/boundary are in sample units; movement uses Lerp.
        public Vector3 FilterPoint(Vector3 sample, float dt, bool fresh = true)
        {
            if (!Initialized)
            {
                Initialized = true;
                Push(sample);
                Average = sample;
                Held = sample;
                return Held;
            }
            Advance(sample, dt, fresh);
            Vector3 target = Average;
            float dist = (target - Held).magnitude;

            if (IsMoving)
            {
                float alpha = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / GlideTime);
                Held = Vector3.Lerp(Held, target, alpha);
                if ((target - Held).magnitude <= Mathf.Max(Deadzone, Boundary * .2f))
                {
                    IsMoving = false;
                    OutsideTime = 0f;
                }
            }
            else if (dist <= Deadzone)
            {
                OutsideTime = 0f;
            }
            else if (dist > Boundary * BreakawayFactor)
            {
                IsMoving = true;
                OutsideTime = 0f;
            }
            else if (dist > Boundary)
            {
                OutsideTime += Mathf.Max(0f, dt);
                if (OutsideTime >= HoldTime)
                {
                    IsMoving = true;
                    OutsideTime = 0f;
                }
            }
            else
            {
                OutsideTime = 0f;
            }
            return Held;
        }
    }
}

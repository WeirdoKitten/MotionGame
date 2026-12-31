using System;
using UnityEngine;
namespace FamilyAdventure.Presentation
{
    // One Euro Filter (Casiez, Roussel, Vogel 2012) for a unit direction, working in the tangent plane of S^2.
    // Directional: each eigen-axis of the K2 noise covariance R gets its own cutoff (noisier axis = lower cutoff) and its
    // own speed threshold, both from the player's still calibration (K1).
    // Uniform: the control. Same steps and same axes, but both sigmas are replaced by sqrt(tr(R)/2), so the only
    // difference between the two is the directional information.
    // Reference values: Tests/PlayMode/Data/one_euro_reference.csv.
    public sealed class SphereOneEuro
    {
        // Starting values, to be tuned on recordings. Beta is in Hz per rad/s.
        public static double DefaultMinCutoff = .2, DefaultBeta = 2;
        // Fixed: the derivative cutoff is the one of the original filter; the threshold is NoiseGain * sigma / dt.
        public const double DerivativeCutoff = 1, NoiseGain = 1;

        public double MinCutoff, Beta;
        public Vector3 D { get; private set; } = Vector3.down;
        public Vector3 E1 { get; private set; } = Vector3.right;
        public Vector3 E2 { get; private set; } = Vector3.forward;
        public bool Initialized { get; private set; }
        double w1, w2;      // filtered velocity in the basis E1, E2 (rad/s)
        float lastTime;

        public SphereOneEuro(double minCutoff = -1, double beta = -1)
        {
            MinCutoff = minCutoff > 0 ? minCutoff : DefaultMinCutoff;
            Beta = beta >= 0 ? beta : DefaultBeta;
        }

        public void Reset() => Initialized = false;

        // Filters the direction z measured at `time` (seconds). Uses the real time since this bone's previous sample, so
        // missed samples count. Samples at the same time return the last value.
        public Vector3 Filter(Vector3 z, float time, BoneNoise noise, float length, bool directional)
        {
            z = z.normalized;
            if (!Initialized) { Start(z, time); return D; }
            double dt = time - lastTime;
            if (dt <= 0) return D;
            lastTime = time;

            // Innovation nu = Log_d(z) in the tangent basis.
            float c = Vector3.Dot(D, z);
            Vector3 t = z - c * D;
            double tm = t.magnitude, k = tm > 1e-9 ? Math.Atan2(tm, c) / tm : 1;
            double n1 = Vector3.Dot(t, E1) * k, n2 = Vector3.Dot(t, E2) * k;

            // K2 at the current filtered direction, then the eigenvalues and eigen-axes (cos, sin), (-sin, cos).
            noise.Tangent(E1, E2, length, out double r11, out double r12, out double r22);
            double mean = (r11 + r22) / 2, half = Math.Sqrt((r11 - r22) * (r11 - r22) / 4 + r12 * r12);
            double phi = .5 * Math.Atan2(2 * r12, r11 - r22), cos = Math.Cos(phi), sin = Math.Sin(phi);
            double sBar = Math.Sqrt(mean);
            double s1 = directional ? Math.Sqrt(mean + half) : sBar;
            double s2 = directional ? Math.Sqrt(Math.Max(mean - half, 1e-12)) : sBar;

            double ad = Alpha(DerivativeCutoff, dt);
            w1 += ad * (n1 / dt - w1); w2 += ad * (n2 / dt - w2);

            double x1 = Gain(cos * w1 + sin * w2, s1, sBar, dt) * (cos * n1 + sin * n2);
            double x2 = Gain(-sin * w1 + cos * w2, s2, sBar, dt) * (-sin * n1 + cos * n2);
            Move((float)(cos * x1 - sin * x2) * E1 + (float)(sin * x1 + cos * x2) * E2);
            return D;
        }

        // Smoothing factor along one axis: the speed counts only above the noise threshold.
        double Gain(double speed, double sigma, double sBar, double dt)
        {
            double above = Math.Max(0, Math.Abs(speed) - NoiseGain * sigma / dt);
            return Alpha(MinCutoff * sBar / sigma + Beta * above, dt);
        }

        static double Alpha(double cutoff, double dt) => 1 / (1 + 1 / (2 * Math.PI * cutoff * dt));

        void Start(Vector3 z, float time)
        {
            D = z;
            Vector3 helper = Mathf.Abs(D.y) < .9f ? Vector3.up : Vector3.right;
            E1 = Vector3.Cross(helper, D).normalized;
            E2 = Vector3.Cross(D, E1);
            w1 = w2 = 0; lastTime = time; Initialized = true;
        }

        // d = Exp_d(g); the basis (and with it the velocity) is parallel-transported along the same geodesic.
        void Move(Vector3 g)
        {
            float a = g.magnitude;
            if (a < 1e-9f) return;
            Vector3 axis = g / a, from = D;
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            D = (ca * from + sa * axis).normalized;
            Vector3 e = E1 + Vector3.Dot(E1, axis) * ((ca - 1) * axis - sa * from);
            E1 = (e - Vector3.Dot(e, D) * D).normalized;
            E2 = Vector3.Cross(D, E1);
        }
    }
}

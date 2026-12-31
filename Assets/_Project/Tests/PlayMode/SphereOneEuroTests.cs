using System.Globalization;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
namespace FamilyAdventure.PlayTests
{
    // Unit tests for the directional One Euro filter on S^2 and its uniform control. No scene or camera needed.
    public sealed class SphereOneEuroTests
    {
        const float Length = .25f, Dt = .08f;

        static BoneNoise Noise(double xx, double xy, double xz, double yy, double yz, double zz)
        {
            var n = new BoneNoise();
            var s = n.SigmaDelta;
            s[0, 0] = xx; s[0, 1] = s[1, 0] = xy; s[0, 2] = s[2, 0] = xz; s[1, 1] = yy; s[1, 2] = s[2, 1] = yz; s[2, 2] = zz;
            return n;
        }

        // atan2 form: exact for the tiny angles compared here, unlike acos of a float dot product.
        static double Degrees(Vector3 a, Vector3 b) => System.Math.Atan2(Vector3.Cross(a, b).magnitude, Vector3.Dot(a, b)) * 180 / System.Math.PI;

        [Test] public void MatchesTheReferenceImplementation()
        {
            // 80 samples (still, then swinging 50 degrees, uneven dt) computed by the Python reference of definition v1.
            var rows = File.ReadAllLines(Path.Combine(Application.dataPath, "_Project/Tests/PlayMode/Data/one_euro_reference.csv")).Skip(1)
                .Where(l => l.Length > 0).Select(l => l.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray();
            Assert.That(rows.Length, Is.EqualTo(80));
            var noise = Noise(2.5e-5, 3e-6, -4e-6, 3.1e-5, 5e-6, 1.2e-4);
            var original = Enumerable.Range(0, 3).Select(_ => new OneEuroFilter(1.2f, .5f, 1f)).ToArray();
            SphereOneEuro uniform = new SphereOneEuro(.2, 2), directional = new SphereOneEuro(.2, 2);
            float time = 0; double apart = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Vector3 At(int column) => new Vector3(rows[i][column], rows[i][column + 1], rows[i][column + 2]);
                time += rows[i][0];
                Vector3 z = At(1), plain = Vector3.zero;
                for (int c = 0; c < 3; c++) plain[c] = original[c].Filter(z[c], time);
                Vector3 u = uniform.Filter(z, time, noise, Length, false), d = directional.Filter(z, time, noise, Length, true);
                Assert.That(Degrees(plain.normalized, At(4)), Is.LessThan(.01), "original, sample " + i);
                Assert.That(Degrees(u, At(7)), Is.LessThan(.01), "uniform, sample " + i);
                Assert.That(Degrees(d, At(10)), Is.LessThan(.01), "directional, sample " + i);
                apart = System.Math.Max(apart, Degrees(u, d));
            }
            Assert.That(apart, Is.GreaterThan(.1), "the two versions must differ here, or the comparison proves nothing");
        }

        [Test] public void EqualNoiseInEveryDirectionMakesBothVersionsTheSame()
        {
            // A still arm, so the speed stays below the threshold (sigma / dt = 0.32 rad/s) on purpose: with exactly equal noise the eigen-axes
            // are arbitrary, so above it the per-axis threshold may pick different axes in the two filters.
            var noise = Noise(4e-5, 0, 0, 4e-5, 0, 4e-5);
            SphereOneEuro uniform = new SphereOneEuro(), directional = new SphereOneEuro();
            var random = new System.Random(4);
            float N() => (float)(random.NextDouble() - .5) * .01f;
            for (int i = 0; i < 100; i++)
            {
                var z = new Vector3(.9f + N(), .3f + N(), .3f + N()).normalized;
                Vector3 u = uniform.Filter(z, i * Dt, noise, Length, false), d = directional.Filter(z, i * Dt, noise, Length, true);
                Assert.That(Degrees(u, d), Is.LessThan(.01), "sample " + i);
            }
        }

        [Test] public void DampsTheNoisyDirectionHarder()
        {
            // An arm to the side; depth (z) is four times noisier than height (y). One equal small step in each direction.
            var noise = Noise(2e-5, 0, 0, 2e-5, 0, 16 * 2e-5);
            double Follow(Vector3 step, bool directional)
            {
                var f = new SphereOneEuro();
                f.Filter(Vector3.right, 0, noise, Length, directional);
                return Degrees(Vector3.right, f.Filter((Vector3.right + step).normalized, Dt, noise, Length, directional));
            }
            Vector3 up = new Vector3(0, .01f, 0), depth = new Vector3(0, 0, .01f);
            Assert.That(Follow(up, true), Is.GreaterThan(3 * Follow(depth, true)));
            Assert.That(Follow(up, false), Is.EqualTo(Follow(depth, false)).Within(1e-3), "the control treats both the same");
        }

        [Test] public void StaysAUnitDirectionAndHandlesRepeatedTimeAndReset()
        {
            var noise = new BoneNoise(); // prior, as before any calibration
            var f = new SphereOneEuro();
            var random = new System.Random(5);
            for (int i = 0; i < 300; i++)
            {
                // Any direction at all, including almost opposite ones.
                var z = new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f);
                Vector3 d = f.Filter(z, i * Dt, noise, Length, true);
                Assert.That(d.magnitude, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(Vector3.Dot(f.E1, d), Is.EqualTo(0f).Within(1e-4f)); Assert.That(Vector3.Dot(f.E1, f.E2), Is.EqualTo(0f).Within(1e-4f));
            }
            Vector3 before = f.D;
            Assert.That(Degrees(f.Filter(Vector3.up, 299 * Dt, noise, Length, true), before), Is.EqualTo(0).Within(1e-6), "same time, same value");
            f.Filter(-before, 301 * Dt, noise, Length, true); // exactly opposite: no defined direction, must not give NaN
            Assert.That(float.IsNaN(f.D.x), Is.False);
            f.Reset();
            Assert.That(Degrees(f.Filter(Vector3.up, 400 * Dt, noise, Length, true), Vector3.up), Is.LessThan(1e-3), "restarts on the new sample");
        }
    }
}

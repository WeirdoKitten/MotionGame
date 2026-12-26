using UnityEngine;
namespace FamilyAdventure.Presentation
{
    // Background music while playing, so a round does not feel empty. A cheerful loop made in code (chords, a
    // bass, an arpeggio and a light beat; no music files). It plays only while a game asks for it every frame
    // (MotionSfx.WantMusic), fades in and out, stays well under the goal sounds and dips for a moment after each.
    public sealed class MusicPlayer : MonoBehaviour
    {
        // Seconds left of the dip after a goal sound; the last time a game asked for music.
        public static float Ducked;
        public static float Wanted = -10;
        public static bool Playing => instance != null && instance.music != null && instance.music.isPlaying && instance.music.volume > .001f;
        static MusicPlayer instance;
        AudioSource music;
        void Awake()
        {
            instance = this;
            music = gameObject.AddComponent<AudioSource>(); music.playOnAwake = false; music.loop = true; music.spatialBlend = 0; music.volume = 0;
        }
        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            Ducked = Mathf.Max(0, Ducked - dt);
            bool want = !MotionSfx.Muted && Time.unscaledTime - Wanted < .25f;
            float target = want ? MotionSfx.MusicVolume * (Ducked > 0 ? MotionSfx.Duck : 1) : 0;
            if (want && !music.isPlaying) { music.clip = MotionMusic.Loop; music.volume = 0; music.Play(); }
            // Fade: quick dip for a goal sound, gentler in and out.
            music.volume = Mathf.MoveTowards(music.volume, target, dt * (Ducked > 0 ? 2f : .5f));
            if (!want && music.isPlaying && music.volume <= .001f) music.Stop();
        }
    }

    public static class MotionMusic
    {
        const int Rate = MotionSfx.Rate;
        public const float Bpm = 112;
        static AudioClip loop;
        public static AudioClip Loop
        {
            get
            {
                if (loop != null) return loop;
                var data = Make();
                loop = AudioClip.Create("music-loop", data.Length, 1, Rate, false); loop.SetData(data, 0);
                return loop;
            }
        }

        // Eight bars: C G Am F, twice, the second time with the arpeggio an octave higher at the end.
        static readonly float[][] Chords =
        {
            new[] { 261.63f, 329.63f, 392.00f }, new[] { 196.00f, 246.94f, 293.66f },
            new[] { 220.00f, 261.63f, 329.63f }, new[] { 174.61f, 220.00f, 261.63f },
        };
        public static float[] Make()
        {
            float beat = 60f / Bpm; int bars = 8, beats = bars * 4;
            var data = new float[Mathf.RoundToInt(beats * beat * Rate)];
            var random = new System.Random(3);
            for (int bar = 0; bar < bars; bar++)
            {
                var chord = Chords[bar % 4]; float start = bar * 4 * beat;
                // Pad: the chord held softly over the bar.
                foreach (var f in chord) Add(data, start, 4 * beat, (t, l) => .05f * Swell(t, l) * (Sine(f, t) + .25f * Sine(f * 2, t)));
                // Bass: the root on beats 1 and 3, plucked.
                for (int b = 0; b < 4; b += 2) { float root = chord[0] * .5f; Add(data, start + b * beat, 1.6f * beat, (t, l) => .2f * Pluck(t, l, 4) * (Sine(root, t) + .3f * Sine(root * 2, t))); }
                // Arpeggio: eighth notes up and down the chord.
                for (int e = 0; e < 8; e++)
                {
                    int[] order = { 0, 1, 2, 1, 0, 1, 2, 1 };
                    float f = chord[order[e]] * (bar >= 6 && e >= 4 ? 4 : 2);
                    Add(data, start + e * beat * .5f, beat * .48f, (t, l) => .07f * Pluck(t, l, 6) * (Sine(f, t) + .2f * Sine(f * 2, t)));
                }
                // Beat: a soft kick on 1 and 3, a light hat on every off-beat.
                for (int b = 0; b < 4; b += 2) Add(data, start + b * beat, .14f, (t, l) => .22f * Pluck(t, l, 6) * Mathf.Sin(2 * Mathf.PI * (110 * t - 160 * t * t)));
                for (int e = 1; e < 8; e += 2)
                {
                    var hat = new float[Mathf.CeilToInt(.04f * Rate) + 1];
                    float last = 0; for (int i = 0; i < hat.Length; i++) { float n = (float)random.NextDouble() * 2 - 1; hat[i] = n - last; last = n; }
                    Add(data, start + e * beat * .5f, .04f, (t, l) => .025f * Pluck(t, l, 5) * hat[Mathf.Min(hat.Length - 1, (int)(t * Rate))]);
                }
            }
            // Under the goal sounds: the loudest moment of the music is half of full scale.
            float peak = 0; foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
            if (peak > 0) for (int i = 0; i < data.Length; i++) data[i] *= .5f / peak;
            return data;
        }
        delegate float Wave(float t, float length);
        // Notes that ring past the end of the loop wrap round to its start, so the loop has no seam.
        static void Add(float[] data, float start, float length, Wave wave)
        {
            int first = Mathf.RoundToInt(start * Rate), count = Mathf.RoundToInt(length * Rate);
            for (int i = 0; i < count; i++) data[(first + i) % data.Length] += wave((float)i / Rate, length);
        }
        static float Sine(float f, float t) => Mathf.Sin(2 * Mathf.PI * f * t);
        static float Pluck(float t, float length, float decay) => Mathf.Clamp01(t / .005f) * Mathf.Clamp01((length - t) / .015f) * Mathf.Exp(-t * decay / length);
        static float Swell(float t, float length) => Mathf.Clamp01(t / (length * .3f)) * Mathf.Clamp01((length - t) / (length * .3f));
    }
}

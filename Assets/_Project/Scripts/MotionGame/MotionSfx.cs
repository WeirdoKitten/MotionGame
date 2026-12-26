using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
namespace FamilyAdventure.Presentation
{
    // Short sounds that tell the child a goal is reached: a star caught, a line finished, a rock dodged, a jump
    // or duck made, a senam pose reached; a soft bump when a rock or a vine hits; the 3-2-1 count and a small
    // fanfare at the end. Made from sine tones and noise in code: no sound files, nothing to license.
    public enum Sfx { Catch, LineDone, Dodge, Jump, Pose, Oops, Tick, Go, Win }

    public static class MotionSfx
    {
        public const int Rate = 44100;
        const string MuteKey = "motion.sound.muted";
        // Goal sounds at full volume; the music well under them (and lower still for a moment after each goal sound).
        public static float Volume = 1f, MusicVolume = .6f;
        public const float Duck = .45f, DuckTime = .6f;
        public static bool Muted
        {
            get => PlayerPrefs.GetInt(MuteKey, 0) == 1;
            set { PlayerPrefs.SetInt(MuteKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }
        // For tests: how many sounds were asked for, and the last one.
        public static int Played { get; private set; }
        public static Sfx Last { get; private set; }
        static AudioSource source;
        static AudioListener ownListener;
        static readonly Dictionary<Sfx, AudioClip> clips = new Dictionary<Sfx, AudioClip>();

        public static void Play(Sfx sound)
        {
            Played++; Last = sound;
            if (Muted || !Application.isPlaying) return;
            Ready();
            // The bump and the countdown ticks stay softer than the goal sounds.
            source.PlayOneShot(Clip(sound), sound == Sfx.Oops ? Volume * .6f : sound == Sfx.Tick ? Volume * .5f : Volume);
            MusicPlayer.Ducked = DuckTime;
        }

        // A game calls this every frame it wants music; the music fades out a moment after the calls stop
        // (round over, game closed).
        public static void WantMusic()
        {
            if (!Application.isPlaying) return;
            MusicPlayer.Wanted = Time.unscaledTime;
            if (!Muted) Ready();
        }

        static void Ready()
        {
            if (source == null)
            {
                var go = new GameObject("Motion sounds"); Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>(); source.playOnAwake = false; source.spatialBlend = 0;
                go.AddComponent<MusicPlayer>();
            }
            // The game scene's camera hears; screens opened without it (tests, tools) get their own listener,
            // switched off again while another one is there.
            var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            bool other = Array.Exists(listeners, l => l != ownListener && l.isActiveAndEnabled);
            if (!other && ownListener == null) ownListener = source.gameObject.AddComponent<AudioListener>();
            if (ownListener != null) ownListener.enabled = !other;
        }

        public static AudioClip Clip(Sfx sound)
        {
            if (clips.TryGetValue(sound, out var clip) && clip != null) return clip;
            var data = Make(sound);
            clip = AudioClip.Create("sfx-" + sound, data.Length, 1, Rate, false); clip.SetData(data, 0);
            clips[sound] = clip; return clip;
        }

        // Notes in Hz.
        const float C5 = 523.25f, E5 = 659.25f, G5 = 783.99f, A5 = 880f, C6 = 1046.5f, E6 = 1318.5f, G6 = 1568f, B6 = 1975.5f, C7 = 2093f;
        static float[] Make(Sfx sound)
        {
            switch (sound)
            {
                // "Ting-ting!": two bright bell notes going up.
                case Sfx.Catch: return Mix(.42f, Bell(E6, 0, .25f, .5f), Bell(B6, .08f, .34f, .5f));
                // A quick rising run for a finished line.
                case Sfx.LineDone: return Mix(.6f, Bell(C6, 0, .2f, .4f), Bell(E6, .07f, .2f, .4f), Bell(G6, .14f, .2f, .4f), Bell(C7, .21f, .4f, .45f));
                // A whoosh past the child, then a light ding.
                case Sfx.Dodge: return Mix(.5f, Whoosh(0, .22f, .35f), Bell(G6, .16f, .32f, .4f));
                // "Boing": a tone springing up.
                case Sfx.Jump: return Mix(.36f, Sweep(330, 880, 0, .3f, .55f), Bell(A5 * 2, .14f, .2f, .25f));
                // A warm two-note chime for a reached senam pose.
                case Sfx.Pose: return Mix(.5f, Bell(A5, 0, .45f, .4f), Bell(E6, .05f, .4f, .35f));
                // A soft, low bump going down: not scary, just "oops".
                case Sfx.Oops: return Mix(.36f, Soft(330, 0, .16f, .5f), Soft(247, .11f, .24f, .5f));
                case Sfx.Tick: return Mix(.16f, Bell(C6, 0, .14f, .35f));
                case Sfx.Go: return Mix(.36f, Bell(G6, 0, .34f, .45f), Bell(C6, 0, .34f, .3f));
                // Small fanfare: up the chord, then the chord held.
                default: return Mix(1.05f, Bell(C5, 0, .16f, .4f), Bell(E5, .12f, .16f, .4f), Bell(G5, .24f, .16f, .4f),
                    Bell(C6, .36f, .65f, .45f), Bell(E6, .36f, .65f, .3f), Bell(G5, .36f, .65f, .3f));
            }
        }

        // A part of a sound: when it starts, how long it lasts, and its samples.
        delegate float Wave(float t, float length);
        readonly struct Part { public readonly float start, length, gain; public readonly Wave wave; public Part(float s, float l, float g, Wave w) { start = s; length = l; gain = g; wave = w; } }

        static float[] Mix(float seconds, params Part[] parts)
        {
            var data = new float[Mathf.CeilToInt(seconds * Rate)];
            foreach (var p in parts)
            {
                int first = Mathf.RoundToInt(p.start * Rate), count = Mathf.RoundToInt(p.length * Rate);
                for (int i = 0; i < count && first + i < data.Length; i++) data[first + i] += p.gain * p.wave((float)i / Rate, p.length);
            }
            // Every sound as loud as it can be without clipping (well over the music).
            float peak = 0; foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
            if (peak > 0) for (int i = 0; i < data.Length; i++) data[i] *= .95f / peak;
            return data;
        }
        // A short attack, then a fade that reaches silence at the end.
        static float Envelope(float t, float length, float decay)
        {
            float attack = Mathf.Clamp01(t / .004f), tail = Mathf.Clamp01((length - t) / .02f);
            return attack * tail * Mathf.Exp(-t * decay / length);
        }
        static float Sine(float f, float t) => Mathf.Sin(2 * Mathf.PI * f * t);
        static Part Bell(float f, float start, float length, float gain) =>
            new Part(start, length, gain, (t, l) => Envelope(t, l, 5) * (Sine(f, t) + .3f * Sine(f * 2.01f, t) * Mathf.Exp(-t * 18) + .12f * Sine(f * 3.02f, t) * Mathf.Exp(-t * 30)));
        // Rounder and duller than a bell (triangle-like), for the bump.
        static Part Soft(float f, float start, float length, float gain) =>
            new Part(start, length, gain, (t, l) => Envelope(t, l, 4) * (Sine(f, t) + .2f * Sine(f * 3, t) / 3));
        // A tone sliding from one pitch to another.
        static Part Sweep(float from, float to, float start, float length, float gain) =>
            new Part(start, length, gain, (t, l) =>
            {
                float k = t / l, phase = 2 * Mathf.PI * (from * t + (to - from) * t * k * .5f);
                return Envelope(t, l, 3) * Mathf.Sin(phase);
            });
        // Noise that swells and fades, made softer by averaging (a simple low-pass).
        static Part Whoosh(float start, float length, float gain)
        {
            var noise = new float[Mathf.CeilToInt(length * Rate) + 1];
            var random = new System.Random(7); float last = 0;
            for (int i = 0; i < noise.Length; i++) { last += ((float)random.NextDouble() * 2 - 1 - last) * .12f; noise[i] = last; }
            return new Part(start, length, gain * 3, (t, l) => Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / l)) * noise[Mathf.Min(noise.Length - 1, (int)(t * Rate))]);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Senam Kreasi: a senam put together from ready-made moves (docs/53). A teacher or parent picks moves on
    // the editor screen (KreasiStudio), sets how many beats each lasts and the tempo; no coordinates, no video.
    // Every move is a template: key poses of a stick figure in body units, and a rule that tells from the
    // child's pose whether the key pose is reached. Left moves are the right ones mirrored.

    // Joints used by the moves, in PoseResult.joints order. Left/right are the child's own sides; on the
    // mirrored screen the child's left is on the screen-left.
    public enum BodyJoint { Nose, LeftShoulder, RightShoulder, LeftElbow, RightElbow, LeftWrist, RightWrist, LeftHip, RightHip, LeftKnee, RightKnee, LeftAnkle, RightAnkle }

    // Body units: x to the screen-right, y up, origin at the hip centre, 1 = torso length (hip centre to
    // shoulder centre). A child of any size and distance from the camera gives the same numbers.
    public static class KreasiPose
    {
        public const int Joints = 13;
        public static readonly Vector2[] Standing =
        {
            new Vector2(0, 1.45f),
            new Vector2(-.36f, 1), new Vector2(.36f, 1),
            new Vector2(-.42f, .5f), new Vector2(.42f, .5f),
            new Vector2(-.45f, .02f), new Vector2(.45f, .02f),
            new Vector2(-.18f, 0), new Vector2(.18f, 0),
            new Vector2(-.2f, -.72f), new Vector2(.2f, -.72f),
            new Vector2(-.21f, -1.42f), new Vector2(.21f, -1.42f),
        };
        // The same joint on the other side (the nose stays).
        public static int Other(int joint) => joint == 0 ? 0 : joint % 2 == 1 ? joint + 1 : joint - 1;
        public static int Other(BodyJoint joint) => Other((int)joint);
        // The standing pose with some joints moved.
        public static Vector2[] With(params (BodyJoint joint, float x, float y)[] changes)
        {
            var pose = (Vector2[])Standing.Clone();
            foreach (var c in changes) pose[(int)c.joint] = new Vector2(c.x, c.y);
            return pose;
        }
        // Left and right swapped, as in a mirror.
        public static Vector2[] Mirror(Vector2[] pose)
        {
            var m = new Vector2[Joints];
            for (int j = 0; j < Joints; j++) { var p = pose[Other(j)]; m[j] = new Vector2(-p.x, p.y); }
            return m;
        }
        public static Vector2[] Shift(Vector2[] pose, float dy, bool legsToo)
        {
            var m = (Vector2[])pose.Clone();
            for (int j = 0; j < Joints; j++) if (legsToo || j < (int)BodyJoint.LeftKnee) m[j].y += dy;
            return m;
        }
        public static void Lerp(Vector2[] a, Vector2[] b, float k, Vector2[] into)
        {
            for (int j = 0; j < Joints; j++) into[j] = Vector2.LerpUnclamped(a[j], b[j], k);
        }
    }

    // The child's pose in body units: p relative to the current hips and torso (arms, head, knees), b relative
    // to the standing body measured in the calibration (steps, squats, jumps), rise = hip height above standing.
    public sealed class KreasiReading
    {
        public readonly Vector2[] p = new Vector2[KreasiPose.Joints], b = new Vector2[KreasiPose.Joints];
        public readonly bool[] seen = new bool[KreasiPose.Joints];
        public float rise;
        public bool Has(BodyJoint j) => seen[(int)j];
        public bool Has(BodyJoint a, BodyJoint c) => seen[(int)a] && seen[(int)c];
        public Vector2 this[BodyJoint j] => p[(int)j];
        public Vector2 Base(BodyJoint j) => b[(int)j];
        public void MirrorInto(KreasiReading into)
        {
            for (int j = 0; j < KreasiPose.Joints; j++)
            {
                int o = KreasiPose.Other(j);
                into.p[j] = new Vector2(-p[o].x, p[o].y); into.b[j] = new Vector2(-b[o].x, b[o].y); into.seen[j] = seen[o];
            }
            into.rise = rise;
        }
    }

    // The child's standing body, measured while the child keeps still in the guide. Maps body units to the
    // screen and back. Without a pose model the guide drawn on the calibration screen sets the body.
    public sealed class KreasiBody
    {
        public Vector2 Hip = new Vector2(.5f, .42f);
        public float Torso = .27f, Aspect = 4f / 3;
        int samples; Vector2 hipSum; float torsoSum;
        public bool Measured => samples >= 5;
        public void Reset() { samples = 0; hipSum = Vector2.zero; torsoSum = 0; }
        static bool Frame(PoseResult pose, float aspect, out Vector2 hip, out float torso)
        {
            hip = default; torso = 0;
            if (pose == null || !pose.found) return false;
            var s = pose.jointSeen;
            if (!s[PoseResult.Of(BodyJoint.LeftHip)] || !s[PoseResult.Of(BodyJoint.RightHip)] || !s[PoseResult.Of(BodyJoint.LeftShoulder)] || !s[PoseResult.Of(BodyJoint.RightShoulder)]) return false;
            var j = pose.joints;
            hip = (j[PoseResult.Of(BodyJoint.LeftHip)] + j[PoseResult.Of(BodyJoint.RightHip)]) * .5f;
            var shoulder = (j[PoseResult.Of(BodyJoint.LeftShoulder)] + j[PoseResult.Of(BodyJoint.RightShoulder)]) * .5f;
            torso = new Vector2((shoulder.x - hip.x) * aspect, shoulder.y - hip.y).magnitude;
            return torso > .02f;
        }
        public void Add(PoseResult pose, float aspect)
        {
            if (!Frame(pose, aspect, out var hip, out var torso)) return;
            samples++; hipSum += hip; torsoSum += torso;
            Hip = hipSum / samples; Torso = torsoSum / samples; Aspect = aspect;
        }
        public Vector2 ToScreen(Vector2 body) => new Vector2(Hip.x + body.x * Torso / Aspect, Hip.y + body.y * Torso);
        Vector2 FromScreen(Vector2 uv, Vector2 hip, float torso) => new Vector2((uv.x - hip.x) * Aspect / torso, (uv.y - hip.y) / torso);

        // The child's pose in body units; false when the hips and shoulders are not seen.
        public bool Read(PoseResult pose, KreasiReading into)
        {
            if (pose == null || !pose.found) return false;
            bool current = Frame(pose, Aspect, out var hip, out var torso);
            if (!current)
            {
                // Hips or shoulders missing: measure from the standing body.
                if (!pose.jointSeen[PoseResult.Of(BodyJoint.LeftShoulder)] && !pose.jointSeen[PoseResult.Of(BodyJoint.LeftHip)]) return false;
                hip = Hip; torso = Torso;
            }
            for (int j = 0; j < KreasiPose.Joints; j++)
            {
                int k = PoseResult.Of((BodyJoint)j);
                into.seen[j] = pose.jointSeen[k];
                into.p[j] = FromScreen(pose.joints[k], hip, torso);
                into.b[j] = FromScreen(pose.joints[k], Hip, Torso);
            }
            into.rise = current ? (hip.y - Hip.y) / Torso : 0;
            return true;
        }

        // A pose model result for a body pose (tests, and the editor's demo child).
        public void ToPose(Vector2[] body, PoseResult into)
        {
            into.Clear();
            for (int j = 0; j < KreasiPose.Joints; j++) { int k = PoseResult.Of((BodyJoint)j); into.joints[k] = ToScreen(body[j]); into.jointSeen[k] = true; }
            BodyJoint[] limbs = { BodyJoint.LeftWrist, BodyJoint.RightWrist, BodyJoint.LeftAnkle, BodyJoint.RightAnkle };
            for (int i = 0; i < 4; i++) { into.limbs[i] = into.joints[PoseResult.Of(limbs[i])]; into.seen[i] = true; }
            for (int i = 0; i < 6; i++) { into.legs[i] = into.joints[PoseResult.Of(BodyJoint.LeftHip) + i]; into.legSeen[i] = true; }
            into.hips = (into.joints[PoseResult.Of(BodyJoint.LeftHip)] + into.joints[PoseResult.Of(BodyJoint.RightHip)]) * .5f;
            into.found = true;
        }
    }

    // One ready-made move: a cycle of key poses repeated for as many beats as the block lasts.
    public sealed class KreasiMove
    {
        public sealed class Step
        {
            public Vector2[] pose;
            public int beats;
            // Null = a resting pose, nothing to reach. The rule is written for the right side; a mirrored step
            // checks the mirrored reading.
            public Func<KreasiReading, bool> rule;
            public bool mirrored;
            // Joints the move is about: drawn brighter on the guide figure, marked on the child's body, and
            // used with camera motion when there is no pose model.
            public BodyJoint[] active = Array.Empty<BodyJoint>();
            public bool Target => rule != null;
            [ThreadStatic] static KreasiReading flipped;
            public bool Check(KreasiReading r)
            {
                if (rule == null) return false;
                if (!mirrored) return rule(r);
                flipped ??= new KreasiReading(); r.MirrorInto(flipped); return rule(flipped);
            }
            public Step Mirror() => new Step
            {
                pose = KreasiPose.Mirror(pose), beats = beats, rule = rule, mirrored = !mirrored,
                active = Array.ConvertAll(active, j => (BodyJoint)KreasiPose.Other(j)),
            };
        }
        public string id, name, cue;
        public int defaultBeats = 8;
        // A held move (hands on the hips) is one key pose for the whole block.
        public bool hold;
        public Step[] cycle;
        public Step Icon => Array.Find(cycle, s => s.Target) ?? cycle[0];
        public KreasiMove Mirror(string mirrorId, string mirrorName, string mirrorCue) => new KreasiMove
        {
            id = mirrorId, name = mirrorName, cue = mirrorCue, defaultBeats = defaultBeats, hold = hold, cycle = Array.ConvertAll(cycle, s => s.Mirror()),
        };
    }

    // The move templates. Thresholds are in body units; a standing child reaches none of them.
    public static class KreasiMoves
    {
        public static readonly IReadOnlyList<KreasiMove> All = Build();
        static readonly Dictionary<string, KreasiMove> byId = new Dictionary<string, KreasiMove>();
        static readonly Dictionary<string, KreasiMove> mirrored = new Dictionary<string, KreasiMove>();
        public static KreasiMove Find(string id)
        {
            if (byId.Count == 0) foreach (var m in All) byId[m.id] = m;
            return id != null && byId.TryGetValue(id, out var move) ? move : null;
        }
        // The move with left and right swapped: the move of the other side when there is one (angkat-kanan
        // becomes angkat-kiri, with its own name and cue), else the same move mirrored (marching starts with
        // the other leg).
        public static KreasiMove Find(string id, bool mirror)
        {
            var move = Find(id);
            if (!mirror || move == null) return move;
            var other = id.Contains("kanan") ? Find(id.Replace("kanan", "kiri")) : id.Contains("kiri") ? Find(id.Replace("kiri", "kanan")) : null;
            if (other != null) return other;
            if (!mirrored.TryGetValue(id, out var m)) mirrored[id] = m = move.Mirror(id + "-cermin", move.name, move.cue);
            return m;
        }

        static KreasiMove.Step Rest(int beats, Vector2[] pose = null) => new KreasiMove.Step { pose = pose ?? KreasiPose.Standing, beats = beats };
        static KreasiMove.Step Pose(int beats, Vector2[] pose, Func<KreasiReading, bool> rule, params BodyJoint[] active) =>
            new KreasiMove.Step { pose = pose, beats = beats, rule = rule, active = active };
        static KreasiMove Move(string id, string name, string cue, int beats, params KreasiMove.Step[] cycle) =>
            new KreasiMove { id = id, name = name, cue = cue, defaultBeats = beats, cycle = cycle };

        // Rules (right side). Hand up: wrist at least head high.
        public static bool HandUp(KreasiReading r) => r.Has(BodyJoint.RightWrist) && r[BodyJoint.RightWrist].y > 1.35f;
        static bool BothUp(KreasiReading r) => HandUp(r) && r.Has(BodyJoint.LeftWrist) && r[BodyJoint.LeftWrist].y > 1.35f;
        static bool Out(KreasiReading r, BodyJoint wrist, float side) =>
            r.Has(wrist) && r[wrist].x * side > .95f && r[wrist].y > .5f && r[wrist].y < 1.5f;
        static bool Spread(KreasiReading r) => Out(r, BodyJoint.RightWrist, 1) && Out(r, BodyJoint.LeftWrist, -1);
        static bool OnHip(KreasiReading r, BodyJoint wrist, BodyJoint elbow)
        {
            if (!r.Has(wrist, elbow)) return false;
            var w = r[wrist]; var e = r[elbow];
            // Elbows clearly out to the sides (hanging arms have the elbow just inside the wrist).
            return w.y > -.35f && w.y < .5f && Mathf.Abs(w.x) > .12f && Mathf.Abs(w.x) < .75f && Mathf.Abs(e.x) > Mathf.Abs(w.x) + .18f;
        }
        static bool Hips(KreasiReading r) => OnHip(r, BodyJoint.LeftWrist, BodyJoint.LeftElbow) && OnHip(r, BodyJoint.RightWrist, BodyJoint.RightElbow);
        static bool Clap(KreasiReading r) =>
            r.Has(BodyJoint.LeftWrist, BodyJoint.RightWrist) && Vector2.Distance(r[BodyJoint.LeftWrist], r[BodyJoint.RightWrist]) < .3f && r[BodyJoint.RightWrist].y > .3f;
        // Right knee (or, if the knees are not seen, the right ankle) higher than the other one.
        static Func<KreasiReading, bool> Knee(float lift) => r =>
            r.Has(BodyJoint.RightKnee, BodyJoint.LeftKnee) ? r[BodyJoint.RightKnee].y - r[BodyJoint.LeftKnee].y > lift
            : r.Has(BodyJoint.RightAnkle, BodyJoint.LeftAnkle) && r[BodyJoint.RightAnkle].y - r[BodyJoint.LeftAnkle].y > lift * 1.2f;
        // Marching: either knee up, or either foot up, whichever side. Children copying the guide often lift
        // the other leg (like a mirror), and the model can swap left and right legs; the knees can also be
        // read badly under loose trousers while the feet are clear.
        static Func<KreasiReading, bool> EitherKnee(float lift) => r =>
            (r.Has(BodyJoint.RightKnee, BodyJoint.LeftKnee) && Mathf.Abs(r[BodyJoint.RightKnee].y - r[BodyJoint.LeftKnee].y) > lift)
            || (r.Has(BodyJoint.RightAnkle, BodyJoint.LeftAnkle) && Mathf.Abs(r[BodyJoint.RightAnkle].y - r[BodyJoint.LeftAnkle].y) > lift * 1.2f);
        // Step out: the right ankle well to the right of where the child stood.
        static bool StepOut(KreasiReading r) => r.Has(BodyJoint.RightAnkle) && r.Base(BodyJoint.RightAnkle).x > .55f;
        static bool Squat(KreasiReading r) => r.rise < -.3f;
        static bool Jump(KreasiReading r) =>
            r.rise > .18f && (!r.Has(BodyJoint.LeftAnkle, BodyJoint.RightAnkle) || (r.Base(BodyJoint.LeftAnkle).y + r.Base(BodyJoint.RightAnkle).y) * .5f > KreasiPose.Standing[(int)BodyJoint.LeftAnkle].y + .1f);
        // Head turned to the right: the nose moves right of the shoulder centre.
        static bool Turn(KreasiReading r) =>
            r.Has(BodyJoint.Nose) && r.Has(BodyJoint.LeftShoulder, BodyJoint.RightShoulder) && r[BodyJoint.Nose].x - (r[BodyJoint.LeftShoulder].x + r[BodyJoint.RightShoulder].x) * .5f > .16f;

        static List<KreasiMove> Build()
        {
            const BodyJoint LW = BodyJoint.LeftWrist, RW = BodyJoint.RightWrist, LE = BodyJoint.LeftElbow, RE = BodyJoint.RightElbow;
            const BodyJoint LK = BodyJoint.LeftKnee, RK = BodyJoint.RightKnee, LA = BodyJoint.LeftAnkle, RA = BodyJoint.RightAnkle;
            var upRight = KreasiPose.With((RE, .48f, 1.48f), (RW, .5f, 1.98f));
            var upBoth = KreasiPose.With((RE, .48f, 1.48f), (RW, .5f, 1.98f), (LE, -.48f, 1.48f), (LW, -.5f, 1.98f));
            var spread = KreasiPose.With((RE, .85f, 1.02f), (RW, 1.35f, 1.05f), (LE, -.85f, 1.02f), (LW, -1.35f, 1.05f));
            var hips = KreasiPose.With((RE, .72f, .5f), (RW, .32f, .12f), (LE, -.72f, .5f), (LW, -.32f, .12f));
            var clap = KreasiPose.With((RE, .4f, .65f), (RW, .04f, 1), (LE, -.4f, .65f), (LW, -.04f, 1));
            var open = KreasiPose.With((RE, .5f, .7f), (RW, .55f, 1), (LE, -.5f, .7f), (LW, -.55f, 1));
            var knee = KreasiPose.With((RK, .24f, -.2f), (RA, .26f, -.85f));
            var march = KreasiPose.With((RK, .22f, -.38f), (RA, .24f, -1.05f), (LE, -.45f, .55f), (LW, -.3f, .35f));
            var step = KreasiPose.With((RK, .45f, -.7f), (RA, .72f, -1.4f), (RE, .6f, .6f), (RW, .8f, .3f));
            var squat = KreasiPose.Shift(KreasiPose.With((RE, .42f, .75f), (RW, .32f, .72f), (LE, -.42f, .75f), (LW, -.32f, .72f)), -.55f, false);
            squat[(int)BodyJoint.LeftKnee] = new Vector2(-.42f, -.62f); squat[(int)BodyJoint.RightKnee] = new Vector2(.42f, -.62f);
            var jump = KreasiPose.Shift(upBoth, .35f, true);
            var turn = KreasiPose.With((BodyJoint.Nose, .26f, 1.42f));

            var upR = Move("angkat-kanan", "Angkat tangan kanan", "Angkat tangan kanan!", 8, Pose(2, upRight, HandUp, RW), Rest(2));
            var kneeR = Move("lutut-kanan", "Angkat lutut kanan", "Angkat lutut kanan!", 8, Pose(2, knee, Knee(.28f), RK), Rest(2));
            var stepR = Move("langkah-kanan", "Langkah ke kanan", "Langkah ke kanan!", 8, Pose(2, step, StepOut, RA), Rest(2));
            var turnR = Move("tengok-kanan", "Tengok kanan", "Tengok ke kanan!", 4, Pose(2, turn, Turn, BodyJoint.Nose), Rest(2));
            var marchR = Pose(1, march, EitherKnee(.2f), RK);
            var all = new List<KreasiMove>
            {
                Move("angkat-dua", "Angkat dua tangan", "Angkat tangan ke atas!", 8, Pose(2, upBoth, BothUp, LW, RW), Rest(2)),
                upR, upR.Mirror("angkat-kiri", "Angkat tangan kiri", "Angkat tangan kiri!"),
                Move("rentang", "Rentangkan tangan", "Rentangkan tangan!", 8, Pose(2, spread, Spread, LW, RW), Rest(2)),
                new KreasiMove { id = "pinggang", name = "Tangan di pinggang", cue = "Tangan di pinggang!", defaultBeats = 4, hold = true, cycle = new[] { Pose(4, hips, Hips, LE, RE) } },
                Move("tepuk", "Tepuk tangan", "Tepuk tangan!", 8, Pose(1, clap, Clap, LW, RW), Rest(1, open)),
                kneeR, kneeR.Mirror("lutut-kiri", "Angkat lutut kiri", "Angkat lutut kiri!"),
                Move("jalan", "Jalan di tempat", "Jalan di tempat!", 8, marchR.Mirror(), marchR),
                stepR, stepR.Mirror("langkah-kiri", "Langkah ke kiri", "Langkah ke kiri!"),
                Move("jongkok", "Jongkok", "Jongkok!", 8, Pose(2, squat, Squat, BodyJoint.Nose), Rest(2)),
                Move("lompat", "Lompat", "Lompat!", 4, Pose(1, jump, Jump, BodyJoint.Nose, LW, RW), Rest(1)),
                turnR, turnR.Mirror("tengok-kiri", "Tengok kiri", "Tengok ke kiri!"),
            };
            return all;
        }
    }

    // A senam made on the editor screen. Saved as JSON (KreasiLibrary).
    // One clip on the editor's timeline. Every setting added after the first version is 0 / false by default,
    // so senam saved before them play as they did: smooth transition of the usual length, normal speed, not
    // mirrored, no pause.
    [Serializable] public sealed class KreasiBlock
    {
        // How the figure moves into the clip's first pose.
        public const int Smooth = 0, Quick = 1, Cut = 2;
        public static readonly string[] TransitionNames = { "Halus", "Cepat", "Langsung" };
        // How fast the move's cycle goes inside the clip (the clip's length stays the same).
        public const int Slow = -1, Normal = 0, Fast = 1;
        public static readonly string[] SpeedNames = { "Lambat", "Normal", "Cepat" };
        public const float SmoothTime = .45f, QuickTime = .2f, MinFade = .1f, MaxFade = 1.2f;
        public string move;
        public int beats;
        public int transition;
        // Seconds the transition takes; 0 = the usual length for its kind.
        public float fade;
        public int speed;
        // Left and right swapped (a right move becomes the left one).
        public bool mirror;
        // Standing seconds after the move.
        public float pause;
        public KreasiBlock() { }
        public KreasiBlock(string move, int beats) { this.move = move; this.beats = beats; }
        public KreasiBlock Copy() => (KreasiBlock)MemberwiseClone();
        public float FadeSeconds => transition == Cut ? 0 : fade > 0 ? Mathf.Clamp(fade, MinFade, MaxFade) : transition == Quick ? QuickTime : SmoothTime;
        public float SpeedFactor => speed < 0 ? .5f : speed > 0 ? 2 : 1;
        public KreasiMove Move => KreasiMoves.Find(move, mirror);
    }
    [Serializable] public sealed class KreasiRoutine
    {
        public const int MinTempo = 60, MaxTempo = 130, MinBeats = 2, MaxBeats = 16;
        // A pause after a clip: up to half a minute of standing and breathing.
        public const float MaxPause = 30;
        public static readonly float[] PauseSteps = { 0, 1, 2, 3, 5, 10, 15, 20, 25, 30 };
        public string id = "";
        public string name = "Senam Baru";
        public int bpm = 90;
        public List<KreasiBlock> blocks = new List<KreasiBlock>();
        public bool IsExample => id != null && id.StartsWith(KreasiLibrary.ExamplePrefix);
        public KreasiRoutine Copy() => JsonUtility.FromJson<KreasiRoutine>(JsonUtility.ToJson(this));
        public static string Clock(float seconds) { int s = Mathf.RoundToInt(seconds); return $"{s / 60}:{s % 60:00}"; }
    }

    // When each key pose of a senam comes. Built from a routine; the guide figure and the judge read it.
    public sealed class KreasiTimeline
    {
        // Standing time before the first move, and after the last. A key pose lasts at least MinStep seconds,
        // however fast the clip is set, so a child can still reach it.
        public const float Lead = 1.5f, Tail = 1, MaxTransition = .45f, MinStep = .35f;
        public sealed class Entry
        {
            public int block;
            public KreasiMove move;
            public KreasiMove.Step step;
            public float start, end;
            public Vector2[] from;
            // The clip's transition, on its first key pose; -1 = the usual short move between poses.
            public float fade = -1;
            public int curve;
            // The standing pause after a clip's move.
            public bool pause;
            public float Transition => fade >= 0 ? Mathf.Min(fade, (end - start) * .8f) : Mathf.Min(MaxTransition, (end - start) * .5f);
            public float Reached => start + Transition;
            // How far the figure has moved from the last pose to this one (0..1).
            public float Blend(float time)
            {
                float length = Transition;
                if (length < 1e-3f) return 1;
                float k = Mathf.Clamp01((time - start) / length);
                return curve == KreasiBlock.Quick ? 1 - (1 - k) * (1 - k) : Mathf.SmoothStep(0, 1, k);
            }
        }
        public readonly List<Entry> Entries = new List<Entry>();
        // BlockStarts has one more item than the clips: the end of the last one. MoveEnds: where each clip's
        // move ends and its pause begins.
        public readonly List<float> BlockStarts = new List<float>(), MoveEnds = new List<float>();
        public readonly float Beat, Duration;
        public int Targets { get; }
        public KreasiTimeline(KreasiRoutine routine)
        {
            Beat = 60f / Mathf.Clamp(routine.bpm, KreasiRoutine.MinTempo, KreasiRoutine.MaxTempo);
            float t = Lead; var last = KreasiPose.Standing;
            for (int b = 0; b < routine.blocks.Count; b++)
            {
                BlockStarts.Add(t);
                var block = routine.blocks[b];
                var move = block.Move;
                float end = t + Mathf.Clamp(block.beats, KreasiRoutine.MinBeats, KreasiRoutine.MaxBeats) * Beat;
                if (move == null) t = end;
                bool first = true;
                for (int i = 0; move != null && t < end - 1e-4f; i = (i + 1) % move.cycle.Length)
                {
                    var step = move.cycle[i];
                    float length = move.hold ? end - t : Mathf.Min(Mathf.Max(MinStep, step.beats * Beat / block.SpeedFactor), end - t);
                    // No sliver of a step at the end of the clip: the last step takes it.
                    if (end - t - length < MinStep) length = end - t;
                    var e = new Entry { block = b, move = move, step = step, start = t, end = t + length, from = last };
                    if (first) { e.fade = block.FadeSeconds; e.curve = block.transition; first = false; }
                    Entries.Add(e);
                    if (step.Target) Targets++;
                    t += length; last = step.pose;
                }
                MoveEnds.Add(t);
                float pause = Mathf.Clamp(block.pause, 0, KreasiRoutine.MaxPause);
                if (pause <= 0) continue;
                Entries.Add(new Entry { block = b, pause = true, step = new KreasiMove.Step { pose = KreasiPose.Standing, beats = Mathf.Max(1, Mathf.RoundToInt(pause / Beat)) }, start = t, end = t + pause, from = last });
                t += pause; last = KreasiPose.Standing;
            }
            BlockStarts.Add(t);
            // Back to standing at the end.
            Entries.Add(new Entry { block = -1, step = new KreasiMove.Step { pose = KreasiPose.Standing, beats = 1 }, start = t, end = t + Tail, from = last });
            Duration = t + Tail;
        }
        public int BlockAt(float time)
        {
            for (int b = 0; b < BlockStarts.Count - 1; b++) if (time >= BlockStarts[b] && time < BlockStarts[b + 1]) return b;
            return -1;
        }
        public int EntryAt(float time)
        {
            for (int i = 0; i < Entries.Count; i++) if (time < Entries[i].end) return time >= Entries[i].start ? i : -1;
            return -1;
        }
        // The guide figure's pose: it moves smoothly into each key pose and holds it.
        public void PoseAt(float time, Vector2[] into)
        {
            int i = EntryAt(time);
            if (i < 0) { Array.Copy(time < Lead || Entries.Count == 0 ? KreasiPose.Standing : Entries[Entries.Count - 1].step.pose, into, KreasiPose.Joints); return; }
            var e = Entries[i];
            KreasiPose.Lerp(e.from, e.step.pose, e.Blend(time), into);
        }
        // In the standing pause after clip b's move.
        public bool Paused(float time, int b) => b >= 0 && b < MoveEnds.Count && time >= MoveEnds[b];
        // The time to show a clip on the preview: its first key pose, reached.
        public float ShowTime(int b)
        {
            foreach (var e in Entries) if (e.block == b && !e.pause) return Mathf.Min(e.Reached + .05f, e.end - .01f);
            return b >= 0 && b < BlockStarts.Count ? BlockStarts[b] : 0;
        }
    }

    // Saved senam (one JSON file each in the app's data folder) and the built-in examples.
    public static class KreasiLibrary
    {
        public const string ExamplePrefix = "contoh-";
        static string folder;
        // Tests point this somewhere else.
        public static string Folder { get => folder ??= Path.Combine(Application.persistentDataPath, "senam-kreasi"); set => folder = value; }
        static KreasiRoutine Make(string id, string name, int bpm, params (string move, int beats)[] blocks)
        {
            var r = new KreasiRoutine { id = ExamplePrefix + id, name = name, bpm = bpm };
            foreach (var b in blocks) r.blocks.Add(new KreasiBlock(b.move, b.beats));
            return r;
        }
        public static List<KreasiRoutine> Examples() => new List<KreasiRoutine>
        {
            Make("pagi", "Senam Pagi", 90, ("angkat-dua", 8), ("rentang", 8), ("pinggang", 4), ("tengok-kanan", 4), ("tengok-kiri", 4),
                ("jalan", 8), ("lutut-kanan", 8), ("lutut-kiri", 8), ("tepuk", 8), ("angkat-dua", 8)),
            Make("lompat", "Senam Lompat", 100, ("jalan", 8), ("langkah-kanan", 8), ("langkah-kiri", 8), ("jongkok", 8), ("lompat", 4),
                ("lompat", 4), ("angkat-kanan", 8), ("angkat-kiri", 8), ("tepuk", 8)),
        };
        public static List<KreasiRoutine> Saved()
        {
            var list = new List<KreasiRoutine>();
            if (!Directory.Exists(Folder)) return list;
            foreach (var file in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    var r = JsonUtility.FromJson<KreasiRoutine>(File.ReadAllText(file));
                    if (r == null) continue;
                    r.id = Path.GetFileNameWithoutExtension(file); r.blocks ??= new List<KreasiBlock>(); list.Add(r);
                }
                catch (Exception e) { Debug.LogWarning("Senam Kreasi not read: " + file + ": " + e.Message); }
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
        public static List<KreasiRoutine> All() { var list = Saved(); list.InsertRange(0, Examples()); return list; }
        // A new senam, or a changed example, gets its own file; returns false if it could not be written.
        public static bool Save(KreasiRoutine r)
        {
            try
            {
                if (string.IsNullOrEmpty(r.id) || r.IsExample) r.id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                if (string.IsNullOrWhiteSpace(r.name)) r.name = "Senam Baru";
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, r.id + ".json"), JsonUtility.ToJson(r, true));
                return true;
            }
            catch (Exception e) { Debug.LogWarning("Senam Kreasi not saved: " + e.Message); return false; }
        }
        public static void Delete(KreasiRoutine r)
        {
            if (r.IsExample || string.IsNullOrEmpty(r.id)) return;
            var path = Path.Combine(Folder, r.id + ".json");
            if (File.Exists(path)) File.Delete(path);
        }
    }

    // Stick figure of a body pose. Fit mode: the whole figure fills the rectangle (guide, previews, icons).
    // With a body set, joints land where that body is on the screen (the see-through shadow on the child).
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class KreasiFigure : MaskableGraphic
    {
        public float thickness = .13f;
        public Color highlight = new Color(1, .82f, .25f);
        public KreasiBody body;
        readonly Vector2[] points = new Vector2[KreasiPose.Joints];
        readonly bool[] bright = new bool[KreasiPose.Joints];
        bool hasPose;
        static readonly int[] Bones = { 1, 2, 1, 3, 3, 5, 2, 4, 4, 6, 7, 8, 7, 9, 9, 11, 8, 10, 10, 12 };
        public void SetPose(Vector2[] pose, BodyJoint[] active = null)
        {
            Array.Copy(pose, points, KreasiPose.Joints); Array.Clear(bright, 0, bright.Length);
            // A bright joint lights its whole limb.
            if (active != null)
                foreach (var j in active)
                {
                    int i = (int)j; bright[i] = true;
                    if (i == 0) continue;
                    int first = (i <= 6 ? 1 : 7) + (i % 2 == 1 ? 0 : 1);
                    for (int k = first; k <= first + 4; k += 2) bright[k] = true;
                }
            hasPose = true; SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (!hasPose) return;
            var r = rectTransform.rect;
            float unit;
            Func<Vector2, Vector2> place;
            if (body != null)
            {
                unit = body.Torso * r.height;
                place = p => { var uv = body.ToScreen(p); return new Vector2(r.xMin + uv.x * r.width, r.yMin + uv.y * r.height); };
            }
            else
            {
                // Body units from -1.6 (feet) to 2.35 (hands up while jumping) and +-1.6 across.
                unit = Mathf.Min(r.height / 3.95f, r.width / 3.2f);
                float x0 = r.center.x, y0 = r.center.y - (2.35f - 1.6f) * .5f * unit;
                place = p => new Vector2(x0 + p.x * unit, y0 + p.y * unit);
            }
            float width = Mathf.Max(2, thickness * unit);
            Vector2 P(int j) => place(points[j]);
            // The shoulder and hip lines stay plain.
            Color C(int a, int b) => b != a + 1 && bright[a] && bright[b] ? highlight : color;
            for (int i = 0; i < Bones.Length; i += 2) Line(vh, P(Bones[i]), P(Bones[i + 1]), width, C(Bones[i], Bones[i + 1]));
            var neck = (P(1) + P(2)) * .5f; var hip = (P(7) + P(8)) * .5f;
            Line(vh, neck, hip, width * 1.15f, color);
            Line(vh, neck, P(0), width * .8f, bright[0] ? highlight : color);
            Disc(vh, P(0), Mathf.Max(width * 1.4f, .24f * unit), bright[0] ? highlight : color);
            foreach (int j in new[] { 5, 6, 11, 12 }) Disc(vh, P(j), width * .85f, bright[j] ? highlight : color);
        }
        static void Line(VertexHelper vh, Vector2 a, Vector2 b, float width, Color c)
        {
            var d = b - a; if (d.sqrMagnitude < 1e-4f) return;
            var n = new Vector2(-d.y, d.x).normalized * width * .5f;
            int i = vh.currentVertCount;
            vh.AddVert(a - n, c, Vector4.zero); vh.AddVert(a + n, c, Vector4.zero); vh.AddVert(b + n, c, Vector4.zero); vh.AddVert(b - n, c, Vector4.zero);
            vh.AddTriangle(i, i + 1, i + 2); vh.AddTriangle(i, i + 2, i + 3);
            Disc(vh, a, width * .5f, c); Disc(vh, b, width * .5f, c);
        }
        static void Disc(VertexHelper vh, Vector2 centre, float radius, Color c)
        {
            const int Sides = 16;
            int first = vh.currentVertCount;
            vh.AddVert(centre, c, Vector4.zero);
            for (int s = 0; s <= Sides; s++)
            {
                float a = s * Mathf.PI * 2 / Sides;
                vh.AddVert(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, c, Vector4.zero);
                if (s > 0) vh.AddTriangle(first, first + s, first + s + 1);
            }
        }
        public static KreasiFigure Create(Transform parent, string name, Color color, float thickness = .13f)
        {
            var f = UiKit.Rect(name, parent).gameObject.AddComponent<KreasiFigure>();
            f.color = color; f.thickness = thickness; f.raycastTarget = false; return f;
        }
    }
}

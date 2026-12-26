using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace FamilyAdventure.Presentation
{
    // Rekam Gerakan: a teacher wearing coloured gloves and socks moves in front of the camera; the moves
    // become a level block. Stepping into a side lane sends rocks to the other lanes, a jump sends a log, a
    // duck sends a hanging rock, a hand held out (up or to the side) becomes a star for the hands and a foot
    // put out to the side a star for the feet. The child plays it with the pose model as usual; the colours
    // only make the teacher's recording easy to read.

    // One thing that happened in a recording. Stars keep where the hand or foot was in body units (see
    // BodyFrame), so they fit a child of any size; rocks keep the free lane.
    [Serializable] public sealed class RecordedEvent
    {
        // Clap: both hands meet in front of the body (a star the child claps on). Step: one foot lifted, as in
        // marching on the spot (a star low beside the body the child lifts a foot to).
        public const int HandStar = 0, FootStar = 1, Rocks = 2, Jump = 3, Duck = 4, Clap = 5, Step = 6;
        public int type;
        // Seconds from the start of the recording.
        public float t;
        public float x, y;
        public int lane;
        public RecordedEvent() { }
        public RecordedEvent(int type, float t, float x = 0, float y = 0, int lane = 1) { this.type = type; this.t = t; this.x = x; this.y = y; this.lane = lane; }
    }

    [Serializable] public sealed class MotionRecording
    {
        public string id = "";
        public string name = "Gerakanku";
        // Seconds recorded.
        public float duration = 20;
        public List<RecordedEvent> events = new List<RecordedEvent>();
        // Things arrive this long after the game starts sending them, so the first move has time to come.
        public const float Lead = 3.5f;
        // Mudah plays the recording slower than it was made, Sulit as it was made.
        public static float Speed(int difficulty) => difficulty <= 0 ? .7f : difficulty >= 2 ? 1f : .85f;
        // Breathing room while playing: a move never reaches the child sooner than Gap seconds after the one before
        // (Mudah, Sedang, Sulit), and MoveRest more around a dodge (step, jump, duck), so the child can finish one move
        // and get ready for the next. Moves the teacher made within Together seconds (both hands at once) stay
        // together. Where the teacher left more time, the recording's own tempo is kept.
        public static float Gap(int difficulty) => difficulty <= 0 ? 2f : difficulty >= 2 ? 1.1f : 1.5f;
        public const float MoveRest = .6f, Together = .3f;
        static bool Dodge(RecordedEvent e) => e.type == RecordedEvent.Rocks || e.type == RecordedEvent.Jump || e.type == RecordedEvent.Duck;
        // When each move reaches the child (seconds of play, the lead included), in the order they were made.
        public List<(float arrive, RecordedEvent e)> Schedule(int difficulty)
        {
            var sorted = new List<RecordedEvent>(events);
            sorted.Sort((a, b) => a.t.CompareTo(b.t));
            var plan = new List<(float, RecordedEvent)>(sorted.Count);
            float speed = Speed(difficulty), gap = Gap(difficulty), last = float.NegativeInfinity;
            RecordedEvent before = null;
            foreach (var e in sorted)
            {
                float arrive = e.t / speed + Lead;
                if (before != null)
                {
                    float made = e.t - before.t;
                    if (made < Together && !Dodge(e) && !Dodge(before)) arrive = last + made / speed;
                    else arrive = Mathf.Max(arrive, last + gap + (Dodge(e) || Dodge(before) ? MoveRest : 0f));
                }
                plan.Add((arrive, e)); last = arrive; before = e;
            }
            return plan;
        }
        public float PlayLength(int difficulty)
        {
            var plan = Schedule(difficulty);
            float end = duration / Speed(difficulty) + Lead;
            if (plan.Count > 0) end = Mathf.Max(end, plan[plan.Count - 1].arrive);
            return end + 1.5f;
        }
        public int Count(int type) { int n = 0; foreach (var e in events) if (e.type == type) n++; return n; }
        public string Summary()
        {
            var parts = new List<string>();
            void Part(int type, string what) { int n = Count(type); if (n > 0) parts.Add(n + " " + what); }
            Part(RecordedEvent.HandStar, "bintang tangan"); Part(RecordedEvent.FootStar, "bintang kaki");
            Part(RecordedEvent.Clap, "tepuk tangan"); Part(RecordedEvent.Step, "angkat kaki");
            Part(RecordedEvent.Rocks, "geser"); Part(RecordedEvent.Jump, "lompat"); Part(RecordedEvent.Duck, "merunduk");
            return parts.Count > 0 ? string.Join(", ", parts) : "belum ada gerakan";
        }
    }

    // Recordings, one JSON file each beside the levels.
    public static class RecordingLibrary
    {
        public static string Folder => Path.Combine(LevelLibrary.Folder, "rekaman");
        public static MotionRecording Load(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var file = Path.Combine(Folder, id + ".json");
            if (!File.Exists(file)) return null;
            try
            {
                var r = JsonUtility.FromJson<MotionRecording>(File.ReadAllText(file));
                if (r == null) return null;
                r.id = id; r.events ??= new List<RecordedEvent>();
                return r;
            }
            catch (Exception e) { Debug.LogWarning("Recording not read: " + file + ": " + e.Message); return null; }
        }
        // Newest first.
        public static List<MotionRecording> Saved()
        {
            var list = new List<MotionRecording>();
            if (!Directory.Exists(Folder)) return list;
            foreach (var file in Directory.GetFiles(Folder, "*.json")) { var r = Load(Path.GetFileNameWithoutExtension(file)); if (r != null) list.Add(r); }
            list.Sort((a, b) => string.CompareOrdinal(b.id, a.id));
            return list;
        }
        public static bool Save(MotionRecording r)
        {
            try
            {
                if (string.IsNullOrEmpty(r.id)) r.id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                if (string.IsNullOrWhiteSpace(r.name)) r.name = "Gerakanku";
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, r.id + ".json"), JsonUtility.ToJson(r, true));
                return true;
            }
            catch (Exception e) { Debug.LogWarning("Recording not saved: " + e.Message); return false; }
        }
        public static void Delete(MotionRecording r)
        {
            if (r == null || string.IsNullOrEmpty(r.id)) return;
            var file = Path.Combine(Folder, r.id + ".json");
            if (File.Exists(file)) File.Delete(file);
        }
    }

    // A body measured while standing in the guide with the arms spread: the middle (cx), the floor (feet)
    // and the height of the spread hands above the floor. Body units put the middle of the floor at 0 and the
    // spread hands at height 1, so a teacher's reach fits a small child. Screen x is stretched by the camera's
    // aspect, which body units take out.
    [Serializable] public struct BodyFrame
    {
        public float cx, floor, height, aspect;
        // Distance between the feet when standing, in body units.
        public float stance;
        // A child standing in the guide's drawing: hands at the ends of its arms, feet at its bottom.
        public static BodyFrame Guide(float aspect) => new BodyFrame { cx = .5f, floor = .08f, height = MotionGame.BodyZone.yMax - .235f - .08f, aspect = aspect, stance = .15f };
        public bool Valid => height > .05f && aspect > 0;
        public Vector2 ToBody(Vector2 uv) => new Vector2((uv.x - cx) * aspect / height, (uv.y - floor) / height);
        public Vector2 ToScreen(Vector2 body) => new Vector2(cx + body.x * height / aspect, floor + body.y * height);
        public float Across(float du) => du * aspect / height;
    }

    // Where the gloves and socks were in one camera frame (mirrored screen space like the motion grid), and
    // the pose model's nose and hips when it runs. NaN = not seen.
    public sealed class MarkerSample
    {
        public float t;
        public readonly List<Vector2> hands = new List<Vector2>(2), feet = new List<Vector2>(2);
        // The pose model's hands and feet at the same moment (for choosing the blobs, and the diagnosis).
        public readonly List<Vector2> poseHands = new List<Vector2>(2), poseFeet = new List<Vector2>(2);
        public float nose = float.NaN, hipX = float.NaN, hipY = float.NaN;
        public MarkerSample Copy(float time)
        {
            var s = new MarkerSample { t = time, nose = nose, hipX = hipX, hipY = hipY };
            s.hands.AddRange(hands); s.feet.AddRange(feet); s.poseHands.AddRange(poseHands); s.poseFeet.AddRange(poseFeet);
            return s;
        }
    }

    // Finds the gloves and the socks by colour: the frame is shrunk to 80 x 60, each pixel near the glove or
    // sock hue (and coloured enough: not grey, skin or dark) is marked, touching marks form a blob, and the two
    // biggest blobs of each colour are the two hands and the two feet.
    public sealed class ColorTracker
    {
        public const int Width = 80, Height = 60, MinArea = 3;
        // Colours a teacher can choose for the gloves and socks (hue in degrees). The chosen hue is looked for;
        // the calibration only fits it to the room's light (within LearnReach of it).
        public static readonly (string name, float hue)[] Colours =
        {
            ("Merah", 0), ("Oranye", 28), ("Kuning", 55), ("Hijau", 125), ("Biru", 220), ("Ungu", 280), ("Merah muda", 330),
        };
        public const float LearnReach = 25;
        public static int ColourIndex(string name) { for (int i = 0; i < Colours.Length; i++) if (Colours[i].name == name) return i; return -1; }
        // Chosen colours are kept between sessions; yellow gloves and blue socks unless chosen otherwise.
        public const string GloveKey = "rekam-gerakan/sarung-tangan", SockKey = "rekam-gerakan/kaus-kaki";
        public static string GloveColour { get => Valid(PlayerPrefs.GetString(GloveKey, "Kuning"), "Kuning"); set { PlayerPrefs.SetString(GloveKey, value); PlayerPrefs.Save(); } }
        public static string SockColour { get => Valid(PlayerPrefs.GetString(SockKey, "Biru"), "Biru"); set { PlayerPrefs.SetString(SockKey, value); PlayerPrefs.Save(); } }
        static string Valid(string name, string fallback) => ColourIndex(name) >= 0 ? name : fallback;
        public static float Hue(string name) { int i = ColourIndex(name); return i >= 0 ? Colours[i].hue : 0; }
        // The colours looked for (set by the recorder from the teacher's choice).
        public const float BlueHue = 220, GreenHue = 125, YellowHue = 55;
        public float GloveHue = YellowHue, SockHue = BlueHue, Tolerance = 22, MinValue = .25f;
        // How coloured a pixel must be to count, for each colour (the calibration fits them to the room: a
        // camera can show a yellow glove pale). Grey walls and skin stay under it.
        public const float DefaultSaturation = .25f;
        public float GloveSaturation = DefaultSaturation, SockSaturation = DefaultSaturation;
        public readonly List<Vector2> Gloves = new List<Vector2>(2), Socks = new List<Vector2>(2);
        // Every blob of each colour, biggest first (area in cells of the 80 x 60 grid), for choosing by place.
        public readonly List<(Vector2 at, int area)> GloveBlobs = new List<(Vector2, int)>(), SockBlobs = new List<(Vector2, int)>();
        // Which grid cells matched (1 glove, 2 sock), for the diagnosis pictures.
        public byte[] Mask => mask;
        readonly byte[] mask = new byte[Width * Height];
        readonly bool[] done = new bool[Width * Height];
        readonly int[] stack = new int[Width * Height];
        readonly List<(int area, Vector2 at)> blobs = new List<(int, Vector2)>();

        public static void Hsv(Color32 c, out float hue, out float saturation, out float value)
        {
            float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f;
            float max = Mathf.Max(r, Mathf.Max(g, b)), min = Mathf.Min(r, Mathf.Min(g, b)), d = max - min;
            value = max; saturation = max > 0 ? d / max : 0; hue = 0;
            if (d <= 0) return;
            if (max == r) hue = 60 * ((g - b) / d);
            else if (max == g) hue = 60 * ((b - r) / d + 2);
            else hue = 60 * ((r - g) / d + 4);
            if (hue < 0) hue += 360;
        }
        public static float HueDistance(float a, float b) { float d = Mathf.Abs(a - b) % 360; return d > 180 ? 360 - d : d; }

        public void Find(Color32[] pixels, int width, int height)
        {
            Gloves.Clear(); Socks.Clear(); GloveBlobs.Clear(); SockBlobs.Clear();
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    var c = pixels[(y * height / Height) * width + x * width / Width];
                    Hsv(c, out float hue, out float s, out float v);
                    byte m = 0;
                    if (v >= MinValue)
                    {
                        if (s >= GloveSaturation && HueDistance(hue, GloveHue) <= Tolerance) m = 1;
                        else if (s >= SockSaturation && HueDistance(hue, SockHue) <= Tolerance) m = 2;
                    }
                    mask[y * Width + x] = m;
                }
            Blobs(1, Gloves, GloveBlobs); Blobs(2, Socks, SockBlobs);
        }
        void Blobs(byte colour, List<Vector2> into, List<(Vector2 at, int area)> all)
        {
            Array.Clear(done, 0, done.Length); blobs.Clear();
            for (int i = 0; i < mask.Length; i++)
            {
                if (mask[i] != colour || done[i]) continue;
                int top = 0, area = 0; float sx = 0, sy = 0;
                stack[top++] = i; done[i] = true;
                while (top > 0)
                {
                    int p = stack[--top], px = p % Width, py = p / Width;
                    area++; sx += px; sy += py;
                    if (px > 0) Push(p - 1); if (px < Width - 1) Push(p + 1);
                    if (py > 0) Push(p - Width); if (py < Height - 1) Push(p + Width);
                }
                // Mirrored like the camera picture on the screen; the bottom row is v = 0.
                if (area >= MinArea) blobs.Add((area, new Vector2(1 - (sx / area + .5f) / Width, (sy / area + .5f) / Height)));
                void Push(int q) { if (mask[q] == colour && !done[q]) { done[q] = true; stack[top++] = q; } }
            }
            blobs.Sort((a, b) => b.area.CompareTo(a.area));
            for (int i = 0; i < blobs.Count; i++) { all.Add((blobs[i].at, blobs[i].area)); if (i < 2) into.Add(blobs[i].at); }
        }
    }

    // Learns how a glove or sock looks in this room from the pixels around where it should be (the hands and
    // feet of the calibration pose): only pixels near the chosen colour count (so skin, the wall or a shirt
    // nearby teach nothing). It gives their mean hue, and how coloured they are, since a camera can show a
    // yellow glove quite pale.
    public sealed class HueLearner
    {
        // Pixels this coloured at least are counted (a wall or skin is far less, or of another colour).
        public const float Floor = .12f;
        readonly List<float> saturations = new List<float>();
        float sx, sy;
        public int Count => saturations.Count;
        public void Clear() { saturations.Clear(); sx = sy = 0; }
        public void Add(Color32[] pixels, int width, int height, Vector2 uv, float radius, float target)
        {
            if (pixels == null || width <= 0 || height <= 0) return;
            int cx = Mathf.RoundToInt((1 - uv.x) * width), cy = Mathf.RoundToInt(uv.y * height), r = Mathf.Max(2, Mathf.RoundToInt(radius * height));
            for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(height - 1, cy + r); y += 2)
                for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(width - 1, cx + r); x += 2)
                {
                    ColorTracker.Hsv(pixels[y * width + x], out float hue, out float s, out float v);
                    if (s < Floor || v < .2f || ColorTracker.HueDistance(hue, target) > ColorTracker.LearnReach) continue;
                    saturations.Add(s); sx += Mathf.Cos(hue * Mathf.Deg2Rad); sy += Mathf.Sin(hue * Mathf.Deg2Rad);
                }
        }
        // The colour as the camera shows it here: its hue, and the least saturation to look for (a little
        // under most of its pixels). Null when too few pixels of that colour were seen.
        public (float hue, float saturation)? Fit()
        {
            if (saturations.Count < 12) return null;
            float hue = Mathf.Atan2(sy, sx) * Mathf.Rad2Deg; if (hue < 0) hue += 360;
            var sorted = new List<float>(saturations); sorted.Sort();
            float typical = sorted[sorted.Count / 2];
            return (hue, Mathf.Clamp(typical * .6f, .15f, .45f));
        }
    }

    // Turns the samples of a recording into events.
    public static class RecordingAnalyzer
    {
        // A side lane is entered when the body moves LaneStep body units from where it stood at the calibration
        // (about one step, whatever the room allows), and left when it comes back within LaneBack. It is taken
        // after the body stays there LaneHold seconds; the event is when it got there.
        public const float LaneStep = .3f, LaneBack = .18f;
        public const float LaneHold = .35f;
        // A jump: both feet this far above the floor (body units), or the hips (pose) this far above standing.
        public const float JumpLift = .06f, HipLift = .15f;
        // A duck: the nose (pose) this far below standing, or (no pose) both hands this low, for this long.
        public const float DuckDrop = .2f, LowHands = .25f, DuckHold = .25f;
        // A star: a hand or foot held this still (body units over StillTime) where it is "out".
        public const float StillMove = .12f, StillTime = .4f;
        // Stars come at least StarGap apart, and not where another star was in the last RepeatTime seconds.
        public const float StarGap = 1.2f, StarApart = .4f, RepeatTime = 3f;
        // A foot star: the feet this much farther apart than when standing, not while changing lanes.
        public const float FootOut = .45f, LaneQuiet = .7f;
        // The first moments are the teacher leaving the calibration pose.
        public const float Settle = .8f;
        // A star needs the hand or foot to have travelled at least MoveFar within MoveTime before it held still.
        public const float MoveFar = .5f, MoveTime = 1.5f;
        // Feet farther apart than this (body units) are not the two feet (something else has the sock colour).
        public const float FeetApart = 1.2f;
        // A jump is both feet (or the hips) up for at least JumpHold seconds (one shaky frame is not a jump).
        public const float JumpHold = .1f;
        // A clap: the hands closer than ClapNear (body units) in front of the body, having been more than
        // ClapApart apart in the ClapTime before.
        public const float ClapNear = .25f, ClapApart = .5f, ClapTime = 1f;
        // A step (marching): one foot lifted more than FootLift above the other, which stays down; a star at its
        // highest, at least StepGap after the last one.
        public const float FootLift = .18f, StepGap = .7f;
        // Events closer than this are thinned (rocks, jumps and ducks win over stars).
        public const float MinGap = .45f;

        // A value (hips, head) is used when it is near the middle value of the frames around it (within
        // SteadyWindow seconds): the pose sometimes gives a frame or two far off as it loses the body (arms
        // overhead), and those are left out. A real move (a jump, a step) lasts longer, so it is kept.
        public const float SteadyReach = .35f, SteadyWindow = .3f;
        static bool Steady(IReadOnlyList<MarkerSample> samples, int i, Func<MarkerSample, float> value, float scale)
        {
            float v = value(samples[i]); if (float.IsNaN(v)) return true;
            var near = new List<float>();
            float t = samples[i].t;
            for (int k = i; k >= 0 && t - samples[k].t <= SteadyWindow; k--) { float x = value(samples[k]); if (!float.IsNaN(x)) near.Add(x); }
            for (int k = i + 1; k < samples.Count && samples[k].t - t <= SteadyWindow; k++) { float x = value(samples[k]); if (!float.IsNaN(x)) near.Add(x); }
            // Too few frames around to tell (the pose was lost): not used.
            if (near.Count < 3) return samples.Count < 3;
            near.Sort();
            return Mathf.Abs(v - near[near.Count / 2]) <= SteadyReach * scale;
        }

        public static List<RecordedEvent> Analyze(IReadOnlyList<MarkerSample> samples, BodyFrame f, float noseBase = float.NaN, float hipBase = float.NaN)
        {
            var events = new List<RecordedEvent>();
            if (samples == null || samples.Count == 0 || !f.Valid) return events;
            int lane = 1, candidate = 1; float candidateSince = 0, laneChanged = -10;
            float bodyX = f.cx, slowX = f.cx, floor = f.floor, last = samples[0].t;
            bool up = false; float lastJump = -10, downSince = -1, upSince = -1; bool ducked = false;
            bool lifted = false; int liftedSide = 0; Vector2 peak = default; float peakLift = 0, peakT = 0, lastStep = -10;
            float lastStar = -10; var stars = new List<(float t, Vector2 at)>();
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i]; float t = s.t, dt = Mathf.Max(0, t - last); last = t;
                // The pose sometimes gives one wild frame as it loses the body (arms overhead): hips or a head far
                // from where they were, not confirmed by the next frame. Such a frame is not used.
                float hipX = s.hipX, hipY = s.hipY, nose = s.nose;
                if (!Steady(samples, i, m => m.hipX, f.height / Mathf.Max(.01f, f.aspect)) || !Steady(samples, i, m => m.hipY, f.height)) hipX = hipY = float.NaN;
                if (!Steady(samples, i, m => m.nose, f.height)) nose = float.NaN;

                // Where the body is: the hips (pose), else between the feet (if they are a likely pair), else between the hands.
                bool feetPair = s.feet.Count == 2 && Mathf.Abs(f.Across(s.feet[0].x - s.feet[1].x)) < FeetApart;
                float x = !float.IsNaN(hipX) ? hipX : feetPair ? (s.feet[0].x + s.feet[1].x) * .5f : s.hands.Count == 2 ? (s.hands[0].x + s.hands[1].x) * .5f : float.NaN;
                if (!float.IsNaN(x)) { bodyX = Mathf.Lerp(bodyX, x, 1 - Mathf.Exp(-dt * 8)); slowX = Mathf.Lerp(slowX, x, 1 - Mathf.Exp(-dt * .7f)); }

                // 1. Lanes: left, middle or right of where the teacher stood (a little room so the edge does not flicker).
                float off = f.Across(bodyX - f.cx), left = lane == 0 ? -LaneBack : -LaneStep, right = lane == 2 ? LaneBack : LaneStep;
                int now = off < left ? 0 : off > right ? 2 : 1;
                // Where the body is not known, a lane is not being held (it must be seen there LaneHold seconds).
                if (float.IsNaN(x) || now == lane) candidate = lane;
                else if (now != candidate) { candidate = now; candidateSince = t; }
                else if (t - candidateSince >= LaneHold)
                {
                    lane = now; laneChanged = candidateSince;
                    events.Add(new RecordedEvent(RecordedEvent.Rocks, candidateSince, lane: lane));
                }

                // 2. Jumps. With the pose: the hips go up, and the head with them (the hips without the head, or
                // with the head lost, is the pose slipping). Without it: both feet off the floor. The floor
                // follows slowly while standing, and at once where the feet are lower.
                bool feetUp = false;
                if (feetPair)
                {
                    float low = Mathf.Min(s.feet[0].y, s.feet[1].y), lift = (low - floor) / f.height;
                    feetUp = lift > JumpLift;
                    if (lift < 0 && downSince < 0) floor = Mathf.Lerp(floor, low, 1 - Mathf.Exp(-dt * 4));
                    else if (lift < JumpLift * .5f && downSince < 0) floor = Mathf.Lerp(floor, (s.feet[0].y + s.feet[1].y) * .5f, 1 - Mathf.Exp(-dt * .5f));
                }
                bool poseHips = !float.IsNaN(hipY) && !float.IsNaN(hipBase);
                bool hipUp = poseHips && (hipY - hipBase) / f.height > HipLift
                    && (float.IsNaN(noseBase) || (!float.IsNaN(nose) && (nose - noseBase) / f.height > HipLift * .5f));
                bool jumping = poseHips ? hipUp : feetUp;
                if (!jumping) upSince = -1; else if (upSince < 0) upSince = t;
                bool inAir = jumping && t - upSince >= JumpHold;
                if (inAir && !up && upSince - lastJump > .5f) { events.Add(new RecordedEvent(RecordedEvent.Jump, upSince)); lastJump = upSince; }
                up = inAir;

                // 3. Ducks: the head goes down (pose), or without a pose both hands go down low.
                bool lowNow;
                if (!float.IsNaN(nose) && !float.IsNaN(noseBase)) lowNow = (noseBase - nose) / f.height > DuckDrop;
                else lowNow = s.hands.Count == 2 && (s.hands[0].y - floor) / f.height < LowHands && (s.hands[1].y - floor) / f.height < LowHands;
                if (lowNow && !up)
                {
                    if (downSince < 0) downSince = t;
                    if (!ducked && t - downSince >= DuckHold) { ducked = true; events.Add(new RecordedEvent(RecordedEvent.Duck, downSince)); }
                }
                else { downSince = -1; ducked = false; }

                if (t < Settle || up || downSince >= 0) continue;

                // 4. Claps: both hands meet in front of the body after being apart (gloves together can be one
                // blob of colour: then that one blob, in front of the body, is both hands).
                if (s.hands.Count >= 1)
                {
                    var a = s.hands[0]; var b = s.hands.Count > 1 ? s.hands[1] : s.hands[0];
                    float near = new Vector2(f.Across(a.x - b.x), (a.y - b.y) / f.height).magnitude;
                    var mid = (a + b) * .5f; float my = (mid.y - floor) / f.height, mx = Mathf.Abs(f.Across(mid.x - bodyX));
                    if (near < ClapNear && my > .35f && my < 1.4f && mx < .35f && WereApart(samples, i, f)) TryStar(RecordedEvent.Clap, mid);
                }

                // 5. Hand stars: a hand held still up high or out to the side (not hanging, not in front of the chest).
                foreach (var hand in s.hands)
                {
                    float by = (hand.y - floor) / f.height, out_ = Mathf.Abs(f.Across(hand.x - bodyX));
                    bool reaching = (by > .75f && out_ > .3f) || by > 1.15f || out_ > .5f;
                    if (reaching && Still(samples, i, hand, true, f) && Moved(samples, i, hand, true, f)) TryStar(RecordedEvent.HandStar, hand);
                }

                // 6. Foot stars: one foot put out to the side (the one farther from where the body stands).
                if (feetPair && candidate == lane && t - laneChanged > LaneQuiet)
                {
                    float apart = Mathf.Abs(f.Across(s.feet[0].x - s.feet[1].x));
                    if (apart > f.stance + FootOut)
                    {
                        var foot = Mathf.Abs(s.feet[0].x - slowX) > Mathf.Abs(s.feet[1].x - slowX) ? s.feet[0] : s.feet[1];
                        if (Still(samples, i, foot, false, f) && Moved(samples, i, foot, false, f)) TryStar(RecordedEvent.FootStar, foot);
                    }
                }


                // 7. Steps (marching): one foot lifted while the other stays down; the star is where it went
                // highest. The other foot coming up next is the next step.
                if (feetPair)
                {
                    int hi = s.feet[0].y > s.feet[1].y ? 0 : 1;
                    float raised = (s.feet[hi].y - floor) / f.height, other = (s.feet[1 - hi].y - floor) / f.height;
                    int side = s.feet[hi].x < s.feet[1 - hi].x ? -1 : 1;
                    bool up_ = raised - other > FootLift && other < FootLift;
                    if (lifted && (!up_ || side != liftedSide) && raised - other < FootLift * .5f || lifted && up_ && side != liftedSide) Step();
                    if (up_)
                    {
                        if (!lifted || raised > peakLift) { peak = s.feet[hi]; peakLift = raised; peakT = t; }
                        lifted = true; liftedSide = side;
                    }
                }
                void Step()
                {
                    lifted = false;
                    // Marching is quick and regular: steps are spaced by StepGap (also after another star), not StarGap.
                    if (peakT - lastStep < StepGap || peakT - lastStar < StepGap) return;
                    lastStep = peakT; lastStar = peakT;
                    events.Add(new RecordedEvent(RecordedEvent.Step, peakT, f.Across(peak.x - f.cx), (peak.y - floor) / f.height));
                }
                void TryStar(int type, Vector2 uv)
                {
                    if (t - lastStar < StarGap) return;
                    var body = new Vector2(f.Across(uv.x - f.cx), (uv.y - floor) / f.height);
                    foreach (var (when, at) in stars) if (t - when < RepeatTime && (at - body).magnitude < StarApart) return;
                    stars.Add((t, body)); lastStar = t;
                    events.Add(new RecordedEvent(type, t, body.x, body.y));
                }
            }
            return Thin(events);
        }

        // The hands were well apart a moment ago (a clap comes from open hands, not hands kept together).
        static bool WereApart(IReadOnlyList<MarkerSample> samples, int i, BodyFrame f)
        {
            for (int j = i; j >= 0 && samples[j].t >= samples[i].t - ClapTime; j--)
            {
                var h = samples[j].hands;
                if (h.Count == 2 && new Vector2(f.Across(h[0].x - h[1].x), (h[0].y - h[1].y) / f.height).magnitude > ClapApart) return true;
            }
            return false;
        }
        // The hand (or foot) came from somewhere else: in the MoveTime before it held still, it (the nearest
        // hand or foot then) was more than MoveFar away. Something of the same colour standing in the room never
        // moves, and a hand kept in one place makes only one star.
        static bool Moved(IReadOnlyList<MarkerSample> samples, int i, Vector2 at, bool hands, BodyFrame f)
        {
            float from = samples[i].t - MoveTime, to = samples[i].t - StillTime;
            for (int j = i; j >= 0 && samples[j].t >= from; j--)
            {
                if (samples[j].t > to) continue;
                var then = hands ? samples[j].hands : samples[j].feet;
                if (then.Count == 0) continue;
                float nearest = float.MaxValue;
                foreach (var p in then) nearest = Mathf.Min(nearest, new Vector2(f.Across(p.x - at.x), (p.y - at.y) / f.height).magnitude);
                if (nearest > MoveFar) return true;
            }
            return false;
        }
        // The hand (or foot) was near this place StillTime ago too.
        static bool Still(IReadOnlyList<MarkerSample> samples, int i, Vector2 at, bool hands, BodyFrame f)
        {
            float since = samples[i].t - StillTime; int j = i;
            while (j > 0 && samples[j].t > since) j--;
            if (samples[j].t > since) return false;
            var then = hands ? samples[j].hands : samples[j].feet;
            foreach (var p in then) if (new Vector2(f.Across(p.x - at.x), (p.y - at.y) / f.height).magnitude < StillMove) return true;
            return false;
        }

        static bool Moves(RecordedEvent e) => e.type == RecordedEvent.Rocks || e.type == RecordedEvent.Jump || e.type == RecordedEvent.Duck;
        static List<RecordedEvent> Thin(List<RecordedEvent> events)
        {
            events.Sort((a, b) => a.t.CompareTo(b.t));
            var kept = new List<RecordedEvent>();
            foreach (var e in events)
            {
                if (kept.Count > 0 && e.t - kept[kept.Count - 1].t < MinGap)
                {
                    if (Moves(e) && !Moves(kept[kept.Count - 1])) kept[kept.Count - 1] = e;
                    continue;
                }
                kept.Add(e);
            }
            return kept;
        }
    }
}

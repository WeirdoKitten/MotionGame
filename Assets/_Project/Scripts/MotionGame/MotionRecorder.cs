using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // The recording screen: the usual guide (stand in it with the arms spread; meanwhile the glove and sock
    // colours are learned from where the hands and feet are), a countdown, then the teacher moves freely for
    // the chosen time while the gloves and socks are followed. At the end the moves are read into events and
    // the teacher saves the recording, records again or leaves.
    public sealed class RecorderGame : MotionGame
    {
        public float Duration = 20;
        public string RecordingName = "Gerakanku";
        // The colours of the gloves and socks (hue in degrees), chosen before recording.
        public float GloveHue = ColorTracker.YellowHue, SockHue = ColorTracker.BlueHue;
        public Action<MotionRecording> Saved;
        public readonly ColorTracker Tracker = new ColorTracker();
        public readonly List<MarkerSample> Samples = new List<MarkerSample>();
        public MotionRecording Result { get; private set; }
        public BodyFrame Frame { get; private set; }
        // The glove and sock colours were fitted to the room (otherwise the chosen colours are looked for).
        public bool LearnedGloves { get; private set; }
        public bool LearnedSocks { get; private set; }
        readonly HueLearner gloveHue = new HueLearner(), sockHue = new HueLearner();
        float elapsed, noseSum, hipSum; int noseCount, hipCount, lastFrame = -1;
        float noseBase = float.NaN, hipBase = float.NaN;
        MarkerSample injected;
        // Glove and sock sizes at the calibration (grid cells), and in the last frame.
        float gloveArea, sockArea, lastGloveArea, lastSockArea;
        // Where the gloves and socks were last found, and when (to look near them when the pose is lost).
        readonly List<Vector2> lastHands = new List<Vector2>(2), lastFeet = new List<Vector2>(2);
        float handsAt = -9, feetAt = -9;
        // What has been read so far, shown while recording; and the diagnosis files.
        int liveCount; float liveCheck, nextPicture;
        RecordingDiagnosis diagnosis;
        Text liveText;
        readonly Image[] dots = new Image[4];
        Text recText;
        RectTransform box;
        protected override string Instruction => "Bergerak! Geser, lompat, merunduk, atau raih ke atas dan ke samping.";
        protected override bool HandsAndFeetOnly => false;
        protected override float RoundTime => Duration;
        protected override bool OwnResult => true;
        // The camera picture stays on while recording, with the glove and sock markers over it, and no character.
        protected override bool KeepCamera => true;
        // Tests (and demos) give the gloves and socks directly, as if the camera had found them.
        public void InjectMarkers(MarkerSample sample) => injected = sample;

        protected override void Setup()
        {
            Samples.Clear(); Result = null; elapsed = 0; lastFrame = -1; box = null; gloveArea = sockArea = 0; liveCount = 0; liveCheck = nextPicture = 0; diagnosis = null;
            for (int i = 0; i < 4; i++) dotSeen[i] = -9;
            gloveHue.Clear(); sockHue.Clear(); noseSum = hipSum = 0; noseCount = hipCount = 0;
            Tracker.GloveHue = GloveHue; Tracker.SockHue = SockHue; Tracker.GloveSaturation = Tracker.SockSaturation = ColorTracker.DefaultSaturation;
            lastHands.Clear(); lastFeet.Clear(); handsAt = feetAt = -9;
            // The gloves and socks as they are found, each in its own colour, so the teacher sees they are seen.
            for (int i = 0; i < 4; i++)
            {
                dots[i] = Sprite("Marker " + i, "star", new Vector2(.5f, .5f), .06f);
                dots[i].color = Color.HSVToRGB((i < 2 ? GloveHue : SockHue) / 360f, .75f, 1f);
                dots[i].gameObject.SetActive(false);
            }
            recText = Text(Area, "", 30, .76f, .86f, .985f, .92f); recText.color = new Color(1, .45f, .4f);
            liveText = Text(Area, "", 24, .02f, .06f, .98f, .12f);
        }

        // Standing in the guide, still: learn the colours where the hands and feet are, and the standing head
        // and hips for the pose. The gloves and socks found are shown from the start, so the teacher sees
        // at once whether the camera finds them.
        protected override void Calibrating()
        {
            var p = Sensor.Pose; bool pose = Sensor.PoseActive && p.found;
            bool fresh = injected != null || (Sensor.Pixels != null && Sensor.Frames != lastFrame);
            if (fresh) { lastFrame = Sensor.Frames; ShowDots(Read(0)); }
            if (Calibration <= 0) return;
            if (fresh && Sensor.Pixels != null)
            {
                foreach (var hand in Hands(p, pose)) gloveHue.Add(Sensor.Pixels, Sensor.FrameWidth, Sensor.FrameHeight, hand, .035f, GloveHue);
                foreach (var foot in Feet(p, pose)) sockHue.Add(Sensor.Pixels, Sensor.FrameWidth, Sensor.FrameHeight, foot, .03f, SockHue);
            }
            if (pose && p.jointSeen[PoseResult.Of(BodyJoint.Nose)]) { noseSum += p.joints[PoseResult.Of(BodyJoint.Nose)].y; noseCount++; }
            if (pose && p.jointSeen[PoseResult.Of(BodyJoint.LeftHip)] && p.jointSeen[PoseResult.Of(BodyJoint.RightHip)]) { hipSum += p.hips.y; hipCount++; }
        }
        // The dots follow the gloves and socks smoothly. Each new point goes to the dot nearest it; a dot not
        // found stays a moment before it hides. Feet close together are one blob of colour: then both foot
        // dots move with it and keep apart, instead of jumping onto one spot.
        readonly Vector2[] dotAt = new Vector2[4];
        readonly float[] dotSeen = { -9, -9, -9, -9 };
        void ShowDots(MarkerSample s)
        {
            float now = Time.time, follow = 1 - Mathf.Exp(-Mathf.Max(Time.deltaTime, .016f) * 12);
            for (int g = 0; g < 2; g++)
            {
                var points = g == 0 ? s.hands : s.feet; int a = g * 2, b = a + 1;
                bool aOn = now - dotSeen[a] < .3f, bOn = now - dotSeen[b] < .3f;
                if (points.Count >= 2)
                {
                    var p = points[0]; var q = points[1];
                    // Keep each dot on the point nearest it (no swapping between the hands or feet).
                    if (aOn && bOn && (dotAt[a] - q).sqrMagnitude + (dotAt[b] - p).sqrMagnitude < (dotAt[a] - p).sqrMagnitude + (dotAt[b] - q).sqrMagnitude) { var x = p; p = q; q = x; }
                    Move(a, p, aOn); Move(b, q, bOn);
                }
                else if (points.Count == 1)
                {
                    var p = points[0];
                    var mid = (dotAt[a] + dotAt[b]) * .5f;
                    bool merged = g == 1 && aOn && bOn && Mathf.Abs(p.x - mid.x) < Mathf.Abs(dotAt[a].x - dotAt[b].x) * .5f + .03f;
                    if (merged) { var shift = p - mid; Move(a, dotAt[a] + shift, true); Move(b, dotAt[b] + shift, true); }
                    else if (!bOn || (aOn && (dotAt[a] - p).sqrMagnitude <= (dotAt[b] - p).sqrMagnitude)) Move(a, p, aOn);
                    else Move(b, p, bOn);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                bool on = now - dotSeen[i] < .3f;
                dots[i].gameObject.SetActive(on);
                if (on) Place(dots[i].rectTransform, dotAt[i], .06f);
            }
            void Move(int i, Vector2 to, bool wasOn) { dotAt[i] = wasOn ? Vector2.Lerp(dotAt[i], to, follow) : to; dotSeen[i] = now; }
        }
        // Where the hands and feet are: from the pose, else the ends of the guide's arms and legs.
        static IEnumerable<Vector2> Hands(PoseResult p, bool pose)
        {
            if (pose && p.seen[PoseResult.LeftHand] && p.seen[PoseResult.RightHand]) { yield return p.limbs[PoseResult.LeftHand]; yield return p.limbs[PoseResult.RightHand]; yield break; }
            var z = BodyZone; yield return new Vector2(z.xMin - .1f, z.yMax - .235f); yield return new Vector2(z.xMax + .1f, z.yMax - .235f);
        }
        static IEnumerable<Vector2> Feet(PoseResult p, bool pose)
        {
            if (pose && p.seen[PoseResult.LeftFoot] && p.seen[PoseResult.RightFoot]) { yield return p.limbs[PoseResult.LeftFoot]; yield return p.limbs[PoseResult.RightFoot]; yield break; }
            yield return new Vector2(BodyZone.center.x - .04f, .1f); yield return new Vector2(BodyZone.center.x + .04f, .1f);
        }

        protected override void Calibrated()
        {
            // The colours as the camera shows them in this room: the hue (within reach of the chosen colour, so
            // skin or a wall is never learned) and how pale they may be. Otherwise the chosen colour is looked for.
            var glove = gloveHue.Fit(); var sock = sockHue.Fit();
            LearnedGloves = glove.HasValue; LearnedSocks = sock.HasValue;
            Tracker.GloveHue = glove?.hue ?? GloveHue; Tracker.GloveSaturation = glove?.saturation ?? ColorTracker.DefaultSaturation;
            Tracker.SockHue = sock?.hue ?? SockHue; Tracker.SockSaturation = sock?.saturation ?? ColorTracker.DefaultSaturation;
            noseBase = noseCount > 0 ? noseSum / noseCount : float.NaN; hipBase = hipCount > 0 ? hipSum / hipCount : float.NaN;
            // The sizes of the gloves and socks as they are now (chosen near the pose's hands and feet).
            var now = Read(0); gloveArea = lastGloveArea; sockArea = lastSockArea;
            Frame = Measure(now);
            if (RecordingDiagnosis.Enabled) { diagnosis = new RecordingDiagnosis(RecordingName); diagnosis.Picture(Sensor, Tracker, now, "kalibrasi"); }
        }
        static bool Spread(MarkerSample s, float aspect)
        {
            float left = Mathf.Min(s.hands[0].x, s.hands[1].x), right = Mathf.Max(s.hands[0].x, s.hands[1].x), feetX = (s.feet[0].x + s.feet[1].x) * .5f;
            float hands = (s.hands[0].y + s.hands[1].y) * .5f, floor = (s.feet[0].y + s.feet[1].y) * .5f;
            return (right - left) * aspect > .15f && feetX > left && feetX < right && hands - floor > .15f && Mathf.Abs(s.feet[0].x - s.feet[1].x) < right - left;
        }
        // The body frame from the spread hands and the feet (gloves and socks), else the pose, else the guide.
        BodyFrame Measure(MarkerSample s)
        {
            float aspect = Sensor.Aspect;
            // Gloves and socks are used when they look like a body with the arms spread: the hands far apart on
            // either side of the feet, well above them, the feet closer together than the hands.
            if (s.hands.Count == 2 && s.feet.Count == 2 && Spread(s, aspect))
            {
                float floor = (s.feet[0].y + s.feet[1].y) * .5f, hands = (s.hands[0].y + s.hands[1].y) * .5f;
                var f = new BodyFrame { cx = (s.feet[0].x + s.feet[1].x) * .5f, floor = floor, height = Mathf.Clamp(hands - floor, .2f, .95f), aspect = aspect };
                f.stance = Mathf.Abs(f.Across(s.feet[0].x - s.feet[1].x));
                return f;
            }
            var p = Sensor.Pose;
            if (Sensor.PoseActive && p.found && p.jointSeen[PoseResult.Of(BodyJoint.LeftWrist)] && p.jointSeen[PoseResult.Of(BodyJoint.RightWrist)]
                && p.jointSeen[PoseResult.Of(BodyJoint.LeftAnkle)] && p.jointSeen[PoseResult.Of(BodyJoint.RightAnkle)])
            {
                float floor = (p.joints[PoseResult.Of(BodyJoint.LeftAnkle)].y + p.joints[PoseResult.Of(BodyJoint.RightAnkle)].y) * .5f;
                float hands = (p.joints[PoseResult.Of(BodyJoint.LeftWrist)].y + p.joints[PoseResult.Of(BodyJoint.RightWrist)].y) * .5f;
                var f = new BodyFrame { cx = p.hips.x, floor = floor, height = Mathf.Clamp(hands - floor, .2f, .95f), aspect = aspect };
                f.stance = Mathf.Abs(f.Across(p.joints[PoseResult.Of(BodyJoint.LeftAnkle)].x - p.joints[PoseResult.Of(BodyJoint.RightAnkle)].x));
                return f;
            }
            return BodyFrame.Guide(aspect);
        }

        // The gloves and socks now (from the camera, or what a test gave), with the pose's head and hips.
        MarkerSample Read(float time)
        {
            if (injected != null) return injected.Copy(time);
            var s = new MarkerSample { t = time };
            var p = Sensor.Pose; bool pose = Sensor.PoseActive && p.found;
            var handsNear = new List<Vector2>(2); var feetNear = new List<Vector2>(2);
            if (pose)
            {
                for (int i = 0; i < 2; i++) if (p.seen[i]) s.poseHands.Add(p.limbs[i]);
                for (int i = 2; i < 4; i++) if (p.seen[i]) s.poseFeet.Add(p.limbs[i]);
                if (p.jointSeen[PoseResult.Of(BodyJoint.Nose)]) s.nose = p.joints[PoseResult.Of(BodyJoint.Nose)].y;
                if (p.jointSeen[PoseResult.Of(BodyJoint.LeftHip)] && p.jointSeen[PoseResult.Of(BodyJoint.RightHip)]) { s.hipX = p.hips.x; s.hipY = p.hips.y; }
                handsNear.AddRange(s.poseHands); feetNear.AddRange(s.poseFeet);
                // The hands and feet missed: the wrists and ankles, which the model often still sees.
                if (handsNear.Count == 0) { Joint(p, BodyJoint.LeftWrist, handsNear); Joint(p, BodyJoint.RightWrist, handsNear); }
                if (feetNear.Count == 0) { Joint(p, BodyJoint.LeftAnkle, feetNear); Joint(p, BodyJoint.RightAnkle, feetNear); }
            }
            // No pose at all for a moment: near where the gloves and socks were just found.
            if (handsNear.Count == 0 && Time.time - handsAt < .5f) handsNear.AddRange(lastHands);
            if (feetNear.Count == 0 && Time.time - feetAt < .5f) feetNear.AddRange(lastFeet);
            if (Sensor.Pixels != null)
            {
                Tracker.Find(Sensor.Pixels, Sensor.FrameWidth, Sensor.FrameHeight);
                float aspect = Sensor.Aspect, gate = Frame.Valid ? Mathf.Max(.06f, .35f * Frame.height) : .12f;
                // The socks are below the hips: a shirt or trousers of the sock colour are never the feet.
                float hipTop = !float.IsNaN(s.hipY) ? s.hipY - .03f : Frame.Valid ? Frame.floor + .45f * Frame.height : .5f;
                lastGloveArea = Choose(Tracker.GloveBlobs, handsNear, Min(gloveArea), gate, aspect, 2, s.hands, Max(gloveArea));
                lastSockArea = Choose(Tracker.SockBlobs, feetNear, Min(sockArea), gate, aspect, hipTop, s.feet, Max(sockArea));
            }
            // The colour not found well (a room of the same colour, the feet or hands together as one blob):
            // the pose model's hands and feet are used.
            if (s.hands.Count < 2 && s.poseHands.Count == 2) { s.hands.Clear(); s.hands.AddRange(s.poseHands); }
            if (s.feet.Count < 2 && s.poseFeet.Count == 2) { s.feet.Clear(); s.feet.AddRange(s.poseFeet); }
            if (s.hands.Count > 0) { lastHands.Clear(); lastHands.AddRange(s.hands); handsAt = Time.time; }
            if (s.feet.Count > 0) { lastFeet.Clear(); lastFeet.AddRange(s.feet); feetAt = Time.time; }
            return s;
        }
        static void Joint(PoseResult p, BodyJoint j, List<Vector2> into) { if (p.jointSeen[PoseResult.Of(j)]) into.Add(p.joints[PoseResult.Of(j)]); }
        // A blob at least a quarter of the size the glove (sock) had at the calibration.
        static int Min(float calibrated) => Mathf.Max(ColorTracker.MinArea, Mathf.RoundToInt(calibrated * .25f));
        // ... and at most four times it: bigger is a floor, a door or a wall of that colour.
        static int Max(float calibrated) => calibrated > 0 ? Mathf.Max(ColorTracker.MinArea * 4, Mathf.RoundToInt(calibrated * 4)) : int.MaxValue;
        // Which blobs are the gloves (or socks): big enough, no higher than top, and the one nearest each
        // hand (foot) of the pose within gate. So something of the same colour elsewhere in the room (a chair,
        // a shirt, a wall) is left out. With nothing to be near: the two biggest. Returns their mean size.
        public static float Choose(List<(Vector2 at, int area)> blobs, List<Vector2> near, int min, float gate, float aspect, float top, List<Vector2> into, int max = int.MaxValue)
        {
            float sum = 0;
            if (near.Count == 0)
            {
                foreach (var b in blobs) { if (b.area < min || b.area > max || b.at.y > top) continue; into.Add(b.at); sum += b.area; if (into.Count == 2) break; }
                return into.Count > 0 ? sum / into.Count : 0;
            }
            foreach (var point in near)
            {
                int best = -1; float bestFar = gate;
                for (int i = 0; i < blobs.Count; i++)
                {
                    if (blobs[i].area < min || blobs[i].area > max || blobs[i].at.y > top || into.Contains(blobs[i].at)) continue;
                    var d = blobs[i].at - point; d.x *= aspect;
                    if (d.magnitude < bestFar) { bestFar = d.magnitude; best = i; }
                }
                if (best >= 0) { into.Add(blobs[best].at); sum += blobs[best].area; }
            }
            return into.Count > 0 ? sum / into.Count : 0;
        }

        protected override void Tick(float dt)
        {
            elapsed += dt;
            // One sample per camera frame (or per frame when a test gives the markers).
            if (injected != null || (Sensor.Pixels != null && Sensor.Frames != lastFrame))
            {
                lastFrame = Sensor.Frames;
                var s = Read(elapsed); Samples.Add(s); ShowDots(s);
                if (diagnosis != null && elapsed >= nextPicture) { nextPicture = elapsed + 1.5f; diagnosis.Picture(Sensor, Tracker, s, $"{elapsed:000.0}"); }
            }
            recText.text = $"● Merekam  {Mathf.CeilToInt(Mathf.Max(0, Duration - elapsed))} dtk";
            // What the moves are read as, while recording, so the teacher sees at once if a move was missed.
            if ((liveCheck -= dt) <= 0)
            {
                liveCheck = .4f;
                var read = RecordingAnalyzer.Analyze(Samples, Frame, noseBase, hipBase);
                if (read.Count > liveCount) Cue("Terbaca: " + Label(read[read.Count - 1]), 1.2f);
                liveCount = read.Count;
                liveText.text = read.Count > 0 ? "Sejauh ini: " + new MotionRecording { events = read }.Summary() : "";
            }
        }
        public static string Label(RecordedEvent e) => e.type switch
        {
            RecordedEvent.HandStar => "bintang tangan",
            RecordedEvent.FootStar => "bintang kaki",
            RecordedEvent.Clap => "tepuk tangan",
            RecordedEvent.Step => "angkat kaki",
            RecordedEvent.Rocks => "geser ke " + (e.lane == 0 ? "kiri" : e.lane == 2 ? "kanan" : "tengah"),
            RecordedEvent.Jump => "lompat",
            _ => "merunduk",
        };

        // The end: what was read from the moves, and save / record again / leave.
        protected override void Finished()
        {
            Result = new MotionRecording { name = RecordingName, duration = Duration, events = RecordingAnalyzer.Analyze(Samples, Frame, noseBase, hipBase) };
            diagnosis?.Finish(this, noseBase, hipBase);
            box = UiKit.Panel("Recorded", Area, UiKit.Paper); UiKit.Anchor(box, .25f, .16f, .75f, .78f);
            var banner = UiKit.Banner(box, "Rekaman selesai", 44); var plate = (RectTransform)banner.transform.parent;
            plate.anchorMin = new Vector2(.12f, .88f); plate.anchorMax = new Vector2(.88f, 1.1f); plate.offsetMin = plate.offsetMax = Vector2.zero;
            var name = UiKit.Label(box, RecordingName, 30, UiKit.Ink); UiKit.Anchor(name.rectTransform, .05f, .72f, .95f, .84f); name.alignment = TextAnchor.MiddleCenter; name.font = UiKit.Bold;
            bool any = Result.events.Count > 0;
            string text = any ? "Menjadi: " + Result.Summary() + "." : "Belum ada gerakan yang terbaca.";
            if (!any || Samples.Count == 0 || !SawMarkers()) text += "\nPastikan sarung tangan dan kaus kaki terlihat jelas di kamera, lalu rekam ulang.";
            var info = UiKit.Label(box, text, 24, UiKit.Ink); UiKit.Anchor(info.rectTransform, .07f, .34f, .93f, .7f); info.alignment = TextAnchor.MiddleCenter;
            var save = UiKit.Button(box, "Simpan", () => Save(), true, 68, "check"); save.name = "Save"; UiKit.Anchor((RectTransform)save.transform, .04f, .06f, .35f, .26f);
            save.interactable = any;
            var again = UiKit.Button(box, "Rekam ulang", Restart, false, 68, "retry"); again.name = "Again"; UiKit.Anchor((RectTransform)again.transform, .36f, .06f, .67f, .26f);
            var back = UiKit.Button(box, "Batal", Quit, false, 68, "close"); back.name = "Back"; UiKit.Anchor((RectTransform)back.transform, .68f, .06f, .96f, .26f);
        }
        bool SawMarkers() { foreach (var s in Samples) if (s.hands.Count > 0 || s.feet.Count > 0) return true; return false; }
        // Saves the recording and leaves the screen; false when there is nothing to save or it could not be written.
        public bool Save()
        {
            if (Result == null || Result.events.Count == 0 || !RecordingLibrary.Save(Result)) return false;
            Saved?.Invoke(Result); Quit();
            return true;
        }
    }

    // A recorded block, played: the recording's events come at their times (slower on Mudah), each one
    // arriving at the child when the teacher made the move. Stars are placed for the child's own size (the
    // body frame of the calibration); rocks and obstacles use Avoid the Rock and Jump & Duck.
    public sealed class RecordedMechanic : MotionMechanic
    {
        public MotionRecording Recording;
        readonly RockMechanic rock = new RockMechanic { Scheduled = true };
        readonly JumpDuckMechanic jump = new JumpDuckMechanic { Scheduled = true, Pattern = JumpDuckMechanic.Kind.Mixed };
        public RockMechanic Rocks => rock;
        public JumpDuckMechanic Jumps => jump;
        bool rocks, obstacles;
        sealed class Star { public Image image; public Vector2 point; public float age, launch; public int type; }
        // While a star waits to be caught the recording waits too, so the moves come one at a time as the
        // teacher made them; a star made with it (the other hand) still comes.
        const float Together = 1f;
        readonly List<Star> stars = new List<Star>();
        readonly List<(float launch, RecordedEvent e)> plan = new List<(float, RecordedEvent)>();
        int next; float clock, lastCalibration, handSum, floorSum, xSum; int measured;
        public BodyFrame Child { get; private set; }
        // Where the child stands (screen x), for aiming the obstacles.
        public float BodyX { get; private set; } = .5f;
        public float Speed => MotionRecording.Speed((int)Difficulty);
        // A star grows until it can be caught, then waits this long.
        const float Ripen = .8f;
        float Life => Pick(5, 4, 3);
        float Reach => Pick(.08f, .07f, .06f);
        public IEnumerable<Vector2> StarPoints { get { foreach (var s in stars) yield return s.point; } }
        public int StarCount => stars.Count;
        public float Clock => clock;
        protected override bool Idle => stars.Count == 0 && (!rocks || rock.Empty) && (!obstacles || jump.Empty);
        public override int Points => base.Points + (rocks ? rock.Points : 0) + (obstacles ? jump.Points : 0);
        public override int Misses => base.Misses + (rocks ? rock.Misses : 0) + (obstacles ? jump.Misses : 0);
        public override string Background => Has(RecordedEvent.Jump) || Has(RecordedEvent.Duck) ? "bg-jump" : Has(RecordedEvent.Rocks) ? "bg-rock" : "bg-star";
        public override bool HandsAndFeetOnly => !Has(RecordedEvent.Rocks) && !Has(RecordedEvent.Jump) && !Has(RecordedEvent.Duck);
        bool Has(int type) => Recording != null && Recording.Count(type) > 0;
        public override string Instruction
        {
            get
            {
                var parts = new List<string>();
                if (Has(RecordedEvent.HandStar) || Has(RecordedEvent.FootStar)) parts.Add("tangkap bintang");
                if (Has(RecordedEvent.Clap)) parts.Add("tepuk tangan di bintang");
                if (Has(RecordedEvent.Step)) parts.Add("angkat kaki");
                if (Has(RecordedEvent.Rocks)) parts.Add("hindari batu");
                if (Has(RecordedEvent.Jump)) parts.Add("lompati kayu");
                if (Has(RecordedEvent.Duck)) parts.Add("merunduk");
                if (parts.Count == 0) return "Ikuti gerakannya!";
                var text = string.Join(", ", parts);
                return char.ToUpper(text[0]) + text.Substring(1) + "!";
            }
        }

        public override void Reset()
        {
            rock.Attach(Game); jump.Attach(Game); jump.Reset();
            handSum = floorSum = xSum = 0; measured = 0; lastCalibration = 0;
            Child = BodyFrame.Guide(Sensor != null ? Sensor.Aspect : 4f / 3);
        }
        // The child's body frame, measured like the teacher's: hands spread in the guide, feet on the floor.
        public override void Calibrating()
        {
            jump.Calibrating();
            if (Game.Calibration < lastCalibration) { handSum = floorSum = xSum = 0; measured = 0; }
            lastCalibration = Game.Calibration;
            var p = Sensor.Pose;
            if (Game.Calibration <= 0 || !Sensor.PoseActive || !p.found) return;
            int lw = PoseResult.Of(BodyJoint.LeftWrist), rw = PoseResult.Of(BodyJoint.RightWrist), la = PoseResult.Of(BodyJoint.LeftAnkle), ra = PoseResult.Of(BodyJoint.RightAnkle);
            if (!p.jointSeen[lw] || !p.jointSeen[rw] || !p.jointSeen[la] || !p.jointSeen[ra]) return;
            handSum += (p.joints[lw].y + p.joints[rw].y) * .5f; floorSum += (p.joints[la].y + p.joints[ra].y) * .5f; xSum += p.hips.x; measured++;
        }
        public override void Calibrated()
        {
            jump.Calibrated();
            float aspect = Sensor.Aspect;
            if (measured == 0) { Child = BodyFrame.Guide(aspect); return; }
            float floor = floorSum / measured;
            Child = new BodyFrame { cx = xSum / measured, floor = floor, height = Mathf.Clamp(handSum / measured - floor, .25f, .9f), aspect = aspect, stance = .15f };
        }

        public override void Begin()
        {
            base.Begin();
            stars.Clear(); plan.Clear(); next = 0; clock = 0; BodyX = Child.cx;
            rock.Difficulty = jump.Difficulty = Difficulty;
            rocks = Has(RecordedEvent.Rocks); obstacles = Has(RecordedEvent.Jump) || Has(RecordedEvent.Duck);
            if (Recording != null)
                foreach (var e in Recording.events)
                {
                    // Each thing reaches the child when the teacher made the move (the recording's time, slowed
                    // on Mudah), so it is sent its travel time before that.
                    float arrive = e.t / Speed + MotionRecording.Lead;
                    float travel = e.type == RecordedEvent.Rocks ? rock.Travel : e.type == RecordedEvent.Jump || e.type == RecordedEvent.Duck ? jump.Travel : Ripen;
                    plan.Add((Mathf.Max(0, arrive - travel), e));
                }
            plan.Sort((a, b) => a.launch.CompareTo(b.launch));
            Count = plan.Count;
            if (rocks) rock.Begin();
            if (obstacles) { jump.Aim = () => BodyX; jump.Begin(); }
        }

        public override void Tick(float dt)
        {
            float oldest = float.MaxValue; foreach (var s in stars) oldest = Mathf.Min(oldest, s.launch);
            clock = stars.Count == 0 ? clock + dt : Mathf.Min(clock + dt, Mathf.Max(clock, oldest + Together));
            var centre = Sensor.Centroid();
            if (centre.HasValue) BodyX = Mathf.Lerp(BodyX, centre.Value.x, 1 - Mathf.Exp(-dt * 6));
            while (next < plan.Count && plan[next].launch <= clock) { Launch(plan[next].e); next++; Sent++; }
            if (rocks) rock.Tick(dt);
            if (obstacles) jump.Tick(dt);
            for (int i = stars.Count - 1; i >= 0; i--)
            {
                var s = stars[i]; s.age += dt;
                float grow = Mathf.Clamp01(s.age / Ripen);
                MotionGame.Place(s.image.rectTransform, s.point + new Vector2(0, Mathf.Sin(s.age * 3) * .01f), Mathf.Lerp(.05f, .18f, grow));
                s.image.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(s.age * 2) * 10);
                if (grow >= .75f && Caught(s))
                {
                    Hit(); Game.Burst(s.point, new Color(1, .9f, .4f)); Game.Cue("Hebat!", .8f);
                    Remove(s.image); stars.RemoveAt(i);
                }
                else if (s.age > Ripen + Life) { Miss(); Remove(s.image); stars.RemoveAt(i); }
            }
        }

        // A star is caught by what made it: a foot star (or a step) by a foot, a clap star by both hands
        // together, a hand star by any hand or foot. Without a pose, by movement there.
        bool Caught(Star s)
        {
            if (!Sensor.PoseActive) return Sensor.Energy(s.point, Reach) > .35f;
            var p = Sensor.Pose; float r = Reach * 1.8f;
            bool Near(int i) { if (!p.seen[i]) return false; var d = p.limbs[i] - s.point; d.y *= .75f; return d.magnitude < r; }
            switch (s.type)
            {
                case RecordedEvent.Clap: return Near(PoseResult.LeftHand) && Near(PoseResult.RightHand);
                case RecordedEvent.FootStar: case RecordedEvent.Step: return Near(PoseResult.LeftFoot) || Near(PoseResult.RightFoot);
                default: return Sensor.Energy(s.point, Reach) > .35f;
            }
        }

        void Launch(RecordedEvent e)
        {
            switch (e.type)
            {
                case RecordedEvent.Rocks: rock.Launch(Mathf.Clamp(e.lane, 0, 2)); break;
                case RecordedEvent.Jump: jump.Launch(false); break;
                case RecordedEvent.Duck: jump.Launch(true); break;
                default:
                    var point = StarPoint(e);
                    var star = new Star { point = point, launch = clock, type = e.type, image = Game.Sprite(e.type == RecordedEvent.FootStar || e.type == RecordedEvent.Step ? "Foot star" : e.type == RecordedEvent.Clap ? "Clap star" : "Hand star", "star", point, .05f) };
                    // A clap star is pink (both hands), a foot star green, a hand star yellow.
                    if (e.type == RecordedEvent.Clap) star.image.color = new Color(1, .6f, .85f); else if (star.image.name == "Foot star") star.image.color = new Color(.6f, 1, .6f);
                    stars.Add(star);
                    break;
            }
        }
        // Where a recorded star goes for this child: the same place in body units, kept on the screen, a hand
        // star off the body and a foot star clear of a standing foot.
        public Vector2 StarPoint(RecordedEvent e)
        {
            var p = Child.ToScreen(new Vector2(e.x, e.y));
            p.x = Mathf.Clamp(p.x, .06f, .94f); p.y = Mathf.Clamp(p.y, .06f, .94f);
            var z = MotionGame.BodyZone;
            if (e.type == RecordedEvent.HandStar && z.Contains(p)) p.x = p.x < z.center.x ? z.xMin - .05f : z.xMax + .05f;
            // A step star: beside the body on its side, at least knee high, so a foot standing still does not reach it.
            if (e.type == RecordedEvent.Step)
            {
                float side = e.x < 0 ? -1 : 1;
                p = Child.ToScreen(new Vector2(side * Mathf.Max(Mathf.Abs(e.x), .15f), Mathf.Max(e.y, .3f)));
                p.x = Mathf.Clamp(p.x, .06f, .94f); p.y = Mathf.Clamp(p.y, .06f, .5f);
            }
            if (e.type == RecordedEvent.FootStar)
            {
                float side = e.x < 0 ? -1 : 1;
                if (Mathf.Abs(p.x - Child.cx) < .17f) p.x = Mathf.Clamp(Child.cx + side * .17f, .06f, .94f);
                p.y = Mathf.Min(p.y, .3f);
            }
            return p;
        }

        public override void End()
        {
            foreach (var s in stars) Remove(s.image);
            stars.Clear();
            if (rocks) rock.End();
            if (obstacles) { jump.End(); jump.Aim = null; }
        }
    }

    // Diagnosis for the developer (only in the editor and development builds): pictures of the camera with
    // what was found drawn on them (at the calibration and every 1.5 s), and at the end every sample, the
    // learned colours, the body frame and the events, in level-gerak/rekaman/diagnosis/<time>/.
    // The pictures are mirrored like the screen. Pink cells: glove colour; cyan cells: sock colour; red boxes:
    // the gloves taken; orange boxes: the socks taken; white boxes: the pose model's hands and feet.
    public sealed class RecordingDiagnosis
    {
        public static bool Enabled => Application.isEditor || Debug.isDebugBuild;
        public string Folder { get; }
        [Serializable] sealed class Sample { public float t, nose, hipX, hipY; public List<Vector2> hands, feet, poseHands, poseFeet; }
        [Serializable] sealed class Report
        {
            public string name; public float duration, gloveHue, sockHue, gloveSaturation, sockSaturation, noseBase, hipBase; public bool learnedGloves, learnedSocks;
            public BodyFrame frame; public List<RecordedEvent> events; public List<Sample> samples = new List<Sample>();
        }
        public RecordingDiagnosis(string name)
        {
            Folder = System.IO.Path.Combine(RecordingLibrary.Folder, "diagnosis", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try { System.IO.Directory.CreateDirectory(Folder); } catch (Exception e) { Debug.LogWarning("Diagnosis folder not made: " + e.Message); }
        }
        public void Picture(MotionSensor sensor, ColorTracker tracker, MarkerSample s, string label)
        {
            var source = sensor.Pixels; int w = sensor.FrameWidth, h = sensor.FrameHeight;
            if (source == null || w <= 0 || h <= 0) return;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = source[y * w + (w - 1 - x)];
            var mask = tracker.Mask;
            for (int y = 0; y < ColorTracker.Height; y++)
                for (int x = 0; x < ColorTracker.Width; x++)
                {
                    byte m = mask[y * ColorTracker.Width + x]; if (m == 0) continue;
                    // The grid is not mirrored; the picture is.
                    Box(px, w, h, w - 1 - (x * w / ColorTracker.Width), y * h / ColorTracker.Height, 1, m == 1 ? new Color32(255, 0, 255, 255) : new Color32(0, 255, 255, 255));
                }
            foreach (var p in s.poseHands) Box(px, w, h, (int)(p.x * w), (int)(p.y * h), 4, new Color32(255, 255, 255, 255));
            foreach (var p in s.poseFeet) Box(px, w, h, (int)(p.x * w), (int)(p.y * h), 4, new Color32(255, 255, 255, 255));
            foreach (var p in s.hands) Box(px, w, h, (int)(p.x * w), (int)(p.y * h), 8, new Color32(255, 30, 30, 255));
            foreach (var p in s.feet) Box(px, w, h, (int)(p.x * w), (int)(p.y * h), 8, new Color32(255, 150, 0, 255));
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(px); texture.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(Folder, label + ".png"), texture.EncodeToPNG());
            }
            catch (Exception e) { Debug.LogWarning("Diagnosis picture not saved: " + e.Message); }
            finally { UnityEngine.Object.Destroy(texture); }
        }
        // An outlined square around a pixel.
        static void Box(Color32[] px, int w, int h, int cx, int cy, int r, Color32 c)
        {
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    if (r > 1 && x > cx - r && x < cx + r && y > cy - r && y < cy + r) continue;
                    px[y * w + x] = c;
                }
        }
        public void Finish(RecorderGame game, float noseBase, float hipBase)
        {
            var report = new Report
            {
                name = game.RecordingName, duration = game.Duration, gloveHue = game.Tracker.GloveHue, sockHue = game.Tracker.SockHue, gloveSaturation = game.Tracker.GloveSaturation, sockSaturation = game.Tracker.SockSaturation,
                learnedGloves = game.LearnedGloves, learnedSocks = game.LearnedSocks, noseBase = noseBase, hipBase = hipBase,
                frame = game.Frame, events = game.Result != null ? game.Result.events : new List<RecordedEvent>(),
            };
            foreach (var s in game.Samples)
                report.samples.Add(new Sample { t = s.t, nose = s.nose, hipX = s.hipX, hipY = s.hipY, hands = new List<Vector2>(s.hands), feet = new List<Vector2>(s.feet), poseHands = new List<Vector2>(s.poseHands), poseFeet = new List<Vector2>(s.poseFeet) });
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Folder, "rekaman.json"), JsonUtility.ToJson(report, true)); }
            catch (Exception e) { Debug.LogWarning("Diagnosis not saved: " + e.Message); }
            Debug.Log("Rekam Gerakan diagnosis: " + Folder);
        }
    }
}

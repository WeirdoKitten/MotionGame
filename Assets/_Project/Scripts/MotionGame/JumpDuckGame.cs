using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    public enum JumpDuckState { Standing, Airborne, Landing, Ducking, Recovered }

    // Lower-body kinematics for Jump and Duck (docs/motion GDD 04, sections 4-6). Heights are normalized
    // screen v (up). Rise is the hip height above the calibrated standing line in units of the standing
    // hip-to-ankle length, so children of any height and distance give the same numbers.
    public sealed class JumpDuckBody
    {
        // State machine thresholds: Rise in hip-to-ankle lengths, angles in degrees.
        public const float JumpRise = .10f, AnkleLift = .05f, LandRise = .04f;
        public const float DuckDrop = -.15f, DuckKnee = 135, RecoverDrop = -.08f, RecoverKnee = 155;
        // A pre-jump dip lasts under .25 s: a squat becomes a duck only after .3 s, and a fast lift
        // (hip lengths per second) cancels it.
        public const float DuckHold = .3f, DipLift = 1.5f;
        // Scoring is a little kinder than the state machine (GDD 8.1).
        public const float ScoreRise = .10f, ScoreDrop = -.12f;
        // The filters work in reference screen pixels and degrees: the GDD's beta (.007) is tuned for pixels.
        const float Pixels = 900;
        public float Baseline { get; private set; }
        public float Floor { get; private set; }
        public float Length { get; private set; }
        public bool Calibrated => Length > 0;
        public float Rise { get; private set; }
        public float Knee { get; private set; } = 180;
        public float Lift { get; private set; }
        public JumpDuckState State { get; private set; }
        public bool Up => State == JumpDuckState.Airborne || Rise > ScoreRise;
        public bool Down => State == JumpDuckState.Ducking || Rise < ScoreDrop;
        readonly OneEuroFilter hip = new OneEuroFilter(), knee = new OneEuroFilter(), ankle = new OneEuroFilter();
        float squat, lastTime = -1, sumHip, sumAnkle;
        public int CalibrationSamples { get; private set; }

        public void Clear() { Length = 0; ResetCalibration(); Restart(); }
        public void ResetCalibration() { sumHip = sumAnkle = 0; CalibrationSamples = 0; }
        public void AddCalibration(float hipY, float ankleY) { sumHip += hipY; sumAnkle += ankleY; CalibrationSamples++; }
        // Averages the standing samples into Y_baseline, Y_floor and L_ref; false when there were none.
        public bool FinishCalibration()
        {
            if (CalibrationSamples == 0) return false;
            Calibrate(sumHip / CalibrationSamples, sumAnkle / CalibrationSamples); ResetCalibration(); return true;
        }
        public void Calibrate(float hipY, float ankleY)
        {
            Baseline = hipY; Floor = ankleY; Length = Mathf.Max(.05f, hipY - ankleY); Restart();
        }
        void Restart()
        {
            hip.Reset(); knee.Reset(); ankle.Reset();
            Rise = 0; Knee = 180; Lift = 0; State = JumpDuckState.Standing; squat = 0; lastTime = -1;
        }
        // One body sample taken at `time` (seconds). NaN knee angle or ankle = not seen; the rule that needs
        // it is then left out, so a child whose feet are out of view can still play.
        public JumpDuckState Step(float hipY, float kneeAngle, float ankleY, float time)
        {
            if (!Calibrated || (lastTime >= 0 && time <= lastTime)) return State;
            float dt = lastTime < 0 ? 0 : time - lastTime; lastTime = time;
            Rise = (hip.Filter(hipY * Pixels, time) / Pixels - Baseline) / Length;
            float speed = hip.Derivative / Pixels / Length;
            bool kneeSeen = !float.IsNaN(kneeAngle), ankleSeen = !float.IsNaN(ankleY);
            if (kneeSeen) Knee = knee.Filter(kneeAngle, time);
            if (ankleSeen) Lift = (ankle.Filter(ankleY * Pixels, time) / Pixels - Floor) / Length;
            switch (State)
            {
                case JumpDuckState.Airborne:
                    if (Rise < LandRise) State = JumpDuckState.Landing;
                    break;
                case JumpDuckState.Ducking:
                    if (Rise > RecoverDrop && (!kneeSeen || Knee > RecoverKnee)) State = JumpDuckState.Recovered;
                    break;
                default:
                    // Landing and Recovered last one sample, then the child is standing again.
                    State = JumpDuckState.Standing;
                    if (Rise > JumpRise && (!ankleSeen || Lift > AnkleLift)) { State = JumpDuckState.Airborne; squat = 0; }
                    else if (Rise < DuckDrop && (!kneeSeen || Knee < DuckKnee))
                    {
                        squat = speed > DipLift ? 0 : squat + dt;
                        if (squat >= DuckHold) State = JumpDuckState.Ducking;
                    }
                    else squat = 0;
                    break;
            }
            return State;
        }
        // Knee flexion from three joints: 180 = straight leg.
        public static float KneeAngle(Vector2 hip, Vector2 knee, Vector2 ankle) => Vector2.Angle(hip - knee, ankle - knee);
    }

    // 4. Jump and Duck: logs roll in low (jump over them) and rocks swing in on a vine at head height (duck
    // under them). The pose model's hips, knees and ankles drive JumpDuckBody; without a pose the camera
    // motion above or around the head stands in, and keys or clicks simulate the moves (testing mode).
    public sealed class JumpDuckMechanic : MotionMechanic
    {
        protected override Sfx HitSound => Sfx.Jump;
        protected override bool MissSound => true;
        public enum Kind { Mixed, JumpOnly, DuckOnly }
        public Kind Pattern = Kind.Mixed;
        // A recorded block sends the obstacles itself (Launch) at the times of the recording, toward where the
        // child stands (Aim, screen x; the middle when not set).
        public bool Scheduled;
        public System.Func<float> Aim;
        float X => Aim != null ? Mathf.Clamp(Aim(), .2f, .8f) : .5f;
        public override string Instruction => Pattern == Kind.JumpOnly ? "Lompat melewati kayunya!"
            : Pattern == Kind.DuckOnly ? "Merunduk di bawah batunya!" : "Lompat untuk rintangan bawah, merunduk untuk rintangan atas!";
        public override string Background => "bg-jump";
        public override bool HandsAndFeetOnly => false;
        public const float HorizonY = .65f, LowY = .14f, HighY = .75f, StartSize = .05f, EndSize = .2f, SimulatedJump = .4f;
        // Seconds an obstacle takes to arrive, and the time between obstacles (first and last of a round).
        public float Travel => Pick(3f, 2.4f, 2f);
        float FirstInterval => Pick(3.4f, 2.5f, 1.9f);
        float LastInterval => Pick(2.8f, 1.8f, 1.4f);
        // The obstacle is judged from a little before it arrives to a little after, so a child who moves a
        // moment early or late still clears it.
        float Early => Pick(.5f, .35f, .3f);
        float Late => Pick(.35f, .25f, .2f);
        public JumpDuckBody Body { get; } = new JumpDuckBody();
        sealed class Obstacle { public Image image; public RectTransform vine; public bool high, warned; public float age; }
        readonly List<Obstacle> obstacles = new List<Obstacle>();
        Image floorPad, skyPad, marker;
        // In a recorded block the warning pads and the star on the body show only while a log or a hanging rock
        // is coming (and a moment after), not from the start of the block to its end.
        float hintShow = 1, hintLinger;
        public const float HintLinger = .8f;
        public float HintAlpha => hintShow;
        float wait, elapsed, jumpTime, duckTime, lastPose, headMotion, motionRest, lastCalibration;
        int run;
        bool lastHigh, poseCalibrated;
        protected override bool Idle => obstacles.Count == 0;

        public override void Reset() { Body.Clear(); poseCalibrated = false; lastPose = -1; lastCalibration = 0; }
        public override void Begin()
        {
            base.Begin(); obstacles.Clear();
            run = 0; wait = .8f; elapsed = 0; jumpTime = duckTime = 0; headMotion = motionRest = 0; hintShow = Scheduled ? 0 : 1; hintLinger = 0;
            // Warning pads: the floor flashes red for a log, the sky over the head flashes yellow for a rock.
            floorPad = Pad("Floor pad", .3f, .02f, .7f, .27f);
            skyPad = Pad("Sky pad", .3f, .63f, .7f, .88f);
            marker = Game.Sprite("Player", "star", new Vector2(.5f, .45f), .07f); marker.color = new Color(.85f, 1, .9f, .9f);
        }
        Image Pad(string name, float x0, float y0, float x1, float y1)
        {
            var pad = UiKit.Panel(name, Area, Color.clear); var image = pad.GetComponent<Image>(); image.raycastTarget = false;
            pad.anchorMin = new Vector2(x0, y0); pad.anchorMax = new Vector2(x1, y1); pad.offsetMin = pad.offsetMax = Vector2.zero;
            return image;
        }

        // Baseline: average standing hips and ankles while the child keeps still in the guide.
        public override void Calibrating()
        {
            if (Game.Calibration < lastCalibration) Body.ResetCalibration();
            lastCalibration = Game.Calibration;
            if (Game.Holding && NewPose() && Legs(out float hip, out _, out float ankle)) Body.AddCalibration(hip, Standing(hip, ankle));
        }
        // Ankles out of view: assume the usual hip-to-ankle length of a child standing in the guide.
        public const float TypicalLeg = .32f;
        static float Standing(float hip, float ankle) => float.IsNaN(ankle) ? hip - TypicalLeg : ankle;
        public override void Calibrated() { poseCalibrated = Body.FinishCalibration(); }

        // Keys and clicks (GDD 9.2): up/space = jump, down/ctrl held = duck; click high = duck, low = jump.
        public void SimulateJump() { jumpTime = SimulatedJump; duckTime = 0; }
        public void SimulateDuck(float seconds = .9f) { duckTime = Mathf.Max(duckTime, seconds); jumpTime = 0; }

        public override void Tick(float dt)
        {
            elapsed += dt;
            ReadInput(dt);
            Sense();
            jumpTime = Mathf.Max(0, jumpTime - dt); duckTime = Mathf.Max(0, duckTime - dt);
            Indicators(dt);
            if (!Scheduled && MoreToSend && (wait -= dt) <= 0) Spawn();
            for (int i = obstacles.Count - 1; i >= 0; i--) if (Move(obstacles[i], dt)) { RemoveObstacle(obstacles[i]); obstacles.RemoveAt(i); }
        }

        void ReadInput(float dt)
        {
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.upArrowKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame) SimulateJump();
                if (keys.downArrowKey.isPressed || keys.leftCtrlKey.isPressed || keys.rightCtrlKey.isPressed) SimulateDuck(.1f);
            }
            Vector2? press = null;
            var touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.wasPressedThisFrame) press = touch.primaryTouch.position.ReadValue();
            else if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) press = Mouse.current.position.ReadValue();
            if (press.HasValue && Screen.height > 0) { if (press.Value.y / Screen.height > .5f) SimulateDuck(); else SimulateJump(); }
            // Camera without a pose: motion above the head is a jump; motion only around the head (it is
            // moving down) for a moment is a duck. A rough stand-in, kept quiet for a moment after each move.
            if (Sensor.HasCamera && !Sensor.PoseActive)
            {
                var z = MotionGame.BodyZone;
                float above = Sensor.Total(new Rect(z.xMin - .04f, z.yMax, z.width + .08f, 1 - z.yMax));
                float head = Sensor.Total(new Rect(z.xMin, z.yMax - .18f, z.width, .18f));
                headMotion = head > 4 && above < .5f ? headMotion + dt : 0;
                if ((motionRest -= dt) <= 0)
                {
                    if (above > 3) { SimulateJump(); motionRest = .6f; }
                    else if (headMotion > .15f) { SimulateDuck(); motionRest = 1; }
                }
            }
        }

        bool NewPose()
        {
            if (!Sensor.PoseActive || Sensor.PoseSeenAt == lastPose) return false;
            lastPose = Sensor.PoseSeenAt; return true;
        }
        // Hip centre, knee angle (average of the legs fully seen) and ankle height from the pose; NaN = not seen.
        bool Legs(out float hip, out float kneeAngle, out float ankle)
        {
            var p = Sensor.Pose; hip = kneeAngle = ankle = float.NaN;
            bool l = p.legSeen[PoseResult.LeftHip], r = p.legSeen[PoseResult.RightHip];
            if (!l && !r) return false;
            hip = l && r ? (p.legs[PoseResult.LeftHip].y + p.legs[PoseResult.RightHip].y) * .5f : p.legs[l ? PoseResult.LeftHip : PoseResult.RightHip].y;
            // Joint positions in camera pixels' proportions, so the angle is not stretched by the screen.
            float aspect = Sensor.Preview != null ? (float)Sensor.Preview.width / Sensor.Preview.height : 4 / 3f;
            Vector2 Joint(int i) => new Vector2(p.legs[i].x * aspect, p.legs[i].y);
            float angles = 0, ankles = 0; int legs = 0, feet = 0;
            for (int side = 0; side < 2; side++)
            {
                int h = PoseResult.LeftHip + side, k = PoseResult.LeftKnee + side, a = PoseResult.LeftAnkle + side;
                if (p.legSeen[a]) { ankles += p.legs[a].y; feet++; }
                if (p.legSeen[h] && p.legSeen[k] && p.legSeen[a]) { angles += JumpDuckBody.KneeAngle(Joint(h), Joint(k), Joint(a)); legs++; }
            }
            if (legs > 0) kneeAngle = angles / legs;
            if (feet > 0) ankle = ankles / feet;
            return true;
        }

        void Sense()
        {
            float now = Time.unscaledTime;
            bool simulated = jumpTime > 0 || duckTime > 0;
            if (!simulated && NewPose() && Legs(out float hip, out float kneeAngle, out float ankle))
            {
                // Pose found only after the calibration: take the first standing moments as the baseline.
                if (!poseCalibrated)
                {
                    Body.AddCalibration(hip, Standing(hip, ankle));
                    if (Body.CalibrationSamples >= 8) poseCalibrated = Body.FinishCalibration();
                    return;
                }
                Body.Step(hip, kneeAngle, ankle, Sensor.PoseSeenAt);
                return;
            }
            if (!simulated && Sensor.PoseActive) return; // waiting for the next pose frame
            // Simulated body (keys, clicks, camera motion, or standing still when nothing is seen).
            if (!Body.Calibrated) Body.Calibrate(.45f, .45f - TypicalLeg);
            float rise = 0, knee = 175, lift = 0;
            if (jumpTime > 0) { rise = lift = .3f * Mathf.Sin((1 - jumpTime / SimulatedJump) * Mathf.PI); }
            else if (duckTime > 0) { rise = -.3f; knee = 100; }
            Body.Step(Body.Baseline + rise * Body.Length, knee, Body.Floor + lift * Body.Length, now);
        }

        void Indicators(float dt)
        {
            if (Scheduled)
            {
                hintLinger = obstacles.Count > 0 ? HintLinger : Mathf.Max(0, hintLinger - dt);
                hintShow = Mathf.MoveTowards(hintShow, hintLinger > 0 ? 1 : 0, dt * 4);
            }
            float blink = .5f + .5f * Mathf.Sin(Time.unscaledTime * 10), h = hintShow;
            bool low = obstacles.Exists(o => !o.high && o.age > Travel * .4f), high = obstacles.Exists(o => o.high && o.age > Travel * .4f);
            floorPad.color = low ? new Color(1, .25f, .2f, (.18f + .17f * blink) * h) : new Color(.4f, 1, .5f, .08f * h);
            skyPad.color = high ? new Color(1, .85f, .2f, (.18f + .17f * blink) * h) : new Color(.6f, .8f, 1, .05f * h);
            // The star on the body follows the hip: up when jumping, down when ducking.
            float x = X;
            if (Aim != null)
            {
                floorPad.rectTransform.anchorMin = new Vector2(x - .2f, .02f); floorPad.rectTransform.anchorMax = new Vector2(x + .2f, .27f);
                skyPad.rectTransform.anchorMin = new Vector2(x - .2f, .63f); skyPad.rectTransform.anchorMax = new Vector2(x + .2f, .88f);
            }
            bool showMarker = ShowMarker && h > .01f;
            if (marker.gameObject.activeSelf != showMarker) marker.gameObject.SetActive(showMarker);
            if (!showMarker) return;
            MotionGame.Place(marker.rectTransform, new Vector2(x, .45f + Mathf.Clamp(Body.Rise, -.5f, .5f) * .4f), .07f);
            marker.color = Body.Up ? new Color(1, .9f, .35f, h) : Body.Down ? new Color(.5f, 1, .6f, h) : new Color(.85f, 1, .9f, .9f * h);
        }
        // A simulated jump or duck (keys, clicks, camera motion) moves the character; a live pose drives it otherwise.
        public override bool DriveAvatar(float dt)
        {
            if (Sensor.PoseActive && jumpTime <= 0 && duckTime <= 0) return false;
            Avatar.ApplySynthetic(X, Mathf.Clamp(Body.Rise, -.45f, .5f), Body.Down, dt); return true;
        }

        void Spawn()
        {
            // Mixed: waves 1-3 teach (low, high, low), then random, never three of a kind in a row.
            int wave = Sent;
            bool high = Pattern == Kind.JumpOnly ? false : Pattern == Kind.DuckOnly ? true : wave < 3 ? wave == 1 : Random.value < .5f;
            if (Pattern == Kind.Mixed && wave >= 3 && run >= 2 && high == lastHigh) high = !high;
            run = high == lastHigh && wave > 0 ? run + 1 : 1; lastHigh = high;
            Add(high);
            Sent++;
            // The pace picks up through the round (a level block: through its obstacles).
            float through = Count > 0 ? (float)Sent / Count : elapsed / MotionGame.PlayTime;
            wait = Mathf.Lerp(FirstInterval, LastInterval, through);
        }
        // One obstacle now: a hanging rock (high) or a log.
        public void Launch(bool high) { Add(high); Sent++; lastHigh = high; }
        void Add(bool high)
        {
            var o = new Obstacle { high = high };
            if (high)
            {
                o.vine = UiKit.Panel("Vine", Area, new Color(.36f, .25f, .13f, .95f));
                o.vine.GetComponent<Image>().raycastTarget = false;
            }
            o.image = Game.Sprite(high ? "High obstacle" : "Low obstacle", high ? "rock-high" : "log", new Vector2(.5f, HorizonY), StartSize);
            // Farther obstacles are drawn behind nearer ones (after the two pads), the vine behind its rock.
            o.image.transform.SetSiblingIndex(2); if (o.vine != null) o.vine.SetSiblingIndex(2);
            obstacles.Add(o);
        }

        // Moves one obstacle toward the child and judges it on arrival; true when it is done.
        bool Move(Obstacle o, float dt)
        {
            o.age += dt;
            float t = o.age / Travel, y = Mathf.Lerp(HorizonY, o.high ? HighY : LowY, t), size = Mathf.LerpUnclamped(StartSize, EndSize, t);
            var point = new Vector2(Mathf.Lerp(.5f, X, t), y);
            if (o.high)
            {
                // Hangs from a vine and swings a little.
                MotionGame.Place(o.image.rectTransform, point, size);
                o.image.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(o.age * 4) * 8);
                o.vine.anchorMin = new Vector2(point.x, y + size * .35f); o.vine.anchorMax = new Vector2(point.x, 1);
                o.vine.sizeDelta = new Vector2(Mathf.Lerp(3, 9, t), 0); o.vine.anchoredPosition = Vector2.zero;
            }
            else
            {
                // Rolls along the path with a small bump.
                MotionGame.Place(o.image.rectTransform, point + new Vector2(0, Mathf.Abs(Mathf.Sin(o.age * 6)) * .01f), size);
            }
            if (!o.warned && t > .5f) { o.warned = true; Game.Cue(o.high ? "Merunduk!" : "Lompat!", 1); }
            if (o.age < Travel - Early) return false;
            if (o.high ? Body.Down : Body.Up)
            {
                Hit();
                Game.Burst(point, o.high ? new Color(.6f, 1, .6f) : new Color(1, .9f, .4f)); Game.Cue(o.high ? "Keren!" : "Hebat!", .8f);
                return true;
            }
            if (o.age < Travel + Late) return false;
            Miss(); Game.Cue(o.high ? "Awas kepalanya!" : "Lompat lebih tinggi!", .9f);
            return true;
        }
        static void RemoveObstacle(Obstacle o)
        {
            if (o.image != null) Object.Destroy(o.image.gameObject);
            if (o.vine != null) Object.Destroy(o.vine.gameObject);
        }
        public override void End()
        {
            foreach (var o in obstacles) RemoveObstacle(o);
            obstacles.Clear();
            Remove(floorPad); Remove(skyPad); Remove(marker); floorPad = skyPad = marker = null;
        }

        // For tests: the next obstacle to arrive (-1 none, 0 low, 1 high) and seconds until it arrives.
        public int NextObstacle => obstacles.Count > 0 ? (obstacles[0].high ? 1 : 0) : -1;
        public float NextArrival => obstacles.Count > 0 ? Travel - obstacles[0].age : -1;
    }

    // 4. Jump and Duck as its own game: one endless round at Medium.
    public sealed class JumpDuckGame : SingleMechanicGame<JumpDuckMechanic>
    {
        public JumpDuckBody Body => Mechanic.Body;
        public int Cleared => Mechanic.Points;
        public int Misses => Mechanic.Misses;
        public void SimulateJump() => Mechanic.SimulateJump();
        public void SimulateDuck(float seconds = .9f) => Mechanic.SimulateDuck(seconds);
        public int NextObstacle => Mechanic.NextObstacle;
        public float NextArrival => Mechanic.NextArrival;
    }
}

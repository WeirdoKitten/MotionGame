using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    public enum Difficulty { Easy, Medium, Hard }

    // What happens on the screen in one motion game (stars, a line, rocks, obstacles), run by a MotionGame.
    // The classic games each run one mechanic endlessly at Medium, which plays exactly as before; a level
    // (LevelGame) runs them in turn, each for a set number of items at its own difficulty.
    public abstract class MotionMechanic
    {
        public MotionGame Game { get; private set; }
        protected MotionSensor Sensor => Game.Sensor;
        protected RectTransform Area => Game.Area;
        public Difficulty Difficulty = Difficulty.Medium;
        // Items in a level block (stars, lines, rock waves, obstacles); 0 = endless.
        public int Count;
        // Items sent so far, and how they ended.
        public int Sent { get; protected set; }
        int points, misses;
        public virtual int Points => points;
        public virtual int Misses => misses;
        protected bool MoreToSend => Count <= 0 || Sent < Count;
        // Nothing of this mechanic is still on its way (no star, line, rock or obstacle).
        protected abstract bool Idle { get; }
        // For a mechanic that runs others (a recorded block): nothing of this one is on the screen.
        public bool Empty => Idle;
        public bool Finished => Count > 0 && Sent >= Count && Idle;
        // 0..1 through the block's items.
        public float Completion => Count > 0 ? Mathf.Clamp01((Sent - (Idle ? 0 : .5f)) / Count) : 0;
        public abstract string Instruction { get; }
        public abstract string Background { get; }
        // Motion in the body zone is ignored (only hands and feet count) unless the whole body plays.
        public virtual bool HandsAndFeetOnly => true;
        protected float Pick(float easy, float medium, float hard) => Difficulty == Difficulty.Easy ? easy : Difficulty == Difficulty.Hard ? hard : medium;
        public void Attach(MotionGame game) => Game = game;
        // A new round (before the calibration): forget the child's body.
        public virtual void Reset() { }
        // The mechanic starts sending its items.
        public virtual void Begin() { Sent = 0; points = 0; misses = 0; }
        public abstract void Tick(float dt);
        // Removes what is left on the screen.
        public virtual void End() { }
        public virtual void Calibrating() { }
        public virtual void Calibrated() { }
        protected PoseAvatar Avatar => Game.Avatar;
        // The star markers on the body only show when there is no character on screen.
        protected bool ShowMarker => Avatar == null || !Avatar.gameObject.activeSelf;
        // A mechanic that moves the character itself (no pose, or mid-jump) does it here and returns true.
        public virtual bool DriveAvatar(float dt) => false;
        // The sound of a reached goal (a caught star by default), and whether a miss is heard: only when
        // something hits the child (a rock, a vine), not for every star that goes by.
        protected virtual Sfx HitSound => Sfx.Catch;
        protected virtual bool MissSound => false;
        protected void Hit() { points++; Game.AddPoint(); Avatar?.SetExpression(AvatarExpression.Happy, .9f); MotionSfx.Play(HitSound); }
        protected void Miss() { misses++; Avatar?.SetExpression(AvatarExpression.Oops, .8f); if (MissSound) MotionSfx.Play(Sfx.Oops); }
        protected static void Remove(Component c) { if (c != null) Object.Destroy(c.gameObject); }
    }

    // A classic game: one mechanic, endless, at Medium.
    public abstract class SingleMechanicGame<T> : MotionGame where T : MotionMechanic, new()
    {
        public T Mechanic { get; } = new T();
        protected override string Instruction => Mechanic.Instruction;
        protected override bool HandsAndFeetOnly => Mechanic.HandsAndFeetOnly;
        protected override void Setup() { Mechanic.Attach(this); Mechanic.Reset(); Mechanic.Begin(); }
        protected override void Calibrating() => Mechanic.Calibrating();
        protected override void Calibrated() => Mechanic.Calibrated();
        protected override void Tick(float dt) => Mechanic.Tick(dt);
        protected override void UpdateAvatar(float dt) { if (!Mechanic.DriveAvatar(dt)) base.UpdateAvatar(dt); }
    }

    // 1. Stars appear and grow as they come close; a hand or foot on the star catches it.
    public sealed class StarMechanic : MotionMechanic
    {
        public enum Spots { Mixed, Hands, Feet }
        public Spots Where = Spots.Mixed;
        // Hands: out to the sides and up; feet: low beside the legs. Never on the body.
        static readonly Vector2[] Mixed =
        {
            new Vector2(.28f, .6f), new Vector2(.72f, .6f), new Vector2(.25f, .78f), new Vector2(.75f, .78f), new Vector2(.36f, .14f),
            new Vector2(.64f, .14f), new Vector2(.2f, .45f), new Vector2(.8f, .45f), new Vector2(.34f, .93f), new Vector2(.66f, .93f),
        };
        static readonly Vector2[] Hands =
        {
            new Vector2(.28f, .6f), new Vector2(.72f, .6f), new Vector2(.25f, .78f), new Vector2(.75f, .78f),
            new Vector2(.2f, .45f), new Vector2(.8f, .45f), new Vector2(.34f, .93f), new Vector2(.66f, .93f),
        };
        // Far enough beside the legs that a foot standing still does not reach them.
        static readonly Vector2[] Feet =
        {
            new Vector2(.3f, .14f), new Vector2(.7f, .14f), new Vector2(.27f, .1f), new Vector2(.73f, .1f), new Vector2(.32f, .2f), new Vector2(.68f, .2f),
        };
        public override string Instruction => Where == Spots.Hands ? "Tangkap bintangnya dengan tanganmu!"
            : Where == Spots.Feet ? "Sentuh bintangnya dengan kakimu!" : "Tangkap bintangnya dengan tangan atau kakimu!";
        public override string Background => "bg-star";
        public Image Star { get; private set; }
        public Vector2 StarPoint { get; private set; }
        float age, wait;
        int next;
        protected override bool Idle => Star == null;
        Vector2[] Pattern => Where == Spots.Hands ? Hands : Where == Spots.Feet ? Feet : Mixed;
        // How long a star waits to be caught, how fast it grows, the pause after it and how near the hand must be.
        float Life => Pick(8, 6, 3.5f);
        float Grow => Pick(1.4f, 1.2f, .8f);
        float Pause => Pick(.9f, .5f, .25f);
        float Reach => Pick(.08f, .07f, .06f);
        public override void Begin() { base.Begin(); next = 0; wait = .3f; Star = null; }
        public override void Tick(float dt)
        {
            if (Star == null)
            {
                if (!MoreToSend || (wait -= dt) > 0) return;
                var pattern = Pattern;
                // After the first round of spots they move a little; foot stars stay put, clear of a standing foot.
                bool jitter = next >= pattern.Length && Where != Spots.Feet;
                StarPoint = pattern[next % pattern.Length] + (jitter ? new Vector2(Random.Range(-.04f, .04f), Random.Range(-.03f, .03f)) : Vector2.zero);
                next++; Sent++; age = 0;
                Star = Game.Sprite("Star", "star", StarPoint, .05f);
                return;
            }
            age += dt;
            // Approach: the star grows, then waits to be caught.
            float grow = Mathf.Clamp01(age / Grow), size = Mathf.Lerp(.05f, .2f, grow);
            var shown = StarPoint + new Vector2(0, Mathf.Sin(age * 3) * .01f);
            MotionGame.Place(Star.rectTransform, shown, size);
            Star.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(age * 2) * 10);
            if (grow >= .6f && Game.Touch(shown, size, Reach, .35f))
            {
                Hit(); Game.Burst(StarPoint, new Color(1, .9f, .4f)); Game.Cue("Hebat!", .8f);
                Remove(Star); Star = null; wait = Pause;
            }
            else if (age > Life)
            {
                Miss(); Game.Cue("Coba lagi!", .8f); Remove(Star); Star = null; wait = Pause;
            }
        }
        public override void End() { Remove(Star); Star = null; }
    }

    // 2. A glowing star leads along a dotted line; keep moving your hand on the star to pull it forward.
    // Finishing a line lights it gold and the next shape appears.
    public sealed class LineMechanic : MotionMechanic
    {
        protected override Sfx HitSound => Sfx.LineDone;
        static Vector2[] Shape(int index)
        {
            var points = new List<Vector2>();
            for (int i = 0; i <= 24; i++)
            {
                float t = i / 24f;
                switch (index % 5)
                {
                    // Right hand up the right side; left hand zigzags down the left side.
                    case 0: points.Add(new Vector2(.74f, Mathf.Lerp(.3f, .85f, t))); break;
                    case 1: points.Add(new Vector2(.26f + (Mathf.PingPong(t * 4, 1) - .5f) * .12f, Mathf.Lerp(.85f, .3f, t))); break;
                    // Feet: along the floor under the body.
                    case 2: points.Add(new Vector2(Mathf.Lerp(.2f, .8f, t), .13f)); break;
                    // Right hand waves down the right side; both hands arch over the head.
                    case 3: points.Add(new Vector2(.72f + Mathf.Sin(t * Mathf.PI * 2) * .07f, Mathf.Lerp(.85f, .3f, t))); break;
                    default: points.Add(new Vector2(.5f - Mathf.Cos(t * Mathf.PI) * .3f, .6f + Mathf.Sin(t * Mathf.PI) * .33f)); break;
                }
            }
            return points.ToArray();
        }
        // Easy: the straight lines; Medium: all five in turn (the classic game); Hard: zigzag, wave and arch.
        static readonly int[] EasyShapes = { 0, 2 }, AllShapes = { 0, 1, 2, 3, 4 }, HardShapes = { 1, 3, 4 };
        public override string Instruction => "Ikuti bintang di garis dengan tangan atau kakimu!";
        public override string Background => "bg-line";
        public Vector2[] Path { get; private set; }
        // How far the star is along the line (0..1).
        public float Along { get; private set; }
        public int Lines { get; private set; }
        public Vector2 Leader => Point(Along);
        readonly List<Image> dots = new List<Image>();
        Image leader;
        float lineTime;
        protected override bool Idle => Path == null;
        float Reach => Pick(.1f, .08f, .065f);
        float Speed => Pick(.2f, .22f, .26f);
        // In a level a line the child cannot finish is let go after this long.
        float GiveUp => Pick(40, 30, 25);
        public override void Begin() { base.Begin(); Lines = 0; dots.Clear(); leader = null; Path = null; NewLine(); }
        void Clear()
        {
            foreach (var d in dots) Remove(d);
            dots.Clear(); Remove(leader); leader = null; Path = null;
        }
        void NewLine()
        {
            Clear();
            if (!MoreToSend) return;
            var shapes = Difficulty == Difficulty.Easy ? EasyShapes : Difficulty == Difficulty.Hard ? HardShapes : AllShapes;
            Path = Shape(shapes[Sent % shapes.Length]); Along = 0; lineTime = 0; Sent++;
            for (int i = 0; i < Path.Length; i++) { var dot = Game.Sprite("Line dot", "star", Path[i], .03f); dot.color = new Color(.5f, .9f, 1f, .75f); dots.Add(dot); }
            leader = Game.Sprite("Leader", "star", Path[0], .13f);
        }
        Vector2 Point(float progress)
        {
            if (Path == null) return Vector2.zero;
            float f = Mathf.Clamp01(progress) * (Path.Length - 1); int i = Mathf.Min(Path.Length - 2, (int)f);
            return Vector2.Lerp(Path[i], Path[i + 1], f - i);
        }
        public override void Tick(float dt)
        {
            if (Path == null) return;
            lineTime += dt;
            var point = Leader;
            // Moving on (or just ahead of) the leader pulls it along; the corridor is generous.
            bool touching = Game.Touch(point, .13f, Reach, .3f) || Game.Touch(Point(Along + .04f), .13f, Reach, .3f);
            // Where a line passes over the body the star glides on by itself.
            if (MotionGame.BodyZone.Contains(point)) touching = true;
            if (touching) Along = Mathf.Min(1, Along + dt * Speed);
            MotionGame.Place(leader.rectTransform, Leader, .13f + Mathf.Sin(Time.unscaledTime * 6) * .01f);
            int lit = Mathf.FloorToInt(Along * (Path.Length - 1));
            for (int i = 0; i <= lit && i < dots.Count; i++) dots[i].color = new Color(1, .85f, .3f, 1);
            if (Along >= 1)
            {
                Hit(); Lines++; Game.Burst(point, new Color(1, .9f, .4f)); Game.Cue("Garis selesai!", 1);
                NewLine();
            }
            else if (Count > 0 && lineTime > GiveUp) { Miss(); Game.Cue("Garis berikutnya!", 1); NewLine(); }
        }
        public override void End() => Clear();
    }

    // 3. Rocks roll toward one or two of three lanes; step your body left or right into a free lane. The
    // body position is the hips (pose) or the centre of the camera motion.
    public sealed class RockMechanic : MotionMechanic
    {
        protected override Sfx HitSound => Sfx.Dodge;
        protected override bool MissSound => true;
        public static readonly float[] Lanes = { .22f, .5f, .78f };
        public enum Kind { Random, Zigzag }
        // Zigzag: two rocks a wave, the free lane swapping between left and right, so the child crosses over.
        public Kind Pattern = Kind.Random;
        // A recorded block sends the waves itself (Launch) at the times of the recording.
        public bool Scheduled;
        public override string Instruction => Pattern == Kind.Zigzag ? "Geser badanmu ke kiri dan ke kanan, hindari batunya!" : "Geser badanmu ke kiri atau kanan, hindari batunya!";
        public override string Background => "bg-rock";
        // This game follows the whole body.
        public override bool HandsAndFeetOnly => false;
        public float Body { get; private set; } = .5f;
        public int BodyLane => Body < .36f ? 0 : Body > .64f ? 2 : 1;
        sealed class Rock { public Image image; public int lane; public float age; }
        readonly List<Rock> rocks = new List<Rock>();
        Image player;
        readonly Image[] laneMarks = new Image[3];
        // How much of the lane pads (and the player marker) shows. A scheduled block (a recording) shows them only
        // while rocks are on the way, plus a moment after, so they do not sit on the screen from the start.
        float hintShow, hintLinger;
        public const float HintLinger = .8f;
        public float HintAlpha => hintShow;
        float wait;
        protected override bool Idle => rocks.Count == 0;
        // Seconds a rock takes to reach the child.
        public float Travel => Pick(3.2f, 2.6f, 2.1f);
        public override void Begin()
        {
            base.Begin(); rocks.Clear(); Body = .5f; wait = .8f; hintShow = Scheduled ? 0f : 1f; hintLinger = 0;
            // Lane pads at the child's end of the path: red where a rock is coming, green where it is safe.
            for (int lane = 0; lane < 3; lane++)
            {
                var pad = UiKit.Panel("Lane " + lane, Area, new Color(.4f, 1, .5f, .2f * hintShow)); pad.GetComponent<Image>().raycastTarget = false;
                pad.anchorMin = new Vector2(Lanes[lane] - .13f, .03f); pad.anchorMax = new Vector2(Lanes[lane] + .13f, .25f); pad.offsetMin = pad.offsetMax = Vector2.zero;
                laneMarks[lane] = pad.GetComponent<Image>();
            }
            player = Game.Sprite("Player", "star", new Vector2(.5f, .14f), .12f); player.color = new Color(.6f, 1f, .7f, hintShow); player.gameObject.SetActive(hintShow > 0);
        }
        public override void Tick(float dt)
        {
            var centre = Sensor.Centroid();
            if (centre.HasValue) Body = Mathf.Lerp(Body, centre.Value.x, 1 - Mathf.Exp(-dt * 6));
            if (!Scheduled) hintShow = 1f;
            else
            {
                hintLinger = rocks.Count > 0 ? HintLinger : Mathf.Max(0, hintLinger - dt);
                hintShow = Mathf.MoveTowards(hintShow, hintLinger > 0 ? 1f : 0f, dt * 4f);
            }
            bool marker = ShowMarker && hintShow > .01f;
            if (player.gameObject.activeSelf != marker) player.gameObject.SetActive(marker);
            if (marker) { var pc = player.color; pc.a = hintShow; player.color = pc; }
            if (ShowMarker) MotionGame.Place(player.rectTransform, new Vector2(Lanes[BodyLane], .14f), .12f);
            for (int lane = 0; lane < 3; lane++)
            {
                bool danger = rocks.Exists(r => r.lane == lane && r.age > Travel * .25f);
                laneMarks[lane].color = danger ? new Color(1, .25f, .2f, (.28f + .12f * Mathf.Sin(Time.unscaledTime * 10)) * hintShow) : new Color(.4f, 1, .5f, (lane == BodyLane ? .3f : .15f) * hintShow);
            }
            if (!Scheduled && MoreToSend && (wait -= dt) <= 0) Send();
            for (int i = rocks.Count - 1; i >= 0; i--)
            {
                var rock = rocks[i]; rock.age += dt;
                float t = rock.age / Travel;
                // Rolls down the path toward the child, growing as it comes near.
                MotionGame.Place(rock.image.rectTransform, new Vector2(Mathf.Lerp(.5f, Lanes[rock.lane], t), Mathf.Lerp(.72f, .14f, t)), Mathf.Lerp(.05f, .2f, t));
                rock.image.rectTransform.localRotation = Quaternion.Euler(0, 0, -rock.age * 160);
                if (t < 1) continue;
                if (rock.lane == BodyLane) { Miss(); Game.Cue("Awas!", .8f); }
                else { Hit(); Game.Burst(new Vector2(Lanes[BodyLane], .2f), new Color(.7f, 1, .7f)); Game.Cue("Hebat!", .6f); }
                Remove(rock.image); rocks.RemoveAt(i);
            }
        }
        // Without a pose the character stands where the camera motion puts the body.
        public override bool DriveAvatar(float dt)
        {
            if (Sensor.PoseActive) return false;
            Avatar.ApplySynthetic(Body, 0f, false, dt); return true;
        }
        // One wave: one rock early on (Easy: always), two later (Hard: from the start), always leaving a free lane.
        void Send()
        {
            bool zigzag = Pattern == Kind.Zigzag;
            int free = zigzag ? (Sent % 2 == 0 ? 0 : 2) : Random.Range(0, 3);
            bool two = zigzag || (Difficulty == Difficulty.Medium && Sent >= 4) || Difficulty == Difficulty.Hard;
            for (int lane = 0; lane < 3; lane++)
            {
                bool send = two ? lane != free : lane == (free + 1) % 3;
                if (!send) continue;
                var image = Game.Sprite("Rock", "rock", new Vector2(Lanes[lane], .75f), .05f);
                rocks.Add(new Rock { image = image, lane = lane });
            }
            Sent++;
            wait = Pick(3.4f, Mathf.Max(1.6f, 3f - Sent * .08f), Mathf.Max(1.4f, 2.2f - Sent * .05f));
        }
        public override void End()
        {
            foreach (var r in rocks) Remove(r.image);
            rocks.Clear();
            for (int lane = 0; lane < 3; lane++) { Remove(laneMarks[lane]); laneMarks[lane] = null; }
            Remove(player); player = null;
        }
        // One wave now, on every lane but the free one.
        public void Launch(int free)
        {
            for (int lane = 0; lane < 3; lane++)
            {
                if (lane == free) continue;
                rocks.Add(new Rock { image = Game.Sprite("Rock", "rock", new Vector2(Lanes[lane], .75f), .05f), lane = lane });
            }
            Sent++;
        }
        public int RockLane => rocks.Count > 0 ? rocks[0].lane : -1;
        public float NextArrival => rocks.Count > 0 ? Travel - rocks[0].age : -1;
    }
}

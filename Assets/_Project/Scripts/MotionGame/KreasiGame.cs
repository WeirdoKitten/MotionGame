using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // 5. Senam Kreasi, played: a senam made on the editor screen (KreasiStudio). The guide figure ("kakak
    // senam", right) shows each move at the senam's tempo, a see-through copy of it lies on the child's own
    // body, and stars mark where the hands, feet or head should go. Reaching a key pose gives a star;
    // missing one costs nothing. With a pose model each move's rule checks the child's pose; without one,
    // camera motion at the marked places counts (playable, like the other games, but not exact).
    public sealed class KreasiGame : MotionGame
    {
        // How long after a key pose's own time it can still be reached.
        public const float Late = .35f;
        // A key pose counts once the rule holds on this many pose frames in a row, so pose jitter does not.
        public const int Hold = 2;
        // A key pose not reached by the end of its step stops the senam there: the guide holds the pose, the
        // stars stay, and the move's cue is said again every Remind seconds. Reaching it goes on; after
        // MaxWait seconds the senam goes on without the star, so a move the child cannot do does not stop it.
        public float MaxWait = 10;
        public const float Remind = 3;
        static readonly Color MarkColor = new Color(1, .86f, .3f);
        // Set before Begin; the first example if not set.
        public KreasiRoutine Routine;
        public KreasiTimeline Timeline { get; private set; }
        public KreasiBody Body { get; } = new KreasiBody();
        // Position in the senam, in seconds.
        public float SongTime { get; private set; }
        public int Hits { get; private set; }
        public int Targets => Timeline != null ? Timeline.Targets : 0;
        public int MarksShown { get; private set; }
        // The key pose (timeline entry) the senam is waiting for, or -1.
        public int Waiting { get; private set; } = -1;
        // Key poses given up after MaxWait.
        public int Skipped { get; private set; }
        protected override string Instruction => "Ikuti gerakan kakak senam!";
        protected override bool HandsAndFeetOnly => false;
        // Marching, steps, squats and jumps read the knees and feet.
        protected override float RoundTime => (Timeline != null ? Timeline.Duration : PlayTime) + 1;
        KreasiFigure guide, shadow;
        Text moveText, beatText, nextText;
        readonly Vector2[] pose = new Vector2[KreasiPose.Joints];
        readonly KreasiReading reading = new KreasiReading();
        readonly List<Image> marks = new List<Image>();
        bool[] hit, skipped;
        int[] streak;
        int first, block;
        float lastCalibration, cueWait, lastPose, waited;
        float Aspect => Sensor.Preview != null ? (float)Sensor.Preview.width / Sensor.Preview.height : 4f / 3;

        protected override void Setup()
        {
            Routine ??= KreasiLibrary.Examples()[0];
            Timeline = new KreasiTimeline(Routine); hit = new bool[Timeline.Entries.Count]; streak = new int[Timeline.Entries.Count]; skipped = new bool[Timeline.Entries.Count];
            Waiting = -1; waited = 0; Skipped = 0;
            SongTime = 0; Hits = 0; first = 0; block = -2; lastCalibration = 0; cueWait = 0; MarksShown = 0; lastPose = -1;
            Body.Reset(); marks.Clear();
            shadow = KreasiFigure.Create(area, "Shadow", new Color(1, 1, 1, .3f), .12f); UiKit.Anchor(shadow.rectTransform, 0, 0, 1, 1);
            shadow.highlight = new Color(1, .86f, .3f, .45f); shadow.body = Body; shadow.gameObject.SetActive(false);
            var panel = UiKit.Panel("Guide", area, new Color(.08f, .16f, .12f, .6f)); UiKit.Anchor(panel, .74f, .16f, .99f, .86f);
            panel.GetComponent<Image>().raycastTarget = false;
            Text(panel, "Kakak senam", 24, 0, .92f, 1, 1);
            guide = KreasiFigure.Create(panel, "Instructor", new Color(1, .95f, .85f), .14f); UiKit.Anchor(guide.rectTransform, .04f, .17f, .96f, .91f);
            guide.SetPose(KreasiPose.Standing);
            moveText = Text(panel, "", 26, 0, .09f, 1, .17f);
            beatText = Text(panel, "", 30, 0, .01f, 1, .09f);
            nextText = Text(area, "", 22, .74f, .1f, .99f, .15f);
        }

        // The standing body is measured while the child keeps still in the guide (pose model only).
        protected override void Calibrating()
        {
            if (Calibration < lastCalibration) Body.Reset();
            lastCalibration = Calibration;
            if (Holding && Sensor.PoseActive) Body.Add(Sensor.Pose, Aspect);
        }

        // The timer bar follows the senam, so it stops while the senam waits.
        protected override float ClockAfter(float clock, float dt) => RoundTime - SongTime;

        protected override void Tick(float dt)
        {
            cueWait -= dt;
            Advance(dt);
            if (!shadow.gameObject.activeSelf) shadow.gameObject.SetActive(true);
            Timeline.PoseAt(SongTime, pose);
            int now = Timeline.EntryAt(SongTime);
            var active = now >= 0 ? Timeline.Entries[now].step.active : null;
            guide.SetPose(pose, active); shadow.SetPose(pose, active);
            Judge();
            DrawMarks();
            DrawLabels();
            if (SongTime >= Timeline.Duration) EndNow();
        }

        // Moves the senam on by dt, unless a key pose whose step has ended is not reached yet.
        void Advance(float dt)
        {
            float next = SongTime + dt;
            int wait = -1;
            var entries = Timeline.Entries;
            for (int i = first; i < entries.Count && entries[i].end <= next; i++)
                if (entries[i].step.Target && !hit[i] && !skipped[i]) { wait = i; break; }
            if (wait < 0) { Waiting = -1; SongTime = next; return; }
            if (wait != Waiting) { Waiting = wait; waited = 0; }
            waited += dt;
            if (waited >= MaxWait) { skipped[wait] = true; Skipped++; Waiting = -1; SongTime = next; return; }
            // Just before the step ends: the guide holds the key pose and the step stays open.
            SongTime = Mathf.Max(SongTime, entries[wait].end - .001f);
            if (cueWait <= 0) { Cue(entries[wait].move.cue, 1.6f); cueWait = Remind; }
        }

        bool Open(int i) => Timeline.Entries[i].step.Target && !hit[i] && !skipped[i] && SongTime >= Timeline.Entries[i].start && SongTime <= Timeline.Entries[i].end + Late;

        void Judge()
        {
            // The pose is judged once per new pose frame; camera motion every frame.
            bool fresh = Sensor.PoseActive && Sensor.PoseSeenAt != lastPose;
            if (fresh) lastPose = Sensor.PoseSeenAt;
            bool read = Sensor.PoseActive && Body.Read(Sensor.Pose, reading);
            if (read && !fresh) return;
            var entries = Timeline.Entries;
            while (first < entries.Count && entries[first].end + Late < SongTime) first++;
            for (int i = first; i < entries.Count && entries[i].start <= SongTime; i++)
            {
                if (!Open(i)) continue;
                var e = entries[i];
                if (read) { streak[i] = e.step.Check(reading) ? streak[i] + 1 : 0; if (streak[i] < Hold) continue; }
                else if (!Motion(e.step)) continue;
                hit[i] = true; Hits++; Score = Hits; MotionSfx.Play(Sfx.Pose);
                Burst(Mark(e.step, 0), MarkColor);
                if (cueWait <= 0 || i == Waiting) Cue("Hebat!", .6f);
            }
        }
        // Without a pose: camera motion where the move's hands, feet or head should be.
        bool Motion(KreasiMove.Step step)
        {
            for (int k = 0; k < step.active.Length; k++) if (Sensor.Energy(Mark(step, k), .08f) > .35f) return true;
            return false;
        }
        Vector2 Mark(KreasiMove.Step step, int k)
        {
            var uv = Body.ToScreen(step.pose[(int)(step.active.Length > 0 ? step.active[k] : BodyJoint.Nose)]);
            return new Vector2(Mathf.Clamp(uv.x, .03f, .97f), Mathf.Clamp(uv.y, .03f, .95f));
        }

        // Stars on the child's body where the open key pose wants the hands, feet or head.
        void DrawMarks()
        {
            int used = 0;
            for (int i = first; i < Timeline.Entries.Count && Timeline.Entries[i].start <= SongTime; i++)
            {
                if (!Open(i)) continue;
                var step = Timeline.Entries[i].step;
                for (int k = 0; k < step.active.Length; k++)
                {
                    if (used == marks.Count) marks.Add(Sprite("Mark", "star", Vector2.zero, .1f));
                    var image = marks[used++]; image.gameObject.SetActive(true);
                    Place(image.rectTransform, Mark(step, k), .1f + .012f * Mathf.Sin(SongTime * 9));
                    image.color = new Color(MarkColor.r, MarkColor.g, MarkColor.b, .8f);
                }
            }
            for (int i = used; i < marks.Count; i++) marks[i].gameObject.SetActive(false);
            MarksShown = Mathf.Max(MarksShown, used);
        }

        void DrawLabels()
        {
            int b = Timeline.BlockAt(SongTime);
            var blocks = Routine.blocks;
            if (b != block)
            {
                block = b;
                var move = b >= 0 ? blocks[b].Move : null;
                if (move != null) { Cue(move.cue, 1.6f); cueWait = 1.6f; }
                moveText.text = move != null ? move.name : SongTime < KreasiTimeline.Lead ? "Siap-siap!" : "Selesai!";
                int next = b >= 0 ? b + 1 : SongTime < KreasiTimeline.Lead ? 0 : blocks.Count;
                var coming = next < blocks.Count ? blocks[next].Move : null;
                nextText.text = coming != null ? "Berikutnya: " + coming.name : b >= 0 ? "Gerakan terakhir!" : "";
            }
            beatText.text = Waiting >= 0 ? "Kakak tunggu ya!" : Timeline.Paused(SongTime, b) ? $"Jeda, tarik napas  {Mathf.CeilToInt(Timeline.BlockStarts[b + 1] - SongTime)}" : b >= 0 ? $"{Mathf.Min(blocks[b].beats, (int)((SongTime - Timeline.BlockStarts[b]) / Timeline.Beat) + 1)} / {blocks[b].beats}" : "";
        }
    }
}

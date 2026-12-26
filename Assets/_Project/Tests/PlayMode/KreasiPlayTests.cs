using System.Collections;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
namespace FamilyAdventure.PlayTests
{
    // Senam Kreasi: move templates, the timeline, saving, the editor screen, and a played senam. The "child"
    // is a body pose placed on a smaller child standing a little to the left of the middle.
    public sealed class KreasiPlayTests
    {
        static readonly KreasiBody Child = new KreasiBody { Hip = new Vector2(.47f, .4f), Torso = .22f, Aspect = 4f / 3 };
        static PoseResult Pose(Vector2[] body) { var p = new PoseResult(); Child.ToPose(body, p); return p; }
        static KreasiBody Measured()
        {
            var body = new KreasiBody();
            for (int i = 0; i < 10; i++) body.Add(Pose(KreasiPose.Standing), 4f / 3);
            return body;
        }
        string folder;
        GameObject events;
        MotionMissionMenu menu;
        [SetUp] public void UseTestFolder()
        {
            folder = Path.Combine(Application.temporaryCachePath, "kreasi-test-" + System.Guid.NewGuid().ToString("N"));
            KreasiLibrary.Folder = folder;
        }
        [TearDown] public void RemoveTestFolder()
        {
            KreasiLibrary.Folder = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Test] public void EveryMoveIsReachedByItsOwnPoseAndNotByStanding()
        {
            var body = Measured();
            Assert.That(body.Measured, Is.True); Assert.That(body.Torso, Is.EqualTo(Child.Torso).Within(.005f)); Assert.That(body.Hip.x, Is.EqualTo(Child.Hip.x).Within(.005f));
            var standing = new KreasiReading(); Assert.That(body.Read(Pose(KreasiPose.Standing), standing), Is.True);
            Assert.That(KreasiMoves.All.Count, Is.EqualTo(15)); Assert.That(KreasiMoves.All.Select(m => m.id).Distinct().Count(), Is.EqualTo(15));
            foreach (var move in KreasiMoves.All)
            {
                Assert.That(move.cycle.Any(s => s.Target), move.id + " has a key pose");
                foreach (var step in move.cycle.Where(s => s.Target))
                {
                    var r = new KreasiReading(); Assert.That(body.Read(Pose(step.pose), r), Is.True);
                    Assert.That(step.Check(r), Is.True, move.id + " reached by its own pose");
                    Assert.That(step.Check(standing), Is.False, move.id + " not reached by standing");
                    Assert.That(step.active, Is.Not.Empty, move.id + " marks a joint");
                }
            }
            // Left is the mirror of right: raising the right hand is not raising the left one.
            var right = new KreasiReading(); body.Read(Pose(KreasiMoves.Find("angkat-kanan").Icon.pose), right);
            Assert.That(KreasiMoves.Find("angkat-kiri").Icon.Check(right), Is.False);
            Assert.That(KreasiMoves.Find("angkat-kiri").Icon.pose[(int)BodyJoint.LeftWrist].y, Is.GreaterThan(1.5f));
            var stepRight = new KreasiReading(); body.Read(Pose(KreasiMoves.Find("langkah-kanan").Icon.pose), stepRight);
            Assert.That(KreasiMoves.Find("langkah-kiri").Icon.Check(stepRight), Is.False);
            // Marching takes either leg: lifting the left knee on the guide's right step counts, and so does a
            // lifted foot when the knees are not seen.
            var march = KreasiMoves.Find("jalan").cycle;
            var leftKnee = new KreasiReading(); body.Read(Pose(KreasiMoves.Find("lutut-kiri").Icon.pose), leftKnee);
            foreach (var step in march) Assert.That(step.Check(leftKnee), Is.True, "either knee up counts on every marching step");
            var feetOnly = Pose(march[0].pose);
            feetOnly.jointSeen[PoseResult.Of(BodyJoint.LeftKnee)] = feetOnly.jointSeen[PoseResult.Of(BodyJoint.RightKnee)] = false;
            var feet = new KreasiReading(); body.Read(feetOnly, feet);
            Assert.That(march[0].Check(feet), Is.True, "a lifted foot counts when the knees are not seen");
        }

        [Test] public void TimelineFollowsBeatsAndTempo()
        {
            var r = new KreasiRoutine { bpm = 60 };
            r.blocks.Add(new KreasiBlock("angkat-dua", 8)); r.blocks.Add(new KreasiBlock("pinggang", 4)); r.blocks.Add(new KreasiBlock("jalan", 8));
            var t = new KreasiTimeline(r);
            Assert.That(t.Beat, Is.EqualTo(1).Within(1e-4f));
            Assert.That(t.Duration, Is.EqualTo(KreasiTimeline.Lead + 20 + KreasiTimeline.Tail).Within(1e-3f));
            Assert.That(t.BlockStarts[1], Is.EqualTo(KreasiTimeline.Lead + 8).Within(1e-3f));
            // Hands up twice (2 beats up, 2 down), hands on the hips once (held), 8 marching steps.
            Assert.That(t.Targets, Is.EqualTo(2 + 1 + 8));
            Assert.That(t.BlockAt(KreasiTimeline.Lead + 9), Is.EqualTo(1));
            var pose = new Vector2[KreasiPose.Joints];
            t.PoseAt(0, pose); Assert.That(pose[(int)BodyJoint.RightWrist], Is.EqualTo(KreasiPose.Standing[(int)BodyJoint.RightWrist]));
            t.PoseAt(KreasiTimeline.Lead + 1, pose); Assert.That(pose[(int)BodyJoint.RightWrist].y, Is.GreaterThan(1.9f), "hands up after the first beat");
            t.PoseAt(KreasiTimeline.Lead + 3, pose); Assert.That(pose[(int)BodyJoint.RightWrist].y, Is.LessThan(.1f), "and down again");
            // Faster tempo, shorter senam; beats are kept between 2 and 16.
            r.bpm = 120; Assert.That(new KreasiTimeline(r).Duration, Is.EqualTo(KreasiTimeline.Lead + 10 + KreasiTimeline.Tail).Within(1e-3f));
            r.blocks[0].beats = 100; Assert.That(new KreasiTimeline(r).BlockStarts[1], Is.EqualTo(KreasiTimeline.Lead + 8).Within(1e-3f));
        }

        [Test] public void SenamIsSavedReadAndDeleted()
        {
            Assert.That(KreasiLibrary.Saved(), Is.Empty);
            var r = new KreasiRoutine { name = "Senam Kelas A", bpm = 80 };
            r.blocks.Add(new KreasiBlock("tepuk", 4)); r.blocks.Add(new KreasiBlock("lompat", 4));
            Assert.That(KreasiLibrary.Save(r), Is.True); Assert.That(r.id, Is.Not.Empty);
            var saved = KreasiLibrary.Saved().Single();
            Assert.That(saved.name, Is.EqualTo("Senam Kelas A")); Assert.That(saved.bpm, Is.EqualTo(80));
            Assert.That(saved.blocks.Select(b => b.move), Is.EqualTo(new[] { "tepuk", "lompat" }));
            // Changing an example saves a copy; the example stays.
            var example = KreasiLibrary.Examples()[0].Copy(); example.bpm = 70;
            Assert.That(KreasiLibrary.Save(example), Is.True); Assert.That(example.IsExample, Is.False);
            Assert.That(KreasiLibrary.All().Count, Is.EqualTo(KreasiLibrary.Examples().Count + 2));
            Assert.That(KreasiLibrary.Examples()[0].bpm, Is.EqualTo(90));
            KreasiLibrary.Delete(saved); KreasiLibrary.Delete(KreasiLibrary.Examples()[0]);
            Assert.That(KreasiLibrary.Saved().Count, Is.EqualTo(1)); Assert.That(KreasiLibrary.Examples().Count, Is.EqualTo(2));
            // Every example uses real moves.
            foreach (var e in KreasiLibrary.Examples()) Assert.That(e.blocks.All(b => KreasiMoves.Find(b.move) != null), e.name);
        }

        // Calibration asks for the arms spread out, like the guide's drawing.
        static Vector2[] Spread => KreasiMoves.Find("rentang").Icon.pose;
        static IEnumerator Calibrate(KreasiGame game)
        {
            game.Sensor.UsePointer = false;
            for (float t = 0; t < 15 && game.State != MotionGame.Phase.Play; t += Time.unscaledDeltaTime)
            {
                game.Sensor.InjectPose(Pose(Spread)); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Play));
        }

        // The editor screen: make a senam from moves, change it, save it, play it. A child copying the guide
        // reaches almost every key pose; a child standing still reaches none.
        [UnityTest] public IEnumerator SenamMadeOnTheEditorIsPlayed()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null); yield return null;
            menu.OpenKreasi(); var studio = menu.Studio;
            Assert.That(studio, Is.Not.Null);
            yield return null; yield return MotionGamesPlayTests.Shot("kreasi-list.png");
            Assert.That(studio.Listed.Count, Is.EqualTo(KreasiLibrary.Examples().Count), "only the examples at first");

            studio.Edit(new KreasiRoutine { name = "Senam Uji" }); yield return null;
            Assert.That(studio.Editing, Is.Not.Null); Assert.That(studio.Selected, Is.EqualTo(-1));
            studio.AddMove("angkat-dua"); studio.AddMove("lompat"); studio.AddMove("tepuk");
            Assert.That(studio.Editing.blocks.Select(b => b.move), Is.EqualTo(new[] { "angkat-dua", "lompat", "tepuk" }));
            Assert.That(studio.Selected, Is.EqualTo(2)); Assert.That(studio.Dirty, Is.True);
            studio.ChangeBeats(-KreasiStudio.BeatStep); Assert.That(studio.Editing.blocks[2].beats, Is.EqualTo(6));
            studio.MoveSelected(-1); Assert.That(studio.Editing.blocks[1].move, Is.EqualTo("tepuk")); Assert.That(studio.Selected, Is.EqualTo(1));
            studio.DuplicateSelected(); Assert.That(studio.Editing.blocks.Count, Is.EqualTo(4)); Assert.That(studio.Selected, Is.EqualTo(2));
            studio.RemoveSelected(); Assert.That(studio.Editing.blocks.Count, Is.EqualTo(3));
            studio.Select(0); studio.AddMove("pinggang"); Assert.That(studio.Editing.blocks[1].move, Is.EqualTo("pinggang"), "added after the chosen move");
            studio.ChangeTempo(KreasiStudio.TempoStep * 10); Assert.That(studio.Editing.bpm, Is.EqualTo(KreasiRoutine.MaxTempo));
            studio.TogglePreview(); Assert.That(studio.Previewing, Is.True);
            yield return new WaitForSecondsRealtime(2.2f); yield return MotionGamesPlayTests.Shot("kreasi-editor.png");
            Assert.That(studio.Save(), Is.True); Assert.That(studio.Dirty, Is.False);
            studio.ShowList(); yield return null;
            Assert.That(studio.Listed.Any(r => r.name == "Senam Uji"), Is.True);

            // Play every move once, fast, copying the guide exactly.
            var all = new KreasiRoutine { name = "Semua gerakan", bpm = KreasiRoutine.MaxTempo };
            foreach (var m in KreasiMoves.All) all.blocks.Add(new KreasiBlock(m.id, 2));
            studio.Edit(all); studio.PlayEditing();
            var game = studio.Current; Assert.That(game, Is.Not.Null);
            // The mapping rules (the T-pose silhouette) are the shared ones, tested in MotionGamesPlayTests.
            yield return Calibrate(game);
            Assert.That(game.Body.Measured, Is.True); Assert.That(game.Body.Torso, Is.EqualTo(Child.Torso).Within(.01f));
            Assert.That(game.Targets, Is.EqualTo(16), "jalan di tempat has a left and a right step");
            var pose = new Vector2[KreasiPose.Joints]; bool shot = false;
            while (game.State == MotionGame.Phase.Play)
            {
                game.Timeline.PoseAt(game.SongTime, pose); game.Sensor.InjectPose(Pose(pose));
                if (!shot && game.SongTime > KreasiTimeline.Lead + .5f) { shot = true; yield return MotionGamesPlayTests.Shot("kreasi-play.png"); }
                yield return null;
            }
            Assert.That(game.Hits, Is.EqualTo(game.Targets), "the senam waits, so copying the guide reaches every key pose");
            Assert.That(game.Skipped, Is.Zero); Assert.That(game.Score, Is.EqualTo(game.Hits));
            Assert.That(game.MarksShown, Is.GreaterThan(0));
            yield return MotionGamesPlayTests.Shot("kreasi-result.png");

            // Again, standing still the whole time: the senam waits at each key pose, then gives it up.
            game.MaxWait = .4f;
            game.GetComponentsInChildren<UnityEngine.UI.Button>().First(b => b.name == "Again").onClick.Invoke();
            yield return Calibrate(game);
            bool waited = false;
            while (game.State == MotionGame.Phase.Play)
            {
                game.Sensor.InjectPose(Pose(KreasiPose.Standing));
                if (game.Waiting >= 0)
                {
                    waited = true;
                    Assert.That(game.SongTime, Is.LessThan(game.Timeline.Entries[game.Waiting].end), "the guide holds the key pose");
                }
                yield return null;
            }
            Assert.That(waited, Is.True, "the senam waited for the child");
            Assert.That(game.Hits, Is.Zero, "standing still reaches nothing"); Assert.That(game.Skipped, Is.EqualTo(game.Targets));
            game.Quit(); yield return null;
            Assert.That(studio.Current, Is.Null);
            studio.Close(); yield return null;
            Assert.That(menu.Studio, Is.Null);
        }

        // The clip settings of the video-editor screen: mirror, pause, speed, transition. A senam saved before
        // them reads with the defaults and plays as it did.
        [Test] public void ClipSettingsShapeTheTimeline()
        {
            var old = JsonUtility.FromJson<KreasiRoutine>("{\"name\":\"Lama\",\"bpm\":60,\"blocks\":[{\"move\":\"angkat-kanan\",\"beats\":8}]}");
            var first = old.blocks[0];
            Assert.That(first.transition, Is.EqualTo(KreasiBlock.Smooth)); Assert.That(first.speed, Is.EqualTo(KreasiBlock.Normal));
            Assert.That(first.mirror, Is.False); Assert.That(first.pause, Is.Zero); Assert.That(first.FadeSeconds, Is.EqualTo(KreasiBlock.SmoothTime));

            var r = new KreasiRoutine { bpm = 60 };
            r.blocks.Add(new KreasiBlock("angkat-kanan", 8)); r.blocks.Add(new KreasiBlock("jalan", 8));
            var plain = new KreasiTimeline(r);
            Assert.That(plain.Targets, Is.EqualTo(2 + 8));
            var pose = new Vector2[KreasiPose.Joints];

            // Mirror: the right move becomes the left one; marching starts with the other leg.
            r.blocks[0].mirror = true; Assert.That(r.blocks[0].Move.id, Is.EqualTo("angkat-kiri"));
            new KreasiTimeline(r).PoseAt(KreasiTimeline.Lead + 1, pose); Assert.That(pose[(int)BodyJoint.LeftWrist].y, Is.GreaterThan(1.9f));
            r.blocks[1].mirror = true;
            Assert.That(r.blocks[1].Move.cycle[0].pose[(int)BodyJoint.RightKnee].y, Is.EqualTo(KreasiMoves.Find("jalan").cycle[0].pose[(int)BodyJoint.LeftKnee].y));
            r.blocks[0].mirror = r.blocks[1].mirror = false;

            // A pause: standing seconds after the move, part of the clip; up to half a minute.
            r.blocks[0].pause = 2; var t = new KreasiTimeline(r);
            Assert.That(t.Duration, Is.EqualTo(plain.Duration + 2).Within(1e-3f));
            Assert.That(t.MoveEnds[0], Is.EqualTo(KreasiTimeline.Lead + 8).Within(1e-3f)); Assert.That(t.BlockStarts[1], Is.EqualTo(KreasiTimeline.Lead + 10).Within(1e-3f));
            Assert.That(t.Paused(KreasiTimeline.Lead + 9, 0), Is.True); Assert.That(t.Paused(KreasiTimeline.Lead + 7, 0), Is.False);
            Assert.That(t.BlockAt(KreasiTimeline.Lead + 9), Is.EqualTo(0));
            t.PoseAt(KreasiTimeline.Lead + 9.8f, pose); Assert.That(pose[(int)BodyJoint.RightWrist].y, Is.LessThan(.1f), "standing in the pause");
            r.blocks[0].pause = 99; Assert.That(new KreasiTimeline(r).Duration, Is.EqualTo(plain.Duration + KreasiRoutine.MaxPause).Within(1e-3f));
            r.blocks[0].pause = 0;

            // Speed: the move's cycle goes twice as fast or half as fast; the clip lasts as long.
            r.blocks[1].speed = KreasiBlock.Fast; t = new KreasiTimeline(r);
            Assert.That(t.Targets, Is.EqualTo(2 + 16)); Assert.That(t.Duration, Is.EqualTo(plain.Duration).Within(1e-3f));
            r.blocks[1].speed = KreasiBlock.Slow; Assert.That(new KreasiTimeline(r).Targets, Is.EqualTo(2 + 4));
            // At the fastest tempo a key pose still lasts long enough to reach.
            r.bpm = KreasiRoutine.MaxTempo; r.blocks[1].speed = KreasiBlock.Fast;
            foreach (var e in new KreasiTimeline(r).Entries.Where(e => e.block == 1)) Assert.That(e.end - e.start, Is.GreaterThanOrEqualTo(KreasiTimeline.MinStep - 1e-4f));
            r.bpm = 60; r.blocks[1].speed = KreasiBlock.Normal;

            // Transitions: a cut is in the pose at once, a quick one gets there before a smooth one.
            r.blocks[0].transition = KreasiBlock.Cut; new KreasiTimeline(r).PoseAt(KreasiTimeline.Lead + .01f, pose);
            Assert.That(pose[(int)BodyJoint.RightWrist].y, Is.GreaterThan(1.9f));
            r.blocks[0].transition = KreasiBlock.Quick; new KreasiTimeline(r).PoseAt(KreasiTimeline.Lead + .1f, pose); float quick = pose[(int)BodyJoint.RightWrist].y;
            r.blocks[0].transition = KreasiBlock.Smooth; new KreasiTimeline(r).PoseAt(KreasiTimeline.Lead + .1f, pose); float smooth = pose[(int)BodyJoint.RightWrist].y;
            Assert.That(quick, Is.GreaterThan(smooth + .3f));
            r.blocks[0].fade = 1; Assert.That(new KreasiTimeline(r).Entries[0].Transition, Is.EqualTo(1).Within(1e-4f));
        }

        static RectTransform Part(KreasiStudio studio, string parent, string name) =>
            studio.GetComponentsInChildren<RectTransform>().First(r => r.name == name && r.parent != null && r.parent.name == parent);
        static void Drag(GameObject target, Vector2 from, Vector2 to)
        {
            var e = new PointerEventData(EventSystem.current) { position = from, pressPosition = from, button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(target, e, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(target, e, ExecuteEvents.beginDragHandler);
            e.dragging = true;
            for (int i = 1; i <= 6; i++) { e.position = Vector2.Lerp(from, to, i / 6f); ExecuteEvents.Execute(target, e, ExecuteEvents.dragHandler); }
            ExecuteEvents.Execute(target, e, ExecuteEvents.endDragHandler);
        }

        // The editor works like a video editor: pull a clip's edge to make it longer, drag the chosen clip to
        // move it, drag a move from the list onto the timeline; the inspector sets each clip.
        [UnityTest] public IEnumerator ClipsAreDraggedOnTheTimeline()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null); yield return null;
            menu.OpenKreasi(); var studio = menu.Studio;
            studio.Edit(new KreasiRoutine { name = "Senam Seret", bpm = 60 });
            studio.AddMove("angkat-dua"); studio.AddMove("tepuk"); studio.AddMove("lompat");
            yield return null; Canvas.ForceUpdateCanvases();
            float scale = Part(studio, "Clips", "Block 1").lossyScale.x, pps = studio.PixelsPerSecond;

            // Edge: three seconds further = three more beats at tempo 60.
            var edge = Part(studio, "Block 1", "Edge"); Vector2 at = edge.position;
            Drag(edge.gameObject, at, at + new Vector2(3 * pps * scale, 0));
            Assert.That(studio.Editing.blocks[0].beats, Is.EqualTo(11)); Assert.That(studio.Dirty, Is.True);
            yield return null; Canvas.ForceUpdateCanvases();

            // An unchosen clip is not moved by a drag (the timeline scrolls instead).
            studio.Select(1); yield return null; Canvas.ForceUpdateCanvases();
            var clip = Part(studio, "Clips", "Block 1"); at = clip.position;
            Drag(clip.gameObject, at, at + new Vector2(600 * scale, 0));
            Assert.That(studio.Editing.blocks.Select(b => b.move), Is.EqualTo(new[] { "angkat-dua", "tepuk", "lompat" }));

            // The chosen clip follows the pointer to the end.
            studio.Select(0); yield return null; Canvas.ForceUpdateCanvases();
            clip = Part(studio, "Clips", "Block 1"); at = clip.position;
            var last = Part(studio, "Clips", "Block 3");
            Drag(clip.gameObject, at, new Vector2(last.position.x + last.rect.width * scale, at.y));
            Assert.That(studio.Editing.blocks.Select(b => b.move), Is.EqualTo(new[] { "tepuk", "lompat", "angkat-dua" }));
            Assert.That(studio.Selected, Is.EqualTo(2));
            yield return null; Canvas.ForceUpdateCanvases();

            // A move dragged from the list lands where it is dropped: just after the second clip starts (clips
            // are placed from their left edge).
            var second = Part(studio, "Clips", "Block 2");
            var jalan = Part(studio, "Grid", "Move jalan");
            Drag(jalan.gameObject, jalan.position, new Vector2(second.position.x + 4 * scale, second.position.y));
            Assert.That(studio.Editing.blocks.Select(b => b.move), Is.EqualTo(new[] { "tepuk", "jalan", "lompat", "angkat-dua" }));
            Assert.That(studio.Selected, Is.EqualTo(1));
            yield return null;

            // Inspector: each setting is tried on the preview at once.
            float length = studio.Line.Duration;
            studio.SetTransition(KreasiBlock.Cut); Assert.That(studio.Editing.blocks[1].transition, Is.EqualTo(KreasiBlock.Cut)); Assert.That(studio.Previewing, Is.True);
            studio.ChangeFade(1); Assert.That(studio.Editing.blocks[1].fade, Is.Zero, "a cut has no length");
            studio.SetTransition(KreasiBlock.Smooth); studio.ChangeFade(1); Assert.That(studio.Editing.blocks[1].FadeSeconds, Is.GreaterThan(KreasiBlock.SmoothTime));
            studio.SetSpeed(KreasiBlock.Fast); Assert.That(studio.Editing.blocks[1].speed, Is.EqualTo(KreasiBlock.Fast));
            studio.ToggleMirror(); Assert.That(studio.Editing.blocks[1].mirror, Is.True);
            for (int i = 0; i < 20; i++) studio.ChangePause(1);
            Assert.That(studio.Editing.blocks[1].pause, Is.EqualTo(KreasiRoutine.MaxPause), "the pause goes up to 30 seconds");
            while (studio.Editing.blocks[1].pause > 2) studio.ChangePause(-1);
            Assert.That(studio.Editing.blocks[1].pause, Is.EqualTo(2));
            Assert.That(studio.Line.Duration, Is.EqualTo(length + 2).Within(1e-3f), "two seconds of pause");
            studio.Scrub(5); Assert.That(studio.Previewing, Is.False); Assert.That(studio.PreviewTime, Is.EqualTo(5).Within(1e-4f));
            studio.Zoom(1); Assert.That(studio.PixelsPerSecond, Is.GreaterThan(pps));
            yield return null; Assert.That(studio.PreviewLabel, Is.Not.Empty);
            studio.Select(1); studio.TogglePreview(); yield return new WaitForSecondsRealtime(.6f);
            yield return MotionGamesPlayTests.Shot("kreasi-timeline.png");

            // Saved and read back with every clip setting.
            Assert.That(studio.Save(), Is.True);
            var saved = KreasiLibrary.Saved().Single().blocks[1];
            Assert.That(saved.move, Is.EqualTo("jalan")); Assert.That(saved.speed, Is.EqualTo(KreasiBlock.Fast)); Assert.That(saved.mirror, Is.True);
            Assert.That(saved.pause, Is.EqualTo(2)); Assert.That(saved.FadeSeconds, Is.GreaterThan(KreasiBlock.SmoothTime));
            studio.Close(); yield return null;
        }

        [UnityTearDown] public IEnumerator Clean()
        {
            MotionSensor.AllowCamera = true;
            if (menu != null) Object.Destroy(menu.gameObject);
            if (events != null) Object.Destroy(events);
            yield return null;
        }
    }
}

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
            feetOnly.jointSeen[(int)BodyJoint.LeftKnee] = feetOnly.jointSeen[(int)BodyJoint.RightKnee] = false;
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
            menu.Play(MotionMissionMenu.Kreasi); var studio = menu.Studio;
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
            // Standing still beside the guide, with the feet out of view, or with the arms down, does not fill the bar.
            game.Sensor.UsePointer = false;
            var aside = new KreasiBody { Hip = new Vector2(.2f, .4f), Torso = .22f, Aspect = 4f / 3 };
            var noFeet = Pose(Spread); noFeet.jointSeen[(int)BodyJoint.LeftAnkle] = noFeet.jointSeen[(int)BodyJoint.RightAnkle] = false;
            for (int i = 0; i < 60; i++)
            {
                var p = new PoseResult(); if (i < 20) aside.ToPose(Spread, p); else if (i < 40) p = noFeet; else p = Pose(KreasiPose.Standing);
                game.Sensor.InjectPose(p); yield return null;
                Assert.That(game.InPlace(), Is.False); Assert.That(game.Calibration, Is.Zero, "not in the guide yet");
            }
            game.Sensor.InjectPose(Pose(Spread)); yield return null;
            Assert.That(game.InPlace(), Is.True, "the test child stands in the guide");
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

        [UnityTearDown] public IEnumerator Clean()
        {
            MotionSensor.AllowCamera = true;
            if (menu != null) Object.Destroy(menu.gameObject);
            if (events != null) Object.Destroy(events);
            yield return null;
        }
    }
}

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
namespace FamilyAdventure.PlayTests
{
    // Rekam Gerakan: finding the gloves and socks by colour, reading the moves into events, the recording
    // screen, a recorded block played in a level, and choosing a recording on the editor.
    public sealed class RecordingPlayTests
    {
        string folder;
        GameObject events, host;
        MotionMissionMenu menu;
        [SetUp] public void UseTestFolder()
        {
            folder = Path.Combine(Application.temporaryCachePath, "rekam-test-" + System.Guid.NewGuid().ToString("N"));
            LevelLibrary.Folder = folder;
        }
        [TearDown] public void RemoveTestFolder()
        {
            LevelLibrary.Folder = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        static MarkerSample Sample(float t, Vector2[] hands, Vector2[] feet)
        {
            var s = new MarkerSample { t = t }; s.hands.AddRange(hands); s.feet.AddRange(feet); return s;
        }

        [Test] public void GlovesAndSocksAreFoundByColour()
        {
            // A grey picture (bottom row first) with two blue gloves, two green socks, a skin patch and a dark navy patch.
            int w = 320, h = 240; var pixels = new Color32[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(128, 128, 128, 255);
            void Square(int x0, int y0, Color32 c) { for (int y = y0; y < y0 + 12; y++) for (int x = x0; x < x0 + 12; x++) pixels[y * w + x] = c; }
            Square(60, 150, new Color32(30, 60, 220, 255)); Square(250, 150, new Color32(30, 60, 220, 255));
            Square(140, 20, new Color32(40, 200, 60, 255)); Square(175, 20, new Color32(40, 200, 60, 255));
            Square(150, 120, new Color32(220, 170, 140, 255)); Square(10, 10, new Color32(10, 10, 40, 255));
            var tracker = new ColorTracker { GloveHue = ColorTracker.BlueHue, SockHue = ColorTracker.GreenHue }; tracker.Find(pixels, w, h);
            Assert.That(tracker.Gloves.Count, Is.EqualTo(2)); Assert.That(tracker.Socks.Count, Is.EqualTo(2));
            // Mirrored like the screen: a glove at the left of the picture is at the right of the screen.
            Assert.That(tracker.Gloves.Any(g => Vector2.Distance(g, new Vector2(1 - 66f / 320, 156f / 240)) < .03f), Is.True);
            Assert.That(tracker.Gloves.Any(g => Vector2.Distance(g, new Vector2(1 - 256f / 320, 156f / 240)) < .03f), Is.True);
            Assert.That(tracker.Socks.All(s => s.y < .2f), Is.True);
            // The colours are learned where the hands and feet are, near the chosen colour; skin and grey teach nothing.
            var glove = new HueLearner(); glove.Add(pixels, w, h, new Vector2(1 - 66f / 320, 156f / 240), .035f, ColorTracker.BlueHue);
            Assert.That(ColorTracker.HueDistance(glove.Fit().Value.hue, 230), Is.LessThan(15));
            var sock = new HueLearner(); sock.Add(pixels, w, h, new Vector2(1 - 146f / 320, 26f / 240), .03f, ColorTracker.GreenHue);
            Assert.That(ColorTracker.HueDistance(sock.Fit().Value.hue, 127), Is.LessThan(15));
            var skin = new HueLearner(); skin.Add(pixels, w, h, new Vector2(.5f, .5f), .03f, ColorTracker.Hue("Kuning"));
            Assert.That(skin.Fit().HasValue, Is.False);

            // Yellow gloves and blue socks (the colours chosen by default): the blue squares are now socks.
            Square(60, 150, new Color32(240, 205, 25, 255)); Square(250, 150, new Color32(240, 205, 25, 255));
            Square(140, 20, new Color32(30, 60, 220, 255)); Square(175, 20, new Color32(30, 60, 220, 255));
            var yellow = new ColorTracker(); yellow.Find(pixels, w, h);
            Assert.That(yellow.GloveHue, Is.EqualTo(ColorTracker.Hue("Kuning"))); Assert.That(yellow.SockHue, Is.EqualTo(ColorTracker.Hue("Biru")));
            Assert.That(yellow.Gloves.Count, Is.EqualTo(2)); Assert.That(yellow.Gloves.All(g => g.y > .5f), Is.True, "the yellow gloves are up, not the skin patch");
            Assert.That(yellow.Socks.Count, Is.EqualTo(2)); Assert.That(yellow.Socks.All(s => s.y < .2f), Is.True);

            // Pale yellow gloves (as a camera shows them in a dim room) are missed at first, then found once
            // their colour is learned at the calibration; the skin patch is still left out.
            Square(60, 150, new Color32(230, 220, 180, 255)); Square(250, 150, new Color32(230, 220, 180, 255));
            var pale = new ColorTracker(); pale.Find(pixels, w, h);
            Assert.That(pale.Gloves.Count, Is.EqualTo(0), "too pale for the default");
            var learner = new HueLearner();
            learner.Add(pixels, w, h, new Vector2(1 - 66f / 320, 156f / 240), .035f, pale.GloveHue);
            learner.Add(pixels, w, h, new Vector2(1 - 256f / 320, 156f / 240), .035f, pale.GloveHue);
            var fit = learner.Fit(); Assert.That(fit.HasValue, Is.True);
            pale.GloveHue = fit.Value.hue; pale.GloveSaturation = fit.Value.saturation; pale.Find(pixels, w, h);
            Assert.That(pale.Gloves.Count, Is.EqualTo(2)); Assert.That(pale.Gloves.All(g => g.y > .5f), Is.True, "the skin patch is not a glove");
        }

        // Clapping (the hands meet in front of the body, or the gloves become one blob there) and marching on
        // the spot (one knee up at a time) are moves too: a clap star and step stars, left and right.
        [Test] public void ClapsAndMarchingBecomeStars()
        {
            var list = new List<MarkerSample>();
            for (int i = 0; i <= 10 * 15; i++)
            {
                float t = i / 15f;
                var hands = new[] { new Vector2(.36f, .4f), new Vector2(.64f, .4f) };
                var feet = new[] { new Vector2(.46f, .1f), new Vector2(.54f, .1f) };
                if (t >= 2 && t < 2.6f) hands = new[] { new Vector2(.49f, .38f), new Vector2(.51f, .38f) };
                if (t >= 4 && t < 4.6f) hands = new[] { new Vector2(.5f, .6f) };
                if (t >= 6.5f && t < 9.5f) { int step = (int)((t - 6.5f) / .75f); if (step % 2 == 0) feet[0].y = .21f; }
                if (t >= 6.5f && t < 9.5f) { int step = (int)((t - 6.5f) / .75f); if (step % 2 == 1) feet[1].y = .21f; }
                list.Add(Sample(t, hands, feet));
            }
            var e = RecordingAnalyzer.Analyze(list, Frame);
            Assert.That(e.Count(x => x.type == RecordedEvent.Clap), Is.EqualTo(2), "a clap in front of the chest and one with the gloves as one blob");
            Assert.That(e.First(x => x.type == RecordedEvent.Clap).t, Is.EqualTo(2).Within(.2f));
            var steps = e.Where(x => x.type == RecordedEvent.Step).ToList();
            Assert.That(steps.Count, Is.GreaterThanOrEqualTo(2)); Assert.That(steps.Any(x => x.x < 0) && steps.Any(x => x.x > 0), Is.True, "both feet");
            Assert.That(steps.All(x => x.y > .1f), Is.True, "where the foot was lifted");
            Assert.That(new MotionRecording { events = e }.Summary(), Does.Contain("tepuk tangan").And.Contain("angkat kaki"));

            // Only clear moves count: feet lifted just a little (shuffling) make no step stars.
            var small = new List<MarkerSample>();
            for (int i = 0; i <= 6 * 15; i++)
            {
                float t = i / 15f; var feet = new[] { new Vector2(.46f, .1f), new Vector2(.54f, .1f) };
                if (t >= 2) { int step = (int)((t - 2) / .75f); feet[step % 2].y = .16f; }
                small.Add(Sample(t, new[] { new Vector2(.36f, .4f), new Vector2(.64f, .4f) }, feet));
            }
            Assert.That(RecordingAnalyzer.Analyze(small, Frame).Count(x => x.type == RecordedEvent.Step), Is.Zero, "small lifts are not steps");
        }

        // The pose slips now and then: one wild frame as it loses the body (each camera frame read twice), or
        // the hips going up without the head. Neither is a jump or a step; a real jump (all of the body up) is.
        [Test] public void APoseSlipIsNotAMove()
        {
            var frame = new BodyFrame { cx = .5f, floor = .1f, height = .5f, aspect = 4f / 3, stance = .16f };
            List<MarkerSample> Make(bool realJump)
            {
                var list = new List<MarkerSample>();
                for (int i = 0; i <= 6 * 15; i++)
                {
                    float t = i / 15f; var s = new MarkerSample { t = t, hipX = .5f, hipY = .35f, nose = .7f };
                    if (i == 45) { s.hipX = .8f; s.hipY = .45f; }
                    else if (i > 45 && i < 60) s.hipX = s.hipY = s.nose = float.NaN;
                    if (t >= 4.5f && t < 4.9f) { s.hipY = .45f; if (realJump) s.nose = .8f; }
                    list.Add(s); list.Add(s.Copy(t + .01f));
                }
                return list;
            }
            Assert.That(RecordingAnalyzer.Analyze(Make(false), frame, .7f, .35f), Is.Empty);
            var jump = RecordingAnalyzer.Analyze(Make(true), frame, .7f, .35f);
            Assert.That(jump.Count, Is.EqualTo(1)); Assert.That(jump[0].type, Is.EqualTo(RecordedEvent.Jump)); Assert.That(jump[0].t, Is.EqualTo(4.5f).Within(.1f));
        }

        // A shirt of the sock colour is above the hips: it is never taken as the feet, even with no pose.
        [Test] public void SocksAreOnlyFoundBelowTheHips()
        {
            var blobs = new List<(Vector2 at, int area)> { (new Vector2(.5f, .55f), 60), (new Vector2(.46f, .1f), 12), (new Vector2(.54f, .1f), 11) };
            var feet = new List<Vector2>();
            RecorderGame.Choose(blobs, new List<Vector2>(), 3, .12f, 4f / 3, .4f, feet);
            Assert.That(feet.Count, Is.EqualTo(2)); Assert.That(feet.All(p => p.y < .2f), Is.True, "the big shirt blob is left out");
            feet.Clear();
            RecorderGame.Choose(blobs, new List<Vector2> { new Vector2(.47f, .12f) }, 3, .12f, 4f / 3, .4f, feet);
            Assert.That(feet.Count, Is.EqualTo(1)); Assert.That(Vector2.Distance(feet[0], new Vector2(.46f, .1f)), Is.LessThan(.01f));
        }

        // A teacher recorded at 15 frames a second: standing, stepping left and back, a jump, a hand held up,
        // a duck (hands down low, no pose) and a foot out to the side.
        static List<MarkerSample> Teacher(float seconds = 12)
        {
            var list = new List<MarkerSample>();
            for (int i = 0; i <= seconds * 15; i++)
            {
                float t = i / 15f, shift = t >= 2 && t < 4 ? -.3f : 0;
                var hands = new[] { new Vector2(.44f, .3f), new Vector2(.56f, .3f) };
                var feet = new[] { new Vector2(.47f, .1f), new Vector2(.53f, .1f) };
                if (t >= 5 && t < 5.4f) feet = new[] { new Vector2(.47f, .16f), new Vector2(.53f, .16f) };
                if (t >= 6.5f && t < 7.5f) hands[1] = new Vector2(.6f, .75f);
                if (t >= 8.5f && t < 9.5f) hands = new[] { new Vector2(.44f, .15f), new Vector2(.56f, .15f) };
                if (t >= 10.5f && t < 11.5f) feet[1] = new Vector2(.72f, .1f);
                for (int k = 0; k < 2; k++) { hands[k].x += shift; feet[k].x += shift; }
                list.Add(Sample(t, hands, feet));
            }
            return list;
        }
        static readonly BodyFrame Frame = new BodyFrame { cx = .5f, floor = .1f, height = .5f, aspect = 4f / 3, stance = .16f };

        [Test] public void MovesBecomeRocksObstaclesAndStars()
        {
            var e = RecordingAnalyzer.Analyze(Teacher(), Frame);
            Assert.That(e.Select(x => x.type), Is.EqualTo(new[] { RecordedEvent.Rocks, RecordedEvent.Rocks, RecordedEvent.Jump, RecordedEvent.HandStar, RecordedEvent.Duck, RecordedEvent.FootStar }));
            // Stepping left leaves the left lane free; coming back, the middle one.
            Assert.That(e[0].lane, Is.EqualTo(0)); Assert.That(e[0].t, Is.EqualTo(2).Within(.3f));
            Assert.That(e[1].lane, Is.EqualTo(1)); Assert.That(e[1].t, Is.EqualTo(4).Within(.3f));
            Assert.That(e[2].t, Is.EqualTo(5).Within(.2f));
            // The hand star keeps where the hand was, in body units: right of the middle, above the head.
            Assert.That(e[3].x, Is.EqualTo((.6f - .5f) * (4f / 3) / .5f).Within(.05f)); Assert.That(e[3].y, Is.EqualTo(1.3f).Within(.05f));
            Assert.That(e[4].t, Is.EqualTo(8.5f).Within(.2f));
            Assert.That(e[5].x, Is.GreaterThan(.3f), "the foot went out to the right");

            // Standing with a little shake, and shuffling the feet a little, make nothing.
            var random = new System.Random(1); float Shake() => (float)(random.NextDouble() - .5) * .02f;
            var still = new List<MarkerSample>(); var march = new List<MarkerSample>();
            for (int i = 0; i <= 20 * 15; i++)
            {
                float t = i / 15f; bool left = (int)(t * 2) % 2 == 0, right = !left; float lift = .05f * Mathf.Abs(Mathf.Sin(t * Mathf.PI * 2));
                still.Add(Sample(t, new[] { new Vector2(.44f + Shake(), .3f + Shake()), new Vector2(.56f + Shake(), .3f + Shake()) }, new[] { new Vector2(.47f + Shake(), .1f + Shake()), new Vector2(.53f + Shake(), .1f + Shake()) }));
                march.Add(Sample(t, new[] { new Vector2(.43f, left ? .36f : .32f), new Vector2(.57f, right ? .36f : .32f) }, new[] { new Vector2(.47f, .1f + (left ? lift : 0)), new Vector2(.53f, .1f + (right ? lift : 0)) }));
            }
            Assert.That(RecordingAnalyzer.Analyze(still, Frame), Is.Empty, "standing still");
            Assert.That(RecordingAnalyzer.Analyze(march, Frame), Is.Empty, "shuffling the feet");
            // A yellow and a blue thing standing in the room, taken for a glove and a sock, while the pose sees the
            // hips in the middle: no lane change, and no star every few seconds where the thing stands.
            var room = new List<MarkerSample>();
            for (int i = 0; i <= 20 * 15; i++)
            {
                var s = Sample(i / 15f, new[] { new Vector2(.8f, .6f), new Vector2(.44f, .3f) }, new[] { new Vector2(.1f, .1f), new Vector2(.47f, .1f) });
                s.hipX = .5f + Shake(); s.hipY = .35f; room.Add(s);
            }
            Assert.That(RecordingAnalyzer.Analyze(room, Frame), Is.Empty, "things of the same colour in the room");

            // Saved and read back.
            var r = new MotionRecording { name = "Uji", duration = 12, events = e };
            Assert.That(RecordingLibrary.Save(r), Is.True);
            var back = RecordingLibrary.Load(r.id);
            Assert.That(back.name, Is.EqualTo("Uji")); Assert.That(back.events.Count, Is.EqualTo(6));
            Assert.That(back.Summary(), Is.EqualTo("1 bintang tangan, 1 bintang kaki, 2 geser, 1 lompat, 1 merunduk"));
            Assert.That(back.PlayLength(0), Is.GreaterThan(back.PlayLength(2)), "Mudah plays slower");
            Assert.That(LevelBlocks.Find("rekaman"), Is.SameAs(LevelBlocks.Recorded));
            Assert.That(LevelBlocks.Recorded.Estimate(new LevelBlock("rekaman", 1, 1) { recording = r.id }), Is.EqualTo(back.PlayLength(1)).Within(.01f));
        }

        static IEnumerator Calibrate(MotionGame game)
        {
            game.Sensor.UsePointer = false;
            game.Sensor.Inject(MotionGame.BodyZone.center, 1, .08f); yield return null;
            for (float t = 0; t < 12 && game.State != MotionGame.Phase.Play; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Play));
        }

        // The recording screen: the gloves and socks given as if seen, the teacher steps left and back and
        // jumps; the end screen reads it and saves it.
        [UnityTest] public IEnumerator TheRecordingScreenReadsAndSavesTheMoves()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            host = new GameObject("Recorder");
            var recorder = host.AddComponent<RecorderGame>(); recorder.Duration = 6; recorder.RecordingName = "Rekaman Uji";
            MotionRecording saved = null; bool closed = false;
            recorder.Saved = r => saved = r;
            var spread = Sample(0, new[] { new Vector2(.3f, .66f), new Vector2(.7f, .66f) }, new[] { new Vector2(.47f, .1f), new Vector2(.53f, .1f) });
            recorder.InjectMarkers(spread);
            recorder.Begin("bg-jump", "Rekam", () => closed = true);
            yield return Calibrate(recorder);
            Assert.That(recorder.Frame.floor, Is.EqualTo(.1f).Within(.01f)); Assert.That(recorder.Frame.height, Is.EqualTo(.56f).Within(.01f));
            float t = 0; bool shot = false;
            while (recorder.State == MotionGame.Phase.Play && t < 10)
            {
                float shift = t >= 1 && t < 3 ? -.3f : 0; float lift = t >= 4 && t < 4.4f ? .07f : 0;
                recorder.InjectMarkers(Sample(0, new[] { new Vector2(.44f + shift, .3f), new Vector2(.56f + shift, .3f) }, new[] { new Vector2(.47f + shift, .1f + lift), new Vector2(.53f + shift, .1f + lift) }));
                if (!shot && t > 1.5f) { shot = true; yield return MotionGamesPlayTests.Shot("rekam-recording.png"); }
                t += Time.unscaledDeltaTime; yield return null;
            }
            Assert.That(recorder.State, Is.EqualTo(MotionGame.Phase.Done));
            Assert.That(recorder.Samples.Count, Is.GreaterThan(30));
            var types = recorder.Result.events.Select(e => e.type).ToList();
            Assert.That(types, Is.EqualTo(new[] { RecordedEvent.Rocks, RecordedEvent.Rocks, RecordedEvent.Jump }));
            Assert.That(recorder.Result.events[0].lane, Is.EqualTo(0));
            yield return MotionGamesPlayTests.Shot("rekam-result.png");
            Assert.That(recorder.Save(), Is.True); yield return null;
            Assert.That(saved, Is.Not.Null); Assert.That(closed, Is.True);
            Assert.That(RecordingLibrary.Saved().Single().name, Is.EqualTo("Rekaman Uji"));
        }

        // Playing a recording: moves crowded together get breathing room (more on Mudah, more around a dodge),
        // moves made at the same moment stay together, and where the teacher left time the tempo is kept.
        [Test] public void ARecordingIsPlayedWithBreathingRoom()
        {
            var r = new MotionRecording { duration = 12 };
            r.events.Add(new RecordedEvent(RecordedEvent.Rocks, 1.4f, lane: 0));
            r.events.Add(new RecordedEvent(RecordedEvent.HandStar, 1f, .8f, 1));
            r.events.Add(new RecordedEvent(RecordedEvent.HandStar, 1.1f, -.8f, 1));
            r.events.Add(new RecordedEvent(RecordedEvent.Jump, 1.8f));
            r.events.Add(new RecordedEvent(RecordedEvent.HandStar, 10f, .8f, 1));
            var hard = r.Schedule(2).Select(p => p.arrive).ToArray();
            float lead = MotionRecording.Lead, gap = MotionRecording.Gap(2), rest = MotionRecording.MoveRest;
            Assert.That(hard[0], Is.EqualTo(1f + lead).Within(.001f), "First move as recorded");
            Assert.That(hard[1] - hard[0], Is.EqualTo(.1f).Within(.001f), "Both hands at once stay together");
            Assert.That(hard[2] - hard[1], Is.EqualTo(gap + rest).Within(.001f), "Room before a dodge");
            Assert.That(hard[3] - hard[2], Is.EqualTo(gap + rest).Within(.001f), "Room between dodges");
            Assert.That(hard[4], Is.EqualTo(10f + lead).Within(.001f), "The teacher's own pause is kept");
            var easy = r.Schedule(0).Select(p => p.arrive).ToArray();
            Assert.That(easy[2] - easy[1], Is.GreaterThanOrEqualTo(hard[2] - hard[1]), "More room on Mudah");
            Assert.That(r.PlayLength(0), Is.GreaterThan(r.PlayLength(2)));
        }

        // A recorded block in a level: a star, a wave of rocks (the left lane free), a log and a hanging rock,
        // played at Sulit (as recorded); the child catches, steps aside, jumps and ducks.
        [UnityTest] public IEnumerator ARecordedBlockIsPlayedInALevel()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            var recording = new MotionRecording { name = "Gerak Uji", duration = 8 };
            recording.events.Add(new RecordedEvent(RecordedEvent.HandStar, .5f, .8f, 1));
            recording.events.Add(new RecordedEvent(RecordedEvent.Rocks, 2.5f, lane: 0));
            recording.events.Add(new RecordedEvent(RecordedEvent.Jump, 4.5f));
            recording.events.Add(new RecordedEvent(RecordedEvent.Duck, 6f));
            Assert.That(RecordingLibrary.Save(recording), Is.True);
            var level = new MotionLevel { name = "Rekaman" };
            level.blocks.Add(new LevelBlock("rekaman", 2, 1) { recording = recording.id });
            host = new GameObject("Level");
            var game = host.AddComponent<LevelGame>(); game.Level = level;
            game.Begin("bg-jump", "Rekaman", null);
            yield return Calibrate(game);
            bool shot = false; int acted = -1; float hintMax = 0;
            for (float t = 0; t < 60 && game.State == MotionGame.Phase.Play; t += Time.unscaledDeltaTime)
            {
                if (!game.Introducing && game.Current is RecordedMechanic m)
                {
                    if (m.StarCount > 0) foreach (var p in m.StarPoints) game.Sensor.Inject(p);
                    // Step into the free (left) lane while rocks come.
                    else if (m.Rocks.RockLane >= 0) game.Sensor.Inject(new Vector2(RockMechanic.Lanes[0], .5f), 1, .1f);
                    var jump = m.Jumps;
                    if (jump.NextObstacle >= 0 && jump.NextArrival < .2f && acted != jump.Sent * 10 + jump.Points)
                    {
                        acted = jump.Sent * 10 + jump.Points;
                        if (jump.NextObstacle == 0) jump.SimulateJump(); else jump.SimulateDuck();
                    }
                    if (!shot && m.StarCount > 0) { Assert.That(m.Rocks.HintAlpha, Is.LessThan(.01f), "No lane hints before any rock"); shot = true; yield return MotionGamesPlayTests.Shot("rekam-play.png"); }
                    if (m.Rocks.RockLane >= 0) hintMax = Mathf.Max(hintMax, m.Rocks.HintAlpha);
                }
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Done)); Assert.That(game.Complete, Is.True);
            Assert.That(game.Results.Single().kind, Is.EqualTo("rekaman"));
            // One star, two rocks passed, one log jumped and one rock ducked.
            Assert.That(game.Results[0].points, Is.EqualTo(5)); Assert.That(game.Results[0].misses, Is.Zero);
            Assert.That(game.Score, Is.EqualTo(5));
            Assert.That(hintMax, Is.GreaterThan(.9f), "Lane hints shown while rocks come");
        }

        // The editor: a recorded block takes the newest recording, can choose another, and is saved with it.
        [UnityTest] public IEnumerator ARecordingIsChosenForABlockOnTheEditor()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null); yield return null;
            menu.OpenLevelEditor(); var studio = menu.Adventure;
            // With no recording yet, adding the block opens the recordings to make one.
            studio.Edit(new MotionLevel { name = "Pakai Rekaman" }); studio.AddBlock("rekaman"); yield return null;
            Assert.That(studio.Picking, Is.True); Assert.That(studio.Recordings, Is.Empty);
            Assert.That(studio.Editing.blocks.Single().kind, Is.EqualTo("rekaman"));
            studio.ShowRecordSetup(); yield return null;
            studio.ChangeSeconds(-100); Assert.That(studio.RecordSeconds, Is.EqualTo(LevelStudio.MinSeconds));
            studio.ChangeSeconds(3); Assert.That(studio.RecordSeconds, Is.EqualTo(LevelStudio.MinSeconds + 3 * LevelStudio.StepSeconds));
            // The glove and sock colours are chosen here and kept; they are never the same colour.
            string oldGlove = ColorTracker.GloveColour, oldSock = ColorTracker.SockColour;
            try
            {
                ColorTracker.GloveColour = "Kuning"; ColorTracker.SockColour = "Biru";
                studio.ChangeGloveColour(1); Assert.That(ColorTracker.GloveColour, Is.EqualTo("Hijau"));
                studio.ChangeGloveColour(1); Assert.That(ColorTracker.GloveColour, Is.EqualTo("Ungu"), "blue is the socks' colour, so it is skipped");
                studio.ChangeSockColour(-1); Assert.That(ColorTracker.SockColour, Is.EqualTo("Hijau"));
            }
            finally { ColorTracker.GloveColour = oldGlove; ColorTracker.SockColour = oldSock; }
            yield return MotionGamesPlayTests.Shot("rekam-setup.png");

            var first = new MotionRecording { name = "Pertama", duration = 10 }; first.events.Add(new RecordedEvent(RecordedEvent.Jump, 2));
            Assert.That(RecordingLibrary.Save(first), Is.True);
            yield return new WaitForSecondsRealtime(.01f);
            var second = new MotionRecording { id = first.id + "-b", name = "Kedua", duration = 15 }; second.events.Add(new RecordedEvent(RecordedEvent.Rocks, 3, lane: 2));
            Assert.That(RecordingLibrary.Save(second), Is.True);
            studio.ShowRecordings(true); yield return null;
            Assert.That(studio.Recordings.Select(r => r.name), Is.EqualTo(new[] { "Kedua", "Pertama" }), "newest first");
            yield return MotionGamesPlayTests.Shot("rekam-list.png");
            studio.PickRecording(first); yield return null;
            Assert.That(studio.Editing.blocks[0].recording, Is.EqualTo(first.id)); Assert.That(studio.Dirty, Is.True, "unsaved changes are kept");
            // A new recorded block takes the newest recording; its count does not change.
            studio.AddBlock("rekaman"); Assert.That(studio.Editing.blocks[1].recording, Is.EqualTo(second.id));
            studio.ChangeCount(5); Assert.That(studio.Editing.blocks[1].count, Is.EqualTo(1));
            studio.SetDifficulty(0); Assert.That(studio.Editing.blocks[1].difficulty, Is.EqualTo(0));
            yield return MotionGamesPlayTests.Shot("rekam-editor.png");
            Assert.That(studio.Save(), Is.True);
            var saved = LevelLibrary.Saved().Single();
            Assert.That(saved.blocks.Select(b => b.recording), Is.EqualTo(new[] { first.id, second.id }));
            Assert.That(saved.Estimate(), Is.GreaterThan(0));
            // A block whose recording was deleted cannot be saved until another is chosen.
            RecordingLibrary.Delete(first); studio.Edit(saved);
            Assert.That(studio.Save(), Is.False); Assert.That(studio.Status, Is.EqualTo("Pilih rekaman dulu"));
            studio.Close(); yield return null;
        }

        [UnityTearDown] public IEnumerator Clean()
        {
            MotionSensor.AllowCamera = true;
            if (menu != null) Object.Destroy(menu.gameObject);
            if (host != null) Object.Destroy(host);
            if (events != null) Object.Destroy(events);
            yield return null;
        }
    }
}

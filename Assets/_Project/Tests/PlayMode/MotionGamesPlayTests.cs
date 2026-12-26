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
    public sealed class MotionGamesPlayTests
    {
        GameObject events;
        MotionMissionMenu menu;
        // Batch mode never reaches end of frame, so overlay canvases are drawn through a temporary camera.
        internal static IEnumerator Shot(string name)
        {
            yield return null;
            var cameraObject = new GameObject("Shot camera"); var shotCamera = cameraObject.AddComponent<Camera>();
            shotCamera.clearFlags = CameraClearFlags.SolidColor; shotCamera.backgroundColor = Color.black; shotCamera.cullingMask = 1 << 5;
            shotCamera.transform.position = new Vector3(0, 0, -5000);
            var target = new RenderTexture(1440, 900, 24); shotCamera.targetTexture = target;
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay && c.gameObject.activeInHierarchy).OrderBy(c => c.sortingOrder).ToArray();
            foreach (var canvas in canvases)
            {
                foreach (var t in canvas.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5;
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = shotCamera; canvas.planeDistance = 1 + (100 - canvas.sortingOrder) * .01f;
            }
            Canvas.ForceUpdateCanvases(); shotCamera.Render();
            RenderTexture.active = target; var texture = new Texture2D(1440, 900, TextureFormat.RGBA32, false); texture.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0); texture.Apply(); RenderTexture.active = null;
            foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.worldCamera = null; }
            Directory.CreateDirectory("Builds/Screenshots"); File.WriteAllBytes("Builds/Screenshots/" + name, texture.EncodeToPNG());
            Object.Destroy(texture); shotCamera.targetTexture = null; target.Release(); Object.Destroy(cameraObject);
        }
        static IEnumerator Started(MotionGame game)
        {
            game.Sensor.UsePointer = false;
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Calibrate));
            // An empty, still view never starts the game.
            for (float t = 0; t < 1.5f; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.Present, Is.False); Assert.That(game.Calibration, Is.Zero); Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Calibrate));
            // The child steps in, then moving before ever holding still never fills the bar.
            game.Sensor.Inject(MotionGame.BodyZone.center, 1, .08f); yield return null;
            Assert.That(game.Present, Is.True);
            for (float t = 0; t < 2; t += Time.unscaledDeltaTime) { game.Sensor.Inject(new Vector2(.3f, .6f)); yield return null; }
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Calibrate)); Assert.That(game.Calibration, Is.LessThan(.5f));
            // Progress, not a restart: still for a while, then a short slip pauses the bar without emptying it.
            for (float t = 0; t < 2; t += Time.unscaledDeltaTime) yield return null;
            float kept = game.Calibration; Assert.That(kept, Is.GreaterThan(1.5f)); Assert.That(game.Holding, Is.True);
            for (float t = 0; t < 1; t += Time.unscaledDeltaTime) { game.Sensor.Inject(new Vector2(.3f, .6f)); yield return null; }
            Assert.That(game.Holding, Is.False); Assert.That(game.Calibration, Is.EqualTo(kept).Within(.05f), "A short slip keeps the progress");
            // A long break (stepped away, moving on and on) starts the five seconds over.
            for (float t = 0; t < MotionGame.RestartAfter + .3f; t += Time.unscaledDeltaTime) { game.Sensor.Inject(new Vector2(.3f, .6f)); yield return null; }
            Assert.That(game.Calibration, Is.Zero, "A long break restarts");
            for (float t = 0; t < 12 && game.State != MotionGame.Phase.Play; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Play));
        }
        // In the full game the menu opens from the egg house; that part of the test stays in Family Adventure.
        [UnityTest] public IEnumerator MissionMenuOpensAndEachGameRespondsToMotion()
        {
            // A busy or missing webcam logs an error; the games fall back to pointer motion, which is what this test uses.
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));

            menu = MotionMissionMenu.Open(null);
            yield return null; yield return Shot("motion-missions.png");
            Assert.That(menu.GetComponentsInChildren<UnityEngine.UI.Button>().Count(b => b.name.StartsWith("Door ")), Is.EqualTo(3), "three doors");
            menu.ShowGames(); yield return null;
            Assert.That(menu.GetComponentsInChildren<UnityEngine.UI.Button>().Count(b => b.name.StartsWith("Mission ")), Is.EqualTo(4), "Main Langsung has the four games");

            // 1. Catch the Star: moving on the star catches it.
            menu.Play(0); var star = (StarCatchGame)menu.Current;
            yield return null; yield return Shot("motion-calibration.png");
            yield return Started(star);
            Assert.That(star.Sensor.Ignore, Is.EqualTo(MotionGame.BodyZone));
            // Body movement does not catch anything.
            for (float t = 0; t < 2; t += Time.unscaledDeltaTime) { star.Sensor.Inject(MotionGame.BodyZone.center, 1, .05f); yield return null; }
            Assert.That(star.Score, Is.Zero); Assert.That(MotionGame.BodyZone.Contains(star.StarPoint), Is.False);
            for (float t = 0; t < 4 && star.Score == 0; t += Time.unscaledDeltaTime)
            {
                if (star.Star != null) star.Sensor.Inject(star.StarPoint);
                yield return null;
            }
            Assert.That(star.Score, Is.EqualTo(1)); Assert.That(MotionSfx.Last, Is.EqualTo(Sfx.Catch), "a caught star is heard");
            Assert.That(Time.unscaledTime - MusicPlayer.Wanted, Is.LessThan(.5f), "music while playing");
            yield return new WaitForSecondsRealtime(1.2f); yield return Shot("motion-star.png");
            star.EndNow(); yield return null;
            Assert.That(star.State, Is.EqualTo(MotionGame.Phase.Done));
            yield return Shot("motion-result.png");
            star.Quit(); yield return null;

            // 2. Follow the Line: moving on the leading star pulls it to the end of the line.
            menu.Play(1); var line = (FollowLineGame)menu.Current; yield return Started(line);
            Assert.That(line.Path.Length, Is.GreaterThan(10));
            float before = line.Progress; yield return new WaitForSecondsRealtime(.5f);
            Assert.That(line.Progress, Is.EqualTo(before), "No motion, no progress");
            bool shotLine = false;
            for (float t = 0; t < 8 && line.Lines == 0; t += Time.unscaledDeltaTime)
            {
                line.Sensor.Inject(line.Leader);
                if (!shotLine && t > 2) { shotLine = true; yield return Shot("motion-line.png"); }
                yield return null;
            }
            Assert.That(line.Lines, Is.EqualTo(1)); Assert.That(line.Score, Is.EqualTo(1)); Assert.That(MotionSfx.Last, Is.EqualTo(Sfx.LineDone));
            line.Quit(); yield return null;

            // 3. Avoid the Rock: standing in the rock's lane is a hit, stepping aside is a dodge.
            menu.Play(2); var rock = (AvoidRockGame)menu.Current; yield return Started(rock);
            bool shotRock = false;
            for (float t = 0; t < 12 && rock.Score < 2; t += Time.unscaledDeltaTime)
            {
                int free = rock.RockLane < 0 ? 1 : (rock.RockLane + 1) % 3;
                rock.Sensor.Inject(new Vector2(AvoidRockGame.Lanes[free], .5f), 1, .1f);
                if (!shotRock && rock.Score == 1 && rock.NextArrival > 0 && rock.NextArrival < 1.2f) { shotRock = true; yield return Shot("motion-rock.png"); }
                yield return null;
            }
            Assert.That(rock.Score, Is.GreaterThanOrEqualTo(2)); Assert.That(rock.Hits, Is.Zero); Assert.That(MotionSfx.Last, Is.EqualTo(Sfx.Dodge));
            // Standing still in the middle while a rock comes down the middle lane is a hit, not a game over.
            for (float t = 0; t < 12 && rock.Hits == 0; t += Time.unscaledDeltaTime)
            {
                if (rock.RockLane >= 0) rock.Sensor.Inject(new Vector2(AvoidRockGame.Lanes[rock.RockLane], .5f), 1, .1f);
                yield return null;
            }
            Assert.That(rock.Hits, Is.GreaterThan(0)); Assert.That(rock.State, Is.EqualTo(MotionGame.Phase.Play)); Assert.That(MotionSfx.Last, Is.EqualTo(Sfx.Oops), "a soft bump when a rock hits");
            rock.Quit(); yield return null;
            Assert.That(menu.Current, Is.Null);
            menu.Close(); yield return null;
        }
        // 4. Jump and Duck: jumping clears logs, ducking clears hanging rocks; standing still or the wrong move
        // is only a miss. Moves are simulated (keys/clicks path), since the test runs without a camera.
        [UnityTest] public IEnumerator JumpDuckGame_RespondsToJumpAndDuck()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null); yield return null;
            menu.Play(3); var game = (JumpDuckGame)menu.Current;
            yield return Started(game);
            Assert.That(game.Sensor.Ignore, Is.EqualTo(default(Rect)), "Whole body counts");

            // Standing still while the first log (always low) rolls in: a miss, not a game over.
            Assert.That(game.NextObstacle, Is.EqualTo(-1));
            for (float t = 0; t < 6 && game.NextObstacle < 0; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.NextObstacle, Is.EqualTo(0), "Wave 1 is a low obstacle");
            for (float t = 0; t < 6 && game.Misses == 0; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.Misses, Is.EqualTo(1)); Assert.That(game.Score, Is.Zero); Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Play));

            // The right move just before each obstacle arrives clears it: duck under the rock, jump over the log.
            int lows = 0, highs = 0, acted = -1; bool shot = false;
            for (float t = 0; t < 15 && (lows == 0 || highs == 0 || game.Cleared < 3); t += Time.unscaledDeltaTime)
            {
                int kind = game.NextObstacle, cleared = game.Cleared;
                if (!shot && kind == 1 && game.NextArrival < 1) { shot = true; yield return Shot("motion-jump.png"); }
                if (kind >= 0 && game.NextArrival < .15f && acted != cleared + game.Misses)
                {
                    acted = cleared + game.Misses;
                    if (kind == 0) game.SimulateJump(); else game.SimulateDuck();
                }
                yield return null;
                if (game.Cleared > cleared) { if (kind == 0) lows++; else highs++; }
            }
            Assert.That(game.Misses, Is.EqualTo(1)); Assert.That(lows, Is.GreaterThan(0)); Assert.That(highs, Is.GreaterThan(0));
            Assert.That(game.Score, Is.EqualTo(game.Cleared));

            // The wrong move is a miss: jumping at everything clears logs but not a hanging rock.
            int missedKind = -1; acted = -1;
            for (float t = 0; t < 10 && game.Misses == 1; t += Time.unscaledDeltaTime)
            {
                int kind = game.NextObstacle, key = game.Cleared + game.Misses;
                if (kind >= 0 && game.NextArrival < .15f && acted != key) { acted = key; game.SimulateJump(); }
                yield return null;
                if (game.Misses > 1) missedKind = kind;
            }
            Assert.That(game.Misses, Is.EqualTo(2)); Assert.That(missedKind, Is.EqualTo(1), "Jumping under a rock is the miss");
            game.EndNow(); yield return null;
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Done));
            game.Quit(); yield return null;
            Assert.That(menu.Current, Is.Null);
        }

        // Kinematics without the game: jitter, the pre-jump dip and tiptoes are not moves; a jump with the feet
        // off the floor and a held squat are.
        [Test] public void JumpDuckBody_RecognisesJumpAndDuck()
        {
            var body = new JumpDuckBody(); body.Calibrate(.5f, .18f);
            Assert.That(body.Length, Is.EqualTo(.32f).Within(1e-5f));
            float time = 0;
            var seen = new System.Collections.Generic.List<JumpDuckState>();
            void Feed(float seconds, float rise, float knee, float lift, float jitter = 0)
            {
                for (float e = 0; e < seconds; e += 1 / 30f)
                {
                    time += 1 / 30f;
                    seen.Add(body.Step(body.Baseline + rise * body.Length + jitter * Mathf.Sin(time * 47), knee, body.Floor + lift * body.Length, time));
                }
            }
            // Standing with landmark jitter (about 2 px): nothing happens.
            Feed(1, 0, 175, 0, .0025f);
            Assert.That(seen, Is.All.EqualTo(JumpDuckState.Standing)); Assert.That(Mathf.Abs(body.Rise), Is.LessThan(.05f));
            // Rising onto tiptoes (hips up, ankles on the floor) is not a jump.
            seen.Clear(); Feed(.5f, .15f, 178, 0); Feed(.5f, 0, 175, 0);
            Assert.That(seen, Has.No.Member(JumpDuckState.Airborne));
            // Pre-jump dip (.2 s squat), then the jump: airborne, never ducking; then landing and standing.
            seen.Clear(); Feed(.2f, -.25f, 120, 0); Feed(.35f, .3f, 175, .3f);
            Assert.That(seen, Has.No.Member(JumpDuckState.Ducking)); Assert.That(body.State, Is.EqualTo(JumpDuckState.Airborne)); Assert.That(body.Up, Is.True);
            Feed(.6f, 0, 175, 0);
            Assert.That(seen, Has.Member(JumpDuckState.Landing)); Assert.That(body.State, Is.EqualTo(JumpDuckState.Standing));
            // A held squat becomes a duck only after it is held; standing up recovers.
            seen.Clear(); Feed(.25f, -.3f, 105, 0);
            Assert.That(seen, Has.No.Member(JumpDuckState.Ducking));
            Feed(.6f, -.3f, 105, 0);
            Assert.That(body.State, Is.EqualTo(JumpDuckState.Ducking)); Assert.That(body.Down, Is.True);
            Feed(.8f, 0, 175, 0);
            Assert.That(seen, Has.Member(JumpDuckState.Recovered)); Assert.That(body.State, Is.EqualTo(JumpDuckState.Standing));
            // Hips down with straight knees (bending over) is not a squat.
            seen.Clear(); Feed(.8f, -.3f, 170, 0);
            Assert.That(seen, Has.No.Member(JumpDuckState.Ducking));
        }

        [Test] public void OneEuroFilter_SmoothsStillAndFollowsFast()
        {
            var filter = new OneEuroFilter(1, .007f, 1);
            float t = 0, value = 0;
            for (int i = 0; i < 60; i++) { t += 1 / 30f; value = filter.Filter(450 + (i % 2 == 0 ? 2 : -2), t); }
            Assert.That(Mathf.Abs(value - 450), Is.LessThan(1), "Jitter of 2 px is damped");
            for (int i = 0; i < 5; i++) { t += 1 / 30f; value = filter.Filter(550, t); }
            Assert.That(value, Is.GreaterThan(530), "A fast 100 px move is followed within 5 frames");
        }

        [UnityTest] public IEnumerator PoseSkeleton_TracksFullBodyAndClampsOutliers()
        {
            var canvasGo = new GameObject("AvatarCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 900);
            var avatar = PoseSkeleton.Create(canvasGo.transform);

            var pose = new PoseResult { found = true };
            void SetStanding()
            {
                pose.Clear(); pose.found = true;
                void J(PoseJoint j, float x, float y) { pose.joints[(int)j] = new Vector2(x, y); pose.jointSeen[(int)j] = true; }
                J(PoseJoint.Nose, .5f, .78f);
                J(PoseJoint.LeftEar, .46f, .79f); J(PoseJoint.RightEar, .54f, .79f);
                J(PoseJoint.LeftShoulder, .43f, .65f); J(PoseJoint.RightShoulder, .57f, .65f);
                J(PoseJoint.LeftElbow, .39f, .52f); J(PoseJoint.RightElbow, .61f, .52f);
                J(PoseJoint.LeftWrist, .37f, .40f); J(PoseJoint.RightWrist, .63f, .40f);
                J(PoseJoint.LeftHip, .45f, .45f); J(PoseJoint.RightHip, .55f, .45f);
                J(PoseJoint.LeftKnee, .45f, .28f); J(PoseJoint.RightKnee, .55f, .28f);
                J(PoseJoint.LeftAnkle, .45f, .12f); J(PoseJoint.RightAnkle, .55f, .12f);
                pose.limbs[PoseResult.LeftHand] = new Vector2(.36f, .38f); pose.seen[PoseResult.LeftHand] = true;
                pose.limbs[PoseResult.RightHand] = new Vector2(.64f, .38f); pose.seen[PoseResult.RightHand] = true;
                pose.hips = new Vector2(.5f, .45f);
            }

            float t = .1f;
            SetStanding();
            for (int i = 0; i < 6; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            Assert.That(avatar.HasLivePose, Is.True);
            Assert.That(avatar.HeadPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));
            Assert.That(float.IsNaN(avatar.HeadPosition.x) || float.IsNaN(avatar.HeadPosition.y), Is.False);

            // Touch follows the drawn hands: on the hand counts, far away from every hand and shoe does not.
            var avatarSize = ((RectTransform)avatar.transform).rect.size;
            Vector2 Uv(Vector2 canvasPos) => new Vector2(canvasPos.x / avatarSize.x, canvasPos.y / avatarSize.y);
            Assert.That(avatar.Touches(Uv(avatar.LeftHandPosition), 10f), Is.True, "Touch on the drawn hand");
            Assert.That(avatar.Touches(new Vector2(.95f, .95f), 10f), Is.False, "No touch far from the skeleton");
            // Head sits on the body: no floating gap between the head and the torso.
            Assert.That(Vector2.Distance(avatar.HeadPosition, avatar.TorsoPosition), Is.LessThan(avatarSize.y * .35f));

            // Raise both hands above the torso and confirm the avatar hands track upward.
            pose.joints[(int)PoseJoint.LeftElbow] = new Vector2(.38f, .72f);
            pose.joints[(int)PoseJoint.RightElbow] = new Vector2(.62f, .72f);
            pose.joints[(int)PoseJoint.LeftWrist] = new Vector2(.36f, .86f);
            pose.joints[(int)PoseJoint.RightWrist] = new Vector2(.64f, .86f);
            pose.limbs[PoseResult.LeftHand] = new Vector2(.36f, .89f);
            pose.limbs[PoseResult.RightHand] = new Vector2(.64f, .89f);
            for (int i = 0; i < 30; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            Assert.That(avatar.LeftHandPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));
            Assert.That(avatar.RightHandPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));

            // Feed an extreme outlier right hand and hide legs past the hold window.
            pose.joints[(int)PoseJoint.RightWrist] = new Vector2(5f, 5f);
            pose.limbs[PoseResult.RightHand] = new Vector2(5f, 5f);
            pose.jointSeen[(int)PoseJoint.LeftKnee] = false;
            pose.jointSeen[(int)PoseJoint.RightKnee] = false;
            pose.jointSeen[(int)PoseJoint.LeftAnkle] = false;
            pose.jointSeen[(int)PoseJoint.RightAnkle] = false;
            for (int i = 0; i < 50; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            float torsoToHead = Vector2.Distance(avatar.HeadPosition, avatar.TorsoPosition);
            Assert.That(float.IsNaN(avatar.RightHandPosition.x) || float.IsInfinity(avatar.RightHandPosition.x), Is.False);
            Assert.That(Vector2.Distance(avatar.RightHandPosition, avatar.TorsoPosition), Is.LessThan(torsoToHead * 6f));

            Object.Destroy(canvasGo);
            yield return null;
        }

        [UnityTest] public IEnumerator PoseAvatar3D_TracksFullBodyWithDepthAndClampsOutliers()
        {
            var canvasGo = new GameObject("Avatar3DCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 900);
            var avatar = PoseAvatar3D.Create(canvasGo.transform);

            var pose = new PoseResult { found = true };
            void SetStanding()
            {
                pose.Clear(); pose.found = true;
                void J(PoseJoint j, float x, float y, float z = 0f) { pose.joints[(int)j] = new Vector2(x, y); pose.jointZ[(int)j] = z; pose.jointSeen[(int)j] = true; }
                J(PoseJoint.Nose, .5f, .78f, -.08f);
                J(PoseJoint.LeftEar, .46f, .79f, .02f); J(PoseJoint.RightEar, .54f, .79f, .02f);
                J(PoseJoint.LeftShoulder, .43f, .65f, -.03f); J(PoseJoint.RightShoulder, .57f, .65f, .03f);
                J(PoseJoint.LeftElbow, .39f, .52f, -.05f); J(PoseJoint.RightElbow, .61f, .52f, -.02f);
                J(PoseJoint.LeftWrist, .37f, .40f, -.10f); J(PoseJoint.RightWrist, .63f, .40f, -.08f);
                J(PoseJoint.LeftHip, .45f, .45f); J(PoseJoint.RightHip, .55f, .45f);
                J(PoseJoint.LeftKnee, .45f, .28f, -.06f); J(PoseJoint.RightKnee, .55f, .28f, -.06f);
                J(PoseJoint.LeftAnkle, .45f, .12f, .02f); J(PoseJoint.RightAnkle, .55f, .12f, .02f);
                pose.limbs[PoseResult.LeftHand] = new Vector2(.36f, .38f); pose.seen[PoseResult.LeftHand] = true;
                pose.limbs[PoseResult.RightHand] = new Vector2(.64f, .38f); pose.seen[PoseResult.RightHand] = true;
                pose.hips = new Vector2(.5f, .45f);
            }

            float t = .1f;
            SetStanding();
            for (int i = 0; i < 6; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            Assert.That(avatar.Texture, Is.Not.Null);
            Assert.That(avatar.HasLivePose, Is.True);
            Assert.That(avatar.HeadPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));
            Assert.That(float.IsNaN(avatar.HeadPosition.x) || float.IsNaN(avatar.HeadPosition.y), Is.False);

            var avatarSize = ((RectTransform)avatar.transform).rect.size;
            if (avatarSize.x <= 1f) avatarSize = new Vector2(1440, 900);
            Vector2 Uv(Vector2 canvasPos) => new Vector2(canvasPos.x / avatarSize.x, canvasPos.y / avatarSize.y);
            Assert.That(avatar.Touches(Uv(avatar.LeftHandPosition), 10f), Is.True, "3D touch on the drawn hand");
            Assert.That(avatar.Touches(new Vector2(.95f, .95f), 10f), Is.False, "No 3D touch far from the character");
            Assert.That(Vector2.Distance(avatar.HeadPosition, avatar.TorsoPosition), Is.LessThan(avatarSize.y * .35f));

            // Raise both hands above the torso and verify 3D hands follow upward.
            pose.joints[(int)PoseJoint.LeftElbow] = new Vector2(.38f, .72f);
            pose.joints[(int)PoseJoint.RightElbow] = new Vector2(.62f, .72f);
            pose.joints[(int)PoseJoint.LeftWrist] = new Vector2(.36f, .86f);
            pose.joints[(int)PoseJoint.RightWrist] = new Vector2(.64f, .86f);
            pose.limbs[PoseResult.LeftHand] = new Vector2(.36f, .89f);
            pose.limbs[PoseResult.RightHand] = new Vector2(.64f, .89f);
            for (int i = 0; i < 30; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            Assert.That(avatar.LeftHandPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));
            Assert.That(avatar.RightHandPosition.y, Is.GreaterThan(avatar.TorsoPosition.y));

            // Feed extreme 3D outlier wrist + missing legs past the hold window.
            pose.joints[(int)PoseJoint.RightWrist] = new Vector2(5f, 5f);
            pose.jointZ[(int)PoseJoint.RightWrist] = 10f;
            pose.limbs[PoseResult.RightHand] = new Vector2(5f, 5f);
            pose.jointSeen[(int)PoseJoint.LeftKnee] = false;
            pose.jointSeen[(int)PoseJoint.RightKnee] = false;
            pose.jointSeen[(int)PoseJoint.LeftAnkle] = false;
            pose.jointSeen[(int)PoseJoint.RightAnkle] = false;
            for (int i = 0; i < 50; i++) { t += 1 / 60f; avatar.ApplyPose(pose, t, 1 / 60f); yield return null; }

            float torsoToHead = Vector2.Distance(avatar.HeadPosition, avatar.TorsoPosition);
            Assert.That(float.IsNaN(avatar.RightHandPosition.x) || float.IsInfinity(avatar.RightHandPosition.x), Is.False);
            Assert.That(Vector2.Distance(avatar.RightHandPosition, avatar.TorsoPosition), Is.LessThan(torsoToHead * 6f));

            avatar.SetExpression(AvatarExpression.Happy, .5f);
            Assert.That(avatar.CurrentExpression, Is.EqualTo(AvatarExpression.Happy));

            Object.Destroy(canvasGo);
            yield return null;
            Assert.That(GameObject.Find("Avatar3DStage"), Is.Null, "3D studio cleans up on destroy");
        }

        [UnityTest] public IEnumerator CameraPreview_ShowsInCalibrationAndHidesInPlayWhenPoseActive()
        {
            var previousModel = MotionSensor.PreferredModel;
            Texture2D dummyTex = null; bool wasVideo = CharacterSwitcher.Video; CharacterSwitcher.Video = false;
            try
            {
                LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
                MotionSensor.PreferredModel = PoseModelKind.BlazePose;
                events = new GameObject("Events", typeof(EventSystem));

                menu = MotionMissionMenu.Open(null);
                yield return null;
                menu.Play(0);
                var star = (StarCatchGame)menu.Current;
                yield return null;

                star.Sensor.UsePointer = false;
                star.Sensor.UseModel(PoseModelKind.BlazePose);
                dummyTex = new Texture2D(4, 4);
                star.SetPreviewTexture(dummyTex);
                // Before any pose is seen the silhouette already has its full size, and its feet stay above the still bar.
                yield return null; yield return null;
                float feet = star.Shape.TemplateToScreen01(new Vector2(720, 30)).y, top = star.Shape.TemplateToScreen01(new Vector2(720, 830)).y;
                Assert.That(top - feet, Is.EqualTo(.8f).Within(.02f), "Full-size silhouette from the first frames");
                Assert.That(feet, Is.GreaterThan(.07f), "Silhouette feet clear of the still bar");

                // A child in the mapping T-pose: joints placed where the silhouette expects them on screen.
                void SetJoint(PoseJoint j, float u, float v) { star.Sensor.Pose.jointSeen[(int)j] = true; star.Sensor.Pose.joints[(int)j] = new Vector2(u, v); }
                void Fit(PoseJoint j)
                {
                    var uv = star.ScreenToCamera(star.Shape.TemplateToScreen01(CalibrationGuide.TemplateJoint(j)));
                    SetJoint(j, uv.x, uv.y);
                }
                void RefreshPose()
                {
                    star.Sensor.Pose.found = true;
                    for (int k = 0; k < PoseResult.JointCount; k++) Fit((PoseJoint)k);
                    star.Sensor.Pose.hips = (star.Sensor.Pose.joints[(int)PoseJoint.LeftHip] + star.Sensor.Pose.joints[(int)PoseJoint.RightHip]) * .5f;
                    star.Sensor.PoseSeenAt = Time.unscaledTime;
                }

                RefreshPose();
                yield return null;
                Assert.That(star.State, Is.EqualTo(MotionGame.Phase.Calibrate));
                Assert.That(star.CameraAlpha, Is.GreaterThan(.45f));
                Assert.That(star.AvatarAlpha, Is.EqualTo(0f), "No character while mapping");
                Assert.That(star.HudVisible, Is.False, "No timer or score while mapping");
                Assert.That(star.PlayAreaVisible, Is.False, "No game pieces while mapping");

                // Arms hanging down from the start (no earlier fit, so no grace time): the silhouette does not fit,
                // so the still timer never runs and the hint says why.
                star.Shape.Reset();
                for (float t = 0; t < 1.5f; t += Time.unscaledDeltaTime)
                {
                    RefreshPose();
                    // Left arm hanging next to the body.
                    var hang = star.ScreenToCamera(star.Shape.TemplateToScreen01(new Vector2(610, 470)));
                    var hand = star.ScreenToCamera(star.Shape.TemplateToScreen01(new Vector2(605, 360)));
                    SetJoint(PoseJoint.LeftElbow, hang.x, hang.y); SetJoint(PoseJoint.LeftWrist, hand.x, hand.y);
                    yield return null;
                }
                Assert.That(star.State, Is.EqualTo(MotionGame.Phase.Calibrate));
                Assert.That(star.PoseFits, Is.False);
                Assert.That(star.Shape.PartFits(CalibrationGuide.Part.LeftArm), Is.False);
                Assert.That(star.Shape.PartFits(CalibrationGuide.Part.RightArm), Is.True);
                // The fill shows it too: white and faint on the arm that does not fit, green and stronger on the one that does.
                var leftFill = star.Shape.FillColor(CalibrationGuide.Part.LeftArm); var rightFill = star.Shape.FillColor(CalibrationGuide.Part.RightArm);
                Assert.That(leftFill.a, Is.EqualTo(CalibrationGuide.IdleFillAlpha).Within(.02f));
                Assert.That(leftFill.g, Is.EqualTo(1f).Within(.02f)); Assert.That(leftFill.r, Is.EqualTo(1f).Within(.02f));
                Assert.That(rightFill.a, Is.GreaterThan(CalibrationGuide.IdleFillAlpha + .05f));
                Assert.That(rightFill.r, Is.LessThan(.6f), "Fitting part filled green");
                Assert.That(star.Shape.Hint, Does.Contain("pesawat"));
                Assert.That(star.Calibration, Is.Zero);
                Assert.That(star.StillBarVisible, Is.False, "No progress bar before the child fits the guide");

                // Pose lost (sitting down, too close): the still timer must not run on camera stillness alone.
                for (float t = 0; t < 1.5f; t += Time.unscaledDeltaTime) yield return null;
                Assert.That(star.Sensor.PoseActive, Is.False);
                Assert.That(star.PoseFits, Is.False);
                Assert.That(star.Calibration, Is.Zero, "No progress without a pose");
                Assert.That(star.StillBarVisible, Is.False);
                Assert.That(star.Shape.Hint, Does.Contain("seluruh badanmu"));
                // A taller child standing off the middle, arms a little low: the shape is judged by their own body,
                // so it still fits.
                for (float t = 0; t < .5f; t += Time.unscaledDeltaTime)
                {
                    RefreshPose();
                    for (int k = 0; k < PoseResult.JointCount; k++)
                    {
                        var tp = CalibrationGuide.TemplateJoint((PoseJoint)k);
                        tp = new Vector2(720, 392) + (tp - new Vector2(720, 392)) * 1.25f + new Vector2(140, -20);
                        if ((PoseJoint)k == PoseJoint.LeftWrist || (PoseJoint)k == PoseJoint.RightWrist) tp.y -= 60;
                        var uv = star.ScreenToCamera(star.Shape.TemplateToScreen01(tp)); SetJoint((PoseJoint)k, uv.x, uv.y);
                    }
                    yield return null;
                }
                Assert.That(star.PoseFits, Is.True, "Bigger, off-centre child with slightly low arms still fits");

                for (float t = 0; t < 12f && star.State != MotionGame.Phase.Play; t += Time.unscaledDeltaTime)
                {
                    RefreshPose();
                    yield return null;
                }
                Assert.That(star.State, Is.EqualTo(MotionGame.Phase.Play));

                for (float t = 0; t < .7f; t += Time.unscaledDeltaTime) { RefreshPose(); yield return null; }
                Assert.That(star.CameraAlpha, Is.LessThan(.05f), "Camera hides in play once pose is active");
                Assert.That(star.Avatar.gameObject.activeInHierarchy, Is.True);
                Assert.That(star.AvatarAlpha, Is.GreaterThan(.95f), "Character shown after mapping");
                Assert.That(star.HudVisible, Is.True, "Timer and score shown in play");
                Assert.That(star.PlayAreaVisible, Is.True, "Game pieces shown in play");
                Assert.That(star.BackgroundBlur, Is.GreaterThan(.95f), "Background blurred while playing");

                // "Video" character: the live camera is the player and no character is drawn; the real
                // hand in the picture catches the star.
                CharacterSwitcher.Video = true;
                for (float t = 0; t < .7f; t += Time.unscaledDeltaTime) { RefreshPose(); yield return null; }
                Assert.That(star.ShowVideo, Is.True);
                Assert.That(star.CameraAlpha, Is.GreaterThan(.95f), "Camera shown while playing in video mode");
                Assert.That(star.AvatarAlpha, Is.LessThan(.05f), "No character in video mode");
                int before = star.Score;
                for (float t = 0; t < 4f && star.Score == before; t += Time.unscaledDeltaTime)
                {
                    RefreshPose();
                    if (star.Star != null) { var hand = star.ScreenToCamera(star.StarPoint); SetJoint(PoseJoint.LeftWrist, hand.x, hand.y); }
                    yield return null;
                }
                Assert.That(star.Score, Is.GreaterThan(before), "The real hand in the video catches the star");
                CharacterSwitcher.Video = false;

                // Pose lost during play: the camera stays hidden and the character keeps playing.
                for (float t = 0; t < 2.5f; t += Time.unscaledDeltaTime) yield return null;
                Assert.That(star.CameraAlpha, Is.LessThan(.05f), "Camera stays hidden when pose is lost");
                Assert.That(star.Avatar.gameObject.activeInHierarchy, Is.True, "Avatar stays visible when pose is lost");

                // Camera-motion fallback (no pose model): still no camera picture in play, avatar still shown.
                star.Sensor.UseModel(null);
                for (float t = 0; t < .7f; t += Time.unscaledDeltaTime) yield return null;
                Assert.That(star.CameraAlpha, Is.LessThan(.05f), "Camera hidden in play without a pose model");
                Assert.That(star.Avatar.gameObject.activeInHierarchy, Is.True, "Avatar shown without a pose model");

                // Result screen: the scene is shown sharp again.
                star.EndNow();
                for (float t = 0; t < 1f; t += Time.unscaledDeltaTime) yield return null;
                Assert.That(star.State, Is.EqualTo(MotionGame.Phase.Done));
                Assert.That(star.BackgroundBlur, Is.LessThan(.05f), "Sharp background on the result screen");
                star.Quit();
                yield return null;
                menu.Close();
                yield return null;
            }
            finally
            {
                MotionSensor.PreferredModel = previousModel;
                if (dummyTex != null) Object.Destroy(dummyTex);
                CharacterSwitcher.Video = wasVideo;
            }
        }

        [UnityTest] public IEnumerator MappingShowsTheWholeCameraPictureUncropped()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null);
            yield return null;
            menu.Play(0);
            var game = menu.Current;
            var tex = new Texture2D(64, 48); // a 4:3 camera
            try
            {
                game.SetPreviewTexture(tex);
                yield return null; yield return null;
                var area = game.CameraArea;
                var screen = ((RectTransform)game.Shape.Root).rect.size;
                // Whole picture, own aspect, centred, touching two opposite screen edges (no crop, no stretch).
                Assert.That(area.width * screen.x / (area.height * screen.y), Is.EqualTo(4f / 3f).Within(.01f));
                Assert.That(Mathf.Max(area.width, area.height), Is.EqualTo(1f).Within(1e-4f));
                Assert.That(area.center.x, Is.EqualTo(.5f).Within(1e-4f)); Assert.That(area.center.y, Is.EqualTo(.5f).Within(1e-4f));
                var preview = game.GetComponentsInChildren<UnityEngine.UI.RawImage>().First(r => r.name == "Camera");
                Assert.That(Mathf.Abs(preview.uvRect.width), Is.EqualTo(1f), "Nothing of the camera picture is cut off");
                // Pose points map onto the shown picture and back.
                var uv = new Vector2(.2f, .7f);
                Assert.That(Vector2.Distance(game.ScreenToCamera(game.CameraToScreen(uv)), uv), Is.LessThan(1e-4f));
                Assert.That(Vector2.Distance(game.CameraToScreen(Vector2.zero), area.min), Is.LessThan(1e-4f));
                // The silhouette stays inside the picture, so every part can be reached.
                var feet = game.Shape.TemplateToScreen01(new Vector2(720, 30)); var head = game.Shape.TemplateToScreen01(new Vector2(720, 830));
                var hand = game.Shape.TemplateToScreen01(new Vector2(300, 610));
                Assert.That(feet.y, Is.GreaterThanOrEqualTo(area.yMin)); Assert.That(head.y, Is.LessThanOrEqualTo(area.yMax));
                Assert.That(hand.x, Is.GreaterThanOrEqualTo(area.xMin));
            }
            finally { Object.Destroy(tex); }
            game.Quit(); yield return null;
        }

        [UnityTearDown] public IEnumerator Clean() { MotionSensor.AllowCamera = true; if (menu != null) Object.Destroy(menu.gameObject); Object.Destroy(events); yield return null; }
    }
}

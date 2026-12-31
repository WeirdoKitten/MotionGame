using System.Collections;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
namespace FamilyAdventure.PlayTests
{
    public sealed class ResearchRecorderTests
    {
        GameObject events;
        MotionMissionMenu menu;
        string folder;

        // A standing child in the T-pose, world landmarks in metres (hip-centred, mirrored: the child's left is -x).
        static readonly Vector3[] TPoseWorld =
        {
            new Vector3(0, .55f, -.05f), new Vector3(-.07f, .55f, 0), new Vector3(.07f, .55f, 0),
            new Vector3(-.15f, .38f, 0), new Vector3(.15f, .38f, 0), new Vector3(-.38f, .38f, 0), new Vector3(.38f, .38f, 0),
            new Vector3(-.6f, .38f, 0), new Vector3(.6f, .38f, 0), new Vector3(-.08f, 0, 0), new Vector3(.08f, 0, 0),
            new Vector3(-.09f, -.35f, 0), new Vector3(.09f, -.35f, 0), new Vector3(-.1f, -.7f, 0), new Vector3(.1f, -.7f, 0),
        };

        [UnityTest] public IEnumerator ScriptedSessionWritesLabelledLandmarkCsv()
        {
            var previousModel = MotionSensor.PreferredModel;
            Texture2D dummy = null;
            folder = Path.Combine(Application.temporaryCachePath, "research-test-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
                MotionSensor.PreferredModel = PoseModelKind.BlazePose;
                ResearchMode.FolderOverride = folder; ResearchMode.RecordGames = false; ResearchMode.Participant = 7;
                RecordingSession.Speed = 20f;
                events = new GameObject("Events", typeof(EventSystem));
                menu = MotionMissionMenu.Open(null);
                yield return null;

                // Hidden from children: four taps do nothing, the fifth opens the researcher panel.
                for (int i = 0; i < 4; i++) menu.TitleTapped();
                Assert.That(menu.ResearchPanelOpen, Is.False);
                menu.TitleTapped();
                Assert.That(menu.ResearchPanelOpen, Is.True);
                var start = menu.GetComponentsInChildren<Button>().First(b => b.name == "StartRecording");
                start.onClick.Invoke();
                yield return null;
                var game = menu.Current as RecordingSession;
                Assert.That(game, Is.Not.Null);
                Assert.That(game.Recording, Is.Not.Null, "The scripted session always records");
                game.Sensor.UsePointer = false;
                game.Sensor.UseModel(PoseModelKind.BlazePose);
                dummy = new Texture2D(4, 4); game.SetPreviewTexture(dummy);

                var random = new System.Random(3);
                float Noise() => (float)(random.NextDouble() - .5) * .006f;
                int frame = 0;
                void Pose(bool found)
                {
                    var p = game.Sensor.Pose;
                    p.Clear();
                    if (found)
                    {
                        p.found = true; p.hasWorld = true;
                        for (int k = 0; k < PoseResult.JointCount; k++)
                        {
                            var uv = game.ScreenToCamera(game.Shape.TemplateToScreen01(CalibrationGuide.TemplateJoint((PoseJoint)k)));
                            p.joints[k] = uv; p.jointSeen[k] = true; p.visibility[k] = 6f; p.presence[k] = 7f;
                            p.world[k] = TPoseWorld[k] + new Vector3(Noise(), Noise(), Noise() * 3);
                        }
                        p.hips = (p.joints[(int)PoseJoint.LeftHip] + p.joints[(int)PoseJoint.RightHip]) * .5f;
                        p.milliseconds = 18f;
                    }
                    game.Sensor.MarkPoseRun();
                }
                for (float t = 0; t < 40f && game.State != MotionGame.Phase.Done; t += Time.unscaledDeltaTime)
                {
                    // Pose found on most runs; now and then the model loses the child during play (rows with found = 0).
                    frame++;
                    Pose(!(game.State == MotionGame.Phase.Play && frame % 11 == 0));
                    yield return null;
                }
                Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Done));
                Assert.That(game.Score, Is.EqualTo(RecordingSession.Script.Length));
                string path = game.Recording.FilePath;
                Assert.That(Path.GetFileName(path), Does.StartWith("P07_rekaman-berskrip_"));
                game.Quit();
                yield return null;

                var lines = File.ReadAllLines(path);
                var meta = lines.Where(l => l.StartsWith("#")).ToArray();
                var table = lines.Where(l => !l.StartsWith("#")).ToArray();
                Assert.That(meta[0], Is.EqualTo("# " + LandmarkRecorder.Format));
                Assert.That(meta, Has.Some.EqualTo("# participant=P07"));
                Assert.That(meta, Has.Some.Contains("model=BlazePose Lite"));
                var header = table[0].Split(',');
                Assert.That(header.Length, Is.EqualTo(7 + 15 * 9 + 8 * 8 + 12 * 5));
                Assert.That(header.Distinct().Count(), Is.EqualTo(header.Length), "Column names are unique");
                var rows = table.Skip(1).Select(l => l.Split(',')).ToArray();
                Assert.That(rows.Length, Is.GreaterThan(50));
                Assert.That(rows.All(r => r.Length == header.Length), "Every row has every column, found or not");
                int Col(string name) => System.Array.IndexOf(header, name);
                // Frames count up and time never goes back.
                for (int i = 1; i < rows.Length; i++)
                {
                    Assert.That(int.Parse(rows[i][0]), Is.EqualTo(int.Parse(rows[i - 1][0]) + 1));
                    Assert.That(float.Parse(rows[i][1], System.Globalization.CultureInfo.InvariantCulture),
                        Is.GreaterThanOrEqualTo(float.Parse(rows[i - 1][1], System.Globalization.CultureInfo.InvariantCulture)));
                }
                var segments = rows.Select(r => r[Col("segment")]).Distinct().ToArray();
                Assert.That(segments, Does.Contain("mapping_diam"), "Still part of the mapping (K1 calibration, E1 data) is labelled");
                Assert.That(segments, Does.Contain("transisi"));
                foreach (var step in RecordingSession.Script) Assert.That(segments, Does.Contain(step.Id));
                // Lost poses are kept as empty rows, so gaps stay visible in the data.
                var lost = rows.Where(r => r[Col("found")] == "0").ToArray();
                Assert.That(lost, Is.Not.Empty);
                Assert.That(lost.All(r => r[Col("l_wrist_wx")] == "" && r[Col("b_l_forearm_dx")] == ""));
                // Found poses carry world landmarks, raw scores, filter time and the live bone filter output.
                var found = rows.Where(r => r[Col("found")] == "1" && r[Col("segment")] == "diam_pesawat").ToArray();
                Assert.That(found, Is.Not.Empty);
                var row = found.Last();
                float F(string name) => float.Parse(row[Col(name)], System.Globalization.CultureInfo.InvariantCulture);
                Assert.That(F("l_wrist_wx"), Is.EqualTo(-.6f).Within(.01f));
                Assert.That(F("l_wrist_vis"), Is.EqualTo(6f).Within(1e-3f));
                Assert.That(row[Col("l_wrist_seen")], Is.EqualTo("1"));
                Assert.That(F("infer_ms"), Is.EqualTo(18f).Within(.01f));
                Assert.That(F("filter_ms"), Is.GreaterThanOrEqualTo(0f));
                Assert.That(row[Col("b_l_forearm_live")], Is.EqualTo("1"));
                // Left forearm points to the child's left (-x) in the T-pose.
                Assert.That(F("b_l_forearm_dx"), Is.LessThan(-.95f));
                // Events: calibration result, every step, and three clap stimuli.
                Assert.That(meta, Has.Some.Contains("still_calibration_done"));
                Assert.That(meta, Has.Some.Contains("play_start"));
                foreach (var step in RecordingSession.Script) Assert.That(meta, Has.Some.Contains("step_start " + step.Id));
                Assert.That(meta.Count(m => m.Contains(" stimulus ")), Is.EqualTo(3));
                Assert.That(meta.Last(), Does.Contain("end rows=" + rows.Length));

                menu.Close();
                yield return null;
            }
            finally
            {
                MotionSensor.PreferredModel = previousModel;
                RecordingSession.Speed = 1f; ResearchMode.FolderOverride = null; ResearchMode.RecordGames = false;
                if (dummy != null) Object.Destroy(dummy);
            }
        }

        [UnityTest] public IEnumerator NormalGamesRecordOnlyWhenSwitchedOn()
        {
            folder = Path.Combine(Application.temporaryCachePath, "research-test-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
                ResearchMode.FolderOverride = folder;
                events = new GameObject("Events", typeof(EventSystem));
                menu = MotionMissionMenu.Open(null);
                yield return null;
                ResearchMode.RecordGames = false;
                menu.Play(0); yield return null;
                Assert.That(menu.Current.Recording, Is.Null, "A child's play is not recorded unless the researcher switches it on");
                menu.Current.Quit(); yield return null;
                ResearchMode.RecordGames = true;
                menu.Play(0); yield return null;
                Assert.That(menu.Current.Recording, Is.Not.Null);
                Assert.That(Path.GetFileName(menu.Current.Recording.FilePath), Does.Contain("catch-the-star"));
                menu.Current.Quit(); yield return null;
                Assert.That(ResearchMode.FileCount(), Is.EqualTo(1));
                menu.Close(); yield return null;
            }
            finally { ResearchMode.FolderOverride = null; ResearchMode.RecordGames = false; }
        }

        [UnityTest] public IEnumerator MenuCardsSettingsAndHoldToClose()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            bool closed = false;
            menu = MotionMissionMenu.Open(() => closed = true);
            yield return null;
            var buttons = menu.GetComponentsInChildren<Button>();
            // While in development the model and filter settings stay on the menu; the character style button is hidden.
            Assert.That(buttons.Any(b => b.name == "Model") && buttons.Any(b => b.name == "FilterMode"), Is.True);
            Assert.That(buttons.Any(b => b.name == "AvatarMode"), Is.False);
            // Card pictures sit in a rounded mask under the card's leaves and flowers.
            foreach (var frame in menu.GetComponentsInChildren<Mask>())
                Assert.That(frame.transform.GetSiblingIndex(), Is.EqualTo(0), "Picture drawn under the ornaments");
            var titles = menu.GetComponentsInChildren<Text>().Where(t => t.name == "Title").Select(t => t.text).ToArray();
            Assert.That(titles, Is.EqualTo(MotionMissionMenu.Doors), "the first page shows the three doors");
            // Card pictures keep their proportions: the shown part of the texture has the box's aspect.
            foreach (var fill in menu.GetComponentsInChildren<AspectFill>())
            {
                var image = fill.GetComponent<RawImage>(); var size = ((RectTransform)fill.transform).rect.size;
                float shown = image.texture.width * image.uvRect.width / (image.texture.height * image.uvRect.height);
                Assert.That(shown, Is.EqualTo(size.x / size.y).Within(.02f), fill.name + " is not stretched");
            }
            // Research settings are on the hidden panel.
            for (int i = 0; i < 5; i++) menu.TitleTapped();
            buttons = menu.GetComponentsInChildren<Button>();
            Assert.That(buttons.Any(b => b.name == "Model"), Is.True);
            var filter = menu.GetComponentsInChildren<Button>().First(b => b.name == "FilterMode" && b.transform.IsChildOf(menu.transform.Find("Mission menu/Research panel")));
            var before = PoseAvatar3D.Filter;
            var seen = new System.Collections.Generic.HashSet<BoneFilterMode>();
            for (int i = 0; i < 6; i++) { filter.onClick.Invoke(); seen.Add(PoseAvatar3D.Filter); }
            Assert.That(seen, Is.EquivalentTo(new[] { BoneFilterMode.KalmanS2, BoneFilterMode.AvgBoundary, BoneFilterMode.OneEuro,
                BoneFilterMode.DirectionalOneEuro, BoneFilterMode.UniformOneEuro, BoneFilterMode.Raw }), "Six filter choices");
            Assert.That(PoseAvatar3D.Filter, Is.EqualTo(before));
            // The superscript two is drawn larger with rich text, not as a plain "2".
            PoseAvatar3D.Filter = BoneFilterMode.KalmanS2; yield return null;
            var label = filter.GetComponentInChildren<Text>(); MotionMissionMenu.ShowFilter(label, BoneFilterMode.KalmanS2);
            Assert.That(label.supportRichText, Is.True);
            Assert.That(label.text, Does.Contain("\u00b2</size>"));
            PoseAvatar3D.Filter = before;
            // A quick tap on the close button does not close; holding it for a second does.
            var hold = menu.GetComponentInChildren<HoldButton>();
            hold.Hold(true); yield return null; yield return null; hold.Hold(false);
            for (float t = 0; t < .3f; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(closed, Is.False);
            hold.Hold(true);
            for (float t = 0; t < 1.5f && !closed; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(closed, Is.True);
            menu = null;
        }

        [UnityTearDown] public IEnumerator Clean()
        {
            MotionSensor.AllowCamera = true;
            if (menu != null) Object.Destroy(menu.gameObject);
            Object.Destroy(events);
            yield return null;
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}

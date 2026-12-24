using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Motion missions opened from the egg house on the main menu: Catch the Star, Follow the Line, Avoid the
    // Rock and Jump & Duck. Specs: docs/motion. All use MotionSensor (pose model, or camera frame differencing
    // as the fallback); positions are normalized screen coordinates (u right, v up). No failure states:
    // misses only get a light cue.
    public sealed class MotionMissionMenu : MonoBehaviour
    {
        public static readonly string[] Titles = { "Catch the Star", "Follow the Line", "Avoid the Rock", "Jump & Duck", KreasiStudio.Title, LevelStudio.Title };
        // Senam Kreasi and Petualangan Gerak have no art of their own yet and borrow the star and jump backgrounds.
        static readonly string[] Backgrounds = { "bg-star", "bg-line", "bg-rock", "bg-jump", "bg-star", LevelStudio.Background };
        public const int Kreasi = 4, Levels = 5;
        Action closed;
        RectTransform root;
        public MotionGame Current { get; private set; }
        // The Senam Kreasi screens (list of senam and the editor) while they are open.
        public KreasiStudio Studio { get; private set; }
        // The level map and editor while they are open.
        public LevelStudio Adventure { get; private set; }
        public static MotionMissionMenu Open(Action onClosed)
        {
            var menu = new GameObject("Motion missions").AddComponent<MotionMissionMenu>(); menu.closed = onClosed; menu.Build(); return menu;
        }
        void Build()
        {
            root = MotionUi.Canvas(transform, "Mission menu", 40);
            var dim = UiKit.Panel("Dim", root, new Color(.05f, .12f, .08f, .45f)); UiKit.Anchor(dim, 0, 0, 1, 1);
            var title = UiKit.Banner(root, "Misi Gerak", 46); UiKit.Anchor((RectTransform)title.transform.parent, .33f, .79f, .67f, .93f);
            // All cards in one row between the margins.
            float gap = .02f, width = (.92f - gap * (Titles.Length - 1)) / Titles.Length;
            for (int i = 0; i < Titles.Length; i++)
            {
                int index = i;
                float x0 = .04f + i * (width + gap);
                var card = UiKit.Panel("Mission " + (i + 1), root, UiKit.Paper); UiKit.Anchor(card, x0, .2f, x0 + width, .74f);
                var button = card.gameObject.AddComponent<Button>(); button.targetGraphic = card.GetComponent<Image>();
                button.onClick.AddListener(() => Play(index));
                var picture = MotionUi.Picture(card, "Picture", Backgrounds[i]); UiKit.Anchor(picture.rectTransform, 0, .3f, 1, 1, 10);
                picture.preserveAspect = false; picture.raycastTarget = false;
                if (i == Kreasi)
                {
                    // A dancing figure on the borrowed background.
                    var figure = KreasiFigure.Create(picture.rectTransform, "Figure", Color.white, .16f); UiKit.Anchor(figure.rectTransform, .1f, .08f, .9f, .92f);
                    var pose = KreasiMoves.Find("angkat-dua").Icon; figure.SetPose(pose.pose, pose.active);
                }
                var plate = UiKit.Rect("Title plate", card);
                if (i < 3) UiKit.Skinned(plate.gameObject, i == 0 ? UiKit.Skin.Gold : i == 1 ? UiKit.Skin.Leaf : UiKit.Skin.Wood);
                else UiKit.Skinned(plate.gameObject, UiKit.Skin.Soft).color = i == 3 ? new Color(.32f, .4f, .78f) : i == Kreasi ? new Color(.78f, .38f, .62f) : new Color(.25f, .6f, .55f); // moonlit trail; senam pink; adventure teal
                UiKit.Anchor(plate, .06f, .05f, .94f, .26f);
                var number = UiKit.Label(plate, Titles[i], 30, Color.white); UiKit.Anchor(number.rectTransform, 0, 0, 1, 1, 6);
                number.alignment = TextAnchor.MiddleCenter; number.font = UiKit.Bold;
                number.resizeTextForBestFit = true; number.resizeTextMinSize = 16; number.resizeTextMaxSize = 30;
                var o = number.gameObject.AddComponent<Outline>(); o.effectColor = new Color(.25f, .14f, .05f, .85f); o.effectDistance = new Vector2(2, -2);
                var badge = UiKit.Disc("Number", card); badge.anchorMin = badge.anchorMax = new Vector2(.12f, .9f); badge.sizeDelta = new Vector2(64, 64);
                var n = UiKit.Label(badge, (i + 1).ToString(), 34, Color.white); UiKit.Anchor(n.rectTransform, 0, 0, 1, 1); n.alignment = TextAnchor.MiddleCenter; n.font = UiKit.Bold;
            }
            MotionUi.Close(root, Close);
            var model = UiKit.Button(root, ModelName(MotionSensor.PreferredModel), () => { }, false, 60, "hand"); model.name = "Model";
            UiKit.Anchor((RectTransform)model.transform, .35f, .05f, .65f, .14f);
            var label = model.GetComponentInChildren<Text>();
            model.onClick.AddListener(() =>
            {
                // BlazePose -> MoveNet -> camera motion only -> BlazePose (for comparing).
                MotionSensor.PreferredModel = MotionSensor.PreferredModel == PoseModelKind.BlazePose ? PoseModelKind.MoveNet
                    : MotionSensor.PreferredModel == PoseModelKind.MoveNet ? (PoseModelKind?)null : PoseModelKind.BlazePose;
                label.text = ModelName(MotionSensor.PreferredModel);
            });
        }
        public static string ModelName(PoseModelKind? kind) => kind.HasValue ? "Deteksi: " + kind.Value : "Deteksi: Gerak kamera";
        public void Play(int index)
        {
            root.gameObject.SetActive(false);
            if (index == Kreasi)
            {
                Studio = KreasiStudio.Open(transform, () => { Studio = null; root.gameObject.SetActive(true); });
                return;
            }
            if (index == Levels)
            {
                Adventure = LevelStudio.Open(transform, () => { Adventure = null; root.gameObject.SetActive(true); });
                return;
            }
            var host = new GameObject(Titles[index]);
            host.transform.SetParent(transform, false);
            Current = index switch
            {
                0 => host.AddComponent<StarCatchGame>(),
                1 => host.AddComponent<FollowLineGame>(),
                2 => host.AddComponent<AvoidRockGame>(),
                _ => host.AddComponent<JumpDuckGame>(),
            };
            Current.Begin(Backgrounds[index], Titles[index], () => { Current = null; root.gameObject.SetActive(true); });
        }
        public void Close() { closed?.Invoke(); Destroy(gameObject); }
    }

    static class MotionUi
    {
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        public static Sprite Sprite(string name)
        {
            if (sprites.TryGetValue(name, out var sprite) && sprite != null) return sprite;
            var texture = Resources.Load<Texture2D>("Motion/" + name);
            if (texture == null) return null;
            sprite = UnityEngine.Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100);
            sprites[name] = sprite; return sprite;
        }
        public static RectTransform Canvas(Transform parent, string name, int order)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1440, 900); scaler.matchWidthOrHeight = .5f;
            return (RectTransform)go.transform;
        }
        public static Image Picture(Transform parent, string name, string sprite)
        {
            var r = UiKit.Rect(name, parent); var image = r.gameObject.AddComponent<Image>(); image.sprite = Sprite(sprite); image.preserveAspect = true; image.raycastTarget = false; return image;
        }
        public static Button Close(RectTransform parent, Action action)
        {
            var r = UiKit.Disc("Close", parent); r.anchorMin = r.anchorMax = new Vector2(.955f, .925f); r.sizeDelta = new Vector2(78, 78);
            var b = r.gameObject.AddComponent<Button>(); b.onClick.AddListener(() => action());
            var g = UiKit.Rect("Icon", r); UiKit.Anchor(g, 0, 0, 1, 1, 12); var icon = g.gameObject.AddComponent<IntroIcon>(); icon.symbol = "close"; icon.color = Color.white; icon.raycastTarget = false;
            return b;
        }
    }

    // Shared frame: background, mirrored camera preview, countdown, timer, star count and results.
    public abstract class MotionGame : MonoBehaviour
    {
        public const float PlayTime = 60, CameraOpacity = .55f, CalibrationTime = 5, StillLimit = 6;
        // Where the child stands (normalized): body and head inside this box; arms reach out, feet below it.
        public static readonly Rect BodyZone = new Rect(.41f, .28f, .18f, .62f);
        // Games that count only hands and feet ignore motion in the body zone.
        protected virtual bool HandsAndFeetOnly => true;
        public float Calibration { get; private set; }
        // The game never starts on an empty view: the child must first be seen moving inside the guide.
        public bool Present { get; private set; }
        public const float PresenceMotion = 4;
        RectTransform guide; Image guideFill;
        public MotionSensor Sensor { get; private set; }
        public int Score { get; protected set; }
        public enum Phase { Calibrate, Ready, Play, Done }
        public Phase State { get; private set; }
        protected RectTransform area;
        // Where games and their mechanics put stars, rocks and pads.
        internal RectTransform Area => area;
        internal void AddPoint() => Score++;
        Image background;
        // A level changes the picture behind the camera with each block.
        internal void SetBackground(string sprite) { if (background != null) background.sprite = MotionUi.Sprite(sprite); }
        // Once, when the result screen opens.
        protected virtual void Finished() { }
        // A game that shows its own end screen (the recorder) gets no star result box.
        protected virtual bool OwnResult => false;
        // The stars on the hands and feet found by the pose model (the recorder shows its own markers).
        protected virtual bool ShowLimbs => true;
        internal RectTransform Root => root;
        RectTransform root, doneBox;
        Text countdown, scoreText, cue;
        Image timerFill;
        RawImage preview;
        Text modelText;
        readonly Image[] limbMarks = new Image[4];
        float clock, cueTime;
        Action finished;
        protected abstract string Instruction { get; }
        // Length of one round in seconds (Senam Kreasi lasts as long as its senam).
        protected virtual float RoundTime => PlayTime;
        // The round clock after one frame. It runs down; Senam Kreasi follows its senam, which can wait for the child.
        protected virtual float ClockAfter(float clock, float dt) => clock - dt;
        public void Begin(string background, string title, Action onFinished)
        {
            finished = onFinished;
            Sensor = gameObject.AddComponent<MotionSensor>();
            root = MotionUi.Canvas(transform, title, 45);
            var back = MotionUi.Picture(root, "Background", background); back.preserveAspect = false; back.raycastTarget = true; UiKit.Anchor(back.rectTransform, 0, 0, 1, 1);
            this.background = back;
            // Full-screen mirrored camera picture, see-through over the background, so the child sees their
            // hand exactly where the stars and lines are (the motion grid covers the same full screen).
            preview = UiKit.Rect("Camera", root).gameObject.AddComponent<RawImage>(); UiKit.Anchor(preview.rectTransform, 0, 0, 1, 1);
            preview.uvRect = new Rect(1, 0, -1, 1); preview.raycastTarget = false; preview.color = Color.clear;
            area = UiKit.Rect("Play area", root); UiKit.Anchor(area, 0, 0, 1, 1);
            var bar = UiKit.Rect("Timer", root); UiKit.Skinned(bar.gameObject, UiKit.Skin.Wood); UiKit.Anchor(bar, .3f, .925f, .7f, .975f);
            timerFill = UiKit.Panel("Fill", bar, UiKit.Gold).GetComponent<Image>(); UiKit.Anchor(timerFill.rectTransform, 0, 0, 1, 1, 7);
            var scorePlate = UiKit.Rect("Score plate", root); UiKit.Skinned(scorePlate.gameObject, UiKit.Skin.Wood); UiKit.Anchor(scorePlate, .012f, .885f, .17f, .975f);
            var star = MotionUi.Picture(root, "Score star", "star"); UiKit.Anchor(star.rectTransform, .02f, .885f, .08f, .975f);
            scoreText = Text(root, "0", 46, .085f, .885f, .165f, .975f); scoreText.alignment = TextAnchor.MiddleLeft;
            cue = Text(root, Instruction, 34, .15f, .8f, .85f, .9f);
            countdown = Text(root, "3", 150, .3f, .3f, .7f, .7f);
            MotionUi.Close(root, Quit);
            modelText = Text(root, "", 20, .7f, .01f, .99f, .05f); modelText.alignment = TextAnchor.MiddleRight;
            for (int i = 0; i < 4; i++)
            {
                limbMarks[i] = MotionUi.Picture(root, "Limb " + i, "star"); limbMarks[i].rectTransform.sizeDelta = new Vector2(46, 46);
                limbMarks[i].color = i < 2 ? new Color(1, .95f, .5f, .9f) : new Color(.5f, .85f, 1, .9f); limbMarks[i].gameObject.SetActive(false);
            }
            BuildGuide();
            StartCalibration();
            Setup();
        }
        protected internal Text Text(Transform parent, string value, int size, float x0, float y0, float x1, float y1)
        {
            var t = UiKit.Label(parent, value, size, Color.white); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            t.alignment = TextAnchor.MiddleCenter; t.font = UiKit.Bold; t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = t.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(.1f, .2f, .15f, .9f); outline.effectDistance = new Vector2(3, -3);
            return t;
        }
        protected internal void Cue(string text, float seconds = 1.2f) { cue.text = text; cueTime = seconds; }
        // Places a sprite image centred on a normalized point, sized as a fraction of screen height.
        protected internal Image Sprite(string name, string sprite, Vector2 uv, float size)
        {
            var image = MotionUi.Picture(area, name, sprite); Place(image.rectTransform, uv, size); return image;
        }
        protected internal static void Place(RectTransform r, Vector2 uv, float size)
        {
            r.anchorMin = r.anchorMax = uv; r.sizeDelta = new Vector2(size * 900, size * 900); r.anchoredPosition = Vector2.zero;
        }
        protected internal void Burst(Vector2 uv, Color color)
        {
            for (int i = 0; i < 8; i++)
            {
                var bit = Sprite("Sparkle", "star", uv, .04f); bit.color = color;
                bit.gameObject.AddComponent<MotionSpark>().velocity = new Vector2(Mathf.Cos(i * Mathf.PI / 4), Mathf.Sin(i * Mathf.PI / 4)) * 260;
            }
        }
        // Standing guide: a body outline to stand in, with a bar that fills while the child keeps still.
        void BuildGuide()
        {
            guide = UiKit.Rect("Calibration", root); UiKit.Anchor(guide, 0, 0, 1, 1);
            var z = BodyZone; var line = new Color(1, 1, 1, .45f);
            void Part(string name, float x0, float y0, float x1, float y1)
            {
                var r = UiKit.Panel(name, guide, new Color(.6f, 1, .7f, .07f)); r.anchorMin = new Vector2(x0, y0); r.anchorMax = new Vector2(x1, y1); r.offsetMin = r.offsetMax = Vector2.zero;
                r.GetComponent<Image>().raycastTarget = false; var o = r.gameObject.AddComponent<Outline>(); o.effectColor = line; o.effectDistance = new Vector2(2, 2);
            }
            float cx = z.center.x;
            Part("Head", cx - .035f, z.yMax - .15f, cx + .035f, z.yMax);
            Part("Body", z.xMin + .03f, z.yMin + .12f, z.xMax - .03f, z.yMax - .16f);
            Part("Left arm", z.xMin - .12f, z.yMax - .26f, z.xMin + .03f, z.yMax - .21f);
            Part("Right arm", z.xMax - .03f, z.yMax - .26f, z.xMax + .12f, z.yMax - .21f);
            Part("Left leg", cx - .06f, .08f, cx - .02f, z.yMin + .12f);
            Part("Right leg", cx + .02f, .08f, cx + .06f, z.yMin + .12f);
            var bar = UiKit.Panel("Still bar", guide, new Color(1, 1, 1, .6f)); UiKit.Anchor(bar, .3f, .015f, .7f, .05f);
            guideFill = UiKit.Panel("Fill", bar, new Color(.4f, .9f, .5f)).GetComponent<Image>(); UiKit.Anchor(guideFill.rectTransform, 0, 0, 0, 1, 3);
        }
        // Calibration problems shorter than this (the pose model missing a joint for a moment, a hand that
        // trembles) pause the still bar; longer ones start it again.
        public const float CalibrationGrace = .6f;
        // With a pose, standing still means every body point stays within this many torso lengths of its own
        // recent average (the pose shakes by much less; lowering an arm or stepping is much more).
        public const float StillReach = .3f;
        float trouble, restPose = -1; bool restPrimed, restStill;
        readonly Vector2[] rest = new Vector2[PoseResult.Joints];
        readonly Vector2[] limbAt = new Vector2[4]; readonly float[] limbLost = new float[4];
        static readonly BodyJoint[] StillJoints = { BodyJoint.Nose, BodyJoint.LeftWrist, BodyJoint.RightWrist, BodyJoint.LeftHip, BodyJoint.RightHip, BodyJoint.LeftAnkle, BodyJoint.RightAnkle };
        bool PoseStill()
        {
            var p = Sensor.Pose;
            if (Sensor.PoseSeenAt == restPose) return restStill;
            restPose = Sensor.PoseSeenAt;
            float aspect = Sensor.Aspect;
            var shoulders = (p.joints[(int)BodyJoint.LeftShoulder] + p.joints[(int)BodyJoint.RightShoulder]) * .5f;
            var hips = (p.joints[(int)BodyJoint.LeftHip] + p.joints[(int)BodyJoint.RightHip]) * .5f;
            float torso = Mathf.Max(.05f, new Vector2((shoulders.x - hips.x) * aspect, shoulders.y - hips.y).magnitude);
            bool still = true;
            foreach (var joint in StillJoints)
            {
                int j = (int)joint; if (!p.jointSeen[j]) continue;
                if (!restPrimed) rest[j] = p.joints[j];
                var d = p.joints[j] - rest[j]; d.x *= aspect;
                if (d.magnitude > StillReach * torso) still = false;
                rest[j] = Vector2.Lerp(rest[j], p.joints[j], .25f);
            }
            restPrimed = true; restStill = still;
            return still;
        }
        void StartCalibration()
        {
            State = Phase.Calibrate; Calibration = 0; Present = false; guide.gameObject.SetActive(true); countdown.gameObject.SetActive(false);
            trouble = 0; restPrimed = false; restPose = -1;
            cue.text = "Masuk ke dalam garis dan lambaikan tangan!";
            Sensor.Ignore = default;
        }
        protected abstract void Setup();
        protected abstract void Tick(float dt);
        // Every frame while the child stands in the guide (Calibration restarts at 0 when they move), and once
        // when the still time is complete: games that need a standing baseline record it here.
        protected virtual void Calibrating() { }
        // Games that judge the legs need the feet in view while calibrating too.
        protected virtual bool WholeBody => false;
        const string Still = "Rentangkan tangan seperti garis, lalu diam 5 detik!";
        static readonly BodyJoint[] Upper = { BodyJoint.Nose, BodyJoint.LeftShoulder, BodyJoint.RightShoulder, BodyJoint.LeftHip, BodyJoint.RightHip, BodyJoint.LeftWrist, BodyJoint.RightWrist };
        // With a pose model the child must really stand in the guide, like its drawing: head over the guide's
        // head, hips in its body, both inside it from side to side (a little room for children of any size),
        // and the arms spread out to the sides. Camera motion alone cannot tell where the body is, so without a
        // pose any place counts (as before).
        public bool InPlace()
        {
            if (!Sensor.PoseActive) return true;
            var p = Sensor.Pose; if (!p.found) return false;
            foreach (var j in Upper) if (!p.jointSeen[(int)j]) return false;
            if (WholeBody && (!p.jointSeen[(int)BodyJoint.LeftAnkle] || !p.jointSeen[(int)BodyJoint.RightAnkle])) return false;
            var nose = p.joints[(int)BodyJoint.Nose];
            var hips = (p.joints[(int)BodyJoint.LeftHip] + p.joints[(int)BodyJoint.RightHip]) * .5f;
            float left = BodyZone.xMin - .06f, right = BodyZone.xMax + .06f;
            if (!(nose.x > left && nose.x < right && hips.x > left && hips.x < right
                && nose.y > BodyZone.yMax - .3f && hips.y > BodyZone.yMin - .1f && hips.y < BodyZone.yMin + .3f)) return false;
            return ArmsOut(p, hips);
        }
        // Both wrists well out to the sides at about shoulder height, measured in torso lengths (hips to
        // shoulders) so any child size counts. Which wrist is which does not matter.
        bool ArmsOut(PoseResult p, Vector2 hips)
        {
            float aspect = Sensor.Preview != null ? (float)Sensor.Preview.width / Sensor.Preview.height : 4f / 3;
            var shoulders = (p.joints[(int)BodyJoint.LeftShoulder] + p.joints[(int)BodyJoint.RightShoulder]) * .5f;
            float torso = new Vector2((shoulders.x - hips.x) * aspect, shoulders.y - hips.y).magnitude;
            if (torso < .02f) return false;
            var a = p.joints[(int)BodyJoint.LeftWrist]; var b = p.joints[(int)BodyJoint.RightWrist];
            float outA = (a.x - hips.x) * aspect / torso, outB = (b.x - hips.x) * aspect / torso;
            float upA = (a.y - hips.y) / torso, upB = (b.y - hips.y) / torso;
            return Mathf.Min(outA, outB) < -.8f && Mathf.Max(outA, outB) > .8f && upA > .5f && upA < 1.6f && upB > .5f && upB < 1.6f;
        }
        protected virtual void Calibrated() { }
        void Update()
        {
            if (preview != null && Sensor.Preview != null && preview.texture == null) { preview.texture = Sensor.Preview; preview.color = new Color(1, 1, 1, CameraOpacity); }
            float dt = Time.unscaledDeltaTime;
            bool pose = Sensor.PoseActive;
            modelText.text = Sensor.Model.HasValue ? Sensor.Model.Value + (pose ? $"  {Sensor.Pose.milliseconds:0} ms" : "  mencari...") : (Sensor.HasCamera ? "Gerak kamera" : "Tanpa kamera");
            // The hand and foot marks glide after the pose (it shakes a little from frame to frame) and stay a
            // moment when a hand or foot is missed once.
            for (int i = 0; i < 4; i++)
            {
                bool seen = pose && Sensor.Pose.seen[i];
                limbLost[i] = seen ? 0 : limbLost[i] + dt;
                bool show = ShowLimbs && pose && limbLost[i] < .3f;
                if (seen) limbAt[i] = limbMarks[i].gameObject.activeSelf ? Vector2.Lerp(limbAt[i], Sensor.Pose.limbs[i], 1 - Mathf.Exp(-dt * 12)) : Sensor.Pose.limbs[i];
                limbMarks[i].gameObject.SetActive(show);
                if (show) { var r = limbMarks[i].rectTransform; r.anchorMin = r.anchorMax = limbAt[i]; r.anchoredPosition = Vector2.zero; }
            }
            if (cueTime > 0 && (cueTime -= dt) <= 0) cue.text = State == Phase.Play ? Instruction : cue.text;
            if (State == Phase.Calibrate)
            {
                // First the child steps into the guide (motion there); then any movement resets the timer and
                // five still seconds start the game. Until both happen the game does not start.
                if (!Present)
                {
                    var inside = new Rect(BodyZone.xMin - .12f, 0, BodyZone.width + .24f, 1);
                    if (Sensor.Total(inside) > PresenceMotion || Sensor.PoseActive) { Present = true; cue.text = Still; }
                    Calibration = 0;
                }
                else
                {
                    // With a pose the stillness is judged on the body itself (each point near where it has been);
                    // camera motion alone also counts trembling, light changes and the room.
                    bool placed = InPlace(), still = Sensor.PoseActive ? PoseStill() : Sensor.Total() <= StillLimit;
                    if (placed && still) { trouble = 0; Calibration += dt; cue.text = Still; }
                    else
                    {
                        // A short problem (a joint missed for a moment, a small wobble) only pauses the bar.
                        trouble += dt;
                        if (trouble > CalibrationGrace)
                        {
                            Calibration = 0;
                            cue.text = !placed ? (WholeBody ? "Berdiri di dalam garis, rentangkan tangan, kepala sampai kaki terlihat!" : "Berdiri di dalam garis dan rentangkan tangan!") : "Tahan, jangan bergerak dulu!";
                        }
                    }
                }
                guideFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(Calibration / CalibrationTime), 1);
                if (Present) Calibrating();
                if (Calibration >= CalibrationTime)
                {
                    Calibrated();
                    guide.gameObject.SetActive(false); countdown.gameObject.SetActive(true); cue.text = Instruction;
                    Sensor.Ignore = HandsAndFeetOnly ? BodyZone : default;
                    State = Phase.Ready; clock = 3.5f;
                }
                return;
            }
            if (State == Phase.Ready)
            {
                clock -= dt; countdown.text = clock > 1 ? ((int)clock).ToString() : "Mulai!";
                if (clock <= 0) { countdown.gameObject.SetActive(false); State = Phase.Play; clock = RoundTime; Sensor.Clear(); }
                return;
            }
            if (State != Phase.Play) return;
            clock = ClockAfter(clock, dt); timerFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(clock / RoundTime), 1);
            Tick(dt);
            scoreText.text = Score.ToString();
            if (clock <= 0) Finish();
        }
        // Tests can shorten a round.
        public void EndNow() { if (State == Phase.Play) clock = 0; }
        void Finish()
        {
            State = Phase.Done; cue.text = "";
            foreach (Transform child in area) child.gameObject.SetActive(false);
            if (OwnResult) { Finished(); return; }
            doneBox = UiKit.Panel("Result", root, UiKit.Paper); UiKit.Anchor(doneBox, .3f, .22f, .7f, .72f);
            var banner = UiKit.Banner(doneBox, "Hebat!", 52); var plate = (RectTransform)banner.transform.parent;
            plate.anchorMin = new Vector2(.12f, .86f); plate.anchorMax = new Vector2(.88f, 1.12f); plate.offsetMin = plate.offsetMax = Vector2.zero;
            var star = MotionUi.Picture(doneBox, "Result star", "star"); UiKit.Anchor(star.rectTransform, .22f, .36f, .45f, .64f);
            var count = UiKit.Label(doneBox, "x " + Score, 60, UiKit.Ink); UiKit.Anchor(count.rectTransform, .47f, .36f, .85f, .64f); count.alignment = TextAnchor.MiddleLeft;
            var again = UiKit.Button(doneBox, "Main lagi", Restart, true, 72, "retry"); again.name = "Again"; UiKit.Anchor((RectTransform)again.transform, .05f, .07f, .48f, .3f);
            var back = UiKit.Button(doneBox, "Misi lain", Quit, false, 72, "home"); back.name = "Back"; UiKit.Anchor((RectTransform)back.transform, .52f, .07f, .95f, .3f);
            Finished();
        }
        protected internal void Restart()
        {
            if (doneBox != null) Destroy(doneBox.gameObject);
            foreach (Transform child in area) Destroy(child.gameObject);
            Score = 0; StartCalibration();
            Setup();
        }
        public void Quit() { finished?.Invoke(); Destroy(gameObject); }
    }

    sealed class MotionSpark : MonoBehaviour
    {
        public Vector2 velocity; float age;
        void Update()
        {
            age += Time.unscaledDeltaTime; var r = (RectTransform)transform; r.anchoredPosition += velocity * Time.unscaledDeltaTime;
            GetComponent<Image>().color *= new Color(1, 1, 1, Mathf.Clamp01(1 - Time.unscaledDeltaTime * 2));
            if (age > .6f) Destroy(gameObject);
        }
    }

    // 1. Catch the Star: a star appears and grows as it comes close; move a hand onto it to catch it.
    public sealed class StarCatchGame : SingleMechanicGame<StarMechanic>
    {
        public Image Star => Mechanic.Star;
        public Vector2 StarPoint => Mechanic.StarPoint;
    }

    // 2. Follow the Line: a glowing star leads along a dotted line; keep moving your hand on the star to
    // pull it forward. Finishing a line lights it gold and the next shape appears.
    public sealed class FollowLineGame : SingleMechanicGame<LineMechanic>
    {
        public Vector2[] Path => Mechanic.Path;
        public float Progress => Mechanic.Along;
        public int Lines => Mechanic.Lines;
        public Vector2 Leader => Mechanic.Leader;
    }

    // 3. Avoid the Rock: rocks roll toward one or two of three lanes; step your body left or right into a
    // free lane.
    public sealed class AvoidRockGame : SingleMechanicGame<RockMechanic>
    {
        public static float[] Lanes => RockMechanic.Lanes;
        public float Body => Mechanic.Body;
        public int BodyLane => Mechanic.BodyLane;
        public int Hits => Mechanic.Misses;
        public int RockLane => Mechanic.RockLane;
        public float NextArrival => Mechanic.NextArrival;
    }
}

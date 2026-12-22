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
        public static readonly string[] Titles = { "Catch the Star", "Follow the Line", "Avoid the Rock", "Jump & Duck" };
        static readonly string[] Backgrounds = { "bg-star", "bg-line", "bg-rock", "bg-jump" };
        static readonly Color32[] PlateColors = { new Color32(240, 182, 64, 255), new Color32(98, 166, 66, 255), new Color32(204, 140, 76, 255), new Color32(84, 104, 196, 255) };
        Action closed;
        RectTransform root;
        public MotionGame Current { get; private set; }
        public static MotionMissionMenu Open(Action onClosed)
        {
            var menu = new GameObject("Motion missions").AddComponent<MotionMissionMenu>(); menu.closed = onClosed; menu.Build(); return menu;
        }
        void Build()
        {
            root = MotionUi.Canvas(transform, "Mission menu", 40);
            // A blurred, softly darkened game scene behind the cards (filled without stretching). The blur is baked into
            // bg-menu.png (bg-star blurred), so phones do no blur work.
            var back = MotionUi.Fill(root, "Background", "bg-menu"); UiKit.Anchor(back.rectTransform, 0, 0, 1, 1);
            var dim = UiKit.Panel("Dim", root, new Color(.04f, .1f, .07f, .5f)); UiKit.Anchor(dim, 0, 0, 1, 1);
            var title = UiKit.Banner(root, "Misi Gerak", 46); UiKit.Anchor((RectTransform)title.transform.parent, .33f, .79f, .67f, .93f);
            // Five quick taps on the title open the researcher panel.
            var titleButton = title.transform.parent.gameObject.AddComponent<Button>(); titleButton.transition = Selectable.Transition.None;
            titleButton.onClick.AddListener(TitleTapped);
            for (int i = 0; i < Titles.Length; i++)
            {
                int index = i;
                float x0 = .045f + i * .235f;
                var card = UiKit.Panel("Mission " + (i + 1), root, UiKit.Paper); UiKit.Anchor(card, x0, .2f, x0 + .205f, .74f);
                var button = card.gameObject.AddComponent<Button>(); button.targetGraphic = card.GetComponent<Image>();
                button.onClick.AddListener(() => Play(index));
                // Picture with rounded corners, filled without stretching; the card's leaves and flowers stay on top of it.
                var frame = UiKit.Rect("Picture frame", card); UiKit.Anchor(frame, 0, .3f, 1, 1, 12);
                var mask = frame.gameObject.AddComponent<Image>(); mask.sprite = UiKit.Sprite(UiKit.Skin.Soft); mask.type = Image.Type.Sliced;
                mask.pixelsPerUnitMultiplier = 2.2f; mask.raycastTarget = false;
                frame.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                var picture = MotionUi.Fill(frame, "Picture", Backgrounds[i]); UiKit.Anchor(picture.rectTransform, 0, 0, 1, 1);
                frame.SetSiblingIndex(0);
                var plate = UiKit.Rect("Title plate", card);
                // Same plate style on every card, one colour per game (star gold, line green, rock wood, moonlit blue).
                UiKit.Plate(plate.gameObject, PlateColors[i]);
                UiKit.Anchor(plate, .06f, .05f, .94f, .26f);
                var name = UiKit.Label(plate, Titles[i], 30, Color.white); name.name = "Title"; UiKit.Anchor(name.rectTransform, 0, 0, 1, 1, 6);
                name.alignment = TextAnchor.MiddleCenter; name.font = UiKit.Bold;
                name.resizeTextForBestFit = true; name.resizeTextMinSize = 18; name.resizeTextMaxSize = 30;
                var o = name.gameObject.AddComponent<Outline>(); o.effectColor = new Color(.25f, .14f, .05f, .85f); o.effectDistance = new Vector2(2, -2);
                var badge = UiKit.Disc("Number", card); badge.anchorMin = badge.anchorMax = new Vector2(.12f, .9f); badge.sizeDelta = new Vector2(64, 64);
                var n = UiKit.Label(badge, (i + 1).ToString(), 34, Color.white); UiKit.Anchor(n.rectTransform, 0, 0, 1, 1); n.alignment = TextAnchor.MiddleCenter; n.font = UiKit.Bold;
            }
            // Closing the whole app needs a one-second hold, so a child's stray tap does not end it.
            MotionUi.HoldClose(root, Close);
            // Development settings (also on the researcher panel). The 3D character is the default; the skeleton view
            // (MotionGame.UseAvatar3D = false) is kept in code, its button hidden.
            var model = UiKit.Button(root, ModelName(MotionSensor.PreferredModel), () => { }, false, 60); model.name = "Model";
            UiKit.Anchor((RectTransform)model.transform, .05f, .05f, .33f, .14f);
            var modelLabel = model.GetComponentInChildren<Text>();
            model.onClick.AddListener(() => { CycleModel(); modelLabel.text = ModelName(MotionSensor.PreferredModel); });
            var filterBtn = UiKit.Button(root, FilterName(PoseAvatar3D.Filter), () => { }, false, 60); filterBtn.name = "FilterMode";
            UiKit.Anchor((RectTransform)filterBtn.transform, .36f, .05f, .64f, .14f);
            var filterLabel = filterBtn.GetComponentInChildren<Text>();
            ShowFilter(filterLabel, PoseAvatar3D.Filter);
            filterBtn.onClick.AddListener(() => { CycleFilter(); ShowFilter(filterLabel, PoseAvatar3D.Filter); });
            // Character: the original kid or CH_ChibiBoy (CharacterSwitcher, also in every game's HUD).
            var character = CharacterSwitcher.CreateButton(root, 60);
            UiKit.Anchor((RectTransform)character.transform, .67f, .05f, .95f, .14f);
            // Labels follow changes made on the researcher panel.
            labels = new[] { modelLabel, filterLabel };
        }
        Text[] labels;
        void Update() { RefreshLabels(); }
        public void RefreshLabels()
        {
            if (labels == null) return;
            labels[0].text = ModelName(MotionSensor.PreferredModel); ShowFilter(labels[1], PoseAvatar3D.Filter);
        }
        // Research settings, shown on the researcher panel.
        public static void CycleModel()
        {
            // BlazePose Lite -> Full -> Heavy -> MoveNet -> Lite. Camera motion is not a choice: it is the automatic
            // fallback when a pose model cannot load or fails on the device.
            var current = MotionSensor.PreferredModel;
            MotionSensor.PreferredModel = current == PoseModelKind.BlazePose ? PoseModelKind.BlazePoseFull
                : current == PoseModelKind.BlazePoseFull ? PoseModelKind.BlazePoseHeavy
                : current == PoseModelKind.BlazePoseHeavy ? PoseModelKind.MoveNet : PoseModelKind.BlazePose;
        }
        // Kalman S2 -> Avg + Batas -> One Euro -> no filter -> Kalman S2.
        public static void CycleFilter() =>
            PoseAvatar3D.Filter = PoseAvatar3D.Filter == BoneFilterMode.KalmanS2 ? BoneFilterMode.AvgBoundary
                : PoseAvatar3D.Filter == BoneFilterMode.AvgBoundary ? BoneFilterMode.OneEuro
                : PoseAvatar3D.Filter == BoneFilterMode.OneEuro ? BoneFilterMode.Raw : BoneFilterMode.KalmanS2;
        public static string FilterName(BoneFilterMode mode) => mode switch
        {
            BoneFilterMode.KalmanS2 => "Filter: Kalman S\u00b2",
            BoneFilterMode.AvgBoundary => "Filter: Avg + Batas",
            BoneFilterMode.OneEuro => "Filter: One Euro",
            _ => "Filter: Tanpa filter",
        };
        // Shows a filter name on a label. The font's own superscript two is tiny (it read as an apostrophe), so it is
        // drawn 1.3x larger: still raised like a superscript, but readable.
        public static void ShowFilter(Text label, BoneFilterMode mode)
        {
            label.supportRichText = true; label.resizeTextForBestFit = false;
            label.text = FilterName(mode).Replace("\u00b2", "<size=" + Mathf.RoundToInt(label.fontSize * 1.3f) + ">\u00b2</size>");
        }
        public static string AvatarModeName(bool is3D) => is3D ? "Tampilan: Karakter 3D" : "Tampilan: Skeleton";
        public static string ModelName(PoseModelKind? kind) => kind.HasValue ? "Deteksi: " + PoseTracker.Label(kind.Value) : "Deteksi: Gerak kamera";
        int titleTaps; float firstTap;
        RectTransform researchPanel;
        public bool ResearchPanelOpen => researchPanel != null && researchPanel.gameObject.activeSelf;
        public void TitleTapped()
        {
            if (Time.unscaledTime - firstTap > 3f) { titleTaps = 0; firstTap = Time.unscaledTime; }
            if (++titleTaps < 5) return;
            titleTaps = 0;
            if (researchPanel == null) researchPanel = ResearchPanel.Build(root, PlayRecording);
            researchPanel.gameObject.SetActive(true); researchPanel.SetAsLastSibling();
        }
        // The scripted recording session for the thesis experiments, opened from the researcher panel.
        public void PlayRecording()
        {
            if (researchPanel != null) researchPanel.gameObject.SetActive(false);
            root.gameObject.SetActive(false);
            var host = new GameObject("Recording session"); host.transform.SetParent(transform, false);
            Current = host.AddComponent<RecordingSession>();
            Current.Begin(Backgrounds[0], "Rekaman", () => { Current = null; root.gameObject.SetActive(true); });
        }
        public void Play(int index)
        {
            root.gameObject.SetActive(false);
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
        // Picture that fills its box without stretching (cropping the overflow), like CSS object-fit: cover.
        public static RawImage Fill(Transform parent, string name, string picture)
        {
            var r = UiKit.Rect(name, parent); var image = r.gameObject.AddComponent<RawImage>(); image.raycastTarget = false;
            image.texture = Resources.Load<Texture2D>("Motion/" + picture);
            r.gameObject.AddComponent<AspectFill>();
            return image;
        }
        // Close button that acts only after being held for `seconds`; a ring fills while held, a quick tap shows a hint.
        public static RectTransform HoldClose(RectTransform parent, Action action, float seconds = 1f)
        {
            var r = UiKit.Disc("Close", parent); r.anchorMin = r.anchorMax = new Vector2(.955f, .925f); r.sizeDelta = new Vector2(78, 78);
            var ring = UiKit.Rect("Hold ring", r); UiKit.Anchor(ring, 0, 0, 1, 1, -7);
            var fill = ring.gameObject.AddComponent<Image>(); fill.sprite = UiKit.Sprite(UiKit.Skin.Disc); fill.color = new Color(1f, .85f, .35f, .9f);
            fill.type = Image.Type.Filled; fill.fillMethod = Image.FillMethod.Radial360; fill.fillOrigin = 2; fill.fillAmount = 0; fill.raycastTarget = false;
            ring.SetAsFirstSibling();
            var g = UiKit.Rect("Icon", r); UiKit.Anchor(g, 0, 0, 1, 1, 12); var icon = g.gameObject.AddComponent<IntroIcon>(); icon.symbol = "close"; icon.color = Color.white; icon.raycastTarget = false;
            var hint = UiKit.Label(parent, "Tahan untuk keluar", 22, Color.white); hint.name = "Close hint"; hint.alignment = TextAnchor.MiddleRight;
            hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(.925f, .925f); hint.rectTransform.pivot = new Vector2(1, .5f);
            hint.rectTransform.sizeDelta = new Vector2(320, 40); hint.rectTransform.anchoredPosition = Vector2.zero;
            var o = hint.gameObject.AddComponent<Outline>(); o.effectColor = new Color(0, 0, 0, .7f); o.effectDistance = new Vector2(2, -2);
            hint.gameObject.SetActive(false);
            var hold = r.gameObject.AddComponent<HoldButton>(); hold.Bind(fill, hint.gameObject, seconds, action);
            return r;
        }
        public static Button Close(RectTransform parent, Action action)
        {
            var r = UiKit.Disc("Close", parent); r.anchorMin = r.anchorMax = new Vector2(.955f, .925f); r.sizeDelta = new Vector2(78, 78);
            var b = r.gameObject.AddComponent<Button>(); b.onClick.AddListener(() => action());
            var g = UiKit.Rect("Icon", r); UiKit.Anchor(g, 0, 0, 1, 1, 12); var icon = g.gameObject.AddComponent<IntroIcon>(); icon.symbol = "close"; icon.color = Color.white; icon.raycastTarget = false;
            return b;
        }
    }

    // Shared frame: background, calibration-only camera preview, 2D pose avatar, countdown, timer, star count and results.
    public abstract class MotionGame : MonoBehaviour
    {
        public const float PlayTime = 60, CameraOpacity = 1f, CalibrationTime = 5, StillLimit = 6;
        public const float PoseLostRevealDelay = 1.2f;
        // Where the child stands (normalized): body and head inside this box; arms reach out, feet below it.
        public static readonly Rect BodyZone = new Rect(.41f, .28f, .18f, .62f);
        // Games that count only hands and feet ignore motion in the body zone.
        protected virtual bool HandsAndFeetOnly => true;
        public float Calibration { get; private set; }
        // The game never starts on an empty view: the child must first be seen moving inside the guide.
        public bool Present { get; private set; }
        // True while the live pose fits the mapping silhouette (always true without a pose model).
        public bool PoseFits { get; private set; }
        public bool StillBarVisible => guideBar != null && guideBar.gameObject.activeSelf;
        public const float PresenceMotion = 4;
        RectTransform guide, guideBar; Image guideFill;
        // Where the whole (mirrored) camera picture sits on screen (0..1): fitted without stretching and without
        // cropping, so the child sees everything the lens sees (head and feet included); dark bars fill the rest.
        // Only the mapping screen shows the picture; gameplay keeps using camera uv as screen space.
        Rect cameraArea = new Rect(0, 0, 1, 1);
        public Rect CameraArea => cameraArea;
        Image cameraBars;
        RawImage backBlur;
        // How much of the blurred background shows (1 while playing; 0 when mapping, counting down and done).
        public float BackgroundBlur => backBlur != null && backBlur.texture != null ? backBlur.color.a : 0f;
        // T-pose silhouette shown over the camera while mapping (null until built).
        public CalibrationGuide Shape { get; private set; }
        public MotionSensor Sensor { get; private set; }
        // On screen after mapping: the 3D character (true) or the pose skeleton (false).
        public static bool UseAvatar3D = true;
        public PoseAvatar Avatar { get; private set; }
        public float CameraAlpha => preview != null ? preview.color.a : 0f;
        public int Score { get; protected set; }
        public enum Phase { Calibrate, Ready, Play, Done }
        public Phase State { get; private set; }
        protected RectTransform area;
        RectTransform root, doneBox;
        Text countdown, scoreText, cue;
        Image timerFill;
        RawImage preview;
        Text modelText;
        float clock, cueTime, poseLostTime;
        bool poseLostWarned;
        CanvasGroup avatarGroup;
        RectTransform hud;
        public bool HudVisible => hud != null && hud.gameObject.activeSelf;
        public bool PlayAreaVisible => area != null && area.gameObject.activeSelf;
        // While mapping only the camera, the silhouette, its hint and the close button are on screen: the game's own
        // pieces (line, lane and warning pads, timer, score) appear with the countdown.
        void ShowGameLayer(bool show)
        {
            if (hud != null && hud.gameObject.activeSelf != show) hud.gameObject.SetActive(show);
            if (area != null && area.gameObject.activeSelf != show) area.gameObject.SetActive(show);
        }
        public float AvatarAlpha => avatarGroup != null ? avatarGroup.alpha : 0f;
        Action finished;
        string title;
        RectTransform cueHome;
        // While mapping the hint sits at the very top (no timer then), above the large silhouette; in play it goes
        // back under the timer bar.
        void PlaceCue(bool mapping)
        {
            if (cueHome == null) return;
            cueHome.anchorMin = new Vector2(.15f, mapping ? .905f : .8f); cueHome.anchorMax = new Vector2(.85f, mapping ? .99f : .9f);
        }
        // Research recording (CSV of every pose run); null unless the researcher switched it on.
        protected LandmarkRecorder Recorder { get; private set; }
        public LandmarkRecorder Recording => Recorder;
        protected virtual bool AlwaysRecord => false;
        // Round length (the recording session runs its script instead of the usual minute).
        protected virtual float RoundTime => PlayTime;
        // Segment label written to the CSV for the current moment.
        protected virtual string PlaySegment => "main";
        public string Segment => State switch
        {
            Phase.Calibrate => Calibration > 0 ? "mapping_diam" : "mapping",
            Phase.Ready => "hitung_mundur",
            Phase.Play => PlaySegment,
            _ => "selesai",
        };
        protected abstract string Instruction { get; }
        public void Begin(string background, string title, Action onFinished)
        {
            finished = onFinished; this.title = title;
            Sensor = gameObject.AddComponent<MotionSensor>();
            root = MotionUi.Canvas(transform, title, 45);
            var back = MotionUi.Fill(root, "Background", background); back.raycastTarget = true; UiKit.Anchor(back.rectTransform, 0, 0, 1, 1);
            // A lightly blurred copy over it while playing, so the stars, rocks and character stand out; it fades away
            // on the result screen to show the scene sharp again. The blur is baked into <background>-blur.png.
            backBlur = MotionUi.Fill(root, "Background blur", background + "-blur"); UiKit.Anchor(backBlur.rectTransform, 0, 0, 1, 1);
            backBlur.color = new Color(1, 1, 1, 0);
            // Full-screen mirrored camera picture, fully opaque while mapping (the child sees themself clearly), then
            // it fades out together with the character fading in over the game background.
            cameraBars = UiKit.Panel("Camera bars", root, new Color(.03f, .05f, .04f, 0f)).GetComponent<Image>(); UiKit.Anchor(cameraBars.rectTransform, 0, 0, 1, 1);
            cameraBars.raycastTarget = false;
            preview = UiKit.Rect("Camera", root).gameObject.AddComponent<RawImage>(); UiKit.Anchor(preview.rectTransform, 0, 0, 1, 1);
            preview.uvRect = new Rect(1, 0, -1, 1); preview.raycastTarget = false; preview.color = Color.clear;
            Avatar = UseAvatar3D ? (PoseAvatar)PoseAvatar3D.Create(root) : PoseSkeleton.Create(root);
            // Hidden while mapping (the child sees the camera), faded in once mapping is done. It keeps tracking
            // while hidden so the bone filter is calibrated and settled when it appears.
            avatarGroup = Avatar.gameObject.AddComponent<CanvasGroup>();
            avatarGroup.alpha = 0f; avatarGroup.blocksRaycasts = false; avatarGroup.interactable = false;
            area = UiKit.Rect("Play area", root); UiKit.Anchor(area, 0, 0, 1, 1);
            // Timer and score only matter once the game runs: hidden while mapping.
            hud = UiKit.Rect("Hud", root); UiKit.Anchor(hud, 0, 0, 1, 1);
            var bar = UiKit.Rect("Timer", hud); UiKit.Skinned(bar.gameObject, UiKit.Skin.Wood); UiKit.Anchor(bar, .3f, .925f, .7f, .975f);
            timerFill = UiKit.Panel("Fill", bar, UiKit.Gold).GetComponent<Image>(); UiKit.Anchor(timerFill.rectTransform, 0, 0, 1, 1, 7);
            var scorePlate = UiKit.Rect("Score plate", hud); UiKit.Skinned(scorePlate.gameObject, UiKit.Skin.Wood); UiKit.Anchor(scorePlate, .012f, .885f, .17f, .975f);
            var star = MotionUi.Picture(hud, "Score star", "star"); UiKit.Anchor(star.rectTransform, .02f, .885f, .08f, .975f);
            scoreText = Text(hud, "0", 46, .085f, .885f, .165f, .975f); scoreText.alignment = TextAnchor.MiddleLeft;
            // Switch the character mid-game: small, bottom-left, away from the play area and hidden while mapping.
            var character = CharacterSwitcher.CreateButton(hud, 44);
            UiKit.Anchor((RectTransform)character.transform, .01f, .012f, .19f, .075f);
            cue = Text(root, Instruction, 34, .15f, .8f, .85f, .9f);
            cueHome = cue.rectTransform;
            countdown = Text(root, "3", 150, .3f, .3f, .7f, .7f);
            MotionUi.Close(root, Quit);
            modelText = Text(root, "", 20, .7f, .01f, .99f, .05f); modelText.alignment = TextAnchor.MiddleRight;
            BuildGuide();
            StartCalibration();
            Setup();
        }
        public void SetPreviewTexture(Texture texture)
        {
            if (preview == null) return;
            preview.texture = texture;
            if (texture != null && State == Phase.Calibrate) preview.color = new Color(1, 1, 1, CameraOpacity);
            else if (texture == null) preview.color = Color.clear;
        }
        // Pose/camera uv (mirrored) -> screen 0..1 of the cropped picture, and back.
        public Vector2 CameraToScreen(Vector2 uv) => cameraArea.min + Vector2.Scale(uv, cameraArea.size);
        public Vector2 ScreenToCamera(Vector2 s) => new Vector2((s.x - cameraArea.xMin) / cameraArea.width, (s.y - cameraArea.yMin) / cameraArea.height);
        void FitCameraPicture()
        {
            var tex = preview.texture; var size = root.rect.size;
            if (tex == null || tex.width < 16 || tex.height < 16 || size.x < 1 || size.y < 1) cameraArea = new Rect(0, 0, 1, 1);
            else
            {
                float camera = (float)tex.width / tex.height, screen = size.x / size.y;
                // Wider camera: full width, bars above and below; narrower camera: full height, bars at the sides.
                cameraArea = camera > screen ? new Rect(0, (1 - screen / camera) * .5f, 1, screen / camera)
                    : new Rect((1 - camera / screen) * .5f, 0, camera / screen, 1);
            }
            var r = preview.rectTransform;
            r.anchorMin = cameraArea.min; r.anchorMax = cameraArea.max; r.offsetMin = r.offsetMax = Vector2.zero;
            preview.uvRect = new Rect(1, 0, -1, 1);
        }
        protected Text Text(Transform parent, string value, int size, float x0, float y0, float x1, float y1)
        {
            var t = UiKit.Label(parent, value, size, Color.white); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            t.alignment = TextAnchor.MiddleCenter; t.font = UiKit.Bold; t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = t.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(.1f, .2f, .15f, .9f); outline.effectDistance = new Vector2(3, -3);
            return t;
        }
        // Touch test against what the child sees: with a live pose, only the character's (or skeleton's) hands and feet
        // overlapping the target sprite count. `size` is the target's sprite size (as given to Sprite/Place);
        // without a pose it falls back to camera motion within `motionRadius`.
        protected bool Touch(Vector2 uv, float size, float motionRadius, float motionLevel)
        {
            if (Avatar != null && Avatar.gameObject.activeInHierarchy && Sensor.PoseActive && Avatar.HasLivePose)
                return Avatar.Touches(uv, size * 450f * .8f);
            return Sensor.Energy(uv, motionRadius) > motionLevel;
        }
        protected void Cue(string text, float seconds = 1.2f) { cue.text = text; cueTime = seconds; }
        // Places a sprite image centred on a normalized point, sized as a fraction of screen height.
        protected Image Sprite(string name, string sprite, Vector2 uv, float size)
        {
            var image = MotionUi.Picture(area, name, sprite); Place(image.rectTransform, uv, size); return image;
        }
        protected static void Place(RectTransform r, Vector2 uv, float size)
        {
            r.anchorMin = r.anchorMax = uv; r.sizeDelta = new Vector2(size * 900, size * 900); r.anchoredPosition = Vector2.zero;
        }
        protected void Burst(Vector2 uv, Color color)
        {
            for (int i = 0; i < 8; i++)
            {
                var bit = Sprite("Sparkle", "star", uv, .04f); bit.color = color;
                bit.gameObject.AddComponent<MotionSpark>().velocity = new Vector2(Mathf.Cos(i * Mathf.PI / 4), Mathf.Sin(i * Mathf.PI / 4)) * 260;
            }
        }
        // Mapping guide: a T-pose silhouette outline over the camera (outside dimmed), parts turning green when the
        // pose fits, and a bar that fills while the child holds still. It sits under the texts so they stay bright.
        void BuildGuide()
        {
            Shape = new CalibrationGuide(root);
            guide = Shape.Root;
            guide.SetSiblingIndex(Avatar.transform.GetSiblingIndex() + 1);
            var bar = UiKit.Panel("Still bar", guide, new Color(1, 1, 1, .6f)); UiKit.Anchor(bar, .3f, .015f, .7f, .05f);
            guideBar = bar; bar.gameObject.SetActive(false);
            guideFill = UiKit.Panel("Fill", bar, new Color(.4f, .9f, .5f)).GetComponent<Image>(); UiKit.Anchor(guideFill.rectTransform, 0, 0, 0, 1, 3);
        }
        void StartCalibration()
        {
            State = Phase.Calibrate; Calibration = 0; Present = false; guide.gameObject.SetActive(true); countdown.gameObject.SetActive(false);
            poseLostTime = 0; poseLostWarned = false;
            Avatar?.ResetTracking(); Avatar?.SetExpression(AvatarExpression.Normal, 0);
            Shape?.Reset(); PoseFits = false; ShowGameLayer(false);
            // Each round (also "Main lagi") gets its own file.
            Recorder?.Dispose(); Recorder = null;
            if (AlwaysRecord || ResearchMode.RecordGames)
            {
                try { Recorder = LandmarkRecorder.Start(AlwaysRecord ? "rekaman_berskrip" : title, Sensor, Avatar); }
                catch (Exception e) { Debug.LogWarning("Research recording unavailable: " + e.Message); }
            }
            cue.text = "Berdiri di dalam garis dan rentangkan tangan seperti pesawat!"; PlaceCue(true);
            Sensor.Ignore = default;
        }
        protected abstract void Setup();
        protected abstract void Tick(float dt);
        protected virtual void UpdateAvatar(float dt)
        {
            if (Sensor.PoseActive) Avatar.ApplyPose(Sensor.Pose, Sensor.PoseSeenAt, dt);
            else Avatar.ApplySynthetic(.5f, 0f, false, dt);
        }
        // Every frame while the child stands in the guide (Calibration restarts at 0 when they move), and once
        // when the still time is complete: games that need a standing baseline record it here.
        protected virtual void Calibrating() { }
        protected virtual void Calibrated() { }
        void Update()
        {
            if (preview != null && Sensor.Preview != null && preview.texture == null) { preview.texture = Sensor.Preview; preview.color = new Color(1, 1, 1, State == Phase.Calibrate ? CameraOpacity : 0f); }
            float dt = Time.unscaledDeltaTime;
            bool pose = Sensor.PoseActive;
            bool poseMode = Sensor.Model.HasValue;
            // The character is the player on screen after mapping; the camera picture is only for mapping.
            if (Avatar != null && !Avatar.gameObject.activeSelf) Avatar.gameObject.SetActive(true);

            modelText.text = (Recorder != null ? "\u25cf REK " + ResearchMode.ParticipantCode + "   " : "") + (poseMode ? PoseTracker.Label(Sensor.Model.Value) + (pose ? $"  {Sensor.Pose.milliseconds:0} ms" : "  mencari...") : (Sensor.HasCamera ? "Gerak kamera" : "Tanpa kamera"));
            if (State == Phase.Calibrate || pose) { poseLostTime = 0; poseLostWarned = false; }
            else if (State == Phase.Play && poseMode)
            {
                poseLostTime += dt;
                if (poseLostTime >= PoseLostRevealDelay && !poseLostWarned) { Cue("Kembali ke depan kamera ya!", 2f); poseLostWarned = true; }
            }
            if (preview != null && preview.texture != null)
            {
                FitCameraPicture();
                float targetAlpha = State == Phase.Calibrate ? CameraOpacity : 0f;
                preview.color = new Color(1, 1, 1, Mathf.MoveTowards(preview.color.a, targetAlpha, dt * 2f));
                var bars = cameraBars.color; bars.a = preview.color.a; cameraBars.color = bars;
            }
            ShowGameLayer(State != Phase.Calibrate);
            if (backBlur != null)
            {
                float blur = State == Phase.Play ? 1f : 0f;
                backBlur.color = new Color(1, 1, 1, Mathf.MoveTowards(backBlur.color.a, blur, dt * 2f));
            }
            if (avatarGroup != null)
                avatarGroup.alpha = State == Phase.Calibrate ? 0f : Mathf.MoveTowards(avatarGroup.alpha, 1f, dt * 3f);
            if (Avatar != null && Avatar.gameObject.activeSelf) UpdateAvatar(dt);
            if (cueTime > 0 && (cueTime -= dt) <= 0) cue.text = State == Phase.Play ? Instruction : cue.text;
            if (State == Phase.Calibrate)
            {
                // First the child steps into the guide (motion there); then any movement resets the timer and
                // five still seconds start the game. Until both happen the game does not start.
                // With a pose model the child must fit the T-pose silhouette; no pose found (sitting, too close, out
                // of view) counts as not fitting. Only camera-motion mode (no model) keeps the old rule: be seen in
                // the guide, then keep still.
                Shape.Area = cameraArea; Shape.Layout();
                bool poseCheck = poseMode;
                PoseFits = !poseCheck || (Sensor.PoseActive ? Shape.Check(Sensor.Pose, CameraToScreen, dt) : Shape.NoPose(dt));
                if (!Present)
                {
                    var inside = new Rect(BodyZone.xMin - .12f, 0, BodyZone.width + .24f, 1);
                    if (Sensor.Total(inside) > PresenceMotion || Sensor.PoseActive) { Present = true; cue.text = "Bagus! Diam 5 detik untuk mulai!"; }
                    Calibration = 0;
                }
                else if (!PoseFits || Sensor.Total() > StillLimit) Calibration = 0;
                else
                {
                    // Each new still stretch restarts the noise measurement of the 3D bone filter.
                    if (Calibration == 0) Avatar?.BeginStillCalibration();
                    Calibration += dt;
                    if (Sensor.PoseActive) Avatar?.AddStillSample(Sensor.Pose, Sensor.PoseSeenAt);
                }
                Shape.Holding = Calibration > 0;
                guideFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(Calibration / CalibrationTime), 1);
                // The still bar only appears once the child is in place and the count is running.
                bool counting = Calibration > 0;
                if (guideBar.gameObject.activeSelf != counting) guideBar.gameObject.SetActive(counting);
                if (Present && poseCheck)
                    cue.text = !PoseFits ? Shape.Hint
                        : Calibration > 0 ? $"Bagus! Tahan ya... {Mathf.CeilToInt(CalibrationTime - Calibration)}" : "Bagus! Sekarang diam ya!";
                if (Present) Calibrating();
                if (Calibration >= CalibrationTime)
                {
                    Avatar?.EndStillCalibration();
                    Recorder?.Note("still_calibration_done " + ((Avatar as PoseAvatar3D)?.CalibrationSummary ?? ""));
                    Calibrated();
                    guide.gameObject.SetActive(false); countdown.gameObject.SetActive(true); cue.text = Instruction; PlaceCue(false);
                    Sensor.Ignore = HandsAndFeetOnly ? BodyZone : default;
                    State = Phase.Ready; clock = 3.5f;
                }
                return;
            }
            if (State == Phase.Ready)
            {
                clock -= dt; countdown.text = clock > 1 ? ((int)clock).ToString() : "Mulai!";
                if (clock <= 0) { countdown.gameObject.SetActive(false); State = Phase.Play; clock = RoundTime; Sensor.Clear(); Recorder?.Note("play_start"); }
                return;
            }
            if (State != Phase.Play) return;
            clock -= dt; timerFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(clock / RoundTime), 1);
            Tick(dt);
            scoreText.text = Score.ToString();
            if (clock <= 0) Finish();
        }
        // After every Update (the sensor runs first, then the game applies the pose to the character): one CSV row per
        // new pose run, so the live filter columns belong to the same sample.
        void LateUpdate() { Recorder?.Capture(Segment, Avatar); }
        void OnDestroy() { Recorder?.Dispose(); Recorder = null; }
        // Tests can shorten a round.
        public void EndNow() { if (State == Phase.Play) clock = 0; }
        void Finish()
        {
            State = Phase.Done; cue.text = "";
            Recorder?.Note("finish score=" + Score);
            Avatar?.SetExpression(AvatarExpression.Happy, 5f);
            foreach (Transform child in area) child.gameObject.SetActive(false);
            doneBox = UiKit.Panel("Result", root, UiKit.Paper); UiKit.Anchor(doneBox, .3f, .22f, .7f, .72f);
            var banner = UiKit.Banner(doneBox, "Hebat!", 52); var plate = (RectTransform)banner.transform.parent;
            plate.anchorMin = new Vector2(.12f, .86f); plate.anchorMax = new Vector2(.88f, 1.12f); plate.offsetMin = plate.offsetMax = Vector2.zero;
            var star = MotionUi.Picture(doneBox, "Result star", "star"); UiKit.Anchor(star.rectTransform, .22f, .36f, .45f, .64f);
            var count = UiKit.Label(doneBox, "x " + Score, 60, UiKit.Ink); UiKit.Anchor(count.rectTransform, .47f, .36f, .85f, .64f); count.alignment = TextAnchor.MiddleLeft;
            var again = UiKit.Button(doneBox, "Main lagi", Restart, true, 72, "retry"); again.name = "Again"; UiKit.Anchor((RectTransform)again.transform, .05f, .07f, .48f, .3f);
            var back = UiKit.Button(doneBox, "Misi lain", Quit, false, 72, "home"); back.name = "Back"; UiKit.Anchor((RectTransform)back.transform, .52f, .07f, .95f, .3f);
        }
        void Restart()
        {
            Destroy(doneBox.gameObject);
            foreach (Transform child in area) Destroy(child.gameObject);
            Score = 0; StartCalibration();
            Setup();
        }
        public void Quit() { finished?.Invoke(); Destroy(gameObject); }
    }

    // Sets a RawImage's uvRect so its texture covers the rect without stretching (cropping the overflow evenly).
    [RequireComponent(typeof(RawImage))]
    public sealed class AspectFill : MonoBehaviour
    {
        RawImage image;
        void OnEnable() { Fit(); }
        void OnRectTransformDimensionsChange() { Fit(); }
        public void Fit()
        {
            if (image == null) image = GetComponent<RawImage>();
            var tex = image != null ? image.texture : null; var size = ((RectTransform)transform).rect.size;
            if (tex == null || size.x < 1 || size.y < 1) return;
            float texAspect = (float)tex.width / tex.height, boxAspect = size.x / size.y;
            image.uvRect = texAspect > boxAspect
                ? new Rect((1 - boxAspect / texAspect) * .5f, 0, boxAspect / texAspect, 1)
                : new Rect(0, (1 - texAspect / boxAspect) * .5f, 1, texAspect / boxAspect);
        }
    }

    // Press-and-hold button: the action runs once the ring is full; letting go early empties it and shows a hint.
    public sealed class HoldButton : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler, UnityEngine.EventSystems.IPointerUpHandler, UnityEngine.EventSystems.IPointerExitHandler
    {
        Image ring; GameObject hint; float seconds; Action action;
        bool held; float progress, hintTime;
        public float Progress => progress;
        public void Bind(Image fill, GameObject hintObject, float holdSeconds, Action onHeld) { ring = fill; hint = hintObject; seconds = holdSeconds; action = onHeld; }
        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e) { held = true; }
        public void OnPointerUp(UnityEngine.EventSystems.PointerEventData e) { Release(); }
        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { Release(); }
        void Release()
        {
            if (held && progress < 1f) { hintTime = 2f; if (hint != null) hint.SetActive(true); }
            held = false;
        }
        // Tests (and keyboard users) can hold it from code.
        public void Hold(bool down) { if (down) held = true; else Release(); }
        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            progress = held ? Mathf.Min(1f, progress + dt / Mathf.Max(.05f, seconds)) : Mathf.Max(0f, progress - dt * 3f);
            if (ring != null) ring.fillAmount = progress;
            if (hintTime > 0 && (hintTime -= dt) <= 0 && hint != null) hint.SetActive(false);
            if (held && progress >= 1f) { held = false; progress = 0; action?.Invoke(); }
        }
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
    public sealed class StarCatchGame : MotionGame
    {
        static readonly Vector2[] Pattern =
        {
            // Hands: out to the sides and up; feet: low beside the legs. Never on the body.
            new Vector2(.28f, .6f), new Vector2(.72f, .6f), new Vector2(.25f, .78f), new Vector2(.75f, .78f), new Vector2(.36f, .14f),
            new Vector2(.64f, .14f), new Vector2(.2f, .45f), new Vector2(.8f, .45f), new Vector2(.34f, .93f), new Vector2(.66f, .93f),
        };
        protected override string Instruction => "Tangkap bintangnya dengan tangan atau kakimu!";
        public Image Star { get; private set; }
        public Vector2 StarPoint { get; private set; }
        float age, wait;
        int next;
        protected override void Setup() { next = 0; wait = .3f; Star = null; }
        protected override void Tick(float dt)
        {
            if (Star == null)
            {
                if ((wait -= dt) > 0) return;
                StarPoint = Pattern[next % Pattern.Length] + (next >= Pattern.Length ? new Vector2(UnityEngine.Random.Range(-.04f, .04f), UnityEngine.Random.Range(-.03f, .03f)) : Vector2.zero);
                next++; age = 0;
                Star = Sprite("Star", "star", StarPoint, .05f);
                return;
            }
            age += dt;
            // Approach: the star grows, then waits to be caught.
            float grow = Mathf.Clamp01(age / 1.2f), size = Mathf.Lerp(.05f, .2f, grow);
            var shown = StarPoint + new Vector2(0, Mathf.Sin(age * 3) * .01f);
            Place(Star.rectTransform, shown, size);
            Star.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(age * 2) * 10);
            if (grow >= .6f && Touch(shown, size, .07f, .35f))
            {
                Score++; Burst(StarPoint, new Color(1, .9f, .4f)); Cue("Hebat!", .8f);
                Avatar?.SetExpression(AvatarExpression.Happy, .9f);
                Destroy(Star.gameObject); Star = null; wait = .5f;
            }
            else if (age > 6)
            {
                Cue("Coba lagi!", .8f); Avatar?.SetExpression(AvatarExpression.Oops, .7f);
                Destroy(Star.gameObject); Star = null; wait = .5f;
            }
        }
    }

    // 2. Follow the Line: a glowing star leads along a dotted line; keep moving your hand on the star to
    // pull it forward. Finishing a line lights it gold and the next shape appears.
    public sealed class FollowLineGame : MotionGame
    {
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
        protected override string Instruction => "Ikuti bintang di garis dengan tangan atau kakimu!";
        public Vector2[] Path { get; private set; }
        public float Progress { get; private set; }
        public int Lines { get; private set; }
        readonly List<Image> dots = new List<Image>();
        Image leader;
        public Vector2 Leader => Point(Progress);
        protected override void Setup() { Lines = 0; NewLine(); }
        void NewLine()
        {
            foreach (var d in dots) if (d != null) Destroy(d.gameObject);
            dots.Clear(); if (leader != null) Destroy(leader.gameObject);
            Path = Shape(Lines); Progress = 0;
            for (int i = 0; i < Path.Length; i++) { var dot = Sprite("Line dot", "star", Path[i], .03f); dot.color = new Color(.5f, .9f, 1f, .75f); dots.Add(dot); }
            leader = Sprite("Leader", "star", Path[0], .13f);
        }
        Vector2 Point(float progress)
        {
            float f = Mathf.Clamp01(progress) * (Path.Length - 1); int i = Mathf.Min(Path.Length - 2, (int)f);
            return Vector2.Lerp(Path[i], Path[i + 1], f - i);
        }
        protected override void Tick(float dt)
        {
            var point = Leader;
            // Moving on (or just ahead of) the leader pulls it along; the corridor is generous.
            bool touching = Touch(point, .13f, .08f, .3f) || Touch(Point(Progress + .04f), .13f, .08f, .3f);
            // Where a line passes over the body the star glides on by itself.
            if (BodyZone.Contains(point)) touching = true;
            if (touching) Progress = Mathf.Min(1, Progress + dt * .22f);
            Place(leader.rectTransform, Leader, .13f + Mathf.Sin(Time.unscaledTime * 6) * .01f);
            int lit = Mathf.FloorToInt(Progress * (Path.Length - 1));
            for (int i = 0; i <= lit && i < dots.Count; i++) dots[i].color = new Color(1, .85f, .3f, 1);
            if (Progress >= 1)
            {
                Score++; Lines++; Burst(point, new Color(1, .9f, .4f)); Cue("Garis selesai!", 1);
                Avatar?.SetExpression(AvatarExpression.Happy, 1f);
                NewLine();
            }
        }
    }

    // 3. Avoid the Rock: rocks roll toward one or two of three lanes; step your body left or right into a
    // free lane. The body position is the centre of the camera motion.
    public sealed class AvoidRockGame : MotionGame
    {
        public static readonly float[] Lanes = { .22f, .5f, .78f };
        protected override string Instruction => "Geser badanmu ke kiri atau kanan, hindari batunya!";
        // This game follows the whole body.
        protected override bool HandsAndFeetOnly => false;
        public float Body { get; private set; } = .5f;
        public int BodyLane => Body < .36f ? 0 : Body > .64f ? 2 : 1;
        public int Hits { get; private set; }
        sealed class Rock { public Image image; public int lane; public float age; }
        readonly List<Rock> rocks = new List<Rock>();
        Image player;
        readonly Image[] laneMarks = new Image[3];
        float wait;
        int wave;
        public const float Travel = 2.6f;
        protected override void Setup()
        {
            rocks.Clear(); Body = .5f; Hits = 0; wave = 0; wait = .8f;
            // Lane pads at the child's end of the path: red where a rock is coming, green where it is safe.
            for (int lane = 0; lane < 3; lane++)
            {
                var pad = UiKit.Panel("Lane " + lane, area, new Color(.4f, 1, .5f, .2f)); pad.GetComponent<Image>().raycastTarget = false;
                pad.anchorMin = new Vector2(Lanes[lane] - .13f, .03f); pad.anchorMax = new Vector2(Lanes[lane] + .13f, .25f); pad.offsetMin = pad.offsetMax = Vector2.zero;
                laneMarks[lane] = pad.GetComponent<Image>();
            }
            player = Sprite("Player", "star", new Vector2(.5f, .14f), .12f); player.color = new Color(.6f, 1f, .7f);
            player.gameObject.SetActive(false);
        }
        protected override void UpdateAvatar(float dt)
        {
            if (Sensor.PoseActive) Avatar.ApplyPose(Sensor.Pose, Sensor.PoseSeenAt, dt);
            else Avatar.ApplySynthetic(Body, 0f, false, dt);
        }
        protected override void Tick(float dt)
        {
            var centre = Sensor.Centroid();
            if (centre.HasValue) Body = Mathf.Lerp(Body, centre.Value.x, 1 - Mathf.Exp(-dt * 6));
            bool showStar = Avatar == null || !Avatar.gameObject.activeSelf;
            if (player.gameObject.activeSelf != showStar) player.gameObject.SetActive(showStar);
            if (showStar) Place(player.rectTransform, new Vector2(Lanes[BodyLane], .14f), .12f);
            for (int lane = 0; lane < 3; lane++)
            {
                bool danger = rocks.Exists(r => r.lane == lane && r.age > Travel * .25f);
                laneMarks[lane].color = danger ? new Color(1, .25f, .2f, .28f + .12f * Mathf.Sin(Time.unscaledTime * 10)) : new Color(.4f, 1, .5f, lane == BodyLane ? .3f : .15f);
            }
            if ((wait -= dt) <= 0)
            {
                // Early waves send one rock; later ones two, always leaving a free lane.
                int free = UnityEngine.Random.Range(0, 3);
                for (int lane = 0; lane < 3; lane++)
                {
                    bool send = wave < 4 ? lane == (free + 1) % 3 : lane != free;
                    if (!send) continue;
                    var image = Sprite("Rock", "rock", new Vector2(Lanes[lane], .75f), .05f);
                    rocks.Add(new Rock { image = image, lane = lane });
                }
                wave++; wait = Mathf.Max(1.6f, 3f - wave * .08f);
            }
            for (int i = rocks.Count - 1; i >= 0; i--)
            {
                var rock = rocks[i]; rock.age += dt;
                float t = rock.age / Travel;
                // Rolls down the path toward the child, growing as it comes near.
                Place(rock.image.rectTransform, new Vector2(Mathf.Lerp(.5f, Lanes[rock.lane], t), Mathf.Lerp(.72f, .14f, t)), Mathf.Lerp(.05f, .2f, t));
                rock.image.rectTransform.localRotation = Quaternion.Euler(0, 0, -rock.age * 160);
                if (t < 1) continue;
                if (rock.lane == BodyLane) { Hits++; Cue("Awas!", .8f); Avatar?.SetExpression(AvatarExpression.Oops, .8f); }
                else { Score++; Burst(new Vector2(Lanes[BodyLane], .2f), new Color(.7f, 1, .7f)); Cue("Hebat!", .6f); Avatar?.SetExpression(AvatarExpression.Happy, .7f); }
                Destroy(rock.image.gameObject); rocks.RemoveAt(i);
            }
        }
        public int RockLane => rocks.Count > 0 ? rocks[0].lane : -1;
        public float NextArrival => rocks.Count > 0 ? Travel - rocks[0].age : -1;
    }
}

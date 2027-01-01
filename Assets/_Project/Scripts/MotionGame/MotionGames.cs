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
    // The mission menu has three doors, each with one purpose: Main Langsung (the four classic games), Petualangan
    // Gerak (play the level map and what the teacher made, nothing to edit) and Game Editor (for teachers and
    // parents: Senam Kreasi, the level editor and Rekam Gerakan).
    public sealed class MotionMissionMenu : MonoBehaviour
    {
        // The four classic games (Main Langsung).
        public static readonly string[] Titles = { "Catch the Star", "Follow the Line", "Avoid the Rock", "Jump & Duck" };
        static readonly string[] Backgrounds = { "bg-star", "bg-line", "bg-rock", "bg-jump" };
        static readonly Color32[] PlateColors = { new Color32(240, 182, 64, 255), new Color32(98, 166, 66, 255), new Color32(204, 140, 76, 255), new Color32(84, 104, 196, 255) };
        // The doors on the first page.
        public const string QuickPlay = "Main Langsung", GameEditor = "Game Editor";
        public static readonly string[] Doors = { QuickPlay, LevelStudio.Title, GameEditor };
        // The tools on the Game Editor page.
        public static readonly string[] Tools = { KreasiStudio.Title, "Editor Level", "Rekam Gerakan" };
        static readonly Color32 Pink = new Color32(199, 97, 158, 255), Teal = new Color32(64, 153, 140, 255), Purple = new Color32(126, 98, 186, 255);
        Action closed;
        RectTransform root, home, games, tools;
        public enum Page { Home, Games, Tools }
        public Page Shown { get; private set; }
        public MotionGame Current { get; private set; }
        // The Senam Kreasi screens (list of senam and the editor) while they are open.
        public KreasiStudio Studio { get; private set; }
        // The level map (to play) or the level editor while it is open.
        public LevelStudio Adventure { get; private set; }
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

            home = Page_("Home");
            Card(home, "Door 1", 0, 3, QuickPlay, "bg-star", PlateColors[0], ShowGames);
            Card(home, "Door 2", 1, 3, LevelStudio.Title, LevelStudio.Background, Teal, OpenAdventure);
            Card(home, "Door 3", 2, 3, GameEditor, "bg-line", Purple, ShowTools, figure: true);
            // Closing the whole app needs a one-second hold, so a child's stray tap does not end it.
            MotionUi.HoldClose(home, Close);
            // Development settings (also on the researcher panel). The 3D character is the default; the skeleton view
            // (MotionGame.UseAvatar3D = false) is kept in code, its button hidden.
            var model = UiKit.Button(home, ModelName(MotionSensor.PreferredModel), () => { }, false, 60); model.name = "Model";
            UiKit.Anchor((RectTransform)model.transform, .05f, .05f, .33f, .14f);
            var modelLabel = model.GetComponentInChildren<Text>();
            model.onClick.AddListener(() => { CycleModel(); modelLabel.text = ModelName(MotionSensor.PreferredModel); });
            var filterBtn = UiKit.Button(home, FilterName(PoseAvatar3D.Filter), () => { }, false, 60); filterBtn.name = "FilterMode";
            UiKit.Anchor((RectTransform)filterBtn.transform, .36f, .05f, .64f, .14f);
            var filterLabel = filterBtn.GetComponentInChildren<Text>();
            ShowFilter(filterLabel, PoseAvatar3D.Filter);
            filterBtn.onClick.AddListener(() => { CycleFilter(); ShowFilter(filterLabel, PoseAvatar3D.Filter); });
            // Character: the original kid or CH_ChibiBoy (CharacterSwitcher, also in every game's HUD).
            var character = CharacterSwitcher.CreateButton(home, 60);
            UiKit.Anchor((RectTransform)character.transform, .67f, .05f, .95f, .14f);
            // Labels follow changes made on the researcher panel.
            labels = new[] { modelLabel, filterLabel };

            games = Page_("Games");
            for (int i = 0; i < Titles.Length; i++) { int index = i; Card(games, "Mission " + (i + 1), i, Titles.Length, Titles[i], Backgrounds[i], PlateColors[i], () => Play(index)); }
            BackTo(games, "Pilih permainan, lalu langsung main!");

            tools = Page_("Tools");
            Card(tools, "Tool 1", 0, 3, Tools[0], "bg-star", Pink, OpenKreasi, figure: true);
            Card(tools, "Tool 2", 1, 3, Tools[1], LevelStudio.Background, Teal, OpenLevelEditor);
            Card(tools, "Tool 3", 2, 3, Tools[2], "bg-rock", PlateColors[2], OpenRecordings);
            BackTo(tools, "Untuk guru dan orang tua: buat senam, susun level, atau rekam gerakan.");
            ShowHome();
        }
        RectTransform Page_(string name) { var r = UiKit.Rect(name, root); UiKit.Anchor(r, 0, 0, 1, 1); return r; }
        // A sub-page: a back button to the doors and a line saying what the page is for.
        void BackTo(RectTransform page, string what)
        {
            var b = UiKit.Button(page, "Kembali", ShowHome, false, 60, "previous"); b.name = "Back"; UiKit.Anchor((RectTransform)b.transform, .02f, .88f, .17f, .97f);
            var t = UiKit.Label(page, what, 26, Color.white); UiKit.Anchor(t.rectTransform, .1f, .06f, .9f, .15f); t.alignment = TextAnchor.MiddleCenter; t.font = UiKit.Bold;
            var o = t.gameObject.AddComponent<Outline>(); o.effectColor = new Color(.1f, .2f, .15f, .9f); o.effectDistance = new Vector2(2, -2);
        }
        // One card of `count` in a row between the margins: a rounded picture, a coloured title plate and a number.
        static void Card(RectTransform page, string name, int i, int count, string title, string picture, Color32 plateColor, Action onClick, bool figure = false)
        {
            float gap = count > 3 ? .02f : .045f, width = (.92f - gap * (count - 1)) / count, x0 = .04f + i * (width + gap);
            var card = UiKit.Panel(name, page, UiKit.Paper); UiKit.Anchor(card, x0, .2f, x0 + width, .74f);
            var button = card.gameObject.AddComponent<Button>(); button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => onClick());
            // Picture with rounded corners, filled without stretching; the card's leaves and flowers stay on top of it.
            var frame = UiKit.Rect("Picture frame", card); UiKit.Anchor(frame, 0, .3f, 1, 1, 12);
            var mask = frame.gameObject.AddComponent<Image>(); mask.sprite = UiKit.Sprite(UiKit.Skin.Soft); mask.type = Image.Type.Sliced;
            mask.pixelsPerUnitMultiplier = 2.2f; mask.raycastTarget = false;
            frame.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var pic = MotionUi.Fill(frame, "Picture", picture); UiKit.Anchor(pic.rectTransform, 0, 0, 1, 1);
            frame.SetSiblingIndex(0);
            if (figure)
            {
                // A dancing figure on the borrowed background.
                var f = KreasiFigure.Create(frame, "Figure", Color.white, .16f); UiKit.Anchor(f.rectTransform, .1f, .08f, .9f, .92f);
                var pose = KreasiMoves.Find("angkat-dua").Icon; f.SetPose(pose.pose, pose.active);
            }
            var plate = UiKit.Rect("Title plate", card);
            UiKit.Plate(plate.gameObject, plateColor);
            UiKit.Anchor(plate, .06f, .05f, .94f, .26f);
            var label = UiKit.Label(plate, title, 30, Color.white); label.name = "Title"; UiKit.Anchor(label.rectTransform, 0, 0, 1, 1, 6);
            label.alignment = TextAnchor.MiddleCenter; label.font = UiKit.Bold;
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 16; label.resizeTextMaxSize = 30;
            var o = label.gameObject.AddComponent<Outline>(); o.effectColor = new Color(.25f, .14f, .05f, .85f); o.effectDistance = new Vector2(2, -2);
            var badge = UiKit.Disc("Number", card); badge.anchorMin = badge.anchorMax = new Vector2(.12f, .9f); badge.sizeDelta = new Vector2(64, 64);
            var n = UiKit.Label(badge, (i + 1).ToString(), 34, Color.white); UiKit.Anchor(n.rectTransform, 0, 0, 1, 1); n.alignment = TextAnchor.MiddleCenter; n.font = UiKit.Bold;
        }
        public void ShowHome() => Show(Page.Home);
        public void ShowGames() => Show(Page.Games);
        public void ShowTools() => Show(Page.Tools);
        void Show(Page page)
        {
            Shown = page;
            home.gameObject.SetActive(page == Page.Home); games.gameObject.SetActive(page == Page.Games); tools.gameObject.SetActive(page == Page.Tools);
        }
        // Each screen opened from the menu brings the menu back on the same page when it closes.
        void Reopen() => root.gameObject.SetActive(true);
        // Petualangan Gerak to play: the level map and "Dari Guru", nothing to change.
        public void OpenAdventure() { root.gameObject.SetActive(false); Adventure = LevelStudio.Open(transform, () => { Adventure = null; Reopen(); }, false); }
        public void OpenKreasi() { root.gameObject.SetActive(false); Studio = KreasiStudio.Open(transform, () => { Studio = null; Reopen(); }); }
        public void OpenLevelEditor() { root.gameObject.SetActive(false); Adventure = LevelStudio.Open(transform, () => { Adventure = null; Reopen(); }, true); }
        public void OpenRecordings() { OpenLevelEditor(); Adventure.ShowRecordings(); }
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
        // Kalman S2 -> Kalman adaptive -> Kalman + One Euro -> One Euro -> One Euro 2D -> Avg + Batas -> no filter -> Kalman S2.
        public static readonly BoneFilterMode[] FilterCycle =
        {
            BoneFilterMode.KalmanS2, BoneFilterMode.KalmanSpeed, BoneFilterMode.KalmanEuro, BoneFilterMode.OneEuro,
            BoneFilterMode.OneEuroTangent, BoneFilterMode.OneEuroUniform, BoneFilterMode.OneEuroDirectional, BoneFilterMode.OneEuroSoft, BoneFilterMode.OneEuroSoftThreshold,
            BoneFilterMode.OneEuro2D, BoneFilterMode.AvgBoundary, BoneFilterMode.Raw,
        };
        public static void CycleFilter() =>
            PoseAvatar3D.Filter = FilterCycle[(System.Array.IndexOf(FilterCycle, PoseAvatar3D.Filter) + 1) % FilterCycle.Length];
        public static string FilterName(BoneFilterMode mode) => mode switch
        {
            BoneFilterMode.KalmanS2 => "Filter: Kalman S\u00b2",
            BoneFilterMode.AvgBoundary => "Filter: Avg + Batas",
            BoneFilterMode.OneEuro => "Filter: One Euro asli",
            BoneFilterMode.OneEuroTangent => "Filter: One Euro singgung",
            BoneFilterMode.OneEuroUniform => "Filter: One Euro seragam",
            BoneFilterMode.OneEuroDirectional => "Filter: One Euro berarah",
            BoneFilterMode.OneEuroSoft => "Filter: One Euro berarah lunak",
            BoneFilterMode.OneEuroSoftThreshold => "Filter: One Euro ambang lunak",
            BoneFilterMode.OneEuro2D => "Filter: One Euro 2D",
            BoneFilterMode.KalmanEuro => "Filter: Kalman S\u00b2 + Euro",
            BoneFilterMode.KalmanSpeed => "Filter: Kalman S\u00b2 adaptif",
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
        // One of the four classic games; afterwards the menu is back on the Main Langsung page.
        public void Play(int index)
        {
            root.gameObject.SetActive(false); Show(Page.Games);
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
        // True on frames where the child fits the guide and keeps still, so the still time (and the noise samples) grow.
        // Calibration keeps its value through a short slip; only RestartAfter seconds out of pose start it over.
        public bool Holding { get; private set; }
        public const float RestartAfter = 3f;
        float outOfPoseTime;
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
        // The child sees their live camera video while playing: the recorder screen always, the games when the
        // "Video" character is chosen. The 3D character keeps tracking, hidden.
        public bool ShowVideo => KeepCamera || CharacterSwitcher.Video;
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
        // Where games and their mechanics put stars, rocks and pads.
        internal RectTransform Area => area;
        internal void AddPoint() => Score++;
        RawImage background;
        // A level changes the picture behind the game with each block.
        internal void SetBackground(string picture)
        {
            if (background == null) return;
            background.texture = Resources.Load<Texture2D>("Motion/" + picture); background.GetComponent<AspectFill>().Fit();
            if (backBlur != null) { backBlur.texture = Resources.Load<Texture2D>("Motion/" + picture + "-blur"); backBlur.GetComponent<AspectFill>().Fit(); }
        }
        // Once, when the result screen opens.
        protected virtual void Finished() { }
        // A game that shows its own end screen (the recorder) gets no star result box.
        protected virtual bool OwnResult => false;
        // The recorder keeps the camera picture on while playing (the teacher sees the glove and sock markers) and
        // shows no character.
        protected virtual bool KeepCamera => false;
        internal RectTransform Root => root;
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
        // The research session keeps the character hidden after mapping (it still tracks and filters, and the CSV
        // records its output), so what the participant sees cannot change how they move. It also plays no music.
        protected virtual bool HideAvatar => false;
        protected virtual bool PlayMusic => true;
        // Round length (the recording session runs its script instead of the usual minute; Senam Kreasi lasts as long
        // as its senam).
        protected virtual float RoundTime => PlayTime;
        // The round clock after one frame. It runs down; Senam Kreasi follows its senam, which can wait for the child.
        protected virtual float ClockAfter(float clock, float dt) => clock - dt;
        // Segment label written to the CSV for the current moment.
        protected virtual string PlaySegment => "main";
        public string Segment => State switch
        {
            Phase.Calibrate => Holding ? "mapping_diam" : "mapping",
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
            this.background = back;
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
            // Video mode while playing: the picture fills the whole screen (cropped, never stretched), so the child's
            // own body is the player and every target on screen can be reached. Mapping shows it whole.
            bool fill = ShowVideo && !KeepCamera && State != Phase.Calibrate;
            if (tex == null || tex.width < 16 || tex.height < 16 || size.x < 1 || size.y < 1) cameraArea = new Rect(0, 0, 1, 1);
            else
            {
                float camera = (float)tex.width / tex.height, screen = size.x / size.y;
                // Fit: wider camera gets full width with bars above and below, narrower full height with bars at the
                // sides. Fill: the other way round, the overflow cropped off-screen.
                cameraArea = camera > screen != fill ? new Rect(0, (1 - screen / camera) * .5f, 1, screen / camera)
                    : new Rect((1 - camera / screen) * .5f, 0, camera / screen, 1);
            }
            var r = preview.rectTransform;
            r.anchorMin = cameraArea.min; r.anchorMax = cameraArea.max; r.offsetMin = r.offsetMax = Vector2.zero;
            preview.uvRect = new Rect(1, 0, -1, 1);
        }
        protected internal Text Text(Transform parent, string value, int size, float x0, float y0, float x1, float y1)
        {
            var t = UiKit.Label(parent, value, size, Color.white); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            t.alignment = TextAnchor.MiddleCenter; t.font = UiKit.Bold; t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = t.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(.1f, .2f, .15f, .9f); outline.effectDistance = new Vector2(3, -3);
            return t;
        }
        // Touch test against what the child sees: with a live pose, only the character's (or skeleton's) hands and feet
        // overlapping the target sprite count; in video mode the real hands and feet in the picture. `size` is the
        // target's sprite size (as given to Sprite/Place); without a pose it falls back to camera motion within `motionRadius`.
        protected internal bool Touch(Vector2 uv, float size, float motionRadius, float motionLevel)
        {
            if (ShowVideo && Sensor.PoseActive) return VideoTouches(uv, size * 450f * .8f);
            if (Avatar != null && Avatar.gameObject.activeInHierarchy && Sensor.PoseActive && Avatar.HasLivePose)
                return Avatar.Touches(uv, size * 450f * .8f);
            return Sensor.Energy(uv, motionRadius) > motionLevel;
        }
        // Hand and foot reach around the wrist and ankle landmarks, as a share of the screen height.
        public const float VideoLimbReach = .06f;
        static readonly PoseJoint[] Limbs = { PoseJoint.LeftWrist, PoseJoint.RightWrist, PoseJoint.LeftAnkle, PoseJoint.RightAnkle };
        bool VideoTouches(Vector2 uv, float radius)
        {
            Vector2 size = root.rect.size; float w = size.x > 1 ? size.x : 1440, h = size.y > 1 ? size.y : 900;
            Vector2 target = new Vector2(uv.x * w, uv.y * h);
            foreach (var j in Limbs)
            {
                if (!Sensor.Pose.jointSeen[(int)j]) continue;
                Vector2 s = CameraToScreen(Sensor.Pose.joints[(int)j]);
                if (Vector2.Distance(new Vector2(s.x * w, s.y * h), target) <= radius + VideoLimbReach * h) return true;
            }
            return false;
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
            State = Phase.Calibrate; Calibration = 0; Holding = false; outOfPoseTime = 0; Present = false; guide.gameObject.SetActive(true); countdown.gameObject.SetActive(false);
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
        // Every frame while the child stands in the guide (measure only when Holding; Calibration drops to 0 on a restart), and once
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
                float targetAlpha = State == Phase.Calibrate || ShowVideo ? CameraOpacity : 0f;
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
                avatarGroup.alpha = State == Phase.Calibrate || ShowVideo || HideAvatar ? 0f : Mathf.MoveTowards(avatarGroup.alpha, 1f, dt * 3f);
            if (Avatar != null && Avatar.gameObject.activeSelf) UpdateAvatar(dt);
            if (cueTime > 0 && (cueTime -= dt) <= 0) cue.text = State == Phase.Play ? Instruction : cue.text;
            if (State == Phase.Calibrate)
            {
                // First the child steps into the guide (motion there); then holding still fills the bar (a slip pauses it,
                // a long break restarts it); five still seconds start the game.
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
                else if (!PoseFits || Sensor.Total() > StillLimit)
                {
                    // Progress, not a restart: a short slip pauses the bar (the bone filter keeps its samples but
                    // no difference spans the slip). Only a long break (stepped away) starts over.
                    Holding = false;
                    if (Calibration > 0) Avatar?.PauseStillCalibration();
                    if ((outOfPoseTime += dt) >= RestartAfter) Calibration = 0;
                }
                else
                {
                    // A fresh start (first time or after a long break) restarts the noise measurement of the 3D bone filter.
                    if (Calibration == 0) Avatar?.BeginStillCalibration();
                    Holding = true; outOfPoseTime = 0;
                    Calibration += dt;
                    if (Sensor.PoseActive) Avatar?.AddStillSample(Sensor.Pose, Sensor.PoseSeenAt);
                }
                if (!Present) Holding = false;
                Shape.Holding = Holding;
                guideFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(Calibration / CalibrationTime), 1);
                // The still bar only appears once the child is in place and the count is running.
                bool counting = Calibration > 0;
                if (guideBar.gameObject.activeSelf != counting) guideBar.gameObject.SetActive(counting);
                if (Present && poseCheck)
                    cue.text = !PoseFits ? Shape.Hint
                        : Holding ? $"Bagus! Tahan ya... {Mathf.CeilToInt(CalibrationTime - Calibration)}"
                        : Calibration > 0 ? "Diam lagi ya, lanjut dari tadi!" : "Bagus! Sekarang diam ya!";
                if (Present) Calibrating();
                if (Calibration >= CalibrationTime)
                {
                    Avatar?.EndStillCalibration();
                    Recorder?.Note("still_calibration_done " + ((Avatar as PoseAvatar3D)?.CalibrationSummary ?? ""));
                    if (Recorder != null && Avatar is PoseAvatar3D a3) Recorder.Note("calibration_sigma " + a3.CalibrationMatrices());
                    Calibrated();
                    guide.gameObject.SetActive(false); countdown.gameObject.SetActive(true); cue.text = Instruction; PlaceCue(false);
                    Sensor.Ignore = HandsAndFeetOnly ? BodyZone : default;
                    State = Phase.Ready; clock = 3.5f;
                }
                return;
            }
            if (State == Phase.Ready)
            {
                if (PlayMusic) MotionSfx.WantMusic();
                // A tick on 3, 2, 1 and a higher note on "Mulai!".
                string shown = countdown.text;
                clock -= dt; countdown.text = clock > 1 ? ((int)clock).ToString() : "Mulai!";
                if (countdown.text != shown) MotionSfx.Play(clock > 1 ? Sfx.Tick : Sfx.Go);
                if (clock <= 0) { countdown.gameObject.SetActive(false); State = Phase.Play; clock = RoundTime; Sensor.Clear(); Recorder?.Note("play_start"); }
                return;
            }
            if (State != Phase.Play) return;
            if (PlayMusic) MotionSfx.WantMusic();
            clock = ClockAfter(clock, dt); timerFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(clock / RoundTime), 1);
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
            State = Phase.Done; cue.text = ""; MotionSfx.Play(Sfx.Win);
            Recorder?.Note("finish score=" + Score);
            Avatar?.SetExpression(AvatarExpression.Happy, 5f);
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

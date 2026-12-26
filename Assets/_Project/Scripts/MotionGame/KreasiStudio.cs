using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Senam Kreasi screens, opened from the Game Editor, for teachers and parents (docs/53):
    // 1. the list of senam (built-in examples and saved ones): play, change, delete, or make a new one;
    // 2. the editor, laid out like a video editor: the moves to pick from, a preview that plays and can be
    //    scrubbed, an inspector for the chosen clip (length, transition, speed, mirror, pause after it), and a
    //    timeline with a time ruler and a playhead. A clip is as wide as it lasts. Tap a move to add it, or drag
    //    it onto the timeline; drag the chosen clip to move it; drag a clip's right edge to change its length;
    //    drag on the ruler to scrub. No coordinates and no video.
    public sealed class KreasiStudio : MonoBehaviour
    {
        public const string Title = "Senam Kreasi", Background = "bg-star";
        public const int BeatStep = 2, TempoStep = 10;
        public const float FadeStep = .1f;
        // Timeline zoom: pixels per second.
        public static readonly float[] Zooms = { 24, 36, 54, 80, 120 };
        const float RulerHeight = 30, ClipBottom = 6, ClipTop = RulerHeight + 6;
        static readonly Color Sheet = new Color(1, .98f, .92f, .94f), Block = new Color(.93f, .87f, .74f), Picked = new Color(1, .8f, .35f), Playing = new Color(.6f, .9f, .55f);
        static readonly Color PauseTint = new Color(.2f, .14f, .06f, .16f), EdgeColor = new Color(.44f, .26f, .12f, .85f);
        static readonly Color Head = new Color(.86f, .18f, .16f), RulerColor = new Color(.88f, .8f, .64f), Marker = new Color(.95f, .55f, .1f);
        static readonly Color FigureInk = new Color32(84, 52, 26, 255), FigureBright = new Color(.9f, .45f, .1f);
        Action closed;
        RectTransform root, screen;
        public KreasiGame Current { get; private set; }
        public List<KreasiRoutine> Listed { get; private set; }
        // The senam on the editor screen (null on the list).
        public KreasiRoutine Editing { get; private set; }
        public int Selected { get; private set; } = -1;
        public bool Dirty { get; private set; }
        // The preview is playing (it can also stand still at PreviewTime).
        public bool Previewing { get; private set; }
        public float PreviewTime { get; private set; }
        public KreasiTimeline Line { get; private set; }
        public float PixelsPerSecond => Zooms[zoom];
        public string Status => status != null ? status.text : "";
        public string PreviewLabel => previewText != null ? previewText.text : "";
        int zoom = 2;
        float stopAt = -1;
        readonly Vector2[] pose = new Vector2[KreasiPose.Joints];
        readonly HashSet<string> confirming = new HashSet<string>();

        // Editor parts.
        Text status, tempoText, totalText, previewText, clockText, playText;
        IntroIcon playIcon;
        KreasiFigure previewFigure;
        RectTransform track, clipLayer, viewport, playhead, marker, ghost;
        ScrollRect timelineScroll;
        KreasiRuler ruler;
        readonly List<Text> rulerLabels = new List<Text>();
        sealed class Clip
        {
            public RectTransform root, content, pause, edge, badge;
            public Image body;
            public Text name, info, badgeText;
        }
        readonly List<Clip> clips = new List<Clip>();
        // Inspector.
        RectTransform inspectorRows;
        Text hint, clipTitle, clipInfo, beatsText, fadeText, pauseText, mirrorText;
        readonly Button[] transitionButtons = new Button[3], speedButtons = new Button[3];
        Button fadeLess, fadeMore, mirrorButton;
        // Dragging: a clip being moved, a clip's edge being pulled, a move from the list.
        int moving = -1, resizing = -1, insertAt = -1;
        float grab;
        string dropping;
        Vector2 pointer;

        public static KreasiStudio Open(Transform parent, Action onClosed)
        {
            var studio = new GameObject(Title).AddComponent<KreasiStudio>(); studio.transform.SetParent(parent, false); studio.closed = onClosed;
            studio.root = MotionUi.Canvas(studio.transform, Title, 42);
            var back = MotionUi.Picture(studio.root, "Background", Background); back.preserveAspect = false; back.raycastTarget = true; UiKit.Anchor(back.rectTransform, 0, 0, 1, 1);
            var dim = UiKit.Panel("Dim", studio.root, new Color(.05f, .12f, .08f, .5f)); UiKit.Anchor(dim, 0, 0, 1, 1);
            studio.ShowList();
            return studio;
        }
        public void Close() { closed?.Invoke(); Destroy(gameObject); }

        RectTransform NewScreen(string name)
        {
            if (screen != null) { screen.gameObject.SetActive(false); Destroy(screen.gameObject); }
            screen = UiKit.Rect(name, root); UiKit.Anchor(screen, 0, 0, 1, 1);
            Previewing = false; Line = null; status = null; previewFigure = null; track = null; clips.Clear(); rulerLabels.Clear(); confirming.Clear();
            moving = resizing = -1; dropping = null; ghost = null; stopAt = -1;
            return screen;
        }
        static Text Label(Transform parent, string text, int size, float x0, float y0, float x1, float y1, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
        {
            var t = UiKit.Label(parent, text, size, color ?? UiKit.Ink); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            // Best fit down to a small size: a label that does not fit even at the smallest size is left out
            // by Unity, which showed blank buttons and labels on some window sizes.
            t.alignment = align; t.resizeTextForBestFit = true; t.resizeTextMinSize = Mathf.Min(8, size); t.resizeTextMaxSize = size;
            return t;
        }
        // height: the button's height in pixels, which sizes its icon; by default from its share of the screen
        // (right for buttons on the screen itself, too big for buttons inside a panel).
        static Button Button(Transform parent, string text, Action action, float x0, float y0, float x1, float y1, bool primary = false, string icon = null, float height = 0)
        {
            var b = UiKit.Button(parent, text, action, primary, height > 0 ? height : (y1 - y0) * 900 * .8f, icon); UiKit.Anchor((RectTransform)b.transform, x0, y0, x1, y1);
            // A label that does not fit at the smallest size is left out by Unity (the button showed blank on
            // some window sizes): shrink further and pad less, so it always fits. - and + are drawn big.
            var label = b.GetComponentInChildren<Text>();
            label.resizeTextMinSize = 8;
            label.rectTransform.offsetMin = new Vector2(label.rectTransform.offsetMin.x, 2); label.rectTransform.offsetMax = new Vector2(label.rectTransform.offsetMax.x, -2);
            if (text.Length == 1) label.resizeTextMaxSize = 34;
            return b;
        }
        static RectTransform Box(string name, Transform parent, Color color, float x0, float y0, float x1, float y1)
        {
            var r = UiKit.Panel(name, parent, color); UiKit.Anchor(r, x0, y0, x1, y1); return r;
        }
        // A plain coloured rectangle.
        static RectTransform Bar(string name, Transform parent, Color color, bool raycast = false)
        {
            var r = UiKit.Rect(name, parent); var image = r.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = raycast; return r;
        }
        static KreasiFigure Icon(Transform parent, KreasiMove move, Color color)
        {
            var f = KreasiFigure.Create(parent, "Figure", color, .16f); f.highlight = FigureBright;
            if (move != null) f.SetPose(move.Icon.pose, move.Icon.active); else f.SetPose(KreasiPose.Standing);
            return f;
        }
        // A rectangle from x to x + width (pixels from the parent's left edge), stretched over the parent's
        // height less bottom and top.
        static void PlaceX(RectTransform r, float x, float width, float bottom, float top)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, .5f);
            r.offsetMin = new Vector2(x, bottom); r.offsetMax = new Vector2(x + Mathf.Max(0, width), -top);
        }
        static void SetOn(Button b, bool on) { b.image.sprite = UiKit.Sprite(on ? UiKit.Skin.Leaf : UiKit.Skin.Wood); }
        static string Info(KreasiRoutine r) => $"{r.blocks.Count} gerakan  ·  {KreasiRoutine.Clock(new KreasiTimeline(r).Duration)}  ·  tempo {r.bpm}";
        static string Seconds(float s) => s.ToString("0.0") + " dtk";
        static string Clock(float s) { s = Mathf.Max(0, s); return $"{(int)s / 60}:{s % 60:00.0}"; }
        static string NameOf(KreasiBlock b) => b.Move != null ? b.Move.name : b.move;

        // 1. List of senam.
        public void ShowList()
        {
            var s = NewScreen("List"); Editing = null; Selected = -1; Dirty = false;
            var banner = UiKit.Banner(s, Title, 46); UiKit.Anchor((RectTransform)banner.transform.parent, .32f, .83f, .68f, .95f);
            Label(s, "Pilih senam untuk dimainkan, atau buat senam sendiri dari gerakan yang tersedia.", 24, .15f, .77f, .85f, .83f, color: Color.white);
            var card = UiKit.Panel("Senam", s, UiKit.Paper); UiKit.Anchor(card, .15f, .16f, .85f, .76f);
            var content = UiKit.Scroll(card);
            Listed = KreasiLibrary.All();
            foreach (var r in Listed) Row(content, r);
            Button(s, "Buat senam baru", () => Edit(new KreasiRoutine()), .35f, .04f, .65f, .13f, true, "check");
            MotionUi.Close(s, Close);
        }
        void Row(RectTransform content, KreasiRoutine r)
        {
            var row = UiKit.Panel("Senam " + r.name, content, new Color(.97f, .92f, .8f));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 96;
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 8, 8); layout.spacing = 12; layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;
            var holder = UiKit.Rect("Icon", row); holder.gameObject.AddComponent<LayoutElement>().preferredWidth = 64;
            var icon = Icon(holder, r.blocks.Count > 0 ? r.blocks[0].Move : null, FigureInk); UiKit.Anchor(icon.rectTransform, 0, 0, 1, 1);
            var text = UiKit.Rect("Text", row); var grow = text.gameObject.AddComponent<LayoutElement>(); grow.flexibleWidth = 1; grow.minWidth = 200;
            var name = Label(text, r.name, 28, 0, .45f, 1, 1, TextAnchor.MiddleLeft); name.font = UiKit.Bold;
            Label(text, (r.IsExample ? "Contoh  ·  " : "") + Info(r), 19, 0, 0, 1, .45f, TextAnchor.MiddleLeft, new Color(.45f, .33f, .2f));
            Wide(UiKit.Button(row, "Mainkan", () => Play(r), true, 64, "play"), 180);
            Wide(UiKit.Button(row, "Ubah", () => Edit(r.Copy()), false, 64), 120);
            if (r.IsExample) return;
            Button delete = null;
            delete = Wide(UiKit.Button(row, "Hapus", () =>
            {
                // Deleting asks once more: the first tap only changes the button.
                if (confirming.Add(r.id)) { delete.GetComponentInChildren<Text>().text = "Yakin?"; return; }
                KreasiLibrary.Delete(r); ShowList();
            }, false, 64), 120);
        }
        static Button Wide(Button b, float width) { b.GetComponent<LayoutElement>().preferredWidth = width; return b; }

        // 2. Editor.
        public void Edit(KreasiRoutine r)
        {
            var s = NewScreen("Editor"); Editing = r; r.blocks ??= new List<KreasiBlock>(); Selected = r.blocks.Count - 1; Dirty = false; PreviewTime = 0;
            // Top bar: back, name, tempo, save, play.
            Button(s, "Kembali", ShowList, .01f, .895f, .115f, .975f, false, "previous");
            var name = UiKit.Input(s, "Nama senam"); UiKit.Anchor((RectTransform)name.transform, .125f, .895f, .4f, .975f);
            name.text = r.name; name.onValueChanged.AddListener(v => { Editing.name = v; Changed(false); });
            var tempo = Box("Tempo", s, Sheet, .41f, .895f, .7f, .975f);
            Label(tempo, "Tempo", 22, .02f, 0, .22f, 1);
            Button(tempo, "-", () => ChangeTempo(-TempoStep), .23f, .1f, .35f, .9f);
            tempoText = Label(tempo, "", 22, .36f, 0, .86f, 1);
            Button(tempo, "+", () => ChangeTempo(TempoStep), .87f, .1f, .99f, .9f);
            status = Label(s, "", 18, .705f, .895f, .8f, .975f, color: Color.white);
            Button(s, "Simpan", () => Save(), .805f, .895f, .895f, .975f, false, "check");
            Button(s, "Mainkan", PlayEditing, .9f, .895f, .99f, .975f, true, "play");
            BuildPalette(s);
            BuildPreview(s);
            BuildInspector(s);
            BuildTimeline(s);
            Refresh();
            if (Selected >= 0) PreviewTime = Line.ShowTime(Selected);
        }

        // Moves to pick from: tap to add after the chosen clip, or drag onto the timeline.
        void BuildPalette(RectTransform s)
        {
            var palette = Box("Moves", s, Sheet, .01f, .42f, .3f, .88f);
            var title = Label(palette, "Gerakan", 22, .04f, .9f, .4f, .99f, TextAnchor.MiddleLeft); title.font = UiKit.Bold;
            Label(palette, "ketuk, atau seret ke timeline", 16, .4f, .9f, .96f, .99f, TextAnchor.MiddleRight, new Color(.45f, .33f, .2f));
            var frame = UiKit.Rect("Scroll", palette); UiKit.Anchor(frame, 0, 0, 1, .9f, 6); frame.offsetMax = new Vector2(-20, -2);
            var view = UiKit.Rect("Viewport", frame); UiKit.Anchor(view, 0, 0, 1, 1); view.gameObject.AddComponent<RectMask2D>();
            view.gameObject.AddComponent<Image>().color = Color.clear;
            var grid = UiKit.Rect("Grid", view); grid.anchorMin = new Vector2(0, 1); grid.anchorMax = Vector2.one; grid.pivot = new Vector2(.5f, 1); grid.offsetMin = grid.offsetMax = Vector2.zero;
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(118, 92); g.spacing = new Vector2(6, 6); g.padding = new RectOffset(2, 2, 2, 2);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 3; g.childAlignment = TextAnchor.UpperCenter;
            grid.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = frame.gameObject.AddComponent<ScrollRect>(); scroll.viewport = view; scroll.content = grid; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 34;
            scroll.verticalScrollbar = ScrollBar(palette, UnityEngine.UI.Scrollbar.Direction.BottomToTop, 1, 0, 1, .9f);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            foreach (var move in KreasiMoves.All) MoveButton(grid, move);
        }
        static UnityEngine.UI.Scrollbar ScrollBar(Transform parent, UnityEngine.UI.Scrollbar.Direction direction, float x0, float y0, float x1, float y1)
        {
            var go = DefaultControls.CreateScrollbar(new DefaultControls.Resources()); go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform; var bar = go.GetComponent<UnityEngine.UI.Scrollbar>(); bar.direction = direction;
            bool vertical = direction == UnityEngine.UI.Scrollbar.Direction.BottomToTop;
            // A thin bar along the right side (vertical) or the bottom (horizontal) of the given area.
            r.anchorMin = new Vector2(x0, y0); r.anchorMax = vertical ? new Vector2(x1, y1) : new Vector2(x1, y0);
            r.offsetMin = vertical ? new Vector2(-18, 8) : new Vector2(10, 6); r.offsetMax = vertical ? new Vector2(-4, -6) : new Vector2(-10, 20);
            go.GetComponent<Image>().color = new Color(.3f, .2f, .1f, .15f);
            bar.handleRect.GetComponent<Image>().color = new Color(.44f, .26f, .12f, .7f);
            return bar;
        }
        void MoveButton(Transform grid, KreasiMove move)
        {
            var r = UiKit.Panel("Move " + move.id, grid, new Color(1, 1, 1, .96f));
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = r.GetComponent<Image>(); b.onClick.AddListener(() => AddMove(move.id));
            var f = Icon(r, move, FigureInk); UiKit.Anchor(f.rectTransform, 0, .3f, 1, 1, 4);
            Label(r, move.name, 16, .03f, 0, .97f, .32f);
            var drag = r.gameObject.AddComponent<KreasiDrag>();
            drag.begin = e => { dropping = move.id; pointer = e.position; MakeGhost(move); };
            drag.drag = e => { pointer = e.position; DragGhost(e); };
            drag.end = e => { pointer = e.position; DropMove(e); };
        }

        // Preview: the guide figure at the playhead; plays the senam or stands at the scrubbed time.
        void BuildPreview(RectTransform s)
        {
            var view = Box("Preview", s, new Color(.08f, .16f, .12f, .8f), .31f, .42f, .6f, .88f);
            Label(view, "Pratinjau", 22, 0, .9f, 1, 1, color: Color.white);
            previewFigure = KreasiFigure.Create(view, "Figure", new Color(1, .95f, .85f), .14f); UiKit.Anchor(previewFigure.rectTransform, .05f, .24f, .95f, .9f);
            previewText = Label(view, "", 20, .02f, .155f, .98f, .235f, color: Color.white);
            Button(view, "Awal", () => Scrub(0), .03f, .02f, .3f, .14f, false, "previous", 44);
            var play = Button(view, "Putar", TogglePreview, .32f, .02f, .68f, .14f, true, "play", 44);
            playText = play.GetComponentInChildren<Text>(); playIcon = play.GetComponentInChildren<IntroIcon>();
            clockText = Label(view, "", 19, .69f, .02f, .99f, .14f, color: Color.white);
        }

        // Inspector: everything about the chosen clip.
        void BuildInspector(RectTransform s)
        {
            var panel = Box("Inspector", s, Sheet, .61f, .42f, .99f, .88f);
            hint = Label(panel, "Pilih klip di timeline untuk mengatur durasi, transisi, kecepatan, cermin, dan jeda.\n\nKetuk klip untuk memilih, seret klip terpilih untuk memindah, tarik ujung kanannya untuk mengubah durasi.", 20, .06f, .1f, .94f, .9f);
            inspectorRows = UiKit.Rect("Rows", panel); UiKit.Anchor(inspectorRows, 0, 0, 1, 1, 6);
            const int Rows = 9; const float H = 1f / Rows;
            RectTransform Row(int k) { var r = UiKit.Rect("Row " + k, inspectorRows); UiKit.Anchor(r, .02f, 1 - (k + 1) * H, .98f, 1 - k * H); return r; }
            Text Name(RectTransform row, string text) => Label(row, text, 19, .01f, 0, .3f, 1, TextAnchor.MiddleLeft);
            const float BH = 34;
            clipTitle = Label(Row(0), "", 24, .01f, 0, .99f, 1, TextAnchor.MiddleLeft); clipTitle.font = UiKit.Bold;
            clipInfo = Label(Row(1), "", 18, .01f, 0, .99f, 1, TextAnchor.MiddleLeft, new Color(.45f, .33f, .2f));
            var row = Row(2); Name(row, "Durasi");
            Button(row, "-", () => ChangeBeats(-BeatStep), .31f, .1f, .41f, .9f, height: BH);
            beatsText = Label(row, "", 19, .42f, 0, .86f, 1);
            Button(row, "+", () => ChangeBeats(BeatStep), .87f, .1f, .97f, .9f, height: BH);
            row = Row(3); Name(row, "Transisi masuk");
            for (int k = 0; k < 3; k++) { int kind = k; transitionButtons[k] = Button(row, KreasiBlock.TransitionNames[k], () => SetTransition(kind), .31f + k * .222f, .1f, .52f + k * .222f, .9f, height: BH); }
            row = Row(4); Name(row, "Lama transisi");
            fadeLess = Button(row, "-", () => ChangeFade(-1), .31f, .1f, .41f, .9f, height: BH);
            fadeText = Label(row, "", 19, .42f, 0, .86f, 1);
            fadeMore = Button(row, "+", () => ChangeFade(1), .87f, .1f, .97f, .9f, height: BH);
            row = Row(5); Name(row, "Kecepatan");
            for (int k = 0; k < 3; k++) { int speed = k - 1; speedButtons[k] = Button(row, KreasiBlock.SpeedNames[k], () => SetSpeed(speed), .31f + k * .222f, .1f, .52f + k * .222f, .9f, height: BH); }
            row = Row(6); Name(row, "Cermin");
            mirrorButton = Button(row, "", ToggleMirror, .31f, .1f, .97f, .9f, height: BH); mirrorText = mirrorButton.GetComponentInChildren<Text>();
            row = Row(7); Name(row, "Jeda setelahnya");
            Button(row, "-", () => ChangePause(-1), .31f, .1f, .41f, .9f, height: BH);
            pauseText = Label(row, "", 19, .42f, 0, .86f, 1);
            Button(row, "+", () => ChangePause(1), .87f, .1f, .97f, .9f, height: BH);
            row = Row(8);
            Button(row, "Kiri", () => MoveSelected(-1), .01f, .08f, .24f, .92f, false, "previous", BH);
            Button(row, "Kanan", () => MoveSelected(1), .26f, .08f, .49f, .92f, false, "next", BH);
            Button(row, "Salin", DuplicateSelected, .51f, .08f, .74f, .92f, height: BH);
            Button(row, "Hapus", RemoveSelected, .76f, .08f, .99f, .92f, false, "close", BH);
        }

        // Timeline: ruler, clips (width = time), transitions between them, the playhead.
        void BuildTimeline(RectTransform s)
        {
            var box = Box("Timeline", s, Sheet, .01f, .02f, .99f, .405f);
            var title = Label(box, "Timeline", 22, .015f, .86f, .15f, .99f, TextAnchor.MiddleLeft); title.font = UiKit.Bold;
            totalText = Label(box, "", 19, .15f, .86f, .66f, .99f, TextAnchor.MiddleLeft);
            Label(box, "Zoom", 19, .79f, .86f, .87f, .99f);
            Button(box, "-", () => Zoom(-1), .87f, .875f, .92f, .985f, height: 34);
            Button(box, "+", () => Zoom(1), .93f, .875f, .98f, .985f, height: 34);
            var frame = UiKit.Rect("Scroll", box); UiKit.Anchor(frame, 0, .1f, 1, .86f, 8);
            viewport = UiKit.Rect("Viewport", frame); UiKit.Anchor(viewport, 0, 0, 1, 1); viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = new Color(.3f, .2f, .1f, .06f);
            track = UiKit.Rect("Content", viewport); track.anchorMin = Vector2.zero; track.anchorMax = new Vector2(0, 1); track.pivot = new Vector2(0, .5f);
            track.offsetMin = track.offsetMax = Vector2.zero;
            ruler = UiKit.Rect("Ruler", track).gameObject.AddComponent<KreasiRuler>(); ruler.color = RulerColor;
            var rr = ruler.rectTransform; rr.anchorMin = new Vector2(0, 1); rr.anchorMax = Vector2.one; rr.pivot = new Vector2(0, 1); rr.offsetMin = new Vector2(0, -RulerHeight); rr.offsetMax = Vector2.zero;
            var scrub = ruler.gameObject.AddComponent<KreasiDrag>();
            scrub.down = e => Scrub(TrackX(e) / PixelsPerSecond); scrub.drag = e => Scrub(TrackX(e) / PixelsPerSecond);
            clipLayer = UiKit.Rect("Clips", track); UiKit.Anchor(clipLayer, 0, 0, 1, 1);
            marker = Bar("Insert", track, Marker); marker.gameObject.SetActive(false);
            playhead = Bar("Playhead", track, Head);
            var knob = Bar("Knob", playhead, Head); knob.anchorMin = knob.anchorMax = new Vector2(.5f, 1); knob.pivot = new Vector2(.5f, 1); knob.sizeDelta = new Vector2(16, 16);
            timelineScroll = frame.gameObject.AddComponent<ScrollRect>(); timelineScroll.viewport = viewport; timelineScroll.content = track;
            timelineScroll.horizontal = true; timelineScroll.vertical = false; timelineScroll.movementType = ScrollRect.MovementType.Clamped; timelineScroll.scrollSensitivity = 34;
            timelineScroll.horizontalScrollbar = ScrollBar(box, UnityEngine.UI.Scrollbar.Direction.LeftToRight, 0, 0, 1, .1f);
            timelineScroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }
        // Pointer position in pixels from the start of the timeline.
        float TrackX(PointerEventData e) => TrackX(e.position, e.pressEventCamera);
        float TrackX(Vector2 screen, Camera cam = null)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(track, screen, cam, out var p); return p.x;
        }

        void MakeClip(int i)
        {
            var block = Editing.blocks[i];
            var c = new Clip();
            c.root = UiKit.Panel("Block " + (i + 1), clipLayer, Block); c.body = c.root.GetComponent<Image>();
            c.pause = UiKit.Panel("Pause", c.root, PauseTint); c.pause.GetComponent<Image>().raycastTarget = false;
            Label(c.pause, "jeda", 14, 0, 0, 1, 1, color: new Color(.3f, .2f, .1f));
            c.content = UiKit.Rect("Content", c.root);
            c.name = Label(c.content, "", 15, 0, .78f, 1, 1); c.name.rectTransform.offsetMin = new Vector2(6, 0); c.name.rectTransform.offsetMax = new Vector2(-14, -2);
            var f = Icon(c.content, block.Move, FigureInk); UiKit.Anchor(f.rectTransform, 0, .2f, 1, .78f, 2); f.rectTransform.offsetMax = new Vector2(-14, -2);
            c.info = Label(c.content, "", 14, 0, 0, 1, .2f); c.info.rectTransform.offsetMax = new Vector2(-14, 0);
            c.edge = Bar("Edge", c.root, EdgeColor, true);
            c.edge.anchorMin = new Vector2(1, 0); c.edge.anchorMax = Vector2.one; c.edge.pivot = new Vector2(1, .5f); c.edge.offsetMin = new Vector2(-12, 8); c.edge.offsetMax = new Vector2(-2, -8);
            int index = i;
            var body = c.root.gameObject.AddComponent<KreasiDrag>();
            body.pass = timelineScroll;
            // Only the chosen clip is moved by dragging; dragging any other clip scrolls the timeline.
            body.take = e => index == Selected;
            body.click = e => Select(index);
            body.begin = e => BeginMove(index, e); body.drag = e => DragMove(e); body.end = e => EndMove(e);
            var edge = c.edge.gameObject.AddComponent<KreasiDrag>();
            edge.begin = e => { resizing = index; StopPreview(); Selected = index; UpdateInspector(); };
            edge.drag = e => Resize(index, TrackX(e));
            edge.end = e => { resizing = -1; Changed(); };
            clips.Add(c);
        }
        void MakeBadge(int i)
        {
            var c = clips[i];
            c.badge = UiKit.Disc("Transition " + (i + 1), clipLayer); c.badge.sizeDelta = new Vector2(30, 30);
            c.badge.anchorMin = c.badge.anchorMax = new Vector2(0, .5f); c.badge.pivot = new Vector2(.5f, .5f);
            c.badgeText = Label(c.badge, "", 16, 0, 0, 1, 1, color: Color.white); c.badgeText.font = UiKit.Bold;
            c.badgeText.gameObject.AddComponent<Outline>().effectColor = new Color(.25f, .14f, .05f, .8f);
            int index = i;
            var b = c.badge.gameObject.AddComponent<Button>(); b.targetGraphic = c.badge.GetComponent<Image>();
            // Tapping a transition chooses its clip and tries the next kind.
            b.onClick.AddListener(() => { Select(index); SetTransition((Editing.blocks[index].transition + 1) % 3); });
        }

        void Changed(bool redraw = true)
        {
            Dirty = true; if (status != null) status.text = "Belum disimpan";
            if (redraw) Refresh();
        }
        // Builds the clips again and lays everything out.
        void Refresh()
        {
            if (Editing == null || track == null) return;
            StopPreview();
            tempoText.text = $"{Editing.bpm} ({(Editing.bpm < 80 ? "lambat" : Editing.bpm <= 100 ? "sedang" : "cepat")})";
            foreach (Transform child in clipLayer) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            clips.Clear();
            for (int i = 0; i < Editing.blocks.Count; i++) MakeClip(i);
            for (int i = 0; i < Editing.blocks.Count; i++) MakeBadge(i);
            Relayout();
            UpdateInspector();
        }
        // Places the clips for the current timing (also while an edge is dragged, without building them again).
        void Relayout()
        {
            Line = new KreasiTimeline(Editing);
            PreviewTime = Mathf.Clamp(PreviewTime, 0, Line.Duration);
            float pps = PixelsPerSecond;
            totalText.text = Editing.blocks.Count == 0 ? "Belum ada gerakan. Ketuk gerakan di kiri atas." : $"{Editing.blocks.Count} klip  ·  {KreasiRoutine.Clock(Line.Duration)}";
            track.sizeDelta = new Vector2(Mathf.Max((Line.Duration + 2) * pps, viewport.rect.width), 0);
            ruler.Set(pps, Line.Duration + 2);
            int step = KreasiRuler.LabelStep(pps), labels = 0;
            for (int t = 0; t <= Line.Duration + 2; t += step)
            {
                if (labels == rulerLabels.Count)
                {
                    var l = Label(ruler.transform, "", 14, 0, 0, 0, 0, TextAnchor.UpperLeft); l.resizeTextForBestFit = false;
                    var lr = l.rectTransform; lr.anchorMin = lr.anchorMax = new Vector2(0, 1); lr.pivot = new Vector2(0, 1); lr.sizeDelta = new Vector2(50, 18);
                    rulerLabels.Add(l);
                }
                var label = rulerLabels[labels++]; label.gameObject.SetActive(true);
                label.text = $"{t / 60}:{t % 60:00}"; label.rectTransform.anchoredPosition = new Vector2(t * pps + 3, -1);
            }
            for (int i = labels; i < rulerLabels.Count; i++) rulerLabels[i].gameObject.SetActive(false);
            for (int i = 0; i < clips.Count; i++)
            {
                var c = clips[i]; var block = Editing.blocks[i];
                float x = Line.BlockStarts[i] * pps, moveWidth = (Line.MoveEnds[i] - Line.BlockStarts[i]) * pps, width = (Line.BlockStarts[i + 1] - Line.BlockStarts[i]) * pps;
                if (i != moving) PlaceX(c.root, x + 1, width - 2, ClipBottom, ClipTop);
                PlaceX(c.content, 0, moveWidth - 2, 0, 0);
                c.pause.gameObject.SetActive(width - moveWidth > 1);
                PlaceX(c.pause, moveWidth - 1, width - moveWidth - 1, 4, 4);
                c.name.text = $"{i + 1}. {NameOf(block)}";
                c.info.text = $"{block.beats} ktk" + (block.speed != 0 ? (block.speed > 0 ? "  ×2" : "  ×½") : "") + (block.mirror ? "  cermin" : "");
                if (c.badge != null)
                {
                    c.badge.anchoredPosition = new Vector2(x, -(ClipTop - ClipBottom) * .5f - 26);
                    // H(alus) on green, C(epat) on gold, L(angsung) on wood: the initials of the inspector's buttons.
                    c.badgeText.text = KreasiBlock.TransitionNames[Mathf.Clamp(block.transition, 0, 2)].Substring(0, 1);
                    c.badge.GetComponent<Image>().sprite = UiKit.Sprite(block.transition == KreasiBlock.Cut ? UiKit.Skin.Wood : block.transition == KreasiBlock.Quick ? UiKit.Skin.Gold : UiKit.Skin.Leaf);
                }
            }
            PlacePlayhead();
        }
        void PlacePlayhead()
        {
            if (playhead == null || Line == null) return;
            float x = PreviewTime * PixelsPerSecond;
            playhead.anchorMin = Vector2.zero; playhead.anchorMax = new Vector2(0, 1); playhead.pivot = new Vector2(.5f, .5f);
            playhead.offsetMin = new Vector2(x - 1.5f, 0); playhead.offsetMax = new Vector2(x + 1.5f, 0);
            playhead.SetAsLastSibling();
        }
        void UpdateInspector()
        {
            if (inspectorRows == null || Editing == null) return;
            bool has = Selected >= 0 && Selected < Editing.blocks.Count && Line != null;
            inspectorRows.gameObject.SetActive(has); hint.gameObject.SetActive(!has);
            if (!has) return;
            var block = Editing.blocks[Selected]; var move = block.Move;
            bool hold = move != null && move.hold;
            float start = Line.BlockStarts[Selected], length = Line.MoveEnds[Selected] - start, pause = Line.BlockStarts[Selected + 1] - Line.MoveEnds[Selected];
            clipTitle.text = $"{Selected + 1}. {NameOf(block)}";
            clipInfo.text = $"Mulai {Clock(start)}  ·  {Seconds(length)}" + (pause > 0 ? $"  ·  jeda {Seconds(pause)}" : "");
            beatsText.text = $"{block.beats} ketukan ({Seconds(length)})";
            for (int k = 0; k < 3; k++) SetOn(transitionButtons[k], block.transition == k);
            bool cut = block.transition == KreasiBlock.Cut;
            fadeText.text = cut ? "langsung, tanpa transisi" : Seconds(block.FadeSeconds);
            fadeLess.interactable = fadeMore.interactable = !cut;
            for (int k = 0; k < 3; k++) { SetOn(speedButtons[k], block.speed == k - 1); speedButtons[k].interactable = !hold; }
            SetOn(mirrorButton, block.mirror);
            mirrorText.text = block.mirror ? "Ya: kanan dan kiri ditukar" : "Tidak";
            pauseText.text = block.pause <= 0 ? "tanpa jeda" : $"{block.pause:0} detik";
        }

        // Dragging the chosen clip along the timeline: it follows the pointer, a bar shows where it will go.
        void BeginMove(int index, PointerEventData e)
        {
            StopPreview(); moving = index; pointer = e.position;
            var c = clips[index]; c.root.SetAsLastSibling();
            grab = TrackX(e) - c.root.offsetMin.x;
            marker.gameObject.SetActive(true); DragMove(e);
        }
        void DragMove(PointerEventData e)
        {
            if (moving < 0) return;
            pointer = e.position;
            var c = clips[moving]; float width = c.root.offsetMax.x - c.root.offsetMin.x, x = TrackX(e) - grab;
            PlaceX(c.root, x, width, ClipBottom - 4, ClipTop - 4);
            insertAt = InsertIndex((x + width * .5f) / PixelsPerSecond, moving);
            ShowMarker(insertAt, moving);
        }
        void EndMove(PointerEventData e)
        {
            if (moving < 0) return;
            int from = moving; moving = -1; marker.gameObject.SetActive(false);
            MoveBlock(from, insertAt);
        }
        // Where a clip centred at this time goes, counted among the clips without the one left out.
        int InsertIndex(float time, int leaveOut)
        {
            int at = 0;
            for (int i = 0; i < Editing.blocks.Count; i++)
                if (i != leaveOut && (Line.BlockStarts[i] + Line.BlockStarts[i + 1]) * .5f < time) at++;
            return at;
        }
        void ShowMarker(int at, int leaveOut)
        {
            float time = KreasiTimeline.Lead; int seen = 0;
            for (int i = 0; i < Editing.blocks.Count; i++)
            {
                if (i == leaveOut) continue;
                if (seen == at) { time = Line.BlockStarts[i]; break; }
                seen++; time = Line.BlockStarts[i + 1];
            }
            PlaceX(marker, time * PixelsPerSecond - 3, 6, 0, RulerHeight);
            marker.SetAsLastSibling();
        }
        // Pulling a clip's right edge: its beats follow the pointer.
        void Resize(int index, float x)
        {
            if (Line == null || index >= Editing.blocks.Count) return;
            var block = Editing.blocks[index];
            float seconds = x / PixelsPerSecond - Line.BlockStarts[index] - (Line.BlockStarts[index + 1] - Line.MoveEnds[index]);
            int beats = Mathf.Clamp(Mathf.RoundToInt(seconds / Line.Beat), KreasiRoutine.MinBeats, KreasiRoutine.MaxBeats);
            if (beats == block.beats) return;
            block.beats = beats; Dirty = true; if (status != null) status.text = "Belum disimpan";
            Relayout(); UpdateInspector();
        }
        // A move dragged from the list: a small card follows the pointer and lands where it is dropped.
        void MakeGhost(KreasiMove move)
        {
            StopPreview();
            ghost = UiKit.Panel("Ghost", root, Picked); ghost.sizeDelta = new Vector2(110, 86); ghost.anchorMin = ghost.anchorMax = new Vector2(.5f, .5f);
            ghost.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            var f = Icon(ghost, move, FigureInk); UiKit.Anchor(f.rectTransform, 0, 0, 1, 1, 6);
        }
        void DragGhost(PointerEventData e)
        {
            if (ghost == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, e.position, e.pressEventCamera, out var p); ghost.anchoredPosition = p;
            bool over = OverTimeline(e.position, e.pressEventCamera);
            marker.gameObject.SetActive(over);
            if (over) { insertAt = InsertIndex(TrackX(e) / PixelsPerSecond, -1); ShowMarker(insertAt, -1); }
        }
        void DropMove(PointerEventData e)
        {
            var id = dropping; dropping = null; marker.gameObject.SetActive(false);
            if (ghost != null) { Destroy(ghost.gameObject); ghost = null; }
            if (id != null && OverTimeline(e.position, e.pressEventCamera)) InsertMove(id, InsertIndex(TrackX(e) / PixelsPerSecond, -1));
        }
        bool OverTimeline(Vector2 screen, Camera cam) => viewport != null && RectTransformUtility.RectangleContainsScreenPoint(viewport, screen, cam);

        // Editing operations (also used by the tests).
        public void AddMove(string id) => InsertMove(id, Editing == null ? 0 : Selected >= 0 ? Selected + 1 : Editing.blocks.Count);
        public void InsertMove(string id, int at)
        {
            var move = KreasiMoves.Find(id); if (move == null || Editing == null) return;
            at = Mathf.Clamp(at, 0, Editing.blocks.Count);
            Editing.blocks.Insert(at, new KreasiBlock(id, move.defaultBeats)); Selected = at; Changed();
            PreviewTime = Line.ShowTime(at); KeepInView(Line.BlockStarts[at + 1] * PixelsPerSecond); PlacePlayhead();
        }
        public void Select(int index)
        {
            if (Editing == null || index < 0 || index >= Editing.blocks.Count) return;
            Selected = index; Refresh();
            PreviewTime = Line.ShowTime(index); PlacePlayhead();
        }
        public void SetBeats(int index, int beats)
        {
            if (Editing == null || index < 0 || index >= Editing.blocks.Count) return;
            var b = Editing.blocks[index];
            beats = Mathf.Clamp(beats, KreasiRoutine.MinBeats, KreasiRoutine.MaxBeats);
            if (beats != b.beats) { b.beats = beats; Changed(); }
        }
        public void ChangeBeats(int delta) { if (Editing != null && Selected >= 0) SetBeats(Selected, Editing.blocks[Selected].beats + delta); }
        public void MoveBlock(int from, int to)
        {
            if (Editing == null || from < 0 || from >= Editing.blocks.Count) return;
            to = Mathf.Clamp(to, 0, Editing.blocks.Count - 1);
            var b = Editing.blocks[from]; Editing.blocks.RemoveAt(from); Editing.blocks.Insert(to, b); Selected = to;
            if (from != to) Changed(); else Refresh();
            PreviewTime = Line.ShowTime(to); PlacePlayhead();
        }
        public void MoveSelected(int direction)
        {
            if (Editing == null || Selected < 0) return;
            int to = Selected + direction; if (to < 0 || to >= Editing.blocks.Count) return;
            MoveBlock(Selected, to);
        }
        public void DuplicateSelected()
        {
            if (Editing == null || Selected < 0) return;
            Editing.blocks.Insert(Selected + 1, Editing.blocks[Selected].Copy()); Selected++; Changed();
        }
        public void RemoveSelected()
        {
            if (Editing == null || Selected < 0) return;
            Editing.blocks.RemoveAt(Selected); Selected = Mathf.Min(Selected, Editing.blocks.Count - 1); Changed();
        }
        public void ChangeTempo(int delta)
        {
            if (Editing == null) return;
            int bpm = Mathf.Clamp(Editing.bpm + delta, KreasiRoutine.MinTempo, KreasiRoutine.MaxTempo);
            if (bpm != Editing.bpm) { Editing.bpm = bpm; Changed(); }
        }
        KreasiBlock Chosen => Editing != null && Selected >= 0 && Selected < Editing.blocks.Count ? Editing.blocks[Selected] : null;
        // Each clip setting is tried at once: the preview plays the part it changes.
        public void SetTransition(int kind)
        {
            var b = Chosen; if (b == null) return;
            b.transition = Mathf.Clamp(kind, KreasiBlock.Smooth, KreasiBlock.Cut); Changed(); TryTransition();
        }
        public void ChangeFade(int direction)
        {
            var b = Chosen; if (b == null || b.transition == KreasiBlock.Cut) return;
            b.fade = Mathf.Clamp(Mathf.Round((b.FadeSeconds + direction * FadeStep) * 10) / 10, KreasiBlock.MinFade, KreasiBlock.MaxFade); Changed(); TryTransition();
        }
        public void SetSpeed(int speed)
        {
            var b = Chosen; if (b == null) return;
            b.speed = Mathf.Clamp(speed, KreasiBlock.Slow, KreasiBlock.Fast); Changed();
            PlayPart(Line.BlockStarts[Selected], Line.MoveEnds[Selected]);
        }
        public void ToggleMirror()
        {
            var b = Chosen; if (b == null) return;
            b.mirror = !b.mirror; Changed();
            PreviewTime = Line.ShowTime(Selected); PlacePlayhead();
        }
        public void ChangePause(int delta)
        {
            var b = Chosen; if (b == null) return;
            // The next pause step up or down: 0, 1, 2, 3, 5, 10 ... 30 seconds.
            var steps = KreasiRoutine.PauseSteps; int at = 0;
            for (int i = 0; i < steps.Length; i++) if (steps[i] <= b.pause + 1e-3f) at = i;
            if (delta < 0 && b.pause > steps[at] + 1e-3f) at++;
            float pause = steps[Mathf.Clamp(at + Math.Sign(delta), 0, steps.Length - 1)];
            if (!Mathf.Approximately(pause, b.pause)) { b.pause = pause; Changed(); }
        }
        public void Zoom(int direction)
        {
            int z = Mathf.Clamp(zoom + direction, 0, Zooms.Length - 1);
            if (z == zoom || Editing == null) return;
            zoom = z; Relayout(); KeepInView(PreviewTime * PixelsPerSecond);
        }
        public void Scrub(float time)
        {
            if (Line == null) return;
            StopPreview(); PreviewTime = Mathf.Clamp(time, 0, Line.Duration); PlacePlayhead();
        }
        void TryTransition() { float start = Line.BlockStarts[Selected]; PlayPart(Mathf.Max(0, start - .6f), Line.ShowTime(Selected) + .5f); }
        void PlayPart(float from, float to)
        {
            if (Line == null) return;
            PreviewTime = from; stopAt = to; Previewing = true; ShowPlaying();
        }
        void StopPreview() { Previewing = false; stopAt = -1; ShowPlaying(); }
        void ShowPlaying()
        {
            if (playText != null) playText.text = Previewing ? "Jeda" : "Putar";
            if (playIcon != null) { playIcon.symbol = Previewing ? "pause" : "play"; playIcon.SetVerticesDirty(); }
        }
        // Scrolls the timeline so x (pixels from its start) is in view.
        void KeepInView(float x)
        {
            if (timelineScroll == null) return;
            Canvas.ForceUpdateCanvases();
            float view = viewport.rect.width, content = track.rect.width, left = -track.anchoredPosition.x;
            if (content <= view) return;
            if (x > left + 40 && x < left + view - 40) return;
            timelineScroll.horizontalNormalizedPosition = Mathf.Clamp01((x - view * .3f) / (content - view));
        }

        public bool Save()
        {
            if (Editing == null) return false;
            if (Editing.blocks.Count == 0) { status.text = "Tambahkan gerakan dulu"; return false; }
            bool example = Editing.IsExample;
            if (!KreasiLibrary.Save(Editing)) { status.text = "Gagal menyimpan"; return false; }
            Dirty = false; status.text = example ? "Disimpan sebagai senam baru" : "Tersimpan!";
            return true;
        }
        public void PlayEditing()
        {
            if (Editing == null) return;
            if (Editing.blocks.Count == 0) { status.text = "Tambahkan gerakan dulu"; return; }
            Play(Editing);
        }
        public void TogglePreview()
        {
            if (Editing == null || Editing.blocks.Count == 0 || Line == null) return;
            if (Previewing) { StopPreview(); return; }
            if (PreviewTime >= Line.Duration - .05f) PreviewTime = 0;
            stopAt = -1; Previewing = true; ShowPlaying();
        }
        void Update()
        {
            if (Editing == null || Line == null || previewFigure == null) return;
            if (Previewing)
            {
                PreviewTime += Time.unscaledDeltaTime;
                float end = stopAt >= 0 ? Mathf.Min(stopAt, Line.Duration) : Line.Duration;
                if (PreviewTime >= end) { PreviewTime = end; StopPreview(); }
                PlacePlayhead();
                if (moving < 0 && resizing < 0 && dropping == null) KeepInView(PreviewTime * PixelsPerSecond);
            }
            Line.PoseAt(PreviewTime, pose);
            int e = Line.EntryAt(PreviewTime), b = Line.BlockAt(PreviewTime);
            previewFigure.SetPose(pose, e >= 0 && !Line.Entries[e].pause ? Line.Entries[e].step.active : null);
            previewText.text = b < 0 ? (PreviewTime < KreasiTimeline.Lead ? "Siap-siap..." : "Selesai")
                : Line.Paused(PreviewTime, b) ? $"{b + 1}. Jeda"
                : $"{b + 1}. {NameOf(Editing.blocks[b])}   {Mathf.Min(Editing.blocks[b].beats, (int)((PreviewTime - Line.BlockStarts[b]) / Line.Beat) + 1)}/{Editing.blocks[b].beats}";
            clockText.text = $"{Clock(PreviewTime)} / {Clock(Line.Duration)}";
            for (int i = 0; i < clips.Count; i++)
            {
                clips[i].body.color = i == moving || i == Selected ? Picked : Previewing && i == b ? Playing : Block;
            }
            // Near the edges while dragging, the timeline scrolls on its own.
            if ((moving >= 0 || resizing >= 0 || dropping != null) && OverTimeline(pointer, null))
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, pointer, null, out var p);
                float w = viewport.rect.width, x = p.x - viewport.rect.xMin, speed = 0;
                if (x < 50) speed = -1; else if (x > w - 50) speed = 1;
                float range = track.rect.width - w;
                if (speed != 0 && range > 0) timelineScroll.horizontalNormalizedPosition = Mathf.Clamp01(timelineScroll.horizontalNormalizedPosition + speed * 500 * Time.unscaledDeltaTime / range);
            }
        }

        // Plays a senam; the studio comes back when the round is over.
        public void Play(KreasiRoutine r)
        {
            StopPreview();
            root.gameObject.SetActive(false);
            var host = new GameObject(r.name); host.transform.SetParent(transform, false);
            Current = host.AddComponent<KreasiGame>(); Current.Routine = r.Copy();
            Current.Begin(Background, Title, () => { Current = null; root.gameObject.SetActive(true); });
        }
    }

    // Pointer events for the editor's drags. A drag it does not take (take returns false) goes to the scroll
    // view it sits in, so the timeline still scrolls when an unchosen clip is dragged.
    public sealed class KreasiDrag : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public Action<PointerEventData> down, click, begin, drag, end;
        public Func<PointerEventData, bool> take;
        public ScrollRect pass;
        bool passing;
        public void OnPointerDown(PointerEventData e) => down?.Invoke(e);
        public void OnPointerClick(PointerEventData e) { if (!e.dragging) click?.Invoke(e); }
        public void OnInitializePotentialDrag(PointerEventData e) { if (pass != null) pass.OnInitializePotentialDrag(e); }
        public void OnBeginDrag(PointerEventData e)
        {
            passing = pass != null && take != null && !take(e);
            if (passing) pass.OnBeginDrag(e); else begin?.Invoke(e);
        }
        public void OnDrag(PointerEventData e) { if (passing) pass.OnDrag(e); else drag?.Invoke(e); }
        public void OnEndDrag(PointerEventData e) { if (passing) pass.OnEndDrag(e); else end?.Invoke(e); passing = false; }
    }

    // The timeline's time ruler: a tick every second (half second when zoomed in), a longer one at each label.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class KreasiRuler : MaskableGraphic
    {
        public Color tick = new Color(.35f, .23f, .12f);
        float pps = 54, seconds = 10;
        public static int LabelStep(float pps) => pps >= 70 ? 1 : pps >= 36 ? 2 : 5;
        public void Set(float pixelsPerSecond, float length) { pps = pixelsPerSecond; seconds = length; SetVerticesDirty(); }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = rectTransform.rect;
            Quad(vh, r.xMin, r.yMin, r.xMax, r.yMax, color);
            float step = pps >= 70 ? .5f : 1; int label = LabelStep(pps);
            for (int n = 0; n * step <= seconds + 1e-3f; n++)
            {
                float t = n * step, x = r.xMin + t * pps;
                bool whole = Mathf.Abs(t - Mathf.Round(t)) < 1e-3f, major = whole && Mathf.RoundToInt(t) % label == 0;
                float h = major ? r.height * .55f : whole ? r.height * .32f : r.height * .18f;
                Quad(vh, x - 1, r.yMin, x + 1, r.yMin + h, tick);
            }
        }
        static void Quad(VertexHelper vh, float x0, float y0, float x1, float y1, Color c)
        {
            int i = vh.currentVertCount;
            vh.AddVert(new Vector3(x0, y0), c, Vector4.zero); vh.AddVert(new Vector3(x0, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(x1, y1), c, Vector4.zero); vh.AddVert(new Vector3(x1, y0), c, Vector4.zero);
            vh.AddTriangle(i, i + 1, i + 2); vh.AddTriangle(i, i + 2, i + 3);
        }
    }
}

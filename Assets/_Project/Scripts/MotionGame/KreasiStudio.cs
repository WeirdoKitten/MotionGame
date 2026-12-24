using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Senam Kreasi screens, opened from the mission menu, for teachers and parents (docs/53):
    // 1. the list of senam (built-in examples and saved ones): play, change, delete, or make a new one;
    // 2. the editor: tap a move to add it, set its beats, move it along the row, set the tempo, watch the
    //    guide figure do the whole senam, save it, play it. No coordinates and no video.
    public sealed class KreasiStudio : MonoBehaviour
    {
        public const string Title = "Senam Kreasi", Background = "bg-star";
        public const int BeatStep = 2, TempoStep = 10;
        static readonly Color Sheet = new Color(1, .98f, .92f, .94f), Block = new Color(.93f, .87f, .74f), Picked = new Color(1, .8f, .35f), Playing = new Color(.6f, .9f, .55f);
        static readonly Color FigureInk = new Color32(84, 52, 26, 255), FigureBright = new Color(.9f, .45f, .1f);
        Action closed;
        RectTransform root, screen;
        public KreasiGame Current { get; private set; }
        public List<KreasiRoutine> Listed { get; private set; }
        // The senam on the editor screen (null on the list).
        public KreasiRoutine Editing { get; private set; }
        public int Selected { get; private set; } = -1;
        public bool Dirty { get; private set; }
        public bool Previewing { get; private set; }
        public string Status => status != null ? status.text : "";
        // Editor parts.
        Text status, tempoText, selectedText, beatsText, totalText, previewText;
        RectTransform timeline;
        ScrollRect timelineScroll;
        KreasiFigure previewFigure;
        Text previewButton;
        readonly List<Image> cards = new List<Image>();
        KreasiTimeline preview;
        float previewTime;
        readonly Vector2[] pose = new Vector2[KreasiPose.Joints];
        readonly HashSet<string> confirming = new HashSet<string>();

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
            Previewing = false; preview = null; status = null; cards.Clear(); confirming.Clear();
            return screen;
        }
        static Text Label(Transform parent, string text, int size, float x0, float y0, float x1, float y1, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
        {
            var t = UiKit.Label(parent, text, size, color ?? UiKit.Ink); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            t.alignment = align; t.resizeTextForBestFit = true; t.resizeTextMinSize = Mathf.Min(12, size); t.resizeTextMaxSize = size;
            return t;
        }
        // height: the button's height in pixels, which sizes its icon; by default from its share of the screen
        // (right for buttons on the screen itself, too big for buttons inside a panel).
        static Button Button(Transform parent, string text, Action action, float x0, float y0, float x1, float y1, bool primary = false, string icon = null, float height = 0)
        {
            var b = UiKit.Button(parent, text, action, primary, height > 0 ? height : (y1 - y0) * 900 * .8f, icon); UiKit.Anchor((RectTransform)b.transform, x0, y0, x1, y1);
            return b;
        }
        static RectTransform Box(string name, Transform parent, Color color, float x0, float y0, float x1, float y1)
        {
            var r = UiKit.Panel(name, parent, color); UiKit.Anchor(r, x0, y0, x1, y1); return r;
        }
        static KreasiFigure Icon(Transform parent, KreasiMove move, Color color)
        {
            var f = KreasiFigure.Create(parent, "Figure", color, .16f); f.highlight = FigureBright;
            if (move != null) f.SetPose(move.Icon.pose, move.Icon.active); else f.SetPose(KreasiPose.Standing);
            return f;
        }
        static string Info(KreasiRoutine r) => $"{r.blocks.Count} gerakan  ·  {KreasiRoutine.Clock(new KreasiTimeline(r).Duration)}  ·  tempo {r.bpm}";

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
            var icon = Icon(holder, r.blocks.Count > 0 ? KreasiMoves.Find(r.blocks[0].move) : null, FigureInk); UiKit.Anchor(icon.rectTransform, 0, 0, 1, 1);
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
            var s = NewScreen("Editor"); Editing = r; r.blocks ??= new List<KreasiBlock>(); Selected = r.blocks.Count - 1; Dirty = false;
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

            // Moves to pick from.
            var palette = Box("Moves", s, Sheet, .01f, .42f, .6f, .88f);
            Label(palette, "Ketuk gerakan untuk menambahkannya ke urutan", 22, .02f, .89f, .98f, .99f);
            var grid = UiKit.Rect("Grid", palette); UiKit.Anchor(grid, 0, 0, 1, .89f, 8);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(160, 106); g.spacing = new Vector2(6, 6);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 5; g.childAlignment = TextAnchor.UpperCenter;
            foreach (var move in KreasiMoves.All) MoveButton(grid, move);

            // Preview: the guide figure does the whole senam.
            var view = Box("Preview", s, new Color(.08f, .16f, .12f, .8f), .61f, .42f, .99f, .88f);
            Label(view, "Pratinjau", 22, 0, .9f, 1, 1, color: Color.white);
            previewFigure = KreasiFigure.Create(view, "Figure", new Color(1, .95f, .85f), .14f); UiKit.Anchor(previewFigure.rectTransform, .05f, .2f, .95f, .9f);
            previewText = Label(view, "", 22, 0, .12f, 1, .2f, color: Color.white);
            var play = Button(view, "Lihat gerakan", TogglePreview, .2f, .015f, .8f, .115f, true, "play", 44); previewButton = play.GetComponentInChildren<Text>();

            // The chosen move: beats, place, copy, delete.
            var pick = Box("Selected", s, Sheet, .01f, .315f, .99f, .41f);
            selectedText = Label(pick, "", 22, .01f, 0, .3f, 1, TextAnchor.MiddleLeft);
            Button(pick, "-", () => ChangeBeats(-BeatStep), .31f, .12f, .36f, .88f);
            beatsText = Label(pick, "", 22, .36f, 0, .48f, 1);
            Button(pick, "+", () => ChangeBeats(BeatStep), .48f, .12f, .53f, .88f);
            Button(pick, "Geser kiri", () => MoveSelected(-1), .55f, .12f, .66f, .88f, false, "previous", 60);
            Button(pick, "Geser kanan", () => MoveSelected(1), .67f, .12f, .78f, .88f, false, "next", 60);
            Button(pick, "Salin", DuplicateSelected, .79f, .12f, .88f, .88f);
            Button(pick, "Hapus", RemoveSelected, .89f, .12f, .99f, .88f, false, "close", 60);

            // The senam in order, one card per move (wider = more beats).
            var row = Box("Order", s, Sheet, .01f, .02f, .99f, .305f);
            Label(row, "Urutan senam", 22, .01f, .82f, .5f, 1, TextAnchor.MiddleLeft);
            totalText = Label(row, "", 22, .5f, .82f, .99f, 1, TextAnchor.MiddleRight);
            var frame = UiKit.Rect("Scroll", row); UiKit.Anchor(frame, 0, 0, 1, .82f, 8);
            var viewport = UiKit.Rect("Viewport", frame); UiKit.Anchor(viewport, 0, 0, 1, 1); viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            timeline = UiKit.Rect("Content", viewport); timeline.anchorMin = new Vector2(0, 0); timeline.anchorMax = new Vector2(0, 1); timeline.pivot = new Vector2(0, .5f);
            timeline.offsetMin = timeline.offsetMax = Vector2.zero;
            var h = timeline.gameObject.AddComponent<HorizontalLayoutGroup>(); h.spacing = 8; h.padding = new RectOffset(4, 4, 2, 2);
            h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
            timeline.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            timelineScroll = frame.gameObject.AddComponent<ScrollRect>(); timelineScroll.viewport = viewport; timelineScroll.content = timeline;
            timelineScroll.horizontal = true; timelineScroll.vertical = false; timelineScroll.movementType = ScrollRect.MovementType.Clamped; timelineScroll.scrollSensitivity = 34;
            Refresh();
        }
        void MoveButton(Transform grid, KreasiMove move)
        {
            var r = UiKit.Panel("Move " + move.id, grid, new Color(1, 1, 1, .96f));
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = r.GetComponent<Image>(); b.onClick.AddListener(() => AddMove(move.id));
            var f = Icon(r, move, FigureInk); UiKit.Anchor(f.rectTransform, 0, .3f, 1, 1, 4);
            Label(r, move.name, 17, .03f, 0, .97f, .32f);
        }

        void Changed(bool redraw = true)
        {
            Dirty = true; if (status != null) status.text = "Belum disimpan";
            if (redraw) Refresh();
        }
        void Refresh()
        {
            if (Editing == null) return;
            Previewing = false; preview = null;
            if (previewButton != null) previewButton.text = "Lihat gerakan";
            tempoText.text = $"{Editing.bpm} ({(Editing.bpm < 80 ? "lambat" : Editing.bpm <= 100 ? "sedang" : "cepat")})";
            totalText.text = Editing.blocks.Count == 0 ? "Belum ada gerakan" : $"{Editing.blocks.Count} gerakan  ·  {KreasiRoutine.Clock(new KreasiTimeline(Editing).Duration)}";
            foreach (Transform child in timeline) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            cards.Clear();
            for (int i = 0; i < Editing.blocks.Count; i++) Card(i);
            var move = Selected >= 0 ? KreasiMoves.Find(Editing.blocks[Selected].move) : null;
            selectedText.text = move != null ? $"{Selected + 1}. {move.name}" : "Ketuk gerakan di atas untuk mulai";
            beatsText.text = move != null ? Editing.blocks[Selected].beats + " ketukan" : "";
            ShowPose(move);
        }
        void Card(int i)
        {
            var block = Editing.blocks[i]; var move = KreasiMoves.Find(block.move);
            var r = UiKit.Panel("Block " + (i + 1), timeline, i == Selected ? Picked : Block);
            r.gameObject.AddComponent<LayoutElement>().preferredWidth = 70 + block.beats * 10;
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = r.GetComponent<Image>(); int index = i; b.onClick.AddListener(() => Select(index));
            Label(r, $"{i + 1}. {(move != null ? move.name : block.move)}", 16, .04f, .76f, .96f, 1);
            var f = Icon(r, move, FigureInk); UiKit.Anchor(f.rectTransform, 0, .2f, 1, .76f, 2);
            Label(r, block.beats + " ketukan", 16, 0, 0, 1, .2f);
            cards.Add(r.GetComponent<Image>());
        }
        void ShowPose(KreasiMove move)
        {
            if (previewFigure == null) return;
            if (move != null) previewFigure.SetPose(move.Icon.pose, move.Icon.active); else previewFigure.SetPose(KreasiPose.Standing);
            previewText.text = move != null ? move.name : "";
        }

        // Editing operations (also used by the tests).
        public void AddMove(string id)
        {
            var move = KreasiMoves.Find(id); if (move == null || Editing == null) return;
            int at = Selected >= 0 ? Selected + 1 : Editing.blocks.Count;
            Editing.blocks.Insert(at, new KreasiBlock(id, move.defaultBeats)); Selected = at; Changed();
            // Keep the new card in view.
            if (timelineScroll != null && at == Editing.blocks.Count - 1) { Canvas.ForceUpdateCanvases(); timelineScroll.horizontalNormalizedPosition = 1; }
        }
        public void Select(int index)
        {
            if (Editing == null || index < 0 || index >= Editing.blocks.Count) return;
            Selected = index; Refresh();
        }
        public void ChangeBeats(int delta)
        {
            if (Editing == null || Selected < 0) return;
            var b = Editing.blocks[Selected];
            int beats = Mathf.Clamp(b.beats + delta, KreasiRoutine.MinBeats, KreasiRoutine.MaxBeats);
            if (beats != b.beats) { b.beats = beats; Changed(); }
        }
        public void MoveSelected(int direction)
        {
            if (Editing == null || Selected < 0) return;
            int to = Selected + direction; if (to < 0 || to >= Editing.blocks.Count) return;
            (Editing.blocks[Selected], Editing.blocks[to]) = (Editing.blocks[to], Editing.blocks[Selected]); Selected = to; Changed();
        }
        public void DuplicateSelected()
        {
            if (Editing == null || Selected < 0) return;
            var b = Editing.blocks[Selected]; Editing.blocks.Insert(Selected + 1, new KreasiBlock(b.move, b.beats)); Selected++; Changed();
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
            if (Editing == null || Editing.blocks.Count == 0) return;
            bool start = !Previewing;
            Refresh();
            if (!start) return;
            Previewing = true; preview = new KreasiTimeline(Editing); previewTime = 0; previewButton.text = "Berhenti";
        }
        void Update()
        {
            if (!Previewing || preview == null) return;
            previewTime += Time.unscaledDeltaTime;
            preview.PoseAt(previewTime, pose);
            int e = preview.EntryAt(previewTime), b = preview.BlockAt(previewTime);
            previewFigure.SetPose(pose, e >= 0 ? preview.Entries[e].step.active : null);
            var move = b >= 0 ? KreasiMoves.Find(Editing.blocks[b].move) : null;
            previewText.text = move != null ? $"{b + 1}. {move.name}   {(int)((previewTime - preview.BlockStarts[b]) / preview.Beat) + 1}/{Editing.blocks[b].beats}" : previewTime < KreasiTimeline.Lead ? "Siap-siap..." : "Selesai";
            for (int i = 0; i < cards.Count; i++) cards[i].color = i == b ? Playing : i == Selected ? Picked : Block;
            if (previewTime > preview.Duration) Refresh();
        }

        // Plays a senam; the studio comes back when the round is over.
        public void Play(KreasiRoutine r)
        {
            Previewing = false;
            root.gameObject.SetActive(false);
            var host = new GameObject(r.name); host.transform.SetParent(transform, false);
            Current = host.AddComponent<KreasiGame>(); Current.Routine = r.Copy();
            Current.Begin(Background, Title, () => { Current = null; root.gameObject.SetActive(true); });
        }
    }
}

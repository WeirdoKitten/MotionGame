using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Petualangan Gerak: the level map and the level editor (in the game, for teachers and parents). Opened to play
    // (from the Petualangan Gerak door) it only plays: the map and "Dari Guru", the levels and senam the teacher
    // made. Opened as the editor (from Game Editor) it also changes, restores, makes and records.
    // The map shows the built-in levels from easy to hard (each opens when the one before it is finished)
    // and the levels made here. The editor arranges pattern blocks; each block gets a difficulty and a count.
    public sealed class LevelStudio : MonoBehaviour
    {
        public const string Title = "Petualangan Gerak", Background = "bg-jump";
        static readonly Color Sheet = new Color(1, .98f, .92f, .94f), Card = new Color(.93f, .87f, .74f), Picked = new Color(1, .8f, .35f);
        static readonly Color[] DifficultyColors = { new Color(.45f, .78f, .4f), new Color(.95f, .7f, .25f), new Color(.88f, .36f, .3f) };
        static readonly Color Brown = new Color(.45f, .33f, .2f);
        Action closed;
        RectTransform root, screen;
        public LevelGame Current { get; private set; }
        public List<MotionLevel> Examples { get; private set; }
        public List<MotionLevel> Listed { get; private set; }
        // The level on the editor screen (null on the map).
        public MotionLevel Editing { get; private set; }
        public int Selected { get; private set; } = -1;
        public bool Dirty { get; private set; }
        public string Status => status != null ? status.text : "";
        Text status, totalText, selectedText;
        RectTransform order, detail, pick;
        ScrollRect orderScroll;
        readonly HashSet<string> confirming = new HashSet<string>();

        // false: the play-only Petualangan Gerak; true: the level editor.
        public bool EditorMode { get; private set; }
        public const string EditorTitle = "Editor Level";
        string Heading => EditorMode ? EditorTitle : Title;
        public static LevelStudio Open(Transform parent, Action onClosed, bool editor)
        {
            var studio = new GameObject(editor ? EditorTitle : Title).AddComponent<LevelStudio>(); studio.transform.SetParent(parent, false); studio.closed = onClosed; studio.EditorMode = editor;
            studio.root = MotionUi.Canvas(studio.transform, Title, 42);
            var back = MotionUi.Picture(studio.root, "Background", Background); back.preserveAspect = false; back.raycastTarget = true; UiKit.Anchor(back.rectTransform, 0, 0, 1, 1);
            var dim = UiKit.Panel("Dim", studio.root, new Color(.05f, .12f, .08f, .5f)); UiKit.Anchor(dim, 0, 0, 1, 1);
            studio.ShowMap();
            return studio;
        }
        public void Close() { closed?.Invoke(); Destroy(gameObject); }

        RectTransform NewScreen(string name)
        {
            if (screen != null) { screen.gameObject.SetActive(false); Destroy(screen.gameObject); }
            screen = UiKit.Rect(name, root); UiKit.Anchor(screen, 0, 0, 1, 1);
            status = null; Shown = null; confirming.Clear();
            return screen;
        }
        static Text Lbl(Transform parent, string text, int size, float x0, float y0, float x1, float y1, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
        {
            var t = UiKit.Label(parent, text, size, color ?? UiKit.Ink); UiKit.Anchor(t.rectTransform, x0, y0, x1, y1);
            t.alignment = align; t.resizeTextForBestFit = true; t.resizeTextMinSize = Mathf.Min(12, size); t.resizeTextMaxSize = size;
            return t;
        }
        // height: the button's height in pixels, which sizes its icon; by default from its share of the screen
        // (right for buttons on the screen itself, too big for buttons inside a panel).
        static Button Btn(Transform parent, string text, Action action, float x0, float y0, float x1, float y1, bool primary = false, string icon = null, float height = 0)
        {
            var b = UiKit.Button(parent, text, action, primary, height > 0 ? height : (y1 - y0) * 900 * .8f, icon); UiKit.Anchor((RectTransform)b.transform, x0, y0, x1, y1);
            return b;
        }
        static RectTransform Box(string name, Transform parent, Color color, float x0, float y0, float x1, float y1)
        {
            var r = UiKit.Panel(name, parent, color); UiKit.Anchor(r, x0, y0, x1, y1); return r;
        }
        static Image Thumb(Transform parent, BlockKind kind, float x0, float y0, float x1, float y1)
        {
            var p = MotionUi.Picture(parent, "Picture", kind != null ? kind.background : Background); p.preserveAspect = false; UiKit.Anchor(p.rectTransform, x0, y0, x1, y1, 3);
            return p;
        }
        static string Info(MotionLevel level) => $"{level.blocks.Count} bagian  ·  {MotionLevel.Minutes(level.Estimate())}";
        static string Describe(LevelBlock b)
        {
            var k = LevelBlocks.Find(b.kind);
            if (k == null) return b.kind;
            string difficulty = LevelBlocks.DifficultyNames[Mathf.Clamp(b.difficulty, 0, 2)];
            if (k.recorded) { var r = RecordingLibrary.Load(b.recording); return $"{difficulty}  ·  {(r != null ? r.name : "belum dipilih")}"; }
            return $"{difficulty}  ·  {b.count} {k.unit}";
        }

        // The screen the editor and a played level go back to: the map, or the list of levels made here.
        Action back;

        // 1. The map: built-in levels along a path. To play: a button to "Dari Guru". In the editor: buttons to the
        // levels made here, the recordings and a new level.
        public void ShowMap()
        {
            var s = NewScreen("Map"); Editing = null; Selected = -1; Dirty = false; back = ShowMap;
            var banner = UiKit.Banner(s, Heading, 46); UiKit.Anchor((RectTransform)banner.transform.parent, .3f, .85f, .7f, .96f);
            Lbl(s, EditorMode ? "Ketuk level untuk mengubahnya, atau buat level sendiri." : "Mainkan level dari yang mudah sampai sulit!", 24, .15f, .79f, .85f, .85f, color: Color.white);
            Examples = LevelLibrary.Examples();
            // The path: rows of five discs from left to right, each row joined by a line.
            int n = Examples.Count, rows = (n + PerRow - 1) / PerRow;
            for (int row = 0; row < rows; row++)
            {
                int inRow = Mathf.Min(PerRow, n - row * PerRow); float y = RowY(row);
                var path = UiKit.Panel("Path " + (row + 1), s, new Color(1, .95f, .8f, .55f)); UiKit.Anchor(path, NodeX(0), y - .005f, NodeX(inRow - 1), y + .005f);
                path.GetComponent<Image>().raycastTarget = false;
            }
            for (int i = 0; i < n; i++) Node(s, i, NodeX(i % PerRow), RowY(i / PerRow));
            Listed = LevelLibrary.Saved();
            if (EditorMode)
            {
                Btn(s, $"Level buatanku ({Listed.Count})", ShowMine, .06f, .05f, .34f, .15f, false, "home");
                Btn(s, "Rekam gerakan", () => ShowRecordings(), .36f, .05f, .64f, .15f, false, "hand");
                Btn(s, "Buat level baru", () => Edit(new MotionLevel()), .66f, .05f, .94f, .15f, true, "check");
            }
            else Btn(s, TeacherTitle, ShowTeacher, .33f, .05f, .67f, .15f, true, "home").name = "Teacher";
            MotionUi.Close(s, Close);
        }

        // To play: what the teacher made in Game Editor, the levels and the senam, each with only "Mainkan".
        public const string TeacherTitle = "Dari Guru";
        public List<KreasiRoutine> Senam { get; private set; }
        public KreasiGame SenamGame { get; private set; }
        public void ShowTeacher()
        {
            var s = NewScreen("Teacher"); Editing = null; Selected = -1; Dirty = false; back = ShowTeacher;
            Btn(s, "Peta", ShowMap, .01f, .895f, .115f, .975f, false, "previous");
            var banner = UiKit.Banner(s, TeacherTitle, 46); UiKit.Anchor((RectTransform)banner.transform.parent, .32f, .85f, .68f, .96f);
            Lbl(s, "Level dan senam yang disiapkan guru. Pilih satu, lalu mainkan!", 24, .15f, .79f, .85f, .85f, color: Color.white);
            var card = UiKit.Panel("Made", s, UiKit.Paper); UiKit.Anchor(card, .12f, .06f, .88f, .78f);
            var content = UiKit.Scroll(card);
            Listed = LevelLibrary.Saved(); Senam = KreasiLibrary.All();
            if (Listed.Count > 0) Section(content, "Level");
            foreach (var level in Listed) PlayRow(content, "Level " + level.name, level.name, Info(level), () => Play(level));
            if (Senam.Count > 0) Section(content, "Senam");
            foreach (var r in Senam)
                PlayRow(content, "Senam " + r.name, r.name, (r.IsExample ? "Contoh  ·  " : "") + $"{r.blocks.Count} gerakan  ·  {KreasiRoutine.Clock(new KreasiTimeline(r).Duration)}", () => PlaySenam(r));
            MotionUi.Close(s, Close);
        }
        static void Section(RectTransform content, string text)
        {
            var t = Lbl(content, text, 28, 0, 0, 1, 1, TextAnchor.MiddleLeft, Brown); t.font = UiKit.Bold;
            t.GetComponent<LayoutElement>().preferredHeight = 44;
        }
        void PlayRow(RectTransform content, string id, string name, string info, Action play)
        {
            var row = UiKit.Panel(id, content, new Color(.97f, .92f, .8f));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 84;
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 8, 8); layout.spacing = 12; layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;
            var text = UiKit.Rect("Text", row); var grow = text.gameObject.AddComponent<LayoutElement>(); grow.flexibleWidth = 1; grow.minWidth = 200;
            Lbl(text, name, 26, 0, .45f, 1, 1, TextAnchor.MiddleLeft).font = UiKit.Bold;
            Lbl(text, info, 18, 0, 0, 1, .45f, TextAnchor.MiddleLeft, Brown);
            Wide(UiKit.Button(row, "Mainkan", play, true, 60, "play"), 190);
        }
        // Plays a senam; "Dari Guru" comes back when the round is over.
        public void PlaySenam(KreasiRoutine r)
        {
            root.gameObject.SetActive(false);
            var host = new GameObject(r.name); host.transform.SetParent(transform, false);
            SenamGame = host.AddComponent<KreasiGame>(); SenamGame.Routine = r.Copy();
            SenamGame.Begin(KreasiStudio.Background, KreasiStudio.Title, () => { SenamGame = null; root.gameObject.SetActive(true); (back ?? ShowMap)(); });
        }
        const int PerRow = 5;
        static float NodeX(int column) => .14f + column * .18f;
        static float RowY(int row) => .7f - row * .27f;

        // 2. The levels made here, as many as there are (the list scrolls).
        public void ShowMine()
        {
            var s = NewScreen("Mine"); Editing = null; Selected = -1; Dirty = false; back = ShowMine;
            Btn(s, "Peta", ShowMap, .01f, .895f, .115f, .975f, false, "previous");
            var banner = UiKit.Banner(s, "Level buatanku", 46); UiKit.Anchor((RectTransform)banner.transform.parent, .32f, .85f, .68f, .96f);
            Lbl(s, "Level yang disusun sendiri. Ketuk Mainkan, Ubah, atau Hapus.", 24, .15f, .79f, .85f, .85f, color: Color.white);
            var card = UiKit.Panel("Made", s, UiKit.Paper); UiKit.Anchor(card, .12f, .16f, .88f, .78f);
            var content = UiKit.Scroll(card);
            Listed = LevelLibrary.Saved();
            if (Listed.Count == 0) Lbl(content, "Belum ada. Ketuk \"Buat level baru\" untuk menyusun level dari blok permainan.", 20, 0, 0, 1, 1, color: Brown).GetComponent<LayoutElement>().preferredHeight = 60;
            foreach (var level in Listed) Row(content, level);
            Btn(s, "Buat level baru", () => Edit(new MotionLevel()), .36f, .04f, .64f, .13f, true, "check");
            MotionUi.Close(s, Close);
        }
        void Node(RectTransform s, int i, float x, float y)
        {
            var level = Examples[i]; bool open = LevelLibrary.Open(Examples, i); int best = LevelLibrary.Best(level);
            var disc = UiKit.Disc("Level " + (i + 1), s); disc.anchorMin = disc.anchorMax = new Vector2(x, y); disc.sizeDelta = new Vector2(84, 84);
            var image = disc.GetComponent<Image>(); image.color = !open ? new Color(.55f, .55f, .55f) : best >= 0 ? new Color(1, .85f, .4f) : Color.white;
            // A locked level can still be opened (in the editor, to change it); only playing waits for the level before.
            var button = disc.gameObject.AddComponent<Button>(); button.targetGraphic = image;
            int index = i; button.onClick.AddListener(() => ShowLevel(index));
            var number = UiKit.Label(disc, (i + 1).ToString(), 38, Color.white); UiKit.Anchor(number.rectTransform, 0, 0, 1, 1); number.alignment = TextAnchor.MiddleCenter; number.font = UiKit.Bold;
            var o = number.gameObject.AddComponent<Outline>(); o.effectColor = new Color(.25f, .14f, .05f, .85f); o.effectDistance = new Vector2(2, -2);
            var name = Lbl(s, level.name, 20, x - .09f, y - .095f, x + .09f, y - .055f, color: Color.white); name.font = UiKit.Bold;
            string state = !open ? "Terkunci" : best >= 0 ? $"Terbaik: {best} bintang" : "Belum dimainkan";
            if (EditorMode && LevelLibrary.IsChanged(level)) state = "Diubah  ·  " + state;
            Lbl(s, state, 16, x - .09f, y - .13f, x + .09f, y - .095f, color: new Color(1, .95f, .8f));
        }

        // A built-in level, chosen on the map: what is in it, and play, change or restore it.
        public RectTransform Shown { get; private set; }
        public void ShowLevel(int index)
        {
            if (Examples == null || index < 0 || index >= Examples.Count) return;
            HideLevel();
            var level = Examples[index]; bool open = LevelLibrary.Open(Examples, index), changed = LevelLibrary.IsChanged(level);
            // A dark layer over the map closes the panel when tapped beside it.
            // (The panel is beside the layer, not on it, so a tap on the panel itself does not close it.)
            Shown = UiKit.Rect("Level panel", screen); UiKit.Anchor(Shown, 0, 0, 1, 1);
            var shade = UiKit.Panel("Shade", Shown, new Color(0, 0, 0, .45f)); UiKit.Anchor(shade, 0, 0, 1, 1);
            var close = shade.gameObject.AddComponent<Button>(); close.targetGraphic = shade.GetComponent<Image>(); close.transition = Selectable.Transition.None; close.onClick.AddListener(HideLevel);
            var panel = UiKit.Panel("Panel", Shown, UiKit.Paper); UiKit.Anchor(panel, .28f, .2f, .72f, .8f);
            var title = UiKit.Banner(panel, $"Level {index + 1}", 36); UiKit.Anchor((RectTransform)title.transform.parent, .2f, .87f, .8f, 1.03f);
            Lbl(panel, level.name, 30, .05f, .74f, .95f, .85f).font = UiKit.Bold;
            string note = Info(level) + (EditorMode && changed ? "  ·  diubah dari bawaan" : "");
            Lbl(panel, note, 18, .05f, .67f, .95f, .74f, color: Brown);
            var parts = new List<string>();
            foreach (var b in level.blocks) { var k = LevelBlocks.Find(b.kind); if (k != null) parts.Add($"{k.name} ({Describe(b).Replace("  ·  ", ", ")})"); }
            Lbl(panel, string.Join("\n", parts), 18, .08f, .33f, .92f, .66f, TextAnchor.UpperLeft);
            if (!open) Lbl(panel, $"Selesaikan level {index} dulu untuk memainkannya.", 18, .05f, .27f, .95f, .33f, color: new Color(.7f, .3f, .2f));
            // To play there is only "Mainkan"; the editor can also change and restore the level.
            var play = Btn(panel, "Mainkan", () => { HideLevel(); Play(level); }, .06f, .14f, EditorMode ? .49f : .94f, .26f, true, "play"); play.interactable = open;
            if (!EditorMode) return;
            Btn(panel, "Ubah", () => { HideLevel(); Edit(level.Copy()); }, .51f, .14f, .94f, .26f);
            if (changed)
            {
                Button restore = null; bool asked = false;
                restore = Btn(panel, "Kembalikan ke bawaan", () =>
                {
                    // Asks once more: the first tap only changes the button.
                    if (!asked) { asked = true; restore.GetComponentInChildren<Text>().text = "Yakin? Ketuk lagi"; return; }
                    RestoreExample(level); ShowMap();
                }, .06f, .02f, .94f, .12f, false, "retry");
            }
        }
        public void HideLevel() { if (Shown != null) { Destroy(Shown.gameObject); Shown = null; } }
        // Back to the level as it was made; the best score stays.
        public void RestoreExample(MotionLevel level) => LevelLibrary.Restore(level);
        void Row(RectTransform content, MotionLevel level)
        {
            var row = UiKit.Panel("Level " + level.name, content, new Color(.97f, .92f, .8f));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 84;
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 8, 8); layout.spacing = 12; layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;
            var text = UiKit.Rect("Text", row); var grow = text.gameObject.AddComponent<LayoutElement>(); grow.flexibleWidth = 1; grow.minWidth = 200;
            var name = Lbl(text, level.name, 26, 0, .45f, 1, 1, TextAnchor.MiddleLeft); name.font = UiKit.Bold;
            int best = LevelLibrary.Best(level);
            Lbl(text, Info(level) + (best >= 0 ? $"  ·  terbaik {best} bintang" : ""), 18, 0, 0, 1, .45f, TextAnchor.MiddleLeft, Brown);
            Wide(UiKit.Button(row, "Mainkan", () => Play(level), true, 60, "play"), 170);
            Wide(UiKit.Button(row, "Ubah", () => Edit(level.Copy()), false, 60), 110);
            Button delete = null;
            delete = Wide(UiKit.Button(row, "Hapus", () =>
            {
                // Deleting asks once more: the first tap only changes the button.
                if (confirming.Add(level.id)) { delete.GetComponentInChildren<Text>().text = "Yakin?"; return; }
                LevelLibrary.Delete(level); LevelLibrary.Forget(level); ShowMine();
            }, false, 60), 110);
        }
        static Button Wide(Button b, float width) { b.GetComponent<LayoutElement>().preferredWidth = width; return b; }

        // 3. Recordings made with the camera (Rekam Gerakan). Opened from the map to make, try and delete
        // them, or from a recorded block on the editor to choose one for it (picking).
        public List<MotionRecording> Recordings { get; private set; }
        public RecorderGame Recorder { get; private set; }
        public bool Picking { get; private set; }
        // Length of one recording: at least a few moves, at most two minutes of play. Exergames for children work best
        // in short bouts of about 15 s to 2 min with rests between (attention and effort drop in longer bouts), and a
        // recording is one block of a level, played slower on Mudah.
        public const float MinSeconds = 15, MaxSeconds = 120, StepSeconds = 5;
        public float RecordSeconds { get; private set; } = 30;
        public string RecordName { get; set; } = "";
        public void ShowRecordings(bool pick = false)
        {
            Picking = pick && Editing != null;
            var s = NewScreen("Recordings");
            if (!Picking) { Editing = null; Selected = -1; Dirty = false; back = () => ShowRecordings(); }
            Btn(s, Picking ? "Kembali" : "Peta", Picking ? (Action)Reopen : ShowMap, .01f, .895f, .115f, .975f, false, "previous");
            var banner = UiKit.Banner(s, "Rekaman gerakan", 46); UiKit.Anchor((RectTransform)banner.transform.parent, .3f, .85f, .7f, .96f);
            Lbl(s, Picking ? "Pilih rekaman untuk blok ini, atau rekam gerakan baru."
                : "Rekam gerakanmu dengan kamera. Geser, lompat, merunduk, dan raihan tangan atau kaki menjadi batu, rintangan, dan bintang.", 24, .12f, .79f, .88f, .85f, color: Color.white);
            var card = UiKit.Panel("Made", s, UiKit.Paper); UiKit.Anchor(card, .12f, .16f, .88f, .78f);
            var content = UiKit.Scroll(card);
            Recordings = RecordingLibrary.Saved();
            if (Recordings.Count == 0) Lbl(content, "Belum ada rekaman. Ketuk \"Rekam baru\" untuk merekam gerakan dengan kamera.", 20, 0, 0, 1, 1, color: Brown).GetComponent<LayoutElement>().preferredHeight = 60;
            foreach (var r in Recordings) RecordingRow(content, r);
            Btn(s, "Rekam baru", ShowRecordSetup, .36f, .04f, .64f, .13f, true, "hand");
            MotionUi.Close(s, Close);
        }
        void RecordingRow(RectTransform content, MotionRecording r)
        {
            var row = UiKit.Panel("Recording " + r.name, content, new Color(.97f, .92f, .8f));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 84;
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 8, 8); layout.spacing = 12; layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;
            var text = UiKit.Rect("Text", row); var grow = text.gameObject.AddComponent<LayoutElement>(); grow.flexibleWidth = 1; grow.minWidth = 200;
            Lbl(text, r.name, 26, 0, .45f, 1, 1, TextAnchor.MiddleLeft).font = UiKit.Bold;
            Lbl(text, $"{r.duration:0} detik  ·  {r.Summary()}", 18, 0, 0, 1, .45f, TextAnchor.MiddleLeft, Brown);
            if (Picking) Wide(UiKit.Button(row, "Pakai", () => PickRecording(r), true, 60, "check"), 150);
            Wide(UiKit.Button(row, "Coba", () => TryRecording(r), !Picking, 60, "play"), 140);
            Button delete = null;
            delete = Wide(UiKit.Button(row, "Hapus", () =>
            {
                if (confirming.Add("rekaman/" + r.id)) { delete.GetComponentInChildren<Text>().text = "Yakin?"; return; }
                RecordingLibrary.Delete(r); ShowRecordings(Picking);
            }, false, 60), 110);
        }
        // The chosen block on the editor plays this recording.
        public void PickRecording(MotionRecording r)
        {
            if (Editing == null || Selected < 0 || Selected >= Editing.blocks.Count || r == null) return;
            Editing.blocks[Selected].recording = r.id;
            Edit(Editing, Selected, true);
        }
        // Plays one recording on its own, as a level of one block, as fast as it was recorded (Sulit).
        public void TryRecording(MotionRecording r)
        {
            var level = new MotionLevel { name = r.name };
            level.blocks.Add(new LevelBlock(LevelBlocks.Recorded.id, 2, 1) { recording = r.id });
            Play(level);
        }

        // Before recording: a name, how long, and what to do.
        public void ShowRecordSetup()
        {
            var s = NewScreen("Record setup");
            if (string.IsNullOrWhiteSpace(RecordName)) RecordName = "Gerakan " + (RecordingLibrary.Saved().Count + 1);
            Btn(s, "Kembali", () => ShowRecordings(Picking), .01f, .895f, .115f, .975f, false, "previous");
            var card = UiKit.Panel("Setup", s, UiKit.Paper); UiKit.Anchor(card, .2f, .1f, .8f, .86f);
            var banner = UiKit.Banner(card, "Rekam gerakan baru", 42); UiKit.Anchor((RectTransform)banner.transform.parent, .15f, .9f, .85f, 1.04f);
            Lbl(card, "Nama", 22, .05f, .79f, .2f, .88f, TextAnchor.MiddleLeft);
            var name = UiKit.Input(card, "Nama rekaman"); UiKit.Anchor((RectTransform)name.transform, .21f, .79f, .95f, .88f);
            name.text = RecordName; name.onValueChanged.AddListener(v => RecordName = v);
            Lbl(card, "Lama rekam", 22, .05f, .68f, .26f, .77f, TextAnchor.MiddleLeft);
            Btn(card, "-", () => ChangeSeconds(-1), .27f, .68f, .38f, .77f, false, null, 60);
            secondsText = Lbl(card, "", 26, .38f, .68f, .62f, .77f); secondsText.font = UiKit.Bold;
            Btn(card, "+", () => ChangeSeconds(1), .62f, .68f, .73f, .77f, false, null, 60);
            ChangeSeconds(0);
            // The colours of the gloves and socks: looked for while recording (the calibration fits them to the light).
            gloveSwatch = ColourRow(card, "Sarung tangan", .57f, ChangeGloveColour);
            sockSwatch = ColourRow(card, "Kaus kaki", .46f, ChangeSockColour);
            ShowColours();
            Lbl(card,
                "1. Pakai sarung tangan dan kaus kaki dengan warna yang dipilih di atas.\n" +
                "2. Berdiri di dalam garis, rentangkan tangan, diam 5 detik. Warnanya dikenali di sini.\n" +
                "3. Setelah hitungan mundur, bergerak bebas sampai waktu habis:\n" +
                "    geser kiri atau kanan  →  batu di jalur lain\n" +
                "    lompat  →  kayu        merunduk  →  batu gantung\n" +
                "    tahan tangan di atas atau samping  →  bintang tangan\n" +
                "    langkahkan satu kaki ke samping  →  bintang kaki",
                18, .06f, .16f, .94f, .44f, TextAnchor.UpperLeft);
            Btn(card, "Mulai rekam", StartRecording, .3f, .03f, .7f, .14f, true, "play");
            MotionUi.Close(s, Close);
        }
        Text secondsText;
        (Image swatch, Text name) gloveSwatch, sockSwatch;
        (Image, Text) ColourRow(RectTransform card, string label, float y, Action<int> change)
        {
            Lbl(card, label, 22, .05f, y, .26f, y + .09f, TextAnchor.MiddleLeft);
            Btn(card, "-", () => change(-1), .27f, y, .38f, y + .09f, false, null, 60);
            var swatch = UiKit.Panel("Colour", card, Color.white); UiKit.Anchor(swatch, .39f, y + .01f, .61f, y + .08f);
            var name = Lbl(swatch, "", 22, 0, 0, 1, 1, color: Color.white); name.font = UiKit.Bold;
            var o = name.gameObject.AddComponent<Outline>(); o.effectColor = new Color(0, 0, 0, .6f); o.effectDistance = new Vector2(2, -2);
            Btn(card, "+", () => change(1), .62f, y, .73f, y + .09f, false, null, 60);
            return (swatch.GetComponent<Image>(), name);
        }
        void ShowColours()
        {
            void Show((Image swatch, Text name) row, string colour)
            {
                if (row.swatch == null) return;
                row.swatch.color = Color.HSVToRGB(ColorTracker.Hue(colour) / 360f, .85f, .95f); row.name.text = colour;
            }
            Show(gloveSwatch, ColorTracker.GloveColour); Show(sockSwatch, ColorTracker.SockColour);
        }
        // The next (or previous) colour, never the same as the other one.
        static string Step(string colour, string other, int steps)
        {
            int n = ColorTracker.Colours.Length, i = Mathf.Max(0, ColorTracker.ColourIndex(colour));
            do i = ((i + steps) % n + n) % n; while (ColorTracker.Colours[i].name == other);
            return ColorTracker.Colours[i].name;
        }
        public void ChangeGloveColour(int steps) { ColorTracker.GloveColour = Step(ColorTracker.GloveColour, ColorTracker.SockColour, steps); ShowColours(); }
        public void ChangeSockColour(int steps) { ColorTracker.SockColour = Step(ColorTracker.SockColour, ColorTracker.GloveColour, steps); ShowColours(); }
        public void ChangeSeconds(int steps)
        {
            RecordSeconds = Mathf.Clamp(RecordSeconds + steps * StepSeconds, MinSeconds, MaxSeconds);
            if (secondsText != null) secondsText.text = RecordSeconds + " detik";
        }

        // Opens the recording screen; afterwards back to the recordings, or to the editor with the new recording
        // chosen for the block.
        public void StartRecording()
        {
            root.gameObject.SetActive(false);
            var host = new GameObject("Rekam Gerakan"); host.transform.SetParent(transform, false);
            Recorder = host.AddComponent<RecorderGame>();
            Recorder.Duration = RecordSeconds; Recorder.RecordingName = string.IsNullOrWhiteSpace(RecordName) ? "Gerakanku" : RecordName.Trim();
            Recorder.GloveHue = ColorTracker.Hue(ColorTracker.GloveColour); Recorder.SockHue = ColorTracker.Hue(ColorTracker.SockColour);
            MotionRecording made = null;
            Recorder.Saved = r => made = r;
            Recorder.Begin(Background, "Rekam Gerakan", () =>
            {
                Recorder = null; root.gameObject.SetActive(true);
                if (made != null) RecordName = "";
                if (made != null && Picking && Editing != null && Selected >= 0) PickRecording(made);
                else ShowRecordings(Picking);
            });
        }

        // 4. The editor.
        public void Edit(MotionLevel level) => Edit(level, (level.blocks ?? new List<LevelBlock>()).Count - 1, false);
        // Back on the editor after choosing a recording: the same level, block and unsaved changes.
        void Reopen() { if (Editing != null) Edit(Editing, Selected, Dirty); }
        void Edit(MotionLevel level, int selected, bool dirty)
        {
            var s = NewScreen("Editor"); Editing = level; level.blocks ??= new List<LevelBlock>(); Selected = Mathf.Min(selected, level.blocks.Count - 1); Dirty = false;
            // Top bar: back, name, length, save, play.
            Btn(s, "Kembali", () => (back ?? ShowMap)(), .01f, .895f, .115f, .975f, false, "previous");
            var name = UiKit.Input(s, "Nama level"); UiKit.Anchor((RectTransform)name.transform, .125f, .895f, .45f, .975f);
            name.text = level.name; name.onValueChanged.AddListener(v => { Editing.name = v; Changed(false); });
            totalText = Lbl(s, "", 22, .46f, .895f, .7f, .975f, color: Color.white);
            status = Lbl(s, "", 18, .705f, .895f, .8f, .975f, color: Color.white);
            Btn(s, "Simpan", () => Save(), .805f, .895f, .895f, .975f, false, "check");
            Btn(s, "Mainkan", PlayEditing, .9f, .895f, .99f, .975f, true, "play");

            // Blocks to pick from.
            var palette = Box("Blocks", s, Sheet, .01f, .42f, .6f, .88f);
            Lbl(palette, "Ketuk blok untuk menambahkannya ke level", 22, .02f, .89f, .98f, .99f);
            // The blocks scroll up and down when they do not all fit (a short or wide screen).
            var paletteFrame = UiKit.Rect("Scroll", palette); UiKit.Anchor(paletteFrame, 0, 0, 1, .89f, 8);
            var paletteView = UiKit.Rect("Viewport", paletteFrame); UiKit.Anchor(paletteView, 0, 0, 1, 1); paletteView.gameObject.AddComponent<RectMask2D>();
            paletteView.gameObject.AddComponent<Image>().color = Color.clear;
            var grid = UiKit.Rect("Grid", paletteView); grid.anchorMin = new Vector2(0, 1); grid.anchorMax = Vector2.one; grid.pivot = new Vector2(.5f, 1);
            grid.offsetMin = grid.offsetMax = Vector2.zero;
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(268, 112); g.spacing = new Vector2(8, 8); g.padding = new RectOffset(0, 0, 2, 8);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 3; g.childAlignment = TextAnchor.UpperCenter;
            grid.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var paletteScroll = paletteFrame.gameObject.AddComponent<ScrollRect>(); paletteScroll.viewport = paletteView; paletteScroll.content = grid;
            paletteScroll.horizontal = false; paletteScroll.vertical = true; paletteScroll.movementType = ScrollRect.MovementType.Clamped; paletteScroll.scrollSensitivity = 34;
            foreach (var kind in LevelBlocks.All) KindButton(grid, kind);
            KindButton(grid, LevelBlocks.Recorded);

            // The chosen block: what the child does, difficulty and count.
            detail = Box("Detail", s, new Color(.08f, .16f, .12f, .85f), .61f, .42f, .99f, .88f);

            // The chosen block's place in the level.
            pick = Box("Selected", s, Sheet, .01f, .315f, .99f, .41f);
            selectedText = Lbl(pick, "", 22, .01f, 0, .39f, 1, TextAnchor.MiddleLeft);
            Btn(pick, "Geser kiri", () => MoveSelected(-1), .4f, .12f, .53f, .88f, false, "previous", 60);
            Btn(pick, "Geser kanan", () => MoveSelected(1), .54f, .12f, .67f, .88f, false, "next", 60);
            Btn(pick, "Salin", DuplicateSelected, .68f, .12f, .8f, .88f, false, null, 60);
            Btn(pick, "Hapus", RemoveSelected, .81f, .12f, .97f, .88f, false, "close", 60);

            // The level in order, one card per block.
            var row = Box("Order", s, Sheet, .01f, .02f, .99f, .305f);
            Lbl(row, "Urutan level", 22, .01f, .82f, .5f, 1, TextAnchor.MiddleLeft);
            var frame = UiKit.Rect("Scroll", row); UiKit.Anchor(frame, 0, 0, 1, .82f, 8);
            var viewport = UiKit.Rect("Viewport", frame); UiKit.Anchor(viewport, 0, 0, 1, 1); viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            order = UiKit.Rect("Content", viewport); order.anchorMin = new Vector2(0, 0); order.anchorMax = new Vector2(0, 1); order.pivot = new Vector2(0, .5f);
            order.offsetMin = order.offsetMax = Vector2.zero;
            var h = order.gameObject.AddComponent<HorizontalLayoutGroup>(); h.spacing = 8; h.padding = new RectOffset(4, 4, 2, 2);
            h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
            order.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            orderScroll = frame.gameObject.AddComponent<ScrollRect>(); orderScroll.viewport = viewport; orderScroll.content = order;
            orderScroll.horizontal = true; orderScroll.vertical = false; orderScroll.movementType = ScrollRect.MovementType.Clamped; orderScroll.scrollSensitivity = 34;
            if (dirty) { Dirty = true; status.text = "Belum disimpan"; }
            Refresh();
        }
        void KindButton(Transform grid, BlockKind kind)
        {
            var r = UiKit.Panel("Block " + kind.id, grid, new Color(1, 1, 1, .96f));
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = r.GetComponent<Image>(); b.onClick.AddListener(() => AddBlock(kind.id));
            Thumb(r, kind, 0, .34f, 1, 1);
            Lbl(r, kind.name, 19, .03f, 0, .97f, .34f).font = UiKit.Bold;
        }

        void Changed(bool redraw = true)
        {
            Dirty = true; if (status != null) status.text = "Belum disimpan";
            if (redraw) Refresh();
        }
        void Refresh()
        {
            if (Editing == null) return;
            totalText.text = Editing.blocks.Count == 0 ? "Belum ada blok" : Info(Editing);
            foreach (Transform child in order) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            for (int i = 0; i < Editing.blocks.Count; i++) OrderCard(i);
            ShowDetail();
        }
        void OrderCard(int i)
        {
            var block = Editing.blocks[i]; var kind = LevelBlocks.Find(block.kind);
            var r = UiKit.Panel("Card " + (i + 1), order, i == Selected ? Picked : Card);
            r.gameObject.AddComponent<LayoutElement>().preferredWidth = 190;
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = r.GetComponent<Image>(); int index = i; b.onClick.AddListener(() => Select(index));
            Lbl(r, $"{i + 1}. {(kind != null ? kind.name : block.kind)}", 16, .04f, .78f, .96f, 1).font = UiKit.Bold;
            Thumb(r, kind, .04f, .3f, .96f, .78f);
            var stripe = UiKit.Panel("Difficulty", r, DifficultyColors[Mathf.Clamp(block.difficulty, 0, 2)]); UiKit.Anchor(stripe, .04f, .04f, .96f, .28f);
            stripe.GetComponent<Image>().raycastTarget = false;
            Lbl(stripe, Describe(block), 15, 0, 0, 1, 1, color: Color.white).font = UiKit.Bold;
        }
        void ShowDetail()
        {
            foreach (Transform child in detail) { child.gameObject.SetActive(false); Destroy(child.gameObject); }

            var block = Selected >= 0 ? Editing.blocks[Selected] : null; var kind = block != null ? LevelBlocks.Find(block.kind) : null;
            selectedText.text = kind != null ? $"{Selected + 1}. {kind.name}" : "Ketuk blok di atas untuk mulai";

            if (kind == null)
            {
                Lbl(detail, "Susun level dari blok permainan. Setiap blok punya tingkat (Mudah, Sedang, Sulit) dan jumlah.", 22, .06f, .2f, .94f, .8f, color: Color.white);
                return;
            }
            if (kind.recorded)
            {
                // A recorded block: which recording, and how fast it plays.
                var rec = RecordingLibrary.Load(block.recording);
                Thumb(detail, kind, .04f, .66f, .4f, .96f);
                Lbl(detail, kind.name, 28, .43f, .8f, .98f, .96f, TextAnchor.MiddleLeft, Color.white).font = UiKit.Bold;
                Lbl(detail, rec != null ? $"{rec.name}  ·  {MotionLevel.Minutes(kind.Estimate(block))}" : "Belum ada rekaman", 18, .43f, .67f, .98f, .8f, TextAnchor.MiddleLeft, new Color(1, .92f, .75f));
                Lbl(detail, rec != null ? "Isi: " + rec.Summary() + "." : "Ketuk Pilih rekaman, lalu pilih rekaman atau rekam gerakan baru.", 19, .04f, .42f, .96f, .64f, TextAnchor.UpperLeft, Color.white);
                Lbl(detail, "Tingkat", 20, .04f, .27f, .22f, .39f, TextAnchor.MiddleLeft, Color.white);
                for (int d = 0; d < 3; d++)
                {
                    int level = d; float x0 = .23f + d * .25f;
                    Btn(detail, $"{LevelBlocks.DifficultyNames[d]} {Mathf.RoundToInt(MotionRecording.Speed(d) * 100)}%", () => SetDifficulty(level), x0, .26f, x0 + .24f, .4f, d == block.difficulty, null, 56);
                }
                Btn(detail, "Pilih rekaman", () => ShowRecordings(true), .04f, .05f, .98f, .21f, false, "hand", 60);
                return;
            }
            Thumb(detail, kind, .04f, .66f, .4f, .96f);
            Lbl(detail, kind.name, 28, .43f, .8f, .98f, .96f, TextAnchor.MiddleLeft, Color.white).font = UiKit.Bold;
            Lbl(detail, MotionLevel.Minutes(kind.Estimate(block)) + " · " + block.count + " " + kind.unit, 18, .43f, .67f, .98f, .8f, TextAnchor.MiddleLeft, new Color(1, .92f, .75f));
            Lbl(detail, kind.description, 19, .04f, .42f, .96f, .64f, TextAnchor.UpperLeft, Color.white);
            // Difficulty: the chosen one is green.
            Lbl(detail, "Tingkat", 20, .04f, .27f, .22f, .39f, TextAnchor.MiddleLeft, Color.white);
            for (int d = 0; d < 3; d++)
            {
                int level = d; float x0 = .23f + d * .25f;
                Btn(detail, LevelBlocks.DifficultyNames[d], () => SetDifficulty(level), x0, .26f, x0 + .24f, .4f, d == block.difficulty, null, 56);
            }
            Lbl(detail, "Jumlah", 20, .04f, .06f, .22f, .2f, TextAnchor.MiddleLeft, Color.white);
            Btn(detail, "-", () => ChangeCount(-1), .23f, .05f, .37f, .21f, false, null, 60);
            Lbl(detail, block.count + " " + kind.unit, 22, .37f, .05f, .83f, .21f, color: Color.white).font = UiKit.Bold;
            Btn(detail, "+", () => ChangeCount(1), .84f, .05f, .98f, .21f, false, null, 60);
        }

        // Editing operations (also used by the tests).
        public void AddBlock(string id)
        {
            var kind = LevelBlocks.Find(id); if (kind == null || Editing == null) return;
            int at = Selected >= 0 ? Selected + 1 : Editing.blocks.Count;
            // A new block starts at the difficulty of the chosen one (Sedang on an empty level).
            int difficulty = Selected >= 0 ? Editing.blocks[Selected].difficulty : 1;
            // A recorded block starts with the newest recording; with none yet, the recordings open to make one.
            var block = new LevelBlock(id, difficulty, kind.defaultCount);
            if (kind.recorded) { var newest = RecordingLibrary.Saved(); if (newest.Count > 0) block.recording = newest[0].id; }
            Editing.blocks.Insert(at, block); Selected = at; Changed();
            if (kind.recorded && string.IsNullOrEmpty(block.recording)) { ShowRecordings(true); return; }
            // Keep the new card in view.
            if (orderScroll != null && at == Editing.blocks.Count - 1) { Canvas.ForceUpdateCanvases(); orderScroll.horizontalNormalizedPosition = 1; }
        }
        public void Select(int index)
        {
            if (Editing == null || index < 0 || index >= Editing.blocks.Count) return;
            Selected = index; Refresh();
        }
        public void SetDifficulty(int difficulty)
        {
            if (Editing == null || Selected < 0) return;
            difficulty = Mathf.Clamp(difficulty, 0, 2);
            if (Editing.blocks[Selected].difficulty != difficulty) { Editing.blocks[Selected].difficulty = difficulty; Changed(); }
        }
        public void ChangeCount(int delta)
        {
            if (Editing == null || Selected < 0) return;
            var b = Editing.blocks[Selected]; if (LevelBlocks.Find(b.kind)?.recorded == true) return;
            int count = Mathf.Clamp(b.count + delta, LevelBlock.MinCount, LevelBlock.MaxCount);
            if (count != b.count) { b.count = count; Changed(); }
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
            var b = Editing.blocks[Selected]; Editing.blocks.Insert(Selected + 1, new LevelBlock(b.kind, b.difficulty, b.count) { recording = b.recording }); Selected++; Changed();
        }
        public void RemoveSelected()
        {
            if (Editing == null || Selected < 0) return;
            Editing.blocks.RemoveAt(Selected); Selected = Mathf.Min(Selected, Editing.blocks.Count - 1); Changed();
        }
        public bool Save()
        {
            if (Editing == null) return false;
            if (Editing.blocks.Count == 0) { status.text = "Tambahkan blok dulu"; return false; }
            if (Editing.blocks.Exists(b => LevelBlocks.Find(b.kind)?.recorded == true && RecordingLibrary.Load(b.recording) == null)) { status.text = "Pilih rekaman dulu"; return false; }
            bool example = Editing.IsExample;
            if (!LevelLibrary.Save(Editing)) { status.text = "Gagal menyimpan"; return false; }
            Dirty = false; status.text = example ? "Level bawaan diubah" : "Tersimpan!";
            return true;
        }
        public void PlayEditing()
        {
            if (Editing == null) return;
            if (Editing.blocks.Count == 0) { status.text = "Tambahkan blok dulu"; return; }
            Play(Editing);
        }

        // Plays a level; the studio comes back when the round is over (the map shows the new best score).
        public void Play(MotionLevel level)
        {
            root.gameObject.SetActive(false);
            var host = new GameObject(level.name); host.transform.SetParent(transform, false);
            Current = host.AddComponent<LevelGame>(); Current.Level = level.Copy();
            var first = level.blocks.Count > 0 ? LevelBlocks.Find(level.blocks[0].kind) : null;
            Current.Begin(first != null ? first.background : Background, Title, () =>
            {
                Current = null; root.gameObject.SetActive(true);
                if (Editing == null) (back ?? ShowMap)();
            });
        }
    }
}

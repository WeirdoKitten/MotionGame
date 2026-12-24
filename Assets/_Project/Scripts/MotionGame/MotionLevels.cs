using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Level editor (Konsep C, stage 1): a level is a row of pattern blocks built on the motion games. Each
    // block is one game's mechanic with a variant (where the stars come, which obstacles), a difficulty and
    // a number of items. The block's contents are made by the game; nobody places anything by hand.
    public sealed class BlockKind
    {
        // Which mechanic plays the block: LevelGame.Star, Line, Rock or JumpDuck.
        public string id, name, unit, description, background;
        public int game, variant, defaultCount;
        // Rough seconds per item at Easy, Medium and Hard (for the length shown on the editor).
        public float[] seconds;
        // The block plays a recording made with the camera (LevelBlock.recording); it lasts as long as that.
        public bool recorded;
        public float Estimate(LevelBlock b)
        {
            if (recorded) { var r = RecordingLibrary.Load(b.recording); return r != null ? r.PlayLength(b.difficulty) : 0; }
            return Mathf.Clamp(b.count, LevelBlock.MinCount, LevelBlock.MaxCount) * seconds[Mathf.Clamp(b.difficulty, 0, 2)];
        }
    }

    public static class LevelBlocks
    {
        static BlockKind Kind(string id, string name, int game, int variant, int count, string unit, string description, string background, params float[] seconds) =>
            new BlockKind { id = id, name = name, game = game, variant = variant, defaultCount = count, unit = unit, description = description, background = background, seconds = seconds };
        public static readonly IReadOnlyList<BlockKind> All = new List<BlockKind>
        {
            Kind("bintang-tangan", "Bintang Tangan", LevelGame.Star, (int)StarMechanic.Spots.Hands, 6, "bintang",
                "Bintang muncul di samping dan di atas kepala. Anak menjangkau dan menangkapnya dengan tangan.", "bg-star", 4, 3, 2),
            Kind("bintang-kaki", "Bintang Kaki", LevelGame.Star, (int)StarMechanic.Spots.Feet, 5, "bintang",
                "Bintang muncul di lantai, di samping kaki. Anak menyentuhnya dengan kaki.", "bg-star", 4, 3, 2),
            Kind("bintang-campur", "Bintang Tangan & Kaki", LevelGame.Star, (int)StarMechanic.Spots.Mixed, 8, "bintang",
                "Bintang muncul di atas, di samping, dan di lantai. Anak memilih tangan atau kaki.", "bg-star", 4, 3, 2),
            Kind("garis", "Ikuti Garis", LevelGame.Line, 0, 3, "garis",
                "Bintang pemandu berjalan di garis. Anak menggerakkan tangan atau kaki mengikuti bintang sampai ujung.", "bg-line", 25, 18, 14),
            Kind("batu", "Hindari Batu", LevelGame.Rock, (int)RockMechanic.Kind.Random, 6, "gelombang batu",
                "Batu menggelinding ke salah satu jalur. Anak bergeser ke jalur yang aman.", "bg-rock", 3.4f, 2.6f, 1.8f),
            Kind("batu-zigzag", "Batu Zigzag", LevelGame.Rock, (int)RockMechanic.Kind.Zigzag, 6, "gelombang batu",
                "Jalur yang aman berpindah kiri dan kanan bergantian. Anak bergeser jauh dari sisi ke sisi.", "bg-rock", 3.4f, 2.6f, 1.8f),
            Kind("lompat", "Lompat", LevelGame.JumpDuck, (int)JumpDuckMechanic.Kind.JumpOnly, 5, "kayu",
                "Kayu menggelinding dari depan. Anak melompat dengan dua kaki.", "bg-jump", 3.1f, 2.2f, 1.7f),
            Kind("merunduk", "Merunduk", LevelGame.JumpDuck, (int)JumpDuckMechanic.Kind.DuckOnly, 5, "batu gantung",
                "Batu tergantung datang setinggi kepala. Anak merunduk atau jongkok.", "bg-jump", 3.1f, 2.2f, 1.7f),
            Kind("lompat-merunduk", "Lompat & Merunduk", LevelGame.JumpDuck, (int)JumpDuckMechanic.Kind.Mixed, 6, "rintangan",
                "Kayu dan batu gantung datang bergantian. Anak memilih melompat atau merunduk.", "bg-jump", 3.1f, 2.2f, 1.7f),
        };
        // Moves recorded with the camera (Rekam Gerakan). Not one of the pattern blocks above: it has no count,
        // its difficulty is how fast the recording plays, and the built-in levels do not use it.
        public static readonly BlockKind Recorded = new BlockKind
        {
            id = "rekaman", name = "Gerakan Rekaman", game = LevelGame.Recorded, defaultCount = 1, unit = "gerakan", recorded = true, background = "bg-jump", seconds = new float[] { 0, 0, 0 },
            description = "Gerakan yang direkam dengan kamera menjadi bintang, batu, dan rintangan. Tingkat mengatur kecepatannya.",
        };
        static readonly Dictionary<string, BlockKind> byId = new Dictionary<string, BlockKind>();
        public static BlockKind Find(string id)
        {
            if (byId.Count == 0) { foreach (var k in All) byId[k.id] = k; byId[Recorded.id] = Recorded; }
            return id != null && byId.TryGetValue(id, out var kind) ? kind : null;
        }
        public static readonly string[] DifficultyNames = { "Mudah", "Sedang", "Sulit" };
    }

    [Serializable] public sealed class LevelBlock
    {
        public const int MinCount = 3, MaxCount = 20;
        public string kind;
        // 0 Mudah, 1 Sedang, 2 Sulit.
        public int difficulty = 1;
        public int count;
        // The recording a recorded block plays (its id), empty for the other blocks.
        public string recording = "";
        public LevelBlock() { }
        public LevelBlock(string kind, int difficulty, int count) { this.kind = kind; this.difficulty = difficulty; this.count = count; }
    }
    [Serializable] public sealed class MotionLevel
    {
        public string id = "";
        public string name = "Level Baru";
        public List<LevelBlock> blocks = new List<LevelBlock>();
        public bool IsExample => id != null && id.StartsWith(LevelLibrary.ExamplePrefix);
        public MotionLevel Copy() => JsonUtility.FromJson<MotionLevel>(JsonUtility.ToJson(this));
        // Rough length in seconds, with the short introduction before each block.
        public float Estimate()
        {
            float total = 0;
            foreach (var b in blocks) { var k = LevelBlocks.Find(b.kind); if (k != null) total += k.Estimate(b) + LevelGame.IntroTime; }
            return total;
        }
        public static string Minutes(float seconds) => seconds < 60 ? "< 1 menit" : $"± {Mathf.RoundToInt(seconds / 60)} menit";
    }

    // Saved levels (one JSON file each in the app's data folder), the built-in levels from easy to hard, and
    // the best score of each level (built-in levels open one after another).
    public static class LevelLibrary
    {
        public const string ExamplePrefix = "contoh-";
        static string folder;
        // Tests point these somewhere else.
        public static string Folder { get => folder ??= Path.Combine(Application.persistentDataPath, "level-gerak"); set => folder = value; }
        public static string ProgressKey = "level-gerak/";
        static MotionLevel Make(string id, string name, params (string kind, int difficulty, int count)[] blocks)
        {
            var level = new MotionLevel { id = ExamplePrefix + id, name = name };
            foreach (var b in blocks) level.blocks.Add(new LevelBlock(b.kind, b.difficulty, b.count));
            return level;
        }
        // From the easiest to the hardest. Levels 1-5 are Mudah and bring in one or two new blocks each;
        // 6-8 are Sedang and mix them (every block is known by level 7); 9-10 are Sulit. Each level is a
        // little longer than the one before (about 40 s to 2.5 min), and a calm block (stars, a line)
        // comes between the tiring ones (jumping, ducking, rocks).
        public static List<MotionLevel> Defaults() => new List<MotionLevel>
        {
            // New: stars for the hands, then for the feet.
            Make("1", "Halo Bintang", ("bintang-tangan", 0, 5), ("bintang-kaki", 0, 4)),
            // New: stepping aside from rocks.
            Make("2", "Geser Kiri Kanan", ("bintang-tangan", 0, 5), ("batu", 0, 5)),
            // New: jumping over logs.
            Make("3", "Lompat Kodok", ("bintang-kaki", 0, 5), ("lompat", 0, 5), ("bintang-tangan", 0, 4)),
            // New: ducking under hanging rocks.
            Make("4", "Awas Kepala", ("merunduk", 0, 5), ("batu", 0, 5), ("lompat", 0, 5)),
            // New: following a line, and stars for hands and feet together.
            Make("5", "Jejak Bintang", ("garis", 0, 2), ("bintang-campur", 0, 6)),
            // Sedang. New: jumping and ducking mixed.
            Make("6", "Sedikit Lebih Cepat", ("bintang-campur", 1, 8), ("batu", 1, 6), ("lompat-merunduk", 1, 6), ("bintang-kaki", 1, 6)),
            // New: zigzag rocks (every block is known now).
            Make("7", "Batu Zigzag", ("batu-zigzag", 1, 8), ("garis", 1, 2), ("lompat-merunduk", 1, 8), ("bintang-tangan", 1, 8)),
            Make("8", "Petualang Tangguh", ("bintang-campur", 1, 10), ("batu-zigzag", 1, 10), ("lompat-merunduk", 1, 10), ("garis", 1, 2)),
            // Sulit.
            Make("9", "Kilat", ("bintang-tangan", 2, 10), ("batu", 2, 10), ("lompat-merunduk", 2, 10), ("bintang-kaki", 2, 8), ("merunduk", 2, 8), ("garis", 2, 2)),
            Make("10", "Tantangan Besar", ("bintang-campur", 2, 12), ("batu-zigzag", 2, 12), ("lompat-merunduk", 2, 12), ("garis", 2, 3), ("bintang-kaki", 2, 10), ("lompat-merunduk", 2, 10)),
        };
        // The built-in levels as the teacher has them: a changed one (saved in the "bawaan" folder) takes the
        // place of the original, keeping its number, so the map order and unlocking stay the same.
        public static List<MotionLevel> Examples()
        {
            var list = Defaults();
            for (int i = 0; i < list.Count; i++)
            {
                var changed = Read(Path.Combine(ChangedFolder, list[i].id + ".json"));
                if (changed != null && changed.blocks.Count > 0) { changed.id = list[i].id; list[i] = changed; }
            }
            return list;
        }
        static string ChangedFolder => Path.Combine(Folder, "bawaan");
        public static bool IsChanged(MotionLevel level) => level.IsExample && File.Exists(Path.Combine(ChangedFolder, level.id + ".json"));
        // The built-in level as it was made, for "Kembalikan ke bawaan".
        public static MotionLevel Original(string id) => Defaults().Find(l => l.id == id);
        public static void Restore(MotionLevel level)
        {
            if (!level.IsExample) return;
            var path = Path.Combine(ChangedFolder, level.id + ".json");
            if (File.Exists(path)) File.Delete(path);
        }
        static MotionLevel Read(string file)
        {
            if (!File.Exists(file)) return null;
            try
            {
                var level = JsonUtility.FromJson<MotionLevel>(File.ReadAllText(file));
                if (level == null) return null;
                level.id = Path.GetFileNameWithoutExtension(file); level.blocks ??= new List<LevelBlock>();
                return level;
            }
            catch (Exception e) { Debug.LogWarning("Level not read: " + file + ": " + e.Message); return null; }
        }
        public static List<MotionLevel> Saved()
        {
            var list = new List<MotionLevel>();
            if (!Directory.Exists(Folder)) return list;
            foreach (var file in Directory.GetFiles(Folder, "*.json")) { var level = Read(file); if (level != null) list.Add(level); }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
        // A new level gets its own file; a changed built-in level is kept beside the original (see Examples).
        // Returns false if it could not be written.
        public static bool Save(MotionLevel level)
        {
            try
            {
                if (string.IsNullOrEmpty(level.id)) level.id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                if (string.IsNullOrWhiteSpace(level.name)) level.name = level.IsExample ? Original(level.id)?.name ?? "Level Baru" : "Level Baru";
                string folder = level.IsExample ? ChangedFolder : Folder;
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, level.id + ".json"), JsonUtility.ToJson(level, true));
                return true;
            }
            catch (Exception e) { Debug.LogWarning("Level not saved: " + e.Message); return false; }
        }
        public static void Delete(MotionLevel level)
        {
            if (level.IsExample || string.IsNullOrEmpty(level.id)) return;
            var path = Path.Combine(Folder, level.id + ".json");
            if (File.Exists(path)) File.Delete(path);
        }
        // Best stars of a level, or -1 if it was never finished.
        public static int Best(MotionLevel level) => PlayerPrefs.GetInt(ProgressKey + level.id, -1);
        public static void Record(MotionLevel level, int stars)
        {
            if (string.IsNullOrEmpty(level.id) || stars <= Best(level)) return;
            PlayerPrefs.SetInt(ProgressKey + level.id, Mathf.Max(0, stars)); PlayerPrefs.Save();
        }
        public static void Forget(MotionLevel level) => PlayerPrefs.DeleteKey(ProgressKey + level.id);
        // The first built-in level is open; each next one opens when the one before it is finished.
        public static bool Open(List<MotionLevel> examples, int index) => index <= 0 || (index < examples.Count && Best(examples[index - 1]) >= 0);
    }

    // Results of one played block, for the end of the level (and later the achievement report).
    public struct BlockResult
    {
        public string kind;
        public int difficulty, points, misses;
    }

    // A level, played: one calibration, then each block in turn. Before a block its name and what to do
    // show for a moment on the block's own background; the block ends when its items are done.
    public sealed class LevelGame : MotionGame
    {
        public const int Star = 0, Line = 1, Rock = 2, JumpDuck = 3, Recorded = 4;
        public const float IntroTime = 2.5f;
        // Set before Begin; the first built-in level if not set.
        public MotionLevel Level;
        readonly MotionMechanic[] mechanics = { new StarMechanic(), new LineMechanic(), new RockMechanic(), new JumpDuckMechanic(), new RecordedMechanic() };
        public IReadOnlyList<MotionMechanic> Mechanics => mechanics;
        public int BlockIndex { get; private set; }
        public MotionMechanic Current { get; private set; }
        public BlockKind CurrentKind { get; private set; }
        public bool Introducing => introLeft > 0;
        public bool Complete { get; private set; }
        public readonly List<BlockResult> Results = new List<BlockResult>();
        float introLeft;
        Text introText;
        protected override string Instruction => "Ikuti petunjuk di setiap bagian!";
        protected override bool HandsAndFeetOnly => false;
        // The timer bar shows how far through the level the child is.
        protected override float RoundTime => 1;
        protected override float ClockAfter(float clock, float dt) => Complete ? 0 : Mathf.Max(.001f, 1 - Progress);
        public float Progress
        {
            get
            {
                int n = Level != null ? Level.blocks.Count : 0;
                if (n == 0) return 1;
                float inBlock = Current != null && !Introducing ? Current.Completion : 0;
                return Mathf.Clamp01((Mathf.Max(0, BlockIndex) + inBlock) / n);
            }
        }

        protected override void Setup()
        {
            Level ??= LevelLibrary.Examples()[0];
            foreach (var m in mechanics) { m.Attach(this); m.Reset(); }
            Current = null; CurrentKind = null; BlockIndex = -1; Complete = false; introLeft = 0; Results.Clear();
            introText = Text(Area, "", 52, .1f, .38f, .9f, .66f); introText.horizontalOverflow = HorizontalWrapMode.Wrap; introText.gameObject.SetActive(false);
            var first = Level.blocks.Count > 0 ? LevelBlocks.Find(Level.blocks[0].kind) : null;
            if (first != null) SetBackground(first.background);
        }
        protected override void Calibrating() { foreach (var m in mechanics) m.Calibrating(); }
        protected override void Calibrated() { foreach (var m in mechanics) m.Calibrated(); }
        protected override void UpdateAvatar(float dt) { if (Current == null || Introducing || !Current.DriveAvatar(dt)) base.UpdateAvatar(dt); }

        protected override void Tick(float dt)
        {
            if (Complete) return;
            if (Current == null) { NextBlock(); if (Complete) return; }
            if (introLeft > 0)
            {
                introLeft -= dt;
                if (introLeft > 0) return;
                introText.gameObject.SetActive(false);
                // Only hands and feet count in the star and line blocks; the whole body in the others.
                Sensor.Ignore = Current.HandsAndFeetOnly ? BodyZone : default; Sensor.Clear();
                Current.Begin(); Cue(Current.Instruction, 2.5f);
                return;
            }
            Current.Tick(dt);
            if (!Current.Finished) return;
            Results.Add(new BlockResult { kind = CurrentKind.id, difficulty = (int)Current.Difficulty, points = Current.Points, misses = Current.Misses });
            Current.End(); Current = null; CurrentKind = null;
        }

        void NextBlock()
        {
            BlockIndex++;
            // Unknown blocks, and recorded blocks whose recording is gone or has nothing in it, are left out.
            MotionRecording recording = null;
            for (; BlockIndex < Level.blocks.Count; BlockIndex++)
            {
                var kind = LevelBlocks.Find(Level.blocks[BlockIndex].kind);
                if (kind == null) continue;
                if (!kind.recorded) break;
                recording = RecordingLibrary.Load(Level.blocks[BlockIndex].recording);
                if (recording != null && recording.events.Count > 0) break;
            }
            if (BlockIndex >= Level.blocks.Count) { Complete = true; EndNow(); return; }
            var block = Level.blocks[BlockIndex];
            CurrentKind = LevelBlocks.Find(block.kind);
            Current = mechanics[CurrentKind.game];
            Current.Difficulty = (Difficulty)Mathf.Clamp(block.difficulty, 0, 2);
            Current.Count = Mathf.Clamp(block.count, LevelBlock.MinCount, LevelBlock.MaxCount);
            string title = CurrentKind.name;
            switch (Current)
            {
                case StarMechanic s: s.Where = (StarMechanic.Spots)CurrentKind.variant; break;
                case RockMechanic r: r.Pattern = (RockMechanic.Kind)CurrentKind.variant; break;
                case JumpDuckMechanic j: j.Pattern = (JumpDuckMechanic.Kind)CurrentKind.variant; break;
                case RecordedMechanic m: m.Recording = recording; title = recording.name; break;
            }
            SetBackground(Current is RecordedMechanic ? Current.Background : CurrentKind.background);
            introText.text = $"Bagian {BlockIndex + 1} dari {Level.blocks.Count}\n{title}";
            introText.gameObject.SetActive(true);
            Cue(Current.Instruction, IntroTime + 2.5f);
            introLeft = IntroTime;
        }

        protected override void Finished()
        {
            Current?.End();
            if (Complete) LevelLibrary.Record(Level, Score);
        }
    }
}

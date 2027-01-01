using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Research tools for the thesis experiments (E1-E3). Hidden from children: the researcher opens the panel by
    // tapping the "Misi Gerak" title five times. Only numbers are saved (pose landmarks, model scores, filter
    // output and timing), never camera pictures. Files go to Application.persistentDataPath/Research, one CSV per
    // session; on Android: Android/data/<package>/files/Research (copy with USB file transfer or adb pull).
    public static class ResearchMode
    {
        // Record every normal game too. Off at every app start, so a child's play is never recorded by accident.
        public static bool RecordGames;
        public static int Participant
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt("research.participant", 1), 1, 99);
            set { PlayerPrefs.SetInt("research.participant", Mathf.Clamp(value, 1, 99)); PlayerPrefs.Save(); }
        }
        public static string ParticipantCode => "P" + Participant.ToString("00", CultureInfo.InvariantCulture);
        // Tests point this at a temporary folder.
        public static string FolderOverride;
        public static string Folder => FolderOverride ?? Path.Combine(Application.persistentDataPath, "Research");
        public static int FileCount() => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.csv").Length : 0;
    }

    // One CSV row per pose-model run (found or not), written after the game has applied that pose to the
    // character, so the live filter columns belong to the same sample. Lines starting with '#' are metadata and
    // events (pandas: read_csv(path, comment='#')).
    public sealed class LandmarkRecorder : IDisposable
    {
        public const string Format = "motion_game_landmarks v1";
        // Column-name stems (ASCII) for the 15 joints, the 8 extra BlazePose points and the 12 filtered bones.
        public static readonly string[] JointNames = { "nose", "l_ear", "r_ear", "l_shoulder", "r_shoulder", "l_elbow", "r_elbow",
            "l_wrist", "r_wrist", "l_hip", "r_hip", "l_knee", "r_knee", "l_ankle", "r_ankle" };
        public static readonly string[] ExtraNames = { "l_index", "r_index", "l_pinky", "r_pinky", "l_heel", "r_heel", "l_toe", "r_toe" };
        public static readonly string[] BoneNames = { "l_upper_arm", "l_forearm", "r_upper_arm", "r_forearm", "l_thigh", "l_shin",
            "r_thigh", "r_shin", "torso_up", "shoulder_line", "neck", "ear_line" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public string FilePath { get; }
        public int Rows { get; private set; }
        readonly StreamWriter writer;
        readonly StringBuilder line = new StringBuilder(4096);
        readonly MotionSensor sensor;
        readonly float start;
        int lastRun;
        Vector2Int camera;
        bool closed;

        LandmarkRecorder(string path, string session, MotionSensor sensor, PoseAvatar avatar)
        {
            FilePath = path; this.sensor = sensor; start = Time.unscaledTime; lastRun = sensor.PoseRuns;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            writer.NewLine = "\n";
            string model = sensor.Model.HasValue ? PoseTracker.Label(sensor.Model.Value) : MotionSensor.PreferredModel.HasValue ? PoseTracker.Label(MotionSensor.PreferredModel.Value) : "none";
            writer.WriteLine("# " + Format);
            writer.WriteLine("# participant=" + ResearchMode.ParticipantCode);
            writer.WriteLine("# session=" + session);
            writer.WriteLine("# started=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", Inv));
            writer.WriteLine("# device=" + Clean(SystemInfo.deviceModel) + "; os=" + Clean(SystemInfo.operatingSystem) + "; cpu=" + Clean(SystemInfo.processorType));
            writer.WriteLine("# app=" + Application.version + "; unity=" + Application.unityVersion);
            writer.WriteLine("# model=" + model + "; filter=" + PoseAvatar3D.Filter + "; character=" + CharacterSwitcher.Name + "; avatar=" + (avatar is PoseAvatar3D ? "3D" : "2D")
                + "; pose_interval_s=" + MotionSensor.PoseInterval.ToString(Inv));
            if (PoseAvatar3D.Filter == BoneFilterMode.DirectionalOneEuro || PoseAvatar3D.Filter == BoneFilterMode.UniformOneEuro)
                writer.WriteLine("# one_euro_s2: min_cutoff_hz=" + SphereOneEuro.DefaultMinCutoff.ToString(Inv) + "; beta=" + SphereOneEuro.DefaultBeta.ToString(Inv)
                    + "; derivative_cutoff_hz=" + SphereOneEuro.DerivativeCutoff.ToString(Inv) + "; noise_gain=" + SphereOneEuro.NoiseGain.ToString(Inv));
            if (PoseAvatar3D.Filter == BoneFilterMode.AvgBoundary) writer.WriteLine("# avg_boundary: " + AvgBoundarySettings.Describe(Inv));
            writer.WriteLine("# units: t = seconds since start (end of the model run); *_u,*_v = mirrored screen 0..1 (v up); *_z = relative image depth;");
            writer.WriteLine("#        *_wx,*_wy,*_wz = world landmarks in metres, hip-centred, mirrored (x right, y up, z negative = closer);");
            writer.WriteLine("#        *_vis,*_pres = raw model scores; *_seen = joint used (1) or not (0); b_* = live bone filter (direction, NIS, live)");
            writer.WriteLine(Header());
        }

        // Starts a new file named <participant>_<session>_<date-time>.csv (a suffix keeps names unique).
        public static LandmarkRecorder Start(string session, MotionSensor sensor, PoseAvatar avatar)
        {
            string stem = ResearchMode.ParticipantCode + "_" + Slug(session) + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv);
            string path = Path.Combine(ResearchMode.Folder, stem + ".csv");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(ResearchMode.Folder, stem + "-" + i + ".csv");
            return new LandmarkRecorder(path, session, sensor, avatar);
        }

        static string Header()
        {
            var h = new StringBuilder("frame,t,segment,found,has_world,infer_ms,filter_ms");
            foreach (var j in JointNames) h.Append($",{j}_u,{j}_v,{j}_z,{j}_wx,{j}_wy,{j}_wz,{j}_vis,{j}_pres,{j}_seen");
            foreach (var e in ExtraNames) h.Append($",{e}_u,{e}_v,{e}_wx,{e}_wy,{e}_wz,{e}_vis,{e}_pres,{e}_seen");
            foreach (var b in BoneNames) h.Append($",b_{b}_dx,b_{b}_dy,b_{b}_dz,b_{b}_nis,b_{b}_live");
            return h.ToString();
        }

        // Called once per frame after the game has applied the pose to the character; writes a row for each new run.
        public void Capture(string segment, PoseAvatar avatar)
        {
            if (closed || sensor.PoseRuns == lastRun) return;
            if (sensor.PoseRuns - lastRun > 1) Note("skipped_runs=" + (sensor.PoseRuns - lastRun - 1));
            lastRun = sensor.PoseRuns;
            var size = sensor.CameraSize;
            if (size != camera) { camera = size; Note("camera=" + size.x + "x" + size.y); }
            var p = sensor.Pose;
            var a3 = avatar as PoseAvatar3D;
            line.Clear();
            line.Append(Rows).Append(',');
            Num(sensor.PoseRunAt - start, "0.0000"); line.Append(',');
            line.Append(segment).Append(',');
            line.Append(p.found ? '1' : '0').Append(',').Append(p.found && p.hasWorld ? '1' : '0').Append(',');
            Num(p.milliseconds, "0.00"); line.Append(',');
            if (p.found && a3 != null && a3.BonesActive) Num((float)a3.FilterMilliseconds, "0.0000");
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                if (!p.found) { line.Append(",,,,,,,,,"); continue; }
                line.Append(','); Num(p.joints[i].x, "0.00000"); line.Append(','); Num(p.joints[i].y, "0.00000");
                line.Append(','); Num(p.jointZ[i], "0.00000");
                World(p.hasWorld, p.world[i]);
                line.Append(','); Num(p.visibility[i], "0.0000"); line.Append(','); Num(p.presence[i], "0.0000");
                line.Append(',').Append(p.jointSeen[i] ? '1' : '0');
            }
            for (int i = 0; i < PoseResult.ExtraCount; i++)
            {
                if (!p.found || !p.hasWorld) { line.Append(",,,,,,,,"); continue; }
                line.Append(','); Num(p.extras[i].x, "0.00000"); line.Append(','); Num(p.extras[i].y, "0.00000");
                World(true, p.extraWorld[i]);
                line.Append(','); Num(p.extraVisibility[i], "0.0000"); line.Append(','); Num(p.extraPresence[i], "0.0000");
                line.Append(',').Append(p.extraSeen[i] ? '1' : '0');
            }
            for (int b = 0; b < PoseAvatar3D.BoneCount; b++)
            {
                // Filter output of the active mode (every mode but One Euro 2D works on the 3D direction; One Euro 2D has
                // no bone output and leaves these empty); NIS for the Kalman modes.
                if (a3 == null || !p.found || !a3.BoneHasOutput(b)) { line.Append(",,,,,"); continue; }
                var d = a3.BoneOutput(b);
                line.Append(','); Num(d.x, "0.000000"); line.Append(','); Num(d.y, "0.000000"); line.Append(','); Num(d.z, "0.000000");
                line.Append(',');
                if (PoseAvatar3D.IsKalman(PoseAvatar3D.Filter)) Num((float)a3.BoneKalman(b).LastNis, "0.0000");
                line.Append(',').Append(a3.BoneLive(b) ? '1' : '0');
            }
            writer.WriteLine(line.ToString());
            if (++Rows % 25 == 0) writer.Flush();
        }

        // Event line (e.g. a stimulus shown, calibration finished), stamped with the same clock as the rows.
        public void Note(string text)
        {
            if (closed) return;
            writer.WriteLine("# event t=" + (Time.unscaledTime - start).ToString("0.0000", Inv) + " " + Clean(text));
            writer.Flush();
        }

        public void Dispose()
        {
            if (closed) return;
            Note("end rows=" + Rows);
            closed = true; writer.Dispose();
        }

        void World(bool has, Vector3 w)
        {
            if (!has) { line.Append(",,,"); return; }
            line.Append(','); Num(w.x, "0.00000"); line.Append(','); Num(w.y, "0.00000"); line.Append(','); Num(w.z, "0.00000");
        }
        void Num(float v, string format)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return;
            line.Append(v.ToString(format, Inv));
        }
        static string Clean(string s) => (s ?? "").Replace('\n', ' ').Replace('\r', ' ');
        static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            return sb.ToString().Trim('-');
        }
    }

    // Scripted recording session (about 2 minutes): the same T-pose mapping as the games (its still part is the K1
    // calibration and the E1 still data), then a fixed list of movements, each shown with a short instruction and
    // labelled in the CSV. A short "transisi" segment between steps keeps the child's reaction time out of the
    // labelled data. The clap step shows a star at random moments and logs each as a stimulus event (lag onset).
    public sealed class RecordingSession : MotionGame
    {
        public readonly struct Step
        {
            public readonly string Id, Text; public readonly float Seconds;
            public Step(string id, string text, float seconds) { Id = id; Text = text; Seconds = seconds; }
        }
        public static readonly Step[] Script =
        {
            new Step("diam_tangan_bawah", "Berdiri diam seperti patung, tangan di samping badan", 10),
            new Step("diam_pesawat", "Rentangkan tangan seperti pesawat, tahan!", 10),
            new Step("angkat_pelan", "Angkat dan turunkan kedua tangan pelan-pelan", 15),
            new Step("ayun_cepat", "Ayunkan kedua tangan cepat-cepat!", 10),
            new Step("dorong_depan", "Dorong tangan ke depan, lalu tarik lagi", 10),
            new Step("putar_badan", "Putar badan ke kiri dan ke kanan", 10),
            new Step("tepuk_atas", "Diam dulu... tepuk tangan di atas kepala saat bintang muncul!", 15),
            new Step("jongkok_berdiri", "Jongkok, lalu berdiri lagi", 10),
            new Step("diam_akhir", "Diam lagi seperti patung", 10),
        };
        public const float Transition = 2.5f;
        // Tests run the script faster (all durations divided by this).
        public static float Speed = 1f;
        // Stimulus times inside the clap step (seconds from its start), each moved by up to +-0.8 s at random.
        static readonly float[] Stimuli = { 3f, 7.5f, 12f };
        public static float ScriptTime
        {
            get { float total = 0; foreach (var s in Script) total += s.Seconds + Transition; return total; }
        }
        protected override string Instruction => "Ikuti perintah di layar ya!";
        protected override bool HandsAndFeetOnly => false;
        protected override bool AlwaysRecord => true;
        protected override float RoundTime => ScriptTime / Speed + .5f;
        public int StepIndex { get; private set; }
        public bool InTransition { get; private set; }
        public string CurrentSegment => StepIndex >= Script.Length ? "selesai" : InTransition ? "transisi" : Script[StepIndex].Id;
        float stepTime;
        readonly float[] stimulusAt = new float[3];
        int stimulusNext;
        Image star; float starTime;
        protected override void Setup() { StepIndex = 0; InTransition = true; stepTime = 0; stimulusNext = 0; Score = 0; star = null; }
        protected override string PlaySegment => CurrentSegment;
        protected override void Tick(float dt)
        {
            if (StepIndex >= Script.Length) { Cue("Selesai! Terima kasih!", 1f); return; }
            stepTime += dt;
            var step = Script[StepIndex];
            if (InTransition)
            {
                Cue("Siap-siap: " + step.Text, 1f);
                if (stepTime < Transition / Speed) return;
                InTransition = false; stepTime = 0; stimulusNext = 0;
                Recorder?.Note("step_start " + step.Id);
                if (step.Id == "tepuk_atas")
                    for (int i = 0; i < Stimuli.Length; i++) stimulusAt[i] = (Stimuli[i] + UnityEngine.Random.Range(-.8f, .8f)) / Speed;
            }
            Cue(step.Text + "  (" + Mathf.CeilToInt(step.Seconds / Speed - stepTime) + ")", 1f);
            if (step.Id == "tepuk_atas")
            {
                if (stimulusNext < Stimuli.Length && stepTime >= stimulusAt[stimulusNext])
                {
                    stimulusNext++;
                    if (star != null) Destroy(star.gameObject);
                    star = Sprite("Stimulus", "star", new Vector2(.5f, .86f), .14f); starTime = 1f;
                    Recorder?.Note("stimulus " + stimulusNext);
                }
                if (star != null && (starTime -= dt * Speed) <= 0) { Destroy(star.gameObject); star = null; }
            }
            if (stepTime < step.Seconds / Speed) return;
            Recorder?.Note("step_end " + step.Id);
            if (star != null) { Destroy(star.gameObject); star = null; }
            Score = ++StepIndex; InTransition = true; stepTime = 0;
            if (StepIndex >= Script.Length) EndNow();
        }
    }

    // Researcher panel on the mission menu: participant number, record-every-game switch, scripted session start.
    static class ResearchPanel
    {
        public static RectTransform Build(RectTransform parent, Action startSession)
        {
            var panel = UiKit.Panel("Research panel", parent, new Color(.03f, .06f, .05f, .82f)); UiKit.Anchor(panel, 0, 0, 1, 1);
            panel.GetComponent<Image>().raycastTarget = true;
            var card = UiKit.Panel("Card", panel, UiKit.Paper, false); UiKit.Anchor(card, .26f, .08f, .74f, .92f);
            var title = UiKit.Label(card, "Mode Peneliti", 40); UiKit.Anchor(title.rectTransform, .05f, .88f, .95f, .97f); title.alignment = TextAnchor.MiddleCenter;
            var who = UiKit.Label(card, "", 34); UiKit.Anchor(who.rectTransform, .3f, .76f, .7f, .86f); who.alignment = TextAnchor.MiddleCenter;
            void ShowWho() => who.text = "Peserta: " + ResearchMode.ParticipantCode;
            ShowWho();
            var minus = UiKit.Button(card, "\u2212", () => { ResearchMode.Participant--; ShowWho(); }, false, 60); minus.name = "ParticipantDown";
            UiKit.Anchor((RectTransform)minus.transform, .08f, .76f, .27f, .86f);
            var plus = UiKit.Button(card, "+", () => { ResearchMode.Participant++; ShowWho(); }, false, 60); plus.name = "ParticipantUp";
            UiKit.Anchor((RectTransform)plus.transform, .73f, .76f, .92f, .86f);
            // Detection model and bone filter (moved here from the children's menu).
            var model = UiKit.Button(card, MotionMissionMenu.ModelName(MotionSensor.PreferredModel), () => { }, false, 56); model.name = "Model";
            UiKit.Anchor((RectTransform)model.transform, .08f, .64f, .49f, .74f);
            var modelLabel = model.GetComponentInChildren<Text>();
            model.onClick.AddListener(() => { MotionMissionMenu.CycleModel(); modelLabel.text = MotionMissionMenu.ModelName(MotionSensor.PreferredModel); });
            var filter = UiKit.Button(card, MotionMissionMenu.FilterName(PoseAvatar3D.Filter), () => { }, false, 56); filter.name = "FilterMode";
            UiKit.Anchor((RectTransform)filter.transform, .51f, .64f, .92f, .74f);
            var filterLabel = filter.GetComponentInChildren<Text>();
            MotionMissionMenu.ShowFilter(filterLabel, PoseAvatar3D.Filter);
            filter.onClick.AddListener(() => { MotionMissionMenu.CycleFilter(); MotionMissionMenu.ShowFilter(filterLabel, PoseAvatar3D.Filter); });
            var record = UiKit.Button(card, RecordName(), () => { }, false, 60); record.name = "RecordGames";
            UiKit.Anchor((RectTransform)record.transform, .08f, .52f, .92f, .62f);
            var recordLabel = record.GetComponentInChildren<Text>();
            record.onClick.AddListener(() => { ResearchMode.RecordGames = !ResearchMode.RecordGames; recordLabel.text = RecordName(); });
            var start = UiKit.Button(card, "Mulai sesi rekaman (\u00b1" + Mathf.CeilToInt(RecordingSession.ScriptTime / 60f + .5f) + " menit)", () => startSession(), true, 60);
            start.name = "StartRecording";
            UiKit.Anchor((RectTransform)start.transform, .08f, .4f, .92f, .5f);
            RectTransform avgPanel = null;
            var avg = UiKit.Button(card, "Atur Avg + Batas", () =>
            {
                if (avgPanel == null) avgPanel = AvgBoundaryPanel.Build(panel);
                avgPanel.gameObject.SetActive(true); avgPanel.SetAsLastSibling();
            }, false, 56); avg.name = "AvgSettings";
            UiKit.Anchor((RectTransform)avg.transform, .08f, .28f, .92f, .38f);
            var info = UiKit.Label(card, "", 18); UiKit.Anchor(info.rectTransform, .06f, .14f, .94f, .27f); info.alignment = TextAnchor.MiddleCenter;
            info.text = "Hanya angka titik tubuh yang disimpan, tanpa video.\n" + ResearchMode.FileCount() + " file di:\n" + ResearchMode.Folder;
            var close = UiKit.Button(card, "Tutup", () => panel.gameObject.SetActive(false), false, 60); close.name = "CloseResearch";
            UiKit.Anchor((RectTransform)close.transform, .3f, .03f, .7f, .13f);
            panel.gameObject.AddComponent<ResearchPanelRefresh>().Bind(info);
            return panel;
        }
        static string RecordName() => "Rekam saat main game: " + (ResearchMode.RecordGames ? "NYALA" : "mati");
    }

    // The Avg + Batas numbers, each with − and +. Changes apply at once and are saved on the device.
    static class AvgBoundaryPanel
    {
        public static RectTransform Build(RectTransform parent)
        {
            var panel = UiKit.Panel("Avg settings", parent, new Color(.03f, .06f, .05f, .6f)); UiKit.Anchor(panel, 0, 0, 1, 1);
            panel.GetComponent<Image>().raycastTarget = true;
            var card = UiKit.Panel("Card", panel, UiKit.Paper, false); UiKit.Anchor(card, .26f, .08f, .74f, .92f);
            var title = UiKit.Label(card, "Avg + Batas", 40); UiKit.Anchor(title.rectTransform, .05f, .88f, .95f, .97f); title.alignment = TextAnchor.MiddleCenter;
            var inv = CultureInfo.InvariantCulture;
            var rows = new System.Collections.Generic.List<Action>();
            void Row(string name, float top, Func<string> show, Action<float> change, float step)
            {
                var label = UiKit.Label(card, "", 28); UiKit.Anchor(label.rectTransform, .25f, top - .1f, .75f, top); label.alignment = TextAnchor.MiddleCenter;
                Action refresh = () => label.text = show();
                rows.Add(refresh);
                var minus = UiKit.Button(card, "\u2212", () => { change(-step); foreach (var r in rows) r(); }, false, 56); minus.name = name + "Down";
                UiKit.Anchor((RectTransform)minus.transform, .06f, top - .1f, .23f, top);
                var plus = UiKit.Button(card, "+", () => { change(step); foreach (var r in rows) r(); }, false, 56); plus.name = name + "Up";
                UiKit.Anchor((RectTransform)plus.transform, .77f, top - .1f, .94f, top);
            }
            float W() => AvgBoundarySettings.WindowSeconds; float B() => AvgBoundarySettings.BoundaryDeg;
            float H() => AvgBoundarySettings.HoldTime; float G() => AvgBoundarySettings.GlideTime;
            Row("Window", .86f, () => "Jendela rata-rata: " + W().ToString("0.00", inv) + " s", d => AvgBoundarySettings.Set(W() + d, B(), H(), G()), .05f);
            Row("Boundary", .74f, () => "Batas: " + B().ToString("0.0", inv) + "\u00b0", d => AvgBoundarySettings.Set(W(), B() + d * 10f, H(), G()), .05f);
            Row("Hold", .62f, () => "Waktu tahan: " + H().ToString("0.00", inv) + " s", d => AvgBoundarySettings.Set(W(), B(), H() + d, G()), .05f);
            Row("Glide", .50f, () => "Waktu meluncur: " + G().ToString("0.00", inv) + " s", d => AvgBoundarySettings.Set(W(), B(), H(), G() + d * .4f), .05f);
            var help = UiKit.Label(card, "Jendela: rata-rata berapa detik terakhir. Batas: gerakan lebih kecil dari ini diabaikan.\n"
                + "Tahan: berapa lama harus di luar batas sebelum bergerak. Meluncur: kecepatan pindah ke posisi baru.", 18);
            UiKit.Anchor(help.rectTransform, .06f, .26f, .94f, .39f); help.alignment = TextAnchor.MiddleCenter;
            var reset = UiKit.Button(card, "Kembali ke bawaan", () => { AvgBoundarySettings.ResetDefaults(); foreach (var r in rows) r(); }, false, 56); reset.name = "AvgDefaults";
            UiKit.Anchor((RectTransform)reset.transform, .08f, .15f, .92f, .25f);
            var close = UiKit.Button(card, "Tutup", () => panel.gameObject.SetActive(false), false, 60); close.name = "CloseAvg";
            UiKit.Anchor((RectTransform)close.transform, .3f, .03f, .7f, .13f);
            foreach (var r in rows) r();
            return panel;
        }
    }

    // Keeps the file count current whenever the panel is shown again.
    sealed class ResearchPanelRefresh : MonoBehaviour
    {
        Text info;
        public void Bind(Text text) => info = text;
        void OnEnable()
        {
            if (info != null) info.text = "Hanya angka titik tubuh yang disimpan, tanpa video.\n" + ResearchMode.FileCount() + " file di:\n" + ResearchMode.Folder;
        }
    }
}

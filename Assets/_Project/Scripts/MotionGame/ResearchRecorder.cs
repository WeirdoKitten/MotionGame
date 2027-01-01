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
        // Recording conditions typed in by the researcher (written to every CSV header): camera-to-heel distance in
        // metres (taped mark on the floor) and the light at the participant's chest in lux (0 = not measured).
        public static float DistanceM
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat("research.distance", 2f), .5f, 5f);
            set { PlayerPrefs.SetFloat("research.distance", Mathf.Clamp(Mathf.Round(value * 10f) / 10f, .5f, 5f)); PlayerPrefs.Save(); }
        }
        public static int Lux
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt("research.lux", 0), 0, 2000);
            set { PlayerPrefs.SetInt("research.lux", Mathf.Clamp(value, 0, 2000)); PlayerPrefs.Save(); }
        }
        public static string Conditions(CultureInfo inv) =>
            "distance_m=" + DistanceM.ToString("0.0", inv) + "; lux=" + (Lux > 0 ? Lux.ToString(inv) : "not_measured");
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
        float rateAt; int rateFrames, rateRender;
        // Camera and render frame rates, logged every RateEvery seconds (the pose rate follows from the rows).
        public const float RateEvery = 5f;

        LandmarkRecorder(string path, string session, MotionSensor sensor, PoseAvatar avatar)
        {
            FilePath = path; this.sensor = sensor; start = Time.unscaledTime; lastRun = sensor.PoseRuns;
            rateAt = start; rateFrames = sensor.Frames; rateRender = Time.frameCount;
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
            if (PoseAvatar3D.Filter == BoneFilterMode.AvgBoundary) writer.WriteLine("# avg_boundary: " + AvgBoundarySettings.Describe(Inv));
            writer.WriteLine("# filter_params: " + PoseAvatar3D.DescribeFilterParams());
            writer.WriteLine("# conditions: " + ResearchMode.Conditions(Inv));
            writer.WriteLine("# units: t = seconds since start (end of the model run); *_u,*_v = mirrored screen 0..1 (v up); *_z = relative image depth;");
            writer.WriteLine("#        *_wx,*_wy,*_wz = world landmarks in metres, hip-centred, mirrored (x right, y up, z negative = closer);");
            writer.WriteLine("#        *_vis,*_pres = raw model scores; *_seen = joint used (1) or not (0); b_* = live bone filter (direction, NIS, live)");
            writer.WriteLine("# timing: the camera is polled once per rendered frame, so t is quantised to the frame time (see the rates events);");
            writer.WriteLine("#        calibration_sigma events = bone vector noise covariance in m^2 (xx xy xz yy yz zz), mean length L (m), samples n");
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
            if (closed) return;
            float now = Time.unscaledTime;
            if (now - rateAt >= RateEvery)
            {
                float span = now - rateAt;
                Note("rates camera_fps=" + ((sensor.Frames - rateFrames) / span).ToString("0.0", Inv) + " render_fps=" + ((Time.frameCount - rateRender) / span).ToString("0.0", Inv));
                rateAt = now; rateFrames = sensor.Frames; rateRender = Time.frameCount;
            }
            if (sensor.PoseRuns == lastRun) return;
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

    // Scripted recording session for the One Euro experiment (proposal III.6): the usual 5 s T-pose mapping (K1
    // calibration), then for each arm orientation (0, 45, 80 deg; the order turns with the participant number) a
    // positioning step and five labelled segments: still, swing A vertical, swing A horizontal, swing B horizontal,
    // still again; a rest between orientations. Swings follow a moving dot and a 60 bpm tick, and their amplitude,
    // frequency and guide phase go into the step_start event. A short "transisi" segment before each step keeps the
    // reaction time out of the labelled data. The character stays hidden (it still tracks and filters) and no music plays.
    public sealed class RecordingSession : MotionGame
    {
        public enum Kind { Position, Still, Swing, Rest }
        public readonly struct Step
        {
            public readonly string Id, Text; public readonly float Seconds; public readonly Kind Kind;
            // Swings: amplitude (deg, half the range), frequency (Hz), plane, and whether the guide starts at one end
            // (-cos) instead of the middle (sin).
            public readonly float Amplitude, Frequency; public readonly bool Vertical, StartAtEnd;
            public Step(string id, string text, float seconds, Kind kind, float amplitude = 0, float frequency = 0, bool vertical = false, bool startAtEnd = false)
            {
                Id = id; Text = text; Seconds = seconds; Kind = kind;
                Amplitude = amplitude; Frequency = frequency; Vertical = vertical; StartAtEnd = startAtEnd;
            }
        }
        public static readonly int[] Orientations = { 0, 45, 80 };
        // Every order of the three orientations (two 3x3 Latin squares, so each one follows each other one equally
        // often); participant n gets order (n - 1) mod 6.
        static readonly int[][] Orders =
        {
            new[] { 0, 45, 80 }, new[] { 45, 80, 0 }, new[] { 80, 0, 45 },
            new[] { 0, 80, 45 }, new[] { 80, 45, 0 }, new[] { 45, 0, 80 },
        };
        public static int[] OrientationOrder(int participant) => Orders[((participant - 1) % Orders.Length + Orders.Length) % Orders.Length];
        public const float PositionSeconds = 10, StillSeconds = 10, SwingASeconds = 10, SwingBSeconds = 20, RestSeconds = 30;
        public const float SwingAAmplitude = 40, SwingAFrequency = .5f, SwingBAmplitude = 20, SwingBFrequency = .1f;
        public const float BeatSeconds = 1f; // metronome, 60 bpm

        static string Pose(int deg) => deg == 0 ? "rentangkan kedua lengan lurus ke samping"
            : deg == 45 ? "arahkan kedua lengan serong 45\u00b0 ke depan, setinggi bahu"
            : "arahkan kedua lengan hampir lurus ke kamera (" + deg + "\u00b0), setinggi bahu";

        public static Step[] BuildScript(int participant)
        {
            var list = new System.Collections.Generic.List<Step>();
            var order = OrientationOrder(participant);
            for (int i = 0; i < order.Length; i++)
            {
                int deg = order[i]; string o = "o" + deg;
                if (i > 0) list.Add(new Step("istirahat", "Istirahat, turunkan lengan", RestSeconds, Kind.Rest));
                list.Add(new Step(o + "_posisi", "Orientasi " + deg + "\u00b0: berdiri di tanda, " + Pose(deg), PositionSeconds, Kind.Position));
                list.Add(new Step(o + "_diam1", "Tahan lengan di " + deg + "\u00b0, diam seperti patung", StillSeconds, Kind.Still));
                list.Add(new Step(o + "_ayunA_tegak", "Ayunkan kedua lengan naik-turun \u00b140\u00b0 mengikuti titik (bolak-balik 2 ketukan)",
                    SwingASeconds, Kind.Swing, SwingAAmplitude, SwingAFrequency, vertical: true));
                list.Add(deg == 0
                    ? new Step(o + "_ayunA_datar", "Ayunkan kedua lengan ke depan sampai 80\u00b0 lalu kembali ke samping, mengikuti titik",
                        SwingASeconds, Kind.Swing, SwingAAmplitude, SwingAFrequency, startAtEnd: true)
                    : new Step(o + "_ayunA_datar", "Ayunkan kedua lengan bersama ke kiri-kanan \u00b140\u00b0 mengikuti titik",
                        SwingASeconds, Kind.Swing, SwingAAmplitude, SwingAFrequency));
                list.Add(deg == 0
                    ? new Step(o + "_ayunB_datar", "Pelan: ayunkan kedua lengan ke depan sampai 40\u00b0 lalu kembali, mengikuti titik (10 ketukan)",
                        SwingBSeconds, Kind.Swing, SwingBAmplitude, SwingBFrequency, startAtEnd: true)
                    : new Step(o + "_ayunB_datar", "Pelan: ayunkan kedua lengan bersama ke kiri-kanan \u00b120\u00b0 mengikuti titik (10 ketukan)",
                        SwingBSeconds, Kind.Swing, SwingBAmplitude, SwingBFrequency));
                list.Add(new Step(o + "_diam2", "Tahan lagi lengan di " + deg + "\u00b0, diam seperti patung", StillSeconds, Kind.Still));
            }
            return list.ToArray();
        }
        // The script of the current participant.
        public static Step[] Script => BuildScript(ResearchMode.Participant);
        public const float Transition = 3f;
        // Tests run the script faster (all durations divided by this).
        public static float Speed = 1f;
        public static float ScriptTime
        {
            get { float total = 0; foreach (var s in Script) total += s.Seconds + Transition; return total; }
        }
        protected override string Instruction => "Ikuti perintah di layar ya!";
        protected override bool HandsAndFeetOnly => false;
        protected override bool AlwaysRecord => true;
        protected override bool HideAvatar => true;
        protected override bool PlayMusic => false;
        protected override float RoundTime => ScriptTime / Speed + .5f;
        public int StepIndex { get; private set; }
        public bool InTransition { get; private set; }
        public Step[] Steps => steps;
        public string CurrentSegment => StepIndex >= steps.Length ? "selesai" : InTransition ? "transisi" : steps[StepIndex].Id;
        // The tempo guide (null until the first swing) and the dot's position along it, -1..1.
        public RectTransform Guide { get; private set; }
        public float GuidePhase { get; private set; }
        Step[] steps = new Step[0];
        float stepTime;
        int beat;
        bool orderNoted;
        Image dot;
        protected override void Setup()
        {
            steps = Script; StepIndex = 0; InTransition = true; stepTime = 0; Score = 0; beat = -1; orderNoted = false;
            ShowGuide(null, 0f);
        }
        protected override string PlaySegment => CurrentSegment;
        protected override void Tick(float dt)
        {
            if (!orderNoted) { Recorder?.Note("orientation_order=" + string.Join(",", OrientationOrder(ResearchMode.Participant))); orderNoted = true; }
            if (StepIndex >= steps.Length) { Cue("Selesai! Terima kasih!", 1f); ShowGuide(null, 0f); return; }
            stepTime += dt;
            var step = steps[StepIndex];
            if (InTransition)
            {
                Cue("Siap-siap: " + step.Text, 1f);
                ShowGuide(step.Kind == Kind.Swing ? (Step?)step : null, step.StartAtEnd ? -1f : 0f);
                if (stepTime < Transition / Speed) return;
                InTransition = false; stepTime = 0; beat = -1;
                var inv = CultureInfo.InvariantCulture;
                Recorder?.Note("step_start " + step.Id + (step.Kind != Kind.Swing ? "" :
                    " amp_deg=" + step.Amplitude.ToString(inv) + " freq_hz=" + step.Frequency.ToString(inv)
                    + " plane=" + (step.Vertical ? "tegak" : "datar") + " guide=" + (step.StartAtEnd ? "-cos" : "sin")));
            }
            Cue(step.Text + "  (" + Mathf.CeilToInt(step.Seconds / Speed - stepTime) + ")", 1f);
            if (step.Kind == Kind.Swing)
            {
                float tau = stepTime * Speed, wt = 2f * Mathf.PI * step.Frequency * tau;
                ShowGuide(step, step.StartAtEnd ? -Mathf.Cos(wt) : Mathf.Sin(wt));
                int now = Mathf.FloorToInt(tau / BeatSeconds);
                if (now > beat) { beat = now; MotionSfx.Play(Sfx.Tick); }
            }
            else ShowGuide(null, 0f);
            if (stepTime < step.Seconds / Speed) return;
            Recorder?.Note("step_end " + step.Id);
            Score = ++StepIndex; InTransition = true; stepTime = 0;
            if (StepIndex >= steps.Length) { ShowGuide(null, 0f); EndNow(); }
        }

        // A track across the middle of the screen (upright for vertical swings) and a star that moves along it.
        void ShowGuide(Step? step, float phase)
        {
            if (step == null) { if (Guide != null) Guide.gameObject.SetActive(false); return; }
            if (Guide == null)
            {
                Guide = UiKit.Rect("Tempo guide", area);
                var track = UiKit.Panel("Track", Guide, new Color(1f, 1f, 1f, .45f)); UiKit.Anchor(track, 0, 0, 1, 1);
                dot = MotionUi.Picture(Guide, "Dot", "star");
            }
            Guide.gameObject.SetActive(true);
            bool up = step.Value.Vertical;
            if (up) UiKit.Anchor(Guide, .495f, .2f, .505f, .8f); else UiKit.Anchor(Guide, .2f, .495f, .8f, .505f);
            GuidePhase = Mathf.Clamp(phase, -1f, 1f);
            float at = .5f + .5f * GuidePhase;
            var r = dot.rectTransform;
            r.anchorMin = r.anchorMax = up ? new Vector2(.5f, at) : new Vector2(at, .5f);
            r.sizeDelta = new Vector2(90, 90); r.anchoredPosition = Vector2.zero;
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
            UiKit.Anchor((RectTransform)avg.transform, .08f, .28f, .49f, .38f);
            RectTransform conditionsPanel = null;
            var conditions = UiKit.Button(card, "Jarak & cahaya", () =>
            {
                if (conditionsPanel == null) conditionsPanel = ConditionsPanel.Build(panel);
                conditionsPanel.gameObject.SetActive(true); conditionsPanel.SetAsLastSibling();
            }, false, 56); conditions.name = "Conditions";
            UiKit.Anchor((RectTransform)conditions.transform, .51f, .28f, .92f, .38f);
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

    // Recording conditions (distance and light), each with - and +, saved on the device and written to every CSV,
    // plus the orientation order the current participant will get.
    static class ConditionsPanel
    {
        public static RectTransform Build(RectTransform parent)
        {
            var panel = UiKit.Panel("Conditions", parent, new Color(.03f, .06f, .05f, .6f)); UiKit.Anchor(panel, 0, 0, 1, 1);
            panel.GetComponent<Image>().raycastTarget = true;
            var card = UiKit.Panel("Card", panel, UiKit.Paper, false); UiKit.Anchor(card, .26f, .08f, .74f, .92f);
            var title = UiKit.Label(card, "Kondisi rekaman", 40); UiKit.Anchor(title.rectTransform, .05f, .88f, .95f, .97f); title.alignment = TextAnchor.MiddleCenter;
            var inv = CultureInfo.InvariantCulture;
            var rows = new System.Collections.Generic.List<Action>();
            void Row(string name, float top, Func<string> show, Action<int> change)
            {
                var label = UiKit.Label(card, "", 28); UiKit.Anchor(label.rectTransform, .25f, top - .1f, .75f, top); label.alignment = TextAnchor.MiddleCenter;
                rows.Add(() => label.text = show());
                var minus = UiKit.Button(card, "\u2212", () => { change(-1); foreach (var r in rows) r(); }, false, 56); minus.name = name + "Down";
                UiKit.Anchor((RectTransform)minus.transform, .06f, top - .1f, .23f, top);
                var plus = UiKit.Button(card, "+", () => { change(1); foreach (var r in rows) r(); }, false, 56); plus.name = name + "Up";
                UiKit.Anchor((RectTransform)plus.transform, .77f, top - .1f, .94f, top);
            }
            Row("Distance", .84f, () => "Jarak kamera: " + ResearchMode.DistanceM.ToString("0.0", inv) + " m", d => ResearchMode.DistanceM += d * .1f);
            Row("Lux", .70f, () => "Cahaya: " + (ResearchMode.Lux > 0 ? ResearchMode.Lux + " lux" : "belum diukur"), d => ResearchMode.Lux += d * 10);
            var order = UiKit.Label(card, "", 22); UiKit.Anchor(order.rectTransform, .06f, .42f, .94f, .56f); order.alignment = TextAnchor.MiddleCenter;
            rows.Add(() => order.text = "Urutan orientasi " + ResearchMode.ParticipantCode + ": "
                + string.Join(" \u2192 ", Array.ConvertAll(RecordingSession.OrientationOrder(ResearchMode.Participant), d => d + "\u00b0")));
            var help = UiKit.Label(card, "Jarak: dari kamera ke tumit (tanda di lantai). Cahaya: luxmeter di dada peserta.\n"
                + "Keduanya tercatat di setiap file CSV.", 18);
            UiKit.Anchor(help.rectTransform, .06f, .26f, .94f, .4f); help.alignment = TextAnchor.MiddleCenter;
            var close = UiKit.Button(card, "Tutup", () => panel.gameObject.SetActive(false), false, 60); close.name = "CloseConditions";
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

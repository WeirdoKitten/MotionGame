using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FamilyAdventure.Presentation
{
    // Pose-driven articulated 3D cartoon character rendered through a dedicated transparent URP studio camera
    // into a RenderTexture displayed inside the MotionGame Canvas. Joints are placed in the camera plane (screen
    // x/y only); BlazePose depth (jointZ) only turns the body and head, through a dead zone and slow smoothing,
    // because it is far noisier than x/y and has a different scale. Hands and feet project back onto the screen
    // exactly where Touches() tests them.
    // Also supports drop-in Humanoid 3D prefabs placed at Resources/Motion/Avatar3D/Character.prefab.
    public sealed class PoseAvatar3D : PoseAvatar
    {
        const int AvatarLayer = 2; // Built-in "Ignore Raycast" layer, isolated from scene UI.
        const float RefW = 1440f, RefH = 900f;
        const float CamDist = 11f;
        const float CamFov = 26f;
        const float HoldTime = .6f;
        const float SmoothRate = 22f;
        const float ScaleSmoothRate = 6f;

        static readonly Vector3 StageOrigin = new Vector3(0f, -200f, 0f);

        RectTransform canvasRect;
        RawImage displayImage;
        GameObject stageRoot;
        Camera studioCamera;
        RenderTexture renderTexture;
        float rtAspect = -1f;

        // Built-in stylized 3D character rig parts.
        Transform characterRoot;
        Transform torsoRoot;
        Transform headRoot;
        GameObject normalEyesGroup, happyEyesGroup, oopsEyesGroup;
        Transform normalLeftEye, normalRightEye;
        Transform leftBrow, rightBrow;
        GameObject normalMouth, happyMouth, oopsMouth;

        struct ArmRig
        {
            public Transform shoulderBall, upperSleeve, upperSkin, elbowBall, forearm, wristBall, handRoot;
        }
        struct LegRig
        {
            public Transform hipBall, upperShorts, upperSkin, kneeBall, lowerSkin, lowerSock, ankleBall, shoeRoot;
        }
        ArmRig leftArm, rightArm;
        LegRig leftLeg, rightLeg;

        // Characters: the original kid built from shapes (kidRoot) and the CH_ChibiBoy humanoid model (chibiRig).
        // Both are driven from the same skeleton; only the active one is shown. Joint limits come from the active
        // character's profile (JointLimitProfile, editable assets in Resources/Characters).
        Transform kidRoot;
        HumanoidCharacterRig chibiRig;
        AvatarCharacter activeCharacter = AvatarCharacter.Kid;
        JointLimitProfile profile;
        public AvatarCharacter ActiveCharacter => activeCharacter;
        public JointLimitProfile Profile => profile != null ? profile : (profile = JointLimitProfile.Load(activeCharacter));
        public HumanoidCharacterRig ChibiRig => chibiRig;

        // Filtering & animation state.
        readonly OneEuroFilter[] jointFilterX = new OneEuroFilter[PoseResult.JointCount];
        readonly OneEuroFilter[] jointFilterY = new OneEuroFilter[PoseResult.JointCount];
        readonly OneEuroFilter[] jointFilterZ = new OneEuroFilter[PoseResult.JointCount];
        readonly Vector3[] filteredJoints = new Vector3[PoseResult.JointCount];
        readonly Vector3[] displayJoints = new Vector3[PoseResult.JointCount];
        readonly bool[] hasSeenJoint = new bool[PoseResult.JointCount];
        readonly float[] jointUnseenAge = new float[PoseResult.JointCount];

        readonly OneEuroFilter[] limbFilterX = new OneEuroFilter[4];
        readonly OneEuroFilter[] limbFilterY = new OneEuroFilter[4];
        readonly Vector2[] filteredLimbs = new Vector2[4];
        readonly Vector2[] displayLimbs = new Vector2[4];
        readonly bool[] hasSeenLimb = new bool[4];
        readonly float[] limbUnseenAge = new float[4];

        float lastPoseTime = -1f;
        float bodyScale = 1.05f;
        float bodyScalePx = 150f;
        bool hasDisplay;
        bool hasLivePose;
        float animClock;

        // Floor: a slowly moving sole height. The lower foot is kept on it (the whole body shifts a little), so the
        // character stands instead of hovering and tracking jitter does not bob it up and down. A clear jump with
        // both feet seen is allowed to leave the floor.
        const float FloorRate = 1.5f, GroundShiftRate = 12f, SoleDrop = .14f, AirGap = .18f, MaxGroundShift = .3f;
        bool hasFloor;
        float floorY, groundShift;
        Vector3 lastSoleL, lastSoleR, lastHipL, lastHipR, lastAnkleL, lastAnkleR;
        public bool HasFloor => hasFloor;

        // Foot planting: a foot resting on the floor is locked in place (knee solved by two-bone IK), together with
        // its toe direction and shoe offset. Each planted foot has a boundary in space and time: the tracked ankle
        // must stay outside StepBoundary for StepHold seconds before the foot moves, and then it glides to the new
        // spot (StepGlide) instead of jumping. Lifting it or moving it far releases it at once (blended).
        const float PlantGap = .06f, LiftGap = .09f, ReleaseDist = .2f, PlantSpeed = .9f;
        const float StraightMin = .9f, StretchMax = 1.06f;
        const float StepBoundary = .06f, StepHold = .2f, StepGlide = .06f, PlantBlendRate = 8f, FootYawRate = 10f;
        readonly bool[] planted = new bool[2], stepping = new bool[2];
        readonly float[] outsideTime = new float[2], plantWeight = new float[2], shownFootYaw = new float[2];
        readonly bool[] hasShownFootYaw = new bool[2];
        readonly Vector3[] plantAnkle = new Vector3[2], prevAnkle = new Vector3[2], plantOffset = new Vector3[2];
        readonly bool[] hasPrevAnkle = new bool[2];
        public bool FootPlanted(int side) => planted[side < 0 ? 0 : 1];

        // Hips at the frame edge (child close to the camera) are guesses: the body then hangs from the shoulders
        // and stands upright, blending over a quarter second so it does not jump.
        float hipTrust = 1f;

        // Still-lock (space + time boundary, then glide): a point holds still while the tracked one stays inside
        // `boundary`; it moves only after staying outside for `hold` seconds, or at once when it is 3x outside,
        // and then glides there (time constant `glide`) instead of jumping. Used for the body root and elbows
        // (elbows relative to their shoulder). Off in the "no filter" mode so that mode shows raw tracking.
        // A glide also ends once the target has settled (a short and a slow mean of it agree and the held point is
        // near the short mean): with noise the sample itself rarely comes within a quarter boundary, which kept the
        // glide going for good and let the body follow the noise (it slowly sank).
        const float FastMeanTime = .08f, SlowMeanTime = .4f, SettleShare = .5f;
        struct StillLock
        {
            bool has, gliding; float outside; Vector3 held, fast, slow;
            public Vector3 Step(Vector3 x, float boundary, float hold, float glide, float dt)
            {
                if (!has) { has = true; held = fast = slow = x; return x; }
                fast = Vector3.Lerp(fast, x, 1f - Mathf.Exp(-dt / FastMeanTime));
                slow = Vector3.Lerp(slow, x, 1f - Mathf.Exp(-dt / SlowMeanTime));
                float off = (x - held).magnitude;
                if (gliding || off > boundary * 3f)
                {
                    gliding = true; outside = 0f;
                    held = Vector3.Lerp(held, x, 1f - Mathf.Exp(-dt / glide));
                    bool settled = (fast - held).magnitude < boundary * SettleShare && (fast - slow).magnitude < boundary * SettleShare;
                    if ((x - held).magnitude < boundary * .25f || settled) gliding = false;
                }
                else if (off > boundary) { outside += dt; if (outside >= hold) gliding = true; }
                else outside = 0f;
                return held;
            }
            public void Reset() { has = gliding = false; outside = 0f; }
        }
        const float RootBoundary = .04f, RootHold = .15f, RootGlide = .06f;
        const float ElbowBoundary = .045f, ElbowHold = .1f, ElbowGlide = .05f;
        StillLock rootLock, elbowLockL, elbowLockR, scaleLock;
        const float ScaleBoundary = .04f, ScaleHold = .3f, ScaleGlide = .15f;
        float refScale;
        /// <summary>Distance to the camera relative to the first tracked frame (1 = same, 2 = twice as far), from
        /// the foreshortening-corrected body size. A monocular estimate: good for "closer / farther", not metres.</summary>
        public float RelativeDistance => refScale > 0f && bodyScale > 0f ? refScale / bodyScale : 1f;
        public float BodyScale => bodyScale;

        // Share of a bone that lies in the picture plane (1 = flat to the camera), from its 3D direction; at least `min`.
        float InPlane(int bone, float min)
        {
            if (!BoneLive(bone)) return 1f;
            Vector3 d = boneDisplay[bone];
            return Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, 1f - d.z * d.z)), min, 1f);
        }
        Vector3 lastElbowL, lastElbowR;
        public Vector3 ElbowPoint(int side) => side < 0 ? lastElbowL : lastElbowR;
        static bool StillLocks => Filter != BoneFilterMode.Raw;
        public float HipTrust => hipTrust;
        /// <summary>Lower sole height minus the floor, in body heights (torso lengths); 0 = standing on it.</summary>
        public float SoleGap => hasFloor ? (Mathf.Min(lastSoleL.y, lastSoleR.y) - floorY) / Mathf.Max(1e-4f, bodyScale) : 0f;
        /// <summary>Last drawn hip and ankle of one leg (side -1 = left), stage space. For tests.</summary>
        public Vector3 HipPoint(int side) => side < 0 ? lastHipL : lastHipR;
        public Vector3 AnklePoint(int side) => side < 0 ? lastAnkleL : lastAnkleR;
        public Vector3 KneePoint(int side) => side < 0 ? lastKneeL : lastKneeR;
        Vector3 lastKneeL, lastKneeR;
        float prevCenterU = .5f;
        Quaternion smoothHeadRot = Quaternion.identity;
        Quaternion smoothTorsoRot = Quaternion.identity;
        // Depth-driven rotations (degrees), smoothed slowly: BlazePose Z is too noisy to place joints.
        float smoothYaw, smoothPitch, smoothHeadPitch;
        // Rotation targets from BlazePose world landmarks (metres, consistent scale), refreshed per pose sample.
        bool depthFromWorld;
        float worldYaw, worldPitch, worldHeadPitch, headDepthBaseline;
        bool hasHeadBaseline;
        // Palm normals and foot yaw from the extra BlazePose points (world space), smoothed.
        readonly Vector3[] palmNormal = new Vector3[2];
        readonly bool[] hasPalm = new bool[2];
        readonly float[] footYaw = new float[2];
        readonly bool[] hasFootYaw = new bool[2];

        // Uncertainty-aware bone filter (K1-K3, see BoneDirectionFilter.cs): one SphereKalman per limb bone,
        // driven by BlazePose world landmarks. Upper arm, forearm, thigh, shin for the left then right side.
        // Default: the thesis method, One Euro with the soft speed threshold (lambda 0.75), quieter than the original
        // and the uniform One Euro at 100-125 ms of added lag in SoftThreshold_FeasibilityTable. Others stay selectable.
        public static BoneFilterMode Filter = BoneFilterMode.OneEuroSoftThreshold;
        // Bones 0-7 are limbs. Bones 8-11 are "virtual" bones that give the torso and head their full orientation:
        // up (hips -> shoulders, shoulders -> ears) and right (left -> right shoulder, left -> right ear). Each end is
        // the midpoint of one or two joints, so the same K1-K3 filter handles them.
        public const int BoneCount = 12;
        public const int BoneLUpperArm = 0, BoneLForearm = 1, BoneRUpperArm = 2, BoneRForearm = 3,
            BoneLThigh = 4, BoneLShin = 5, BoneRThigh = 6, BoneRShin = 7,
            BoneTorsoUp = 8, BoneShoulderLine = 9, BoneNeck = 10, BoneEarLine = 11;
        static readonly PoseJoint[][] BoneFrom =
        {
            new[] { PoseJoint.LeftShoulder }, new[] { PoseJoint.LeftElbow }, new[] { PoseJoint.RightShoulder }, new[] { PoseJoint.RightElbow },
            new[] { PoseJoint.LeftHip }, new[] { PoseJoint.LeftKnee }, new[] { PoseJoint.RightHip }, new[] { PoseJoint.RightKnee },
            new[] { PoseJoint.LeftHip, PoseJoint.RightHip }, new[] { PoseJoint.LeftShoulder },
            new[] { PoseJoint.LeftShoulder, PoseJoint.RightShoulder }, new[] { PoseJoint.LeftEar },
        };
        static readonly PoseJoint[][] BoneTo =
        {
            new[] { PoseJoint.LeftElbow }, new[] { PoseJoint.LeftWrist }, new[] { PoseJoint.RightElbow }, new[] { PoseJoint.RightWrist },
            new[] { PoseJoint.LeftKnee }, new[] { PoseJoint.LeftAnkle }, new[] { PoseJoint.RightKnee }, new[] { PoseJoint.RightAnkle },
            new[] { PoseJoint.LeftShoulder, PoseJoint.RightShoulder }, new[] { PoseJoint.RightShoulder },
            new[] { PoseJoint.LeftEar, PoseJoint.RightEar }, new[] { PoseJoint.RightEar },
        };
        public static readonly string[] BoneName = { "lengan atas L", "lengan bawah L", "lengan atas R", "lengan bawah R",
            "paha L", "betis L", "paha R", "betis R", "badan", "garis bahu", "leher", "garis telinga" };
        // Torso and head orientation limits for the cartoon (degrees), and how much rest offset calibration may remove.
        const float MaxBodyLean = 35f, MaxBodyYaw = 70f, MaxHeadTurn = 40f, MaxRestCorrection = 20f;
        Quaternion torsoRest = Quaternion.identity, headRest = Quaternion.identity;
        public const int MinCalibrationSamples = 25;
        readonly SphereKalman[] boneFilter = new SphereKalman[BoneCount];
        readonly BoneNoise[] boneNoise = new BoneNoise[BoneCount];
        readonly StillCalibrator calibrator = new StillCalibrator(BoneCount);
        readonly Vector3[] boneDisplay = new Vector3[BoneCount];
        readonly float[] boneUnseenAge = new float[BoneCount];
        readonly bool[] boneSeen = new bool[BoneCount];
        bool bonesActive;
        float lastBoneTime = -1f, lastStillTime = -1f;
        public BoneNoise Noise(int bone) => boneNoise[bone];
        public SphereKalman BoneKalman(int bone) => boneFilter[bone];
        public Vector3 BoneDirection(int bone) => boneDisplay[bone];
        // Filter output for each bone in the active mode (Kalman S², One Euro on the 3D direction, or raw), before
        // display smoothing. This is what the research CSV records.
        readonly Vector3[] boneOut = new Vector3[BoneCount];
        readonly OneEuroFilter[] boneEuro = new OneEuroFilter[BoneCount * 3];
        readonly DirectionalOneEuro[] boneSphereEuro = new DirectionalOneEuro[BoneCount];
        readonly WindowBoundaryFilter[] boneAvg = new WindowBoundaryFilter[BoneCount];
        readonly Vector3[] boneRawDir = new Vector3[BoneCount];
        readonly bool[] boneHasRaw = new bool[BoneCount];
        readonly WindowBoundaryFilter[] jointAvg = new WindowBoundaryFilter[PoseResult.JointCount];
        readonly WindowBoundaryFilter[] limbAvg = new WindowBoundaryFilter[4];
        public Vector3 BoneOutput(int bone) => boneOut[bone];

        // Lag cap (0 = off): the filtered bone may not stay further from the newest raw direction than the raw
        // direction of LagCapSeconds ago was, plus LagCapMargin x the bone's noise (so noise alone never trips it).
        // Applied to the filter output and to the displayed direction; the filters' own state is left alone.
        // Measures lag behind the newest pose sample; the 12.5 Hz sampling itself adds its own delay on top.
        public static float LagCapSeconds = 0f;
        public static float LagCapMargin = 1f;
        const int LagHistory = 8;
        readonly Vector3[] lagDir = new Vector3[BoneCount * LagHistory];
        readonly float[] lagTime = new float[BoneCount * LagHistory];
        readonly int[] lagCount = new int[BoneCount], lagHead = new int[BoneCount];
        readonly float[] lagLength = new float[BoneCount];

        void PushLagHistory(int b, Vector3 dir, float time, float length)
        {
            if (lagCount[b] > 0 && time - lagTime[b * LagHistory + (lagHead[b] + LagHistory - 1) % LagHistory] > HoldTime) lagCount[b] = 0;
            lagDir[b * LagHistory + lagHead[b]] = dir; lagTime[b * LagHistory + lagHead[b]] = time;
            lagHead[b] = (lagHead[b] + 1) % LagHistory; lagCount[b] = Mathf.Min(LagHistory, lagCount[b] + 1);
            lagLength[b] = length;
        }

        // Raw direction at `time`, between the two samples around it (the oldest kept one if older).
        Vector3 RawAt(int b, float time)
        {
            int newest = (lagHead[b] + LagHistory - 1) % LagHistory;
            Vector3 later = lagDir[b * LagHistory + newest]; float laterT = lagTime[b * LagHistory + newest];
            for (int k = 1; k < lagCount[b]; k++)
            {
                int i = (newest - k + LagHistory) % LagHistory;
                Vector3 d = lagDir[b * LagHistory + i]; float dT = lagTime[b * LagHistory + i];
                if (dT <= time)
                {
                    float span = laterT - dT;
                    return span > 1e-5f ? Vector3.Slerp(d, later, Mathf.Clamp01((time - dT) / span)).normalized : later;
                }
                later = d; laterT = dT;
            }
            return later;
        }

        Vector3 CapLag(int b, Vector3 v)
        {
            if (LagCapSeconds <= 0f || lagCount[b] == 0 || v.sqrMagnitude < .5f) return v;
            int newest = (lagHead[b] + LagHistory - 1) % LagHistory;
            Vector3 now = lagDir[b * LagHistory + newest];
            Vector3 then = RawAt(b, lagTime[b * LagHistory + newest] - LagCapSeconds);
            Vector3 e1 = Vector3.Cross(now, Mathf.Abs(now.y) < .9f ? Vector3.up : Vector3.right).normalized, e2 = Vector3.Cross(now, e1);
            boneNoise[b].Tangent(e1, e2, lagLength[b], out double r11, out _, out double r22);
            float sigma = (float)System.Math.Sqrt(.5 * (r11 + r22)) * Mathf.Rad2Deg;
            float allowed = Vector3.Angle(then, now) + LagCapMargin * sigma;
            float off = Vector3.Angle(v, now);
            return off > allowed && off > 1e-3f ? Vector3.Slerp(now, v, allowed / off).normalized : v;
        }
        readonly OneEuroFilter[] boneEuroCascade = new OneEuroFilter[BoneCount * 3];
        // Drawn direction of a limb bone (0-7) from the final skeleton points (after limits, grounding and foot
        // planting), in every mode including One Euro 2D. For comparing modes on what is actually drawn.
        public Vector3 DrawnLimbDirection(int bone)
        {
            Vector3 a, c;
            switch (bone)
            {
                case BoneLUpperArm: a = drawnShoulder[0]; c = drawnElbow[0]; break;
                case BoneLForearm: a = drawnElbow[0]; c = drawnWrist[0]; break;
                case BoneRUpperArm: a = drawnShoulder[1]; c = drawnElbow[1]; break;
                case BoneRForearm: a = drawnElbow[1]; c = drawnWrist[1]; break;
                case BoneLThigh: a = lastHipL; c = lastKneeL; break;
                case BoneLShin: a = lastKneeL; c = lastAnkleL; break;
                case BoneRThigh: a = lastHipR; c = lastKneeR; break;
                default: a = lastKneeR; c = lastAnkleR; break;
            }
            Vector3 d = c - a;
            return d.sqrMagnitude > 1e-10f ? d.normalized : Vector3.down;
        }
        readonly Vector3[] drawnShoulder = new Vector3[2], drawnElbow = new Vector3[2], drawnWrist = new Vector3[2];
        public bool BoneHasOutput(int bone) => bonesActive && boneSeen[bone];
        public Quaternion TorsoRotation => smoothTorsoRot;
        public Quaternion HeadRotation => smoothHeadRot;
        public bool BoneLive(int bone) => bonesActive && boneSeen[bone] && boneUnseenAge[bone] <= HoldTime;
        // Time spent in the bone filter (K2 + K3, all 12 bones) for the latest pose sample, in milliseconds.
        public double FilterMilliseconds { get; private set; }
        // Bone directions come from world landmarks for the latest sample (any filter mode, BlazePose only).
        public bool BonesActive => bonesActive;
        // Result of the last still calibration (sigma x/y/z in mm, eigen ratio, samples per bone), for logs and CSV.
        public string CalibrationSummary { get; private set; } = "";
        // Full noise covariance of each calibrated bone vector (m^2; the six distinct entries xx xy xz yy yz zz), its
        // mean length (m) and sample count, so the analysis can rebuild R = B^T Sigma B / L^2 exactly as the app did.
        public string CalibrationMatrices()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            for (int b = 0; b < BoneCount; b++)
            {
                var n = boneNoise[b];
                if (!n.Calibrated) continue;
                var m = n.SigmaDelta;
                sb.Append(LandmarkRecorder.BoneNames[b]).Append('=')
                  .Append(string.Join(" ", new[] { m[0, 0], m[0, 1], m[0, 2], m[1, 1], m[1, 2], m[2, 2] }.Select(v => v.ToString("0.000e+0", inv))))
                  .Append(" L=").Append(n.Length.ToString("0.0000", inv)).Append(" n=").Append(n.Samples).Append("; ");
            }
            return sb.ToString().TrimEnd(' ', ';');
        }

        // The tunable filter numbers in force, for the CSV header.
        public static string DescribeFilterParams()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(inv, "euro_fmin={0}; euro_beta={1}; sphere_euro_fmin={2}; sphere_euro_beta={3}; sphere_euro_k={4}; cascade_fmin={5}; cascade_beta={6}; kalman_q={7}; kalman_speed_qbase={8}; lag_cap_s={9}; sphere_euro_gamma={10}; sphere_euro_lambda={11}",
                BoneEuroMinCutoff, BoneEuroBeta, SphereEuroMinCutoff, SphereEuroBeta, SphereEuroK, CascadeEuroMinCutoff, CascadeEuroBeta,
                SphereKalman.DefaultProcessNoise, SpeedQBase, LagCapSeconds, SphereEuroGamma, SphereEuroLambda);
        }

        Vector2 headCanvasPos, torsoCanvasPos, leftHandCanvasPos, rightHandCanvasPos, leftShoeCanvasPos, rightShoeCanvasPos;

        AvatarExpression expression = AvatarExpression.Normal;
        float expressionTimer;
        float blinkTimer = 3.2f;
        float blinkRemaining;
        AvatarExpression appliedExpression = (AvatarExpression)(-1);
        bool appliedBlink;

        public override bool HasLivePose => hasLivePose;
        public override AvatarExpression CurrentExpression => expression;
        public override Vector2 HeadPosition => headCanvasPos;
        public override Vector2 TorsoPosition => torsoCanvasPos;
        public override Vector2 LeftHandPosition => leftHandCanvasPos;
        public override Vector2 RightHandPosition => rightHandCanvasPos;
        public RenderTexture Texture => renderTexture;

        public static PoseAvatar3D Create(Transform parent)
        {
            var go = new GameObject("Avatar", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var avatar = go.AddComponent<PoseAvatar3D>();
            avatar.Build(rt);
            return avatar;
        }

        void Build(RectTransform root)
        {
            canvasRect = root;
            displayImage = root.gameObject.AddComponent<RawImage>();
            displayImage.color = Color.white;
            displayImage.raycastTarget = false;

            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                jointFilterX[i] = new OneEuroFilter(1.6f, .015f, 1f);
                jointFilterY[i] = new OneEuroFilter(1.6f, .015f, 1f);
                jointFilterZ[i] = new OneEuroFilter(1.2f, .008f, 1f);
                jointAvg[i] = new WindowBoundaryFilter(WindowBoundaryFilter.DefaultWindowSize);
            }
            for (int i = 0; i < 4; i++)
            {
                limbFilterX[i] = new OneEuroFilter(1.6f, .015f, 1f);
                limbAvg[i] = new WindowBoundaryFilter(WindowBoundaryFilter.DefaultWindowSize);
                if (i == 0) for (int b = 0; b < BoneCount; b++)
                {
                    boneFilter[b] = new SphereKalman();
                    boneNoise[b] = new BoneNoise();
                    boneSphereEuro[b] = new DirectionalOneEuro();
                    for (int c = 0; c < 3; c++) boneEuro[b * 3 + c] = new OneEuroFilter(BoneEuroMinCutoff, BoneEuroBeta, 1f);
                    for (int c = 0; c < 3; c++) boneEuroCascade[b * 3 + c] = new OneEuroFilter(CascadeEuroMinCutoff, CascadeEuroBeta, 1f);
                    boneAvg[b] = new WindowBoundaryFilter(WindowBoundaryFilter.DefaultWindowSize);
                }
                limbFilterY[i] = new OneEuroFilter(1.6f, .015f, 1f);
            }

            ApplyAvgSettings();
            BuildStudio();
            BuildCharacter();
            EnsureRenderTexture(RefW, RefH);
            ApplyHeadExpression(false);
        }

        void BuildStudio()
        {
            stageRoot = new GameObject("Avatar3DStage");
            stageRoot.transform.position = StageOrigin;
            stageRoot.layer = AvatarLayer;

            // Dedicated perspective camera rendering transparently into a RenderTexture.
            var camGo = new GameObject("Avatar3DCamera");
            camGo.transform.SetParent(stageRoot.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 0f, -CamDist);
            camGo.transform.localRotation = Quaternion.identity;
            camGo.layer = AvatarLayer;

            studioCamera = camGo.AddComponent<Camera>();
            studioCamera.orthographic = false;
            studioCamera.fieldOfView = CamFov;
            studioCamera.nearClipPlane = .5f;
            studioCamera.farClipPlane = 40f;
            studioCamera.clearFlags = CameraClearFlags.SolidColor;
            studioCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            studioCamera.cullingMask = 1 << AvatarLayer;
            studioCamera.allowHDR = false;
            studioCamera.allowMSAA = true;
            studioCamera.depth = -10f;
        }

        void BuildCharacter()
        {
            characterRoot = new GameObject("Character3D").transform;
            characterRoot.SetParent(stageRoot.transform, false);
            characterRoot.gameObject.layer = AvatarLayer;

            kidRoot = new GameObject("Kid").transform;
            kidRoot.SetParent(characterRoot, false);
            kidRoot.gameObject.layer = AvatarLayer;
            BuildStylizedKid();
            chibiRig = HumanoidCharacterRig.LoadChibi(characterRoot, AvatarLayer);
            SetCharacter(CharacterSwitcher.Current);
            CharacterSwitcher.Changed += OnCharacterChanged;
        }

        void OnCharacterChanged() { if (this != null) SetCharacter(CharacterSwitcher.Current); }

        /// <summary>Shows one character and points the pose driver at it. The chibi is posed from its own rest
        /// pose every frame, so switching back and forth never accumulates rotations.</summary>
        public void SetCharacter(AvatarCharacter character)
        {
            if (character == AvatarCharacter.Chibi && chibiRig == null) character = AvatarCharacter.Kid;
            activeCharacter = character;
            profile = JointLimitProfile.Load(character);
            BlazePoseTracker.MinVisibility = profile.minVisibility;
            if (kidRoot != null) kidRoot.gameObject.SetActive(character == AvatarCharacter.Kid);
            if (chibiRig != null)
            {
                chibiRig.ResetToRest();
                chibiRig.Root.gameObject.SetActive(character == AvatarCharacter.Chibi);
            }
        }

        void BuildStylizedKid()
        {
            var sphere = Avatar3DArt.Sphere();
            var cyl = Avatar3DArt.Cylinder();

            // Torso assembly: white t-shirt + collar/neck + extruded golden star + navy shorts pelvis.
            torsoRoot = new GameObject("Torso").transform;
            torsoRoot.SetParent(kidRoot, false);
            torsoRoot.gameObject.layer = AvatarLayer;

            MakePart("ShirtBody", torsoRoot, cyl, "shirt", new Vector3(0f, .12f, 0f), new Vector3(.96f, .76f, .58f));
            MakePart("ShirtTop", torsoRoot, sphere, "shirt", new Vector3(0f, .44f, 0f), new Vector3(.98f, .36f, .58f));
            MakePart("ShirtHem", torsoRoot, sphere, "shirt", new Vector3(0f, -.22f, 0f), new Vector3(.94f, .24f, .58f));
            MakePart("Collar", torsoRoot, sphere, "shirt-trim", new Vector3(0f, .55f, 0f), new Vector3(.42f, .14f, .38f));
            MakePart("Neck", torsoRoot, cyl, "skin-shade", new Vector3(0f, .64f, 0f), new Vector3(.27f, .26f, .27f));
            MakePart("StarEmblem", torsoRoot, Avatar3DArt.Star3D(), "star", new Vector3(0f, .15f, -.30f), new Vector3(.46f, .46f, .30f));
            MakePart("ShortsWaist", torsoRoot, cyl, "shorts", new Vector3(0f, -.34f, 0f), new Vector3(.90f, .30f, .56f));
            MakePart("ShortsPelvis", torsoRoot, sphere, "shorts", new Vector3(0f, -.46f, 0f), new Vector3(.90f, .36f, .56f));

            // Head assembly: round head, ears, layered 3D sculpted hair, expressive face.
            headRoot = new GameObject("Head").transform;
            headRoot.SetParent(kidRoot, false);
            headRoot.gameObject.layer = AvatarLayer;

            MakePart("Skull", headRoot, sphere, "skin", Vector3.zero, new Vector3(1.06f, .98f, .96f));
            MakePart("LeftEar", headRoot, sphere, "skin-shade", new Vector3(-.52f, -.03f, .02f), new Vector3(.20f, .24f, .16f));
            MakePart("RightEar", headRoot, sphere, "skin-shade", new Vector3(.52f, -.03f, .02f), new Vector3(.20f, .24f, .16f));

            // Layered 3D cartoon hair.
            MakePart("HairCrown", headRoot, sphere, "hair", new Vector3(0f, .12f, .08f), new Vector3(1.14f, .98f, 1.04f));
            MakePart("HairTopCurl", headRoot, sphere, "hair-light", new Vector3(.08f, .54f, -.05f), new Vector3(.44f, .24f, .38f), Quaternion.Euler(0f, 0f, -12f));
            MakePart("HairBangL", headRoot, sphere, "hair", new Vector3(-.30f, .34f, -.33f), new Vector3(.38f, .26f, .32f), Quaternion.Euler(10f, 14f, 16f));
            MakePart("HairBangM", headRoot, sphere, "hair-light", new Vector3(.02f, .36f, -.39f), new Vector3(.44f, .25f, .30f), Quaternion.Euler(12f, 0f, -6f));
            MakePart("HairBangR", headRoot, sphere, "hair", new Vector3(.32f, .33f, -.32f), new Vector3(.36f, .25f, .32f), Quaternion.Euler(10f, -14f, -18f));
            MakePart("SideburnL", headRoot, sphere, "hair", new Vector3(-.49f, .12f, -.08f), new Vector3(.18f, .34f, .24f));
            MakePart("SideburnR", headRoot, sphere, "hair", new Vector3(.49f, .12f, -.08f), new Vector3(.18f, .34f, .24f));

            // Cheeks, button nose, eyebrows.
            MakePart("CheekL", headRoot, sphere, "cheek", new Vector3(-.33f, -.11f, -.40f), new Vector3(.17f, .11f, .06f));
            MakePart("CheekR", headRoot, sphere, "cheek", new Vector3(.33f, -.11f, -.40f), new Vector3(.17f, .11f, .06f));
            MakePart("Nose", headRoot, sphere, "skin-shade", new Vector3(0f, -.05f, -.49f), new Vector3(.10f, .08f, .09f));
            leftBrow = MakePart("BrowL", headRoot, cyl, "hair", new Vector3(-.21f, .17f, -.44f), new Vector3(.036f, .15f, .036f), Quaternion.Euler(0f, 0f, 82f));
            rightBrow = MakePart("BrowR", headRoot, cyl, "hair", new Vector3(.21f, .17f, -.44f), new Vector3(.036f, .15f, .036f), Quaternion.Euler(0f, 0f, -82f));

            // Normal / Blink eyes.
            normalEyesGroup = new GameObject("NormalEyes");
            normalEyesGroup.transform.SetParent(headRoot, false);
            normalEyesGroup.layer = AvatarLayer;
            normalLeftEye = MakeEye(normalEyesGroup.transform, "EyeL", -.20f);
            normalRightEye = MakeEye(normalEyesGroup.transform, "EyeR", .20f);

            // Happy ^ ^ eyes.
            happyEyesGroup = new GameObject("HappyEyes");
            happyEyesGroup.transform.SetParent(headRoot, false);
            happyEyesGroup.layer = AvatarLayer;
            MakePart("HappyEyeL", happyEyesGroup.transform, Avatar3DArt.HappyEyeArc(), "eye-dark", new Vector3(-.20f, .01f, -.46f), Vector3.one);
            MakePart("HappyEyeR", happyEyesGroup.transform, Avatar3DArt.HappyEyeArc(), "eye-dark", new Vector3(.20f, .01f, -.46f), Vector3.one);

            // Oops wide eyes.
            oopsEyesGroup = new GameObject("OopsEyes");
            oopsEyesGroup.transform.SetParent(headRoot, false);
            oopsEyesGroup.layer = AvatarLayer;
            for (int side = -1; side <= 1; side += 2)
            {
                float ex = side * .20f;
                MakePart("Sclera", oopsEyesGroup.transform, sphere, "eye-white", new Vector3(ex, .04f, -.435f), new Vector3(.16f, .17f, .07f));
                MakePart("Pupil", oopsEyesGroup.transform, sphere, "eye-dark", new Vector3(ex, .04f, -.465f), new Vector3(.075f, .075f, .05f));
                MakePart("Spec", oopsEyesGroup.transform, sphere, "eye-white", new Vector3(ex + .02f, .065f, -.485f), new Vector3(.028f, .028f, .028f));
            }

            // Dynamic 3D mouths.
            normalMouth = MakePart("NormalMouth", headRoot, Avatar3DArt.SmileArc(), "mouth", new Vector3(0f, -.07f, -.455f), Vector3.one).gameObject;

            happyMouth = new GameObject("HappyMouth");
            happyMouth.transform.SetParent(headRoot, false);
            happyMouth.layer = AvatarLayer;
            MakePart("Grin", happyMouth.transform, sphere, "mouth", new Vector3(0f, -.20f, -.44f), new Vector3(.23f, .16f, .08f));
            MakePart("Tongue", happyMouth.transform, sphere, "tongue", new Vector3(0f, -.24f, -.465f), new Vector3(.13f, .08f, .06f));

            oopsMouth = MakePart("OopsMouth", headRoot, sphere, "mouth", new Vector3(0f, -.20f, -.455f), new Vector3(.11f, .13f, .07f)).gameObject;

            // Limbs.
            leftArm = BuildArm("Left", -1);
            rightArm = BuildArm("Right", 1);
            leftLeg = BuildLeg("Left", -1);
            rightLeg = BuildLeg("Right", 1);
        }

        Transform MakeEye(Transform parent, string name, float x)
        {
            var eyeRoot = new GameObject(name).transform;
            eyeRoot.SetParent(parent, false);
            eyeRoot.localPosition = new Vector3(x, .04f, -.44f);
            eyeRoot.gameObject.layer = AvatarLayer;
            MakePart("Iris", eyeRoot, Avatar3DArt.Sphere(), "eye-dark", Vector3.zero, new Vector3(.11f, .135f, .07f));
            MakePart("Spec", eyeRoot, Avatar3DArt.Sphere(), "eye-white", new Vector3(.025f, .035f, -.032f), new Vector3(.038f, .038f, .038f));
            return eyeRoot;
        }

        ArmRig BuildArm(string label, int side)
        {
            var sphere = Avatar3DArt.Sphere();
            var cyl = Avatar3DArt.Cylinder();
            var arm = new ArmRig
            {
                shoulderBall = MakePart(label + "Shoulder", kidRoot, sphere, "shirt", Vector3.zero, Vector3.one),
                upperSleeve = MakePart(label + "Sleeve", kidRoot, cyl, "shirt", Vector3.zero, Vector3.one),
                upperSkin = MakePart(label + "UpperArm", kidRoot, cyl, "skin", Vector3.zero, Vector3.one),
                elbowBall = MakePart(label + "Elbow", kidRoot, sphere, "skin", Vector3.zero, Vector3.one),
                forearm = MakePart(label + "Forearm", kidRoot, cyl, "skin", Vector3.zero, Vector3.one),
                wristBall = MakePart(label + "Wrist", kidRoot, sphere, "skin", Vector3.zero, Vector3.one),
                handRoot = new GameObject(label + "Hand").transform
            };
            arm.handRoot.SetParent(kidRoot, false);
            arm.handRoot.gameObject.layer = AvatarLayer;
            MakePart("Palm", arm.handRoot, sphere, "skin", Vector3.zero, new Vector3(1f, 1.05f, .78f));
            // Thumb points inward-up on palm facing camera (-side * X).
            MakePart("Thumb", arm.handRoot, sphere, "skin-shade", new Vector3(-side * .48f, .18f, -.12f), new Vector3(.42f, .52f, .38f), Quaternion.Euler(0f, 0f, side * 34f));
            return arm;
        }

        LegRig BuildLeg(string label, int side)
        {
            var sphere = Avatar3DArt.Sphere();
            var cyl = Avatar3DArt.Cylinder();
            var leg = new LegRig
            {
                hipBall = MakePart(label + "Hip", kidRoot, sphere, "shorts", Vector3.zero, Vector3.one),
                upperShorts = MakePart(label + "UpperShorts", kidRoot, cyl, "shorts", Vector3.zero, Vector3.one),
                upperSkin = MakePart(label + "UpperSkin", kidRoot, cyl, "skin", Vector3.zero, Vector3.one),
                kneeBall = MakePart(label + "Knee", kidRoot, sphere, "skin", Vector3.zero, Vector3.one),
                lowerSkin = MakePart(label + "LowerSkin", kidRoot, cyl, "skin", Vector3.zero, Vector3.one),
                lowerSock = MakePart(label + "Sock", kidRoot, cyl, "shoe-white", Vector3.zero, Vector3.one),
                ankleBall = MakePart(label + "Ankle", kidRoot, sphere, "shoe-white", Vector3.zero, Vector3.one),
                shoeRoot = new GameObject(label + "Shoe").transform
            };
            leg.shoeRoot.SetParent(kidRoot, false);
            leg.shoeRoot.gameObject.layer = AvatarLayer;
            // Chunky cartoon sneaker facing forward (-Z).
            MakePart("Upper", leg.shoeRoot, sphere, "shoe-blue", new Vector3(0f, .06f, -.08f), new Vector3(.62f, .50f, 1.05f));
            MakePart("ToeCap", leg.shoeRoot, sphere, "shoe-white", new Vector3(0f, .0f, -.44f), new Vector3(.56f, .38f, .44f));
            MakePart("Sole", leg.shoeRoot, cyl, "shoe-white", new Vector3(0f, -.16f, -.14f), new Vector3(.64f, .16f, 1.15f));
            MakePart("Lace1", leg.shoeRoot, cyl, "shoe-white", new Vector3(0f, .24f, -.16f), new Vector3(.06f, .32f, .06f), Quaternion.Euler(0f, 0f, 90f));
            MakePart("Lace2", leg.shoeRoot, cyl, "shoe-white", new Vector3(0f, .20f, -.28f), new Vector3(.06f, .28f, .06f), Quaternion.Euler(0f, 0f, 90f));
            return leg;
        }

        static Transform MakePart(string name, Transform parent, Mesh mesh, string matName, Vector3 localPos, Vector3 localScale, Quaternion? localRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            go.layer = AvatarLayer;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Avatar3DArt.Mat(matName);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go.transform;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursive(child.gameObject, layer);
        }

        void EnsureRenderTexture(float canvasW, float canvasH)
        {
            float aspect = Mathf.Clamp(canvasW / Mathf.Max(1f, canvasH), .75f, 2.5f);
            if (renderTexture != null && Mathf.Abs(aspect - rtAspect) < .04f) return;

            if (renderTexture != null)
            {
                if (studioCamera != null) studioCamera.targetTexture = null;
                renderTexture.Release();
                Destroy(renderTexture);
            }

            rtAspect = aspect;
            const int rtH = 768;
            int rtW = Mathf.Clamp(Mathf.RoundToInt(rtH * aspect), 512, 1600);
            renderTexture = new RenderTexture(rtW, rtH, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = SystemInfo.supportsMultisampledTextures != 0 ? 2 : 1,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "Avatar3D_RT"
            };
            renderTexture.Create();
            if (studioCamera != null)
            {
                studioCamera.targetTexture = renderTexture;
                studioCamera.aspect = (float)rtW / rtH;
            }
            if (displayImage != null) displayImage.texture = renderTexture;
        }

        public override void SetExpression(AvatarExpression next, float duration = .9f)
        {
            expression = next;
            expressionTimer = next == AvatarExpression.Normal ? 0f : Mathf.Max(.05f, duration);
            UpdateExpression(0f);
        }

        public override void ResetTracking()
        {
            lastPoseTime = -1f;
            hasDisplay = false;
            hasLivePose = false;
            smoothYaw = smoothPitch = smoothHeadPitch = 0f;
            depthFromWorld = false; hasHeadBaseline = false;
            hasPalm[0] = hasPalm[1] = hasFootYaw[0] = hasFootYaw[1] = false;
            bonesActive = false; lastBoneTime = -1f;
            hasFloor = false; groundShift = 0f; hipTrust = 1f;
            rootLock.Reset(); elbowLockL.Reset(); elbowLockR.Reset(); scaleLock.Reset(); refScale = 0f;
            for (int e = 0; e < boneEuro.Length; e++) { boneEuro[e]?.Reset(); boneEuroCascade[e]?.Reset(); }
            for (int b = 0; b < BoneCount; b++) { boneAvg[b]?.Reset(); boneHasRaw[b] = false; lagCount[b] = 0; }
            for (int i = 0; i < PoseResult.JointCount; i++) jointAvg[i]?.Reset();
            for (int i = 0; i < 4; i++) limbAvg[i]?.Reset();
            for (int f = 0; f < 2; f++) { planted[f] = stepping[f] = hasPrevAnkle[f] = hasShownFootYaw[f] = false; plantWeight[f] = outsideTime[f] = 0f; }
            torsoRest = headRest = Quaternion.identity;
            for (int b = 0; b < BoneCount; b++) { boneSeen[b] = false; boneUnseenAge[b] = 0f; }
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                hasSeenJoint[i] = false;
                jointUnseenAge[i] = 0f;
                jointFilterX[i].Reset();
                jointFilterY[i].Reset();
                jointFilterZ[i].Reset();
            }
            for (int i = 0; i < 4; i++)
            {
                hasSeenLimb[i] = false;
                limbUnseenAge[i] = 0f;
                limbFilterX[i].Reset();
                limbFilterY[i].Reset();
            }
        }

        public override void ApplyPose(PoseResult pose, float poseTimestamp, float dt)
        {
            if (pose == null) return;
            dt = Mathf.Max(0f, dt);
            hasLivePose = true;
            animClock += dt;
            UpdateExpression(dt);

            bool newSample = poseTimestamp > lastPoseTime;
            if (newSample)
            {
                lastPoseTime = poseTimestamp;
                ReadWorld(pose, dt);
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                UpdateBones(pose, poseTimestamp, dt);
                FilterMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                for (int i = 0; i < PoseResult.JointCount; i++)
                {
                    if (pose.jointSeen[i] && IsFinite(pose.joints[i]))
                    {
                        if (!hasSeenJoint[i] || jointUnseenAge[i] > HoldTime)
                        {
                            jointFilterX[i].Reset();
                            jointFilterY[i].Reset();
                            jointFilterZ[i].Reset();
                            jointAvg[i].Reset();
                        }
                        float fx = jointFilterX[i].Filter(pose.joints[i].x * RefW, poseTimestamp);
                        float fy = jointFilterY[i].Filter(pose.joints[i].y * RefH, poseTimestamp);
                        float rawZ = float.IsNaN(pose.jointZ[i]) || float.IsInfinity(pose.jointZ[i]) ? 0f : Mathf.Clamp(pose.jointZ[i], -.45f, .45f);
                        float fz = jointFilterZ[i].Filter(rawZ * 100f, poseTimestamp) / 100f;
                        filteredJoints[i] = new Vector3(fx / RefW, fy / RefH, fz);
                        hasSeenJoint[i] = true;
                        jointUnseenAge[i] = 0f;
                    }
                    else if (hasSeenJoint[i])
                    {
                        jointUnseenAge[i] += dt;
                    }
                }

                for (int i = 0; i < 4; i++)
                {
                    if (pose.seen[i] && IsFinite(pose.limbs[i]))
                    {
                        if (!hasSeenLimb[i] || limbUnseenAge[i] > HoldTime)
                        {
                            limbFilterX[i].Reset();
                            limbFilterY[i].Reset();
                            limbAvg[i].Reset();
                        }
                        float fx = limbFilterX[i].Filter(pose.limbs[i].x * RefW, poseTimestamp);
                        float fy = limbFilterY[i].Filter(pose.limbs[i].y * RefH, poseTimestamp);
                        filteredLimbs[i] = new Vector2(fx / RefW, fy / RefH);
                        hasSeenLimb[i] = true;
                        limbUnseenAge[i] = 0f;
                    }
                    else if (hasSeenLimb[i])
                    {
                        limbUnseenAge[i] += dt;
                    }
                }
            }
            else
            {
                for (int i = 0; i < PoseResult.JointCount; i++)
                    if (hasSeenJoint[i] && !pose.jointSeen[i]) jointUnseenAge[i] += dt;
                for (int i = 0; i < 4; i++)
                    if (hasSeenLimb[i] && !pose.seen[i]) limbUnseenAge[i] += dt;
            }

            bool avgMode = Filter == BoneFilterMode.AvgBoundary;
            if (avgMode)
            {
                if (avgSettingsVersion != AvgBoundarySettings.Version) ApplyAvgSettings();
                // The original rule (for comparison only) pushed every render tick into a 100-tick window.
                bool avgFresh = newSample || AvgBoundarySettings.LegacyFrameWindow;
                // AvgBoundary glides on every render tick, but only a fresh pose sample enters the average: the window
                // is AvgBoundarySettings.WindowSeconds of real samples on any phone, not N render frames.
                for (int i = 0; i < PoseResult.JointCount; i++)
                {
                    if (!pose.jointSeen[i] || !IsFinite(pose.joints[i])) continue;
                    float rawZ = float.IsNaN(pose.jointZ[i]) || float.IsInfinity(pose.jointZ[i]) ? 0f : Mathf.Clamp(pose.jointZ[i], -.45f, .45f);
                    filteredJoints[i] = jointAvg[i].FilterPoint(new Vector3(pose.joints[i].x, pose.joints[i].y, rawZ), dt, avgFresh);
                }
                for (int i = 0; i < 4; i++)
                {
                    if (!pose.seen[i] || !IsFinite(pose.limbs[i])) continue;
                    Vector3 f = limbAvg[i].FilterPoint(new Vector3(pose.limbs[i].x, pose.limbs[i].y, 0f), dt, avgFresh);
                    filteredLimbs[i] = new Vector2(f.x, f.y);
                }
                if (bonesActive)
                {
                    for (int b = 0; b < BoneCount; b++)
                    {
                        if (!boneHasRaw[b] || !boneSeen[b]) continue;
                        boneOut[b] = boneAvg[b].FilterDirection(boneRawDir[b], dt, avgFresh);
                    }
                }
            }

            bool snap = !hasDisplay;
            float alpha = snap ? 1f : 1f - Mathf.Exp(-dt * SmoothRate);
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                if (!JointAvailable(i)) continue;
                displayJoints[i] = snap || avgMode || (jointUnseenAge[i] == 0f && displayJoints[i].sqrMagnitude < 1e-6f)
                    ? filteredJoints[i]
                    : Vector3.Lerp(displayJoints[i], filteredJoints[i], alpha);
            }
            for (int i = 0; i < 4; i++)
            {
                if (!LimbAvailable(i)) continue;
                displayLimbs[i] = snap || avgMode || (limbUnseenAge[i] == 0f && displayLimbs[i].sqrMagnitude < 1e-6f)
                    ? filteredLimbs[i]
                    : Vector2.Lerp(displayLimbs[i], filteredLimbs[i], alpha);
            }
            for (int b = 0; b < BoneCount; b++)
            {
                if (!BoneLive(b)) continue;
                if (LagCapSeconds > 0f && Filter != BoneFilterMode.Raw) boneOut[b] = CapLag(b, boneOut[b]);
                Vector3 target = boneOut[b];
                // No extra display smoothing in Raw (shows jitter) or AvgBoundary (already glides smoothly).
                boneDisplay[b] = snap || Filter == BoneFilterMode.Raw || avgMode || boneDisplay[b].sqrMagnitude < .5f ? target : Vector3.Slerp(boneDisplay[b], target, alpha).normalized;
                if (LagCapSeconds > 0f && Filter != BoneFilterMode.Raw) boneDisplay[b] = CapLag(b, boneDisplay[b]);
            }
            hasDisplay = true;

            RenderPose(dt, snap, 1f);
        }

        public override void ApplySynthetic(float centerU, float jumpRise, bool ducking, float dt)
        {
            dt = Mathf.Max(0f, dt);
            hasLivePose = false;
            depthFromWorld = false;
            bonesActive = false;
            hasPalm[0] = hasPalm[1] = hasFootYaw[0] = hasFootYaw[1] = false;
            animClock += dt;
            UpdateExpression(dt);

            float safeCenter = Mathf.Clamp(centerU, .12f, .88f);
            float vx = dt > .001f ? Mathf.Clamp((safeCenter - prevCenterU) / dt, -1.5f, 1.5f) : 0f;
            prevCenterU = safeCenter;

            float moveMag = Mathf.Clamp01(Mathf.Abs(vx) * 2.2f);
            float stepWave = Mathf.Sin(animClock * 11f) * moveMag;
            float idleBob = 0f; // no idle bobbing: it read as floating

            float riseUv = Mathf.Clamp(jumpRise, -.45f, .5f) * .34f;
            float duckAmount = ducking ? .16f : Mathf.Max(0f, -riseUv);
            float liftAmount = Mathf.Max(0f, riseUv);
            bool jumping = jumpRise > .06f;

            float lean = -vx * .035f;
            float yawZ = Mathf.Clamp(vx * .10f, -.10f, .10f);
            float ankleBase = .12f + liftAmount;
            float lLift = Mathf.Max(0f, stepWave) * .035f + (jumping ? .03f : 0f);
            float rLift = Mathf.Max(0f, -stepWave) * .035f + (jumping ? .03f : 0f);

            float hipY = .42f + idleBob + liftAmount - duckAmount;
            float kneeY = .27f + liftAmount * 1.15f - duckAmount * .55f;
            float shoulderY = .62f + idleBob * 1.3f + liftAmount - duckAmount * 1.05f;
            float noseY = .725f + idleBob * 1.4f + liftAmount - duckAmount * 1.08f;
            float kneeFlare = ducking ? .045f : (jumping ? .02f : 0f);
            float kneeForwardZ = ducking ? -.22f : (jumping ? -.16f : -.05f);

            var target = new Vector3[PoseResult.JointCount];
            target[(int)PoseJoint.Nose] = new Vector3(safeCenter + lean * 1.2f, noseY, ducking ? -.14f : -.06f);
            target[(int)PoseJoint.LeftEar] = new Vector3(safeCenter + lean * 1.2f - .04f, noseY + .005f, .02f - yawZ);
            target[(int)PoseJoint.RightEar] = new Vector3(safeCenter + lean * 1.2f + .04f, noseY + .005f, .02f + yawZ);

            target[(int)PoseJoint.LeftShoulder] = new Vector3(safeCenter + lean - .065f, shoulderY, -yawZ);
            target[(int)PoseJoint.RightShoulder] = new Vector3(safeCenter + lean + .065f, shoulderY, yawZ);

            if (jumping)
            {
                target[(int)PoseJoint.LeftElbow] = new Vector3(safeCenter - .13f, shoulderY + .07f, -.08f);
                target[(int)PoseJoint.RightElbow] = new Vector3(safeCenter + .13f, shoulderY + .07f, -.08f);
                target[(int)PoseJoint.LeftWrist] = new Vector3(safeCenter - .17f, shoulderY + .17f, -.14f);
                target[(int)PoseJoint.RightWrist] = new Vector3(safeCenter + .17f, shoulderY + .17f, -.14f);
            }
            else if (ducking)
            {
                target[(int)PoseJoint.LeftElbow] = new Vector3(safeCenter - .11f, shoulderY - .06f, -.12f);
                target[(int)PoseJoint.RightElbow] = new Vector3(safeCenter + .11f, shoulderY - .06f, -.12f);
                target[(int)PoseJoint.LeftWrist] = new Vector3(safeCenter - .07f, shoulderY + .03f, -.22f);
                target[(int)PoseJoint.RightWrist] = new Vector3(safeCenter + .07f, shoulderY + .03f, -.22f);
            }
            else
            {
                float armSwing = stepWave * .03f;
                target[(int)PoseJoint.LeftElbow] = new Vector3(safeCenter + lean * .6f - .105f, shoulderY - .095f + armSwing, -.03f - armSwing);
                target[(int)PoseJoint.RightElbow] = new Vector3(safeCenter + lean * .6f + .105f, shoulderY - .095f - armSwing, -.03f + armSwing);
                target[(int)PoseJoint.LeftWrist] = new Vector3(safeCenter + lean * .4f - .12f, shoulderY - .195f + armSwing * 1.4f, -.08f - armSwing * 2f);
                target[(int)PoseJoint.RightWrist] = new Vector3(safeCenter + lean * .4f + .12f, shoulderY - .195f - armSwing * 1.4f, -.08f + armSwing * 2f);
            }

            target[(int)PoseJoint.LeftHip] = new Vector3(safeCenter - .045f, hipY, .02f);
            target[(int)PoseJoint.RightHip] = new Vector3(safeCenter + .045f, hipY, .02f);
            target[(int)PoseJoint.LeftKnee] = new Vector3(safeCenter - .048f - kneeFlare, kneeY + lLift * .6f, kneeForwardZ - lLift * 1.2f);
            target[(int)PoseJoint.RightKnee] = new Vector3(safeCenter + .048f + kneeFlare, kneeY + rLift * .6f, kneeForwardZ - rLift * 1.2f);
            target[(int)PoseJoint.LeftAnkle] = new Vector3(safeCenter - .048f, ankleBase + lLift, .04f);
            target[(int)PoseJoint.RightAnkle] = new Vector3(safeCenter + .048f, ankleBase + rLift, .04f);

            bool snap = !hasDisplay;
            float alpha = snap ? 1f : 1f - Mathf.Exp(-dt * 18f);
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                hasSeenJoint[i] = true;
                jointUnseenAge[i] = 0f;
                displayJoints[i] = snap ? target[i] : Vector3.Lerp(displayJoints[i], target[i], alpha);
            }
            hasSeenLimb[PoseResult.LeftHand] = true;
            hasSeenLimb[PoseResult.RightHand] = true;
            limbUnseenAge[PoseResult.LeftHand] = 0f;
            limbUnseenAge[PoseResult.RightHand] = 0f;
            Vector2 lw = displayJoints[(int)PoseJoint.LeftWrist], le = displayJoints[(int)PoseJoint.LeftElbow];
            Vector2 rw = displayJoints[(int)PoseJoint.RightWrist], re = displayJoints[(int)PoseJoint.RightElbow];
            displayLimbs[PoseResult.LeftHand] = lw + (lw - le).normalized * .022f;
            displayLimbs[PoseResult.RightHand] = rw + (rw - re).normalized * .022f;
            hasSeenLimb[PoseResult.LeftFoot] = false;
            hasSeenLimb[PoseResult.RightFoot] = false;
            hasDisplay = true;

            float shadowScale = Mathf.Clamp(1f - liftAmount * 2.2f, .55f, 1.15f);
            RenderPose(dt, snap, shadowScale);
        }

        // World landmarks are metric and hip-centred, so their depth differences mean the same thing at every
        // distance from the camera: use them (with dead zones) for body/head turn, palm facing and foot direction.
        // K3 per pose sample: bone direction from world landmarks -> predict -> gated update with K2 noise.
        // One Euro on the 3D bone direction (per component, then normalised): the classic baseline on the same data.
        // Static (not const) so the tuning test can sweep them; the filters read them on every sample.
        public static float BoneEuroMinCutoff = 1.2f, BoneEuroBeta = .5f;
        // Kalman -> One Euro cascade: the One Euro smooths the Kalman output more when still (low min cutoff) and
        // opens up quickly when the bone moves (high beta), to cut Kalman's still jitter without its lag.
        public static float CascadeEuroMinCutoff = .8f, CascadeEuroBeta = 2f;
        // Tangent-plane One Euro modes (tangent, uniform, directional): min cutoff (Hz), beta (per rad/s) and the
        // noise threshold k (in sigmas per sample; the tangent mode always uses 0).
        public static float SphereEuroMinCutoff = .4f, SphereEuroBeta = 8f, SphereEuroK = 1f;
        // OneEuroSoft: how much of the noise ratio splits the base cutoff (0 = uniform, 1 = directional).
        public static float SphereEuroGamma = .5f;
        // OneEuroSoftThreshold: base cutoff as uniform (gamma 0), speed threshold s_mean (s_i/s_mean)^lambda per axis.
        public static float SphereEuroLambda = .75f;
        public static bool IsSphereEuro(BoneFilterMode m) => m == BoneFilterMode.OneEuroTangent || m == BoneFilterMode.OneEuroUniform || m == BoneFilterMode.OneEuroDirectional || m == BoneFilterMode.OneEuroSoft || m == BoneFilterMode.OneEuroSoftThreshold;
        public DirectionalOneEuro BoneSphereEuro(int bone) => boneSphereEuro[bone];
        // Kalman with speed-driven process noise: a 10x lower base Q (smoother when still), raised by the larger of
        // the NIS scale and 1 + (speed / SpeedQRef)^2, where speed is the filter's own angular speed estimate. NIS
        // only jumps at the start of a move and falls once the filter catches up; the speed stays high while the
        // bone keeps moving, so Q does not drop mid-move.
        public static double SpeedQBase = .03;
        const double SpeedQRef = .5, SpeedQMaxScale = 2000;
        // Copies the Avg + Batas settings into every WindowBoundaryFilter. Bone boundaries are angles; torso and head
        // bones get a slightly tighter boundary and a slower hold/glide (they are longer and steadier). Screen joints use
        // the same setting scaled to screen units (4.5 deg ~ .015). The deadzone is a fixed share of the boundary.
        int avgSettingsVersion;
        void ApplyAvgSettings()
        {
            avgSettingsVersion = AvgBoundarySettings.Version;
            float window = AvgBoundarySettings.WindowSeconds, hold = AvgBoundarySettings.HoldTime, glide = AvgBoundarySettings.GlideTime;
            float limbRad = AvgBoundarySettings.BoundaryDeg * Mathf.Deg2Rad;
            void Set(WindowBoundaryFilter f, float boundary, float holdTime, float glideTime)
            {
                if (f == null) return;
                f.WindowSeconds = AvgBoundarySettings.LegacyFrameWindow ? 0f : window;
                f.Boundary = boundary; f.Deadzone = boundary * .3f;
                f.HoldTime = holdTime; f.GlideTime = Mathf.Max(.001f, glideTime);
            }
            for (int b = 0; b < BoneCount; b++)
            {
                bool core = b >= BoneTorsoUp;
                Set(boneAvg[b], core ? limbRad * .875f : limbRad, core ? hold + .05f : hold, core ? glide * 1.25f : glide);
            }
            float screen = .015f * AvgBoundarySettings.BoundaryDeg / AvgBoundarySettings.DefaultBoundaryDeg;
            for (int i = 0; i < PoseResult.JointCount; i++) Set(jointAvg[i], screen, hold, glide * .875f);
            for (int i = 0; i < 4; i++) Set(limbAvg[i], screen, hold, glide * .875f);
        }

        public static bool IsKalman(BoneFilterMode m) => m == BoneFilterMode.KalmanS2 || m == BoneFilterMode.KalmanEuro || m == BoneFilterMode.KalmanSpeed;

        void UpdateBones(PoseResult pose, float timestamp, float dt)
        {
            // Every mode uses the same 3D bone directions from world landmarks and differs only in the filter:
            // Kalman S² (K2 + K3), Avg + Batas (WindowBoundaryFilter), One Euro on the direction, or Raw (every sample as it is).
            bool raw = Filter == BoneFilterMode.Raw, euro = Filter == BoneFilterMode.OneEuro, avg = Filter == BoneFilterMode.AvgBoundary;
            bool cascade = Filter == BoneFilterMode.KalmanEuro, speedQ = Filter == BoneFilterMode.KalmanSpeed, sphere = IsSphereEuro(Filter);
            // One Euro 2D (the original path) draws the limbs from the 2D screen joints: no 3D bones.
            bonesActive = pose.hasWorld && Filter != BoneFilterMode.OneEuro2D;
            if (!bonesActive) { lastBoneTime = -1f; return; }
            float step = lastBoneTime >= 0f ? Mathf.Clamp(timestamp - lastBoneTime, 0f, .5f) : 0f;
            lastBoneTime = timestamp;
            for (int b = 0; b < BoneCount; b++)
            {
                if (!TryBone(pose, b, out Vector3 delta))
                {
                    if (boneSeen[b]) boneUnseenAge[b] += Mathf.Max(step, dt);
                    continue;
                }
                float len = delta.magnitude;
                Vector3 z = delta / len;
                boneRawDir[b] = z;
                boneHasRaw[b] = true;
                PushLagHistory(b, z, timestamp, len);
                var kf = boneFilter[b];
                if (avg)
                {
                    if (!boneSeen[b] || boneUnseenAge[b] > HoldTime) boneAvg[b].Reset();
                    boneOut[b] = boneAvg[b].Initialized ? boneAvg[b].Held : z;
                    boneSeen[b] = true; boneUnseenAge[b] = 0f;
                    continue;
                }
                if (euro)
                {
                    bool restart = !boneSeen[b] || boneUnseenAge[b] > HoldTime;
                    Vector3 f = Vector3.zero;
                    for (int c = 0; c < 3; c++)
                    {
                        var e = boneEuro[b * 3 + c];
                        e.MinCutoff = BoneEuroMinCutoff; e.Beta = BoneEuroBeta;
                        if (restart) e.Reset();
                        f[c] = e.Filter(z[c], timestamp);
                    }
                    boneOut[b] = f.sqrMagnitude > 1e-6f ? f.normalized : z;
                    boneSeen[b] = true; boneUnseenAge[b] = 0f;
                    continue;
                }
                if (sphere)
                {
                    var se = boneSphereEuro[b];
                    if (!boneSeen[b] || boneUnseenAge[b] > HoldTime) se.Reset(z);
                    else
                    {
                        bool directional = Filter == BoneFilterMode.OneEuroDirectional;
                        double k = Filter == BoneFilterMode.OneEuroTangent ? 0 : SphereEuroK;
                        float noiseLen = boneNoise[b].Calibrated ? boneNoise[b].Length : len;
                        if (Filter == BoneFilterMode.OneEuroSoftThreshold)
                            se.Update(z, step, boneNoise[b], noiseLen, SphereEuroMinCutoff, SphereEuroBeta, k, 0, SphereEuroLambda, 0);
                        else if (Filter == BoneFilterMode.OneEuroSoft)
                            se.Update(z, step, boneNoise[b], noiseLen, SphereEuroMinCutoff, SphereEuroBeta, k, SphereEuroGamma, true);
                        else
                            se.Update(z, step, boneNoise[b], noiseLen, SphereEuroMinCutoff, SphereEuroBeta, k, directional);
                    }
                    boneOut[b] = se.D;
                    boneSeen[b] = true; boneUnseenAge[b] = 0f;
                    continue;
                }
                if (raw) kf.Reset(z);
                else if (!kf.Initialized || !boneSeen[b] || boneUnseenAge[b] > HoldTime)
                {
                    kf.Reset(z);
                    boneNoise[b].Tangent(kf.E1, kf.E2, boneNoise[b].Calibrated ? boneNoise[b].Length : len, out double a, out double c, out double d);
                    kf.Reset(z, a, c, d);
                }
                else
                {
                    double q = -1;
                    if (speedQ)
                    {
                        double speed = kf.Velocity.magnitude, ratio = speed / SpeedQRef;
                        q = SpeedQBase * System.Math.Min(SpeedQMaxScale, System.Math.Max(kf.ProcessScale, 1 + ratio * ratio));
                    }
                    kf.Predict(step, q);
                    boneNoise[b].Tangent(kf.E1, kf.E2, boneNoise[b].Calibrated ? boneNoise[b].Length : len, out double r11, out double r12, out double r22);
                    kf.Update(z, r11, r12, r22);
                }
                boneOut[b] = kf.D;
                if (cascade)
                {
                    bool restart = !boneSeen[b] || boneUnseenAge[b] > HoldTime;
                    Vector3 f = Vector3.zero;
                    for (int c = 0; c < 3; c++)
                    {
                        var e = boneEuroCascade[b * 3 + c];
                        e.MinCutoff = CascadeEuroMinCutoff; e.Beta = CascadeEuroBeta;
                        if (restart) e.Reset();
                        f[c] = e.Filter(kf.D[c], timestamp);
                    }
                    if (f.sqrMagnitude > 1e-6f) boneOut[b] = f.normalized;
                }
                boneSeen[b] = true; boneUnseenAge[b] = 0f;
            }
        }

        static bool TryBone(PoseResult pose, int b, out Vector3 delta)
        {
            delta = Vector3.zero;
            if (!pose.hasWorld || !Mid(pose, BoneFrom[b], out Vector3 from) || !Mid(pose, BoneTo[b], out Vector3 to)) return false;
            delta = to - from;
            return IsFinite(delta) && delta.sqrMagnitude > .0004f; // > 2 cm
        }

        static bool Mid(PoseResult pose, PoseJoint[] joints, out Vector3 p)
        {
            p = Vector3.zero;
            foreach (var j in joints)
            {
                if (!pose.jointSeen[(int)j]) return false;
                p += pose.world[(int)j];
            }
            p /= joints.Length;
            return true;
        }

        // Full orientation from a filtered "up" and a filtered "right" direction (Gram-Schmidt), in the same
        // convention as the rig: LookRotation(forward, up) with forward = right x up.
        static bool Frame(Vector3 up, Vector3 rightRaw, out Quaternion rot)
        {
            rot = Quaternion.identity;
            Vector3 right = rightRaw - up * Vector3.Dot(rightRaw, up);
            if (up.sqrMagnitude < .5f || right.sqrMagnitude < .04f) return false;
            right.Normalize();
            rot = Quaternion.LookRotation(Vector3.Cross(right, up).normalized, up);
            return true;
        }

        // Torso orientation from bones 8 and 9, clamped for the cartoon, with the rest offset from calibration removed.
        bool TorsoFrame(out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (!BoneLive(BoneTorsoUp) || !BoneLive(BoneShoulderLine) || !Frame(boneDisplay[BoneTorsoUp], boneDisplay[BoneShoulderLine], out Quaternion raw)) return false;
            raw = raw * Quaternion.Inverse(torsoRest);
            Vector3 up = raw * Vector3.up;
            float maxLean = Mathf.Min(MaxBodyLean, Profile.torsoLean), maxTwist = Mathf.Min(MaxBodyYaw, Profile.torsoTwist);
            if (Vector3.Angle(Vector3.up, up) > maxLean)
                raw = Quaternion.FromToRotation(up, Vector3.RotateTowards(Vector3.up, up, maxLean * Mathf.Deg2Rad, 0f)) * raw;
            up = raw * Vector3.up;
            Vector3 fwd = raw * Vector3.forward;
            float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.forward, up), fwd, up);
            if (Mathf.Abs(yaw) > maxTwist) raw = Quaternion.AngleAxis(Mathf.Clamp(yaw, -maxTwist, maxTwist) - yaw, up) * raw;
            rot = raw;
            return true;
        }

        // Head orientation from bones 10 and 11, relative to the torso and limited to MaxHeadTurn.
        bool HeadFrame(Quaternion torso, out Quaternion rot)
        {
            rot = torso;
            if (!BoneLive(BoneNeck) || !BoneLive(BoneEarLine) || !Frame(boneDisplay[BoneNeck], boneDisplay[BoneEarLine], out Quaternion raw)) return false;
            // Head relative to the uncorrected torso, minus its rest offset, then put back on the displayed torso.
            Frame(boneDisplay[BoneTorsoUp], boneDisplay[BoneShoulderLine], out Quaternion torsoRaw);
            Quaternion rel = Quaternion.Inverse(torsoRaw) * raw * Quaternion.Inverse(headRest);
            rot = Quaternion.RotateTowards(torso, torso * rel, MaxHeadTurn);
            return true;
        }

        // Raw frames from the current filter state (no rest correction), used to capture the rest pose.
        bool RawFrame(int upBone, int rightBone, out Quaternion rot)
        {
            rot = Quaternion.identity;
            return boneSeen[upBone] && boneSeen[rightBone] && Frame(boneOut[upBone], boneOut[rightBone], out rot);
        }

        // K1: the game's still phase. Begin when the child is (again) standing still, add every pose sample while
        // they stay still, End when the 5 s are complete. Bones without enough samples keep the prior noise.
        public override void BeginStillCalibration() { calibrator.Begin(); lastStillTime = -1f; }
        public override void PauseStillCalibration() { for (int b = 0; b < BoneCount; b++) calibrator.Miss(b); }

        public override void AddStillSample(PoseResult pose, float timestamp)
        {
            if (pose == null || !pose.hasWorld || timestamp <= lastStillTime) return;
            lastStillTime = timestamp;
            for (int b = 0; b < BoneCount; b++)
            {
                if (TryBone(pose, b, out Vector3 delta)) calibrator.Add(b, delta);
                else calibrator.Miss(b);
            }
        }

        public override void EndStillCalibration()
        {
            int done = calibrator.Finish(boneNoise, MinCalibrationSamples);
            // The child stood upright facing the camera: whatever small tilt the landmarks show now (e.g. ears sit a
            // little behind the shoulders) is the rest offset, removed later so the cartoon stands straight.
            if (RawFrame(BoneTorsoUp, BoneShoulderLine, out Quaternion torso))
            {
                torsoRest = Quaternion.RotateTowards(Quaternion.identity, torso, MaxRestCorrection);
                if (RawFrame(BoneNeck, BoneEarLine, out Quaternion head))
                    headRest = Quaternion.RotateTowards(Quaternion.identity, Quaternion.Inverse(torso) * head, MaxRestCorrection);
            }
            if (done == 0) return;
            var sb = new System.Text.StringBuilder("[BoneFilter] still calibration (sigma x/y/z in mm, eigen ratio):");
            for (int b = 0; b < BoneCount; b++)
            {
                var n = boneNoise[b];
                if (!n.Calibrated) continue;
                sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, " {0}={1:0.0}/{2:0.0}/{3:0.0} r{4:0.0} n{5};",
                    BoneName[b], System.Math.Sqrt(n.SigmaDelta[0, 0]) * 1000, System.Math.Sqrt(n.SigmaDelta[1, 1]) * 1000,
                    System.Math.Sqrt(n.SigmaDelta[2, 2]) * 1000, n.EigenRatio(), n.Samples);
            }
            CalibrationSummary = sb.ToString().Substring(sb.ToString().IndexOf(':') + 1).Trim();
            Debug.Log(sb.ToString());
        }

        void ReadWorld(PoseResult pose, float dt)
        {
            depthFromWorld = pose.hasWorld;
            if (!pose.hasWorld) { hasPalm[0] = hasPalm[1] = hasFootYaw[0] = hasFootYaw[1] = false; return; }
            Vector3 W(PoseJoint j) => pose.world[(int)j];
            bool Seen(PoseJoint j) => pose.jointSeen[(int)j] && IsFinite(pose.world[(int)j]);
            bool ls = Seen(PoseJoint.LeftShoulder), rs = Seen(PoseJoint.RightShoulder), lh = Seen(PoseJoint.LeftHip), rh = Seen(PoseJoint.RightHip);

            worldYaw = 0f; worldPitch = 0f;
            Vector3 shoulder = ls && rs ? (W(PoseJoint.LeftShoulder) + W(PoseJoint.RightShoulder)) * .5f : ls ? W(PoseJoint.LeftShoulder) : rs ? W(PoseJoint.RightShoulder) : Vector3.zero;
            if (ls && rs)
            {
                Vector3 span = W(PoseJoint.RightShoulder) - W(PoseJoint.LeftShoulder);
                worldYaw = Mathf.Clamp(Mathf.Atan2(DeadZone(span.z, WorldYawDeadZone), Mathf.Max(.05f, Mathf.Abs(span.x))) * Mathf.Rad2Deg, -MaxYaw, MaxYaw);
            }
            if ((ls || rs) && (lh || rh))
            {
                Vector3 hip = lh && rh ? (W(PoseJoint.LeftHip) + W(PoseJoint.RightHip)) * .5f : lh ? W(PoseJoint.LeftHip) : W(PoseJoint.RightHip);
                Vector3 torso = shoulder - hip;
                worldPitch = Mathf.Clamp(Mathf.Atan2(DeadZone(torso.z, WorldPitchDeadZone), Mathf.Max(.1f, torso.y)) * Mathf.Rad2Deg, -MaxPitch, MaxPitch);
            }
            // The nose always sits in front of the shoulders, so head pitch is measured against a slow baseline.
            worldHeadPitch = 0f;
            if (Seen(PoseJoint.Nose) && (ls || rs))
            {
                Vector3 toNose = W(PoseJoint.Nose) - shoulder;
                if (!hasHeadBaseline) { headDepthBaseline = toNose.z; hasHeadBaseline = true; }
                headDepthBaseline = Mathf.Lerp(headDepthBaseline, toNose.z, 1f - Mathf.Exp(-Mathf.Max(dt, PoseIntervalGuess) * .3f));
                worldHeadPitch = Mathf.Clamp(Mathf.Atan2(DeadZone(toNose.z - headDepthBaseline, WorldPitchDeadZone * .75f), Mathf.Max(.05f, toNose.y)) * Mathf.Rad2Deg, -MaxHeadPitch, MaxHeadPitch);
            }

            // Palm normal = cross(index - wrist, pinky - wrist); the side sign makes it point out of the palm.
            for (int side = 0; side < 2; side++)
            {
                var wrist = side == 0 ? PoseJoint.LeftWrist : PoseJoint.RightWrist;
                int index = side == 0 ? PoseResult.LeftIndexTip : PoseResult.RightIndexTip;
                int pinky = side == 0 ? PoseResult.LeftPinky : PoseResult.RightPinky;
                bool ok = Seen(wrist) && pose.extraSeen[index] && pose.extraSeen[pinky];
                if (ok)
                {
                    Vector3 n = Vector3.Cross(pose.extraWorld[index] - W(wrist), pose.extraWorld[pinky] - W(wrist)) * (side == 0 ? -1f : 1f);
                    ok = n.sqrMagnitude > 1e-6f && IsFinite(n);
                    if (ok) palmNormal[side] = hasPalm[side] ? Vector3.Slerp(palmNormal[side], n.normalized, .35f) : n.normalized;
                }
                hasPalm[side] = ok;

                int heel = side == 0 ? PoseResult.LeftHeel : PoseResult.RightHeel;
                int toe = side == 0 ? PoseResult.LeftToe : PoseResult.RightToe;
                bool foot = pose.extraSeen[heel] && pose.extraSeen[toe];
                if (foot)
                {
                    Vector3 f = pose.extraWorld[toe] - pose.extraWorld[heel];
                    foot = new Vector2(f.x, f.z).sqrMagnitude > 1e-4f && IsFinite(f);
                    // The shoe's toe points along local -Z: yaw so that -Z lines up with heel -> toe.
                    if (foot)
                    {
                        float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg), -MaxFootYaw, MaxFootYaw);
                        footYaw[side] = hasFootYaw[side] ? Mathf.LerpAngle(footYaw[side], yaw, .35f) : yaw;
                    }
                }
                hasFootYaw[side] = foot;
            }
        }

        bool JointAvailable(int index) => hasSeenJoint[index] && jointUnseenAge[index] <= HoldTime;
        bool LimbAvailable(int index) => hasSeenLimb[index] && limbUnseenAge[index] <= HoldTime;

        void UpdateExpression(float dt)
        {
            if (expression != AvatarExpression.Normal && expressionTimer > 0f)
            {
                expressionTimer -= dt;
                if (expressionTimer <= 0f) expression = AvatarExpression.Normal;
            }

            bool blink = false;
            if (expression == AvatarExpression.Normal)
            {
                if (blinkRemaining > 0f)
                {
                    blinkRemaining -= dt;
                    blink = blinkRemaining > 0f;
                }
                else
                {
                    blinkTimer -= dt;
                    if (blinkTimer <= 0f)
                    {
                        blinkRemaining = .12f;
                        blinkTimer = 3.2f + (Mathf.Sin(animClock * 1.7f) + 1f) * .6f;
                        blink = true;
                    }
                }
            }

            if (appliedExpression != expression || appliedBlink != blink) ApplyHeadExpression(blink);
        }

        void ApplyHeadExpression(bool blink)
        {
            appliedExpression = expression;
            appliedBlink = blink;
            if (normalEyesGroup == null) return;

            normalEyesGroup.SetActive(expression == AvatarExpression.Normal);
            happyEyesGroup.SetActive(expression == AvatarExpression.Happy);
            oopsEyesGroup.SetActive(expression == AvatarExpression.Oops);

            if (expression == AvatarExpression.Normal)
            {
                float eyeScaleY = blink ? .14f : 1f;
                normalLeftEye.localScale = new Vector3(1f, eyeScaleY, 1f);
                normalRightEye.localScale = new Vector3(1f, eyeScaleY, 1f);
            }

            normalMouth.SetActive(expression == AvatarExpression.Normal);
            happyMouth.SetActive(expression == AvatarExpression.Happy);
            oopsMouth.SetActive(expression == AvatarExpression.Oops);

            float browY = expression == AvatarExpression.Oops ? .21f : .17f;
            leftBrow.localPosition = new Vector3(-.21f, browY, -.44f);
            rightBrow.localPosition = new Vector3(.21f, browY, -.44f);
        }

        // Child proportions in units of the tracked torso (big head, chubby limbs, snug joints).
        const float TorsoLen = 1f, ShoulderHalf = .32f, HipHalf = .19f;
        const float UpperArmLen = .48f, ForearmLen = .42f, ThighLen = .58f, ShinLen = .54f;
        const float ArmRadius = .12f, LegRadius = .14f, HeadSize = 1.0f, HandSize = .30f, ShoeW = .44f;
        // Depth rotations: dead zones (in jointZ units), limits (degrees) and smoothing rate (1/s).
        // World-landmark dead zones are in metres.
        const float WorldYawDeadZone = .03f, WorldPitchDeadZone = .04f, MaxFootYaw = 60f, PoseIntervalGuess = .08f;
        const float YawDeadZone = .025f, PitchDeadZone = .04f, MaxYaw = 35f, MaxPitch = 12f, MaxHeadPitch = 12f, DepthSmoothRate = 4f;

        void RenderPose(float dt, bool snap, float shadowScaleHint)
        {
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW;
            float h = size.y > 1f ? size.y : RefH;
            EnsureRenderTexture(w, h);

            float aspect = studioCamera != null ? studioCamera.aspect : (w / h);
            float halfH = CamDist * Mathf.Tan(CamFov * .5f * Mathf.Deg2Rad);
            float halfW = halfH * aspect;

            // Perspective-compensated UV + Z -> stage-local 3D world position.
            // Joints sit in the camera plane; depth is used only for rotations below.
            Vector3 ToWorld(Vector3 uvz) => new Vector3((uvz.x - .5f) * 2f * halfW, (uvz.y - .5f) * 2f * halfH, 0f);

            Vector3 ToWorld2D(Vector2 uv, float z)
            {
                float scaleAtZ = (CamDist + z) / CamDist;
                return new Vector3((uv.x - .5f) * 2f * halfW * scaleAtZ, (uv.y - .5f) * 2f * halfH * scaleAtZ, z);
            }

            Vector2 ProjectCanvas(Vector3 localPos)
            {
                float dist = Mathf.Max(.5f, CamDist + localPos.z);
                float u = localPos.x / (2f * halfW * (dist / CamDist)) + .5f;
                float v = localPos.y / (2f * halfH * (dist / CamDist)) + .5f;
                return new Vector2(u * w, v * h);
            }

            Vector3 J(int idx) => ToWorld(displayJoints[idx]);

            bool hasLS = JointAvailable((int)PoseJoint.LeftShoulder);
            bool hasRS = JointAvailable((int)PoseJoint.RightShoulder);
            bool hasLH = JointAvailable((int)PoseJoint.LeftHip);
            bool hasRH = JointAvailable((int)PoseJoint.RightHip);

            Vector3 rawLS = hasLS ? J((int)PoseJoint.LeftShoulder) : Vector3.zero;
            Vector3 rawRS = hasRS ? J((int)PoseJoint.RightShoulder) : Vector3.zero;
            Vector3 rawLH = hasLH ? J((int)PoseJoint.LeftHip) : Vector3.zero;
            Vector3 rawRH = hasRH ? J((int)PoseJoint.RightHip) : Vector3.zero;

            bool HipTrusted(int i) => jointUnseenAge[i] == 0f && displayJoints[i].y > .04f && displayJoints[i].x > .01f && displayJoints[i].x < .99f;
            bool hipsTrusted = (hasLH && HipTrusted((int)PoseJoint.LeftHip)) || (hasRH && HipTrusted((int)PoseJoint.RightHip));
            bool shouldersSeen = hasLS || hasRS;
            float hipTarget = hipsTrusted || !shouldersSeen ? 1f : 0f;
            hipTrust = snap ? hipTarget : Mathf.MoveTowards(hipTrust, hipTarget, dt * 4f);

            Vector3 hipMid;
            if (hasLH && hasRH) hipMid = (rawLH + rawRH) * .5f;
            else if (hasLH) hipMid = rawLH + new Vector3(bodyScale * .2f, 0f, 0f);
            else if (hasRH) hipMid = rawRH - new Vector3(bodyScale * .2f, 0f, 0f);
            else if (hasLS && hasRS) hipMid = (rawLS + rawRS) * .5f - new Vector3(0f, bodyScale, 0f);
            else if (hasLS) hipMid = rawLS + new Vector3(bodyScale * .3f, -bodyScale, 0f);
            else if (hasRS) hipMid = rawRS + new Vector3(-bodyScale * .3f, -bodyScale, 0f);
            else hipMid = new Vector3(0f, -.4f, 0f);

            Vector3 rawShoulderMid;
            if (hasLS && hasRS) rawShoulderMid = (rawLS + rawRS) * .5f;
            else if (hasLS) rawShoulderMid = rawLS + new Vector3(bodyScale * .3f, 0f, 0f);
            else if (hasRS) rawShoulderMid = rawRS - new Vector3(bodyScale * .3f, 0f, 0f);
            else rawShoulderMid = hipMid + new Vector3(0f, bodyScale, 0f);
            if (shouldersSeen && hipTrust < 1f)
            {
                // Hang the hips straight below the shoulders, one (held) body length down.
                Vector3 fromShoulders = rawShoulderMid - new Vector3(0f, bodyScale, 0f);
                hipMid = hasLH || hasRH ? Vector3.Lerp(fromShoulders, hipMid, hipTrust) : fromShoulders;
            }

            // Body size on screen = distance to the camera. A segment that tilts toward or away from the camera looks
            // shorter on screen (foreshortening), which made the character shrink when the child bent or turned.
            // The 3D bone direction says how much of it lies in the picture plane: divide that back out.
            float rawScale = bodyScale;
            if ((hasLS || hasRS) && hipsTrusted)
                rawScale = Vector2.Distance(new Vector2(rawShoulderMid.x, rawShoulderMid.y), new Vector2(hipMid.x, hipMid.y))
                    / InPlane(BoneTorsoUp, .7f);
            else if (hasLS && hasRS)
                rawScale = Vector2.Distance(new Vector2(rawLS.x, rawLS.y), new Vector2(rawRS.x, rawRS.y)) * 1.45f
                    / InPlane(BoneShoulderLine, .5f);
            float minScale = 70f / RefH * (2f * halfH);
            float maxScale = 260f / RefH * (2f * halfH);
            rawScale = Mathf.Clamp(rawScale, minScale, maxScale);
            bodyScale = snap ? rawScale : Mathf.Lerp(bodyScale, rawScale, 1f - Mathf.Exp(-dt * ScaleSmoothRate));
            // Distance (size) holds still through jitter like the root; it changes when the child really moves.
            if (StillLocks && !snap) bodyScale = scaleLock.Step(new Vector3(bodyScale, 0f, 0f), ScaleBoundary * bodyScale, ScaleHold, ScaleGlide, dt).x;
            else scaleLock.Reset();
            if (refScale <= 0f || snap) refScale = bodyScale;
            float s = bodyScale;
            bodyScalePx = s / (2f * halfH) * h;

            // Depth signals (already One-Euro filtered), turned into slowly smoothed angles with dead zones so
            // jitter in BlazePose Z does not wobble the body. MoveNet has no Z: everything stays at 0.
            float Z(int i) => displayJoints[i].z;
            Vector2 Uv(int i) => new Vector2(displayJoints[i].x, displayJoints[i].y);
            int iLS = (int)PoseJoint.LeftShoulder, iRS = (int)PoseJoint.RightShoulder, iLH = (int)PoseJoint.LeftHip, iRH = (int)PoseJoint.RightHip;
            float shoulderZ = hasLS && hasRS ? (Z(iLS) + Z(iRS)) * .5f : hasLS ? Z(iLS) : hasRS ? Z(iRS) : 0f;
            float hipZ = hasLH && hasRH ? (Z(iLH) + Z(iRH)) * .5f : hasLH ? Z(iLH) : hasRH ? Z(iRH) : shoulderZ;
            float torsoUv = Mathf.Max(.05f, s / (2f * halfH));
            float yawTarget = 0f, pitchTarget = 0f, headPitchTarget = 0f;
            if (hasLS && hasRS)
            {
                float span = Mathf.Max(.02f, Mathf.Abs(Uv(iRS).x - Uv(iLS).x));
                yawTarget = Mathf.Clamp(Mathf.Atan2(DeadZone(Z(iRS) - Z(iLS), YawDeadZone), span) * Mathf.Rad2Deg, -MaxYaw, MaxYaw);
            }
            if ((hasLS || hasRS) && (hasLH || hasRH))
                pitchTarget = Mathf.Clamp(Mathf.Atan2(DeadZone(shoulderZ - hipZ, PitchDeadZone), torsoUv) * Mathf.Rad2Deg, -MaxPitch, MaxPitch);
            if (JointAvailable((int)PoseJoint.Nose) && (hasLS || hasRS))
                headPitchTarget = Mathf.Clamp(Mathf.Atan2(DeadZone(Z((int)PoseJoint.Nose) - shoulderZ, PitchDeadZone), torsoUv * .5f) * Mathf.Rad2Deg, -MaxHeadPitch, MaxHeadPitch);
            if (depthFromWorld) { yawTarget = worldYaw; pitchTarget = worldPitch; headPitchTarget = worldHeadPitch; }
            pitchTarget *= hipTrust; // no forward bend measured against guessed hips
            float depthK = snap ? 1f : 1f - Mathf.Exp(-dt * DepthSmoothRate);
            smoothYaw = Mathf.Lerp(smoothYaw, yawTarget, depthK);
            smoothPitch = Mathf.Lerp(smoothPitch, pitchTarget, depthK);
            smoothHeadPitch = Mathf.Lerp(smoothHeadPitch, headPitchTarget, depthK);

            // Keep the body mostly upright (lean clamped to +-35 deg); depth only adds the smoothed pitch & yaw.
            Vector3 torsoVec = rawShoulderMid - hipMid;
            Vector2 up2D = new Vector2(torsoVec.x, torsoVec.y);
            up2D = up2D.sqrMagnitude > .001f ? up2D.normalized : Vector2.up;
            float leanMax = Mathf.Min(35f, Profile.torsoLean);
            float lean = Mathf.Clamp(Vector2.SignedAngle(Vector2.up, up2D), -leanMax, leanMax) * hipTrust;
            Vector2 clampedUp2D = Quaternion.Euler(0f, 0f, lean) * Vector2.up;
            Vector3 up = new Vector3(clampedUp2D.x, clampedUp2D.y, Mathf.Tan(smoothPitch * Mathf.Deg2Rad)).normalized;

            Vector2 right2D = new Vector2(clampedUp2D.y, -clampedUp2D.x);
            float yawRad = smoothYaw * Mathf.Deg2Rad;
            Vector3 rightRaw = new Vector3(right2D.x * Mathf.Cos(yawRad), right2D.y * Mathf.Cos(yawRad), Mathf.Sin(yawRad));
            Vector3 right = rightRaw - up * Vector3.Dot(rightRaw, up);
            if (right.sqrMagnitude < 1e-4f) right = Vector3.Cross(up, Vector3.forward);
            right.Normalize();
            Vector3 forward = Vector3.Cross(right, up).normalized;
            right = Vector3.Cross(up, forward).normalized;
            // Kalman mode: the torso orientation comes from the filtered virtual bones instead (no extra smoothing).
            Quaternion filteredTorso = Quaternion.identity;
            bool torsoFiltered = hipTrust > .5f && TorsoFrame(out filteredTorso);
            if (torsoFiltered)
            {
                up = filteredTorso * Vector3.up; forward = filteredTorso * Vector3.forward; right = filteredTorso * Vector3.right;
            }

            // The root stands still through hip jitter (space + time boundary), gliding when the child really moves.
            if (StillLocks) hipMid = snap ? hipMid : rootLock.Step(hipMid, RootBoundary * s, RootHold, RootGlide, dt);
            // Anchor torso at hipMid with fixed child proportions so every joint stays connected.
            Vector3 shoulderMid = hipMid + up * (TorsoLen * s);
            Vector3 ls = shoulderMid - right * (ShoulderHalf * s) - up * (.07f * s);
            Vector3 rs = shoulderMid + right * (ShoulderHalf * s) - up * (.07f * s);
            Vector3 lh = hipMid - right * (HipHalf * s) + up * (.05f * s);
            Vector3 rh = hipMid + right * (HipHalf * s) + up * (.05f * s);

            ResolveArm(-1, ls, hasLS ? rawLS : ls, up, right, forward, s, J, ToWorld2D, out Vector3 lElbow, out Vector3 lWrist, out Vector3 lHand, out Vector3 lHandDir);
            ResolveArm(1, rs, hasRS ? rawRS : rs, up, right, forward, s, J, ToWorld2D, out Vector3 rElbow, out Vector3 rWrist, out Vector3 rHand, out Vector3 rHandDir);
            if (StillLocks && !snap)
            {
                // Elbows hold still relative to their shoulder; the upper arm keeps its length. Hands are untouched,
                // so catching stays as quick as before.
                float upperL = (lElbow - ls).magnitude, upperR = (rElbow - rs).magnitude;
                Vector3 heldL = elbowLockL.Step(lElbow - ls, ElbowBoundary * s, ElbowHold, ElbowGlide, dt);
                Vector3 heldR = elbowLockR.Step(rElbow - rs, ElbowBoundary * s, ElbowHold, ElbowGlide, dt);
                if (heldL.sqrMagnitude > 1e-8f) lElbow = ls + heldL.normalized * upperL;
                if (heldR.sqrMagnitude > 1e-8f) rElbow = rs + heldR.normalized * upperR;
            }
            ResolveLeg(-1, lh, hasLH ? rawLH : lh, up, right, forward, s, J, out Vector3 lKnee, out Vector3 lAnkle, out Vector3 lShoe);
            ResolveLeg(1, rh, hasRH ? rawRH : rh, up, right, forward, s, J, out Vector3 rKnee, out Vector3 rAnkle, out Vector3 rShoe);

            // Joint limits of the active character (anatomical, on the shared skeleton; `forward` is the body's back).
            LimitArm(ls, up, forward, ref lElbow, ref lWrist, ref lHand);
            LimitArm(rs, up, forward, ref rElbow, ref rWrist, ref rHand);
            LimitLeg(lh, up, forward, ref lKnee, ref lAnkle, ref lShoe);
            LimitLeg(rh, up, forward, ref rKnee, ref rAnkle, ref rShoe);

            // Stand on the floor: shift the whole body so the lower sole touches it.
            bool lLegSeen = LegSeen(-1), rLegSeen = LegSeen(1);
            float sole = Mathf.Min(lShoe.y, rShoe.y) - SoleDrop * s;
            float gap = sole - floorY;
            bool airborne = hasFloor && lLegSeen && rLegSeen && gap > AirGap * s;
            if (lLegSeen && rLegSeen)
            {
                if (!hasFloor || snap) { floorY = sole; hasFloor = true; }
                else if (!airborne) floorY = Mathf.Lerp(floorY, sole, 1f - Mathf.Exp(-dt * FloorRate));
            }
            float targetShift = 0f;
            if (hasFloor && !airborne)
            {
                targetShift = floorY - sole;
                // Legs guessed (not seen): only pull a hovering body down, never lift a ducking one.
                if (!(lLegSeen && rLegSeen)) targetShift = Mathf.Min(0f, targetShift);
                targetShift = Mathf.Clamp(targetShift, -MaxGroundShift * s, MaxGroundShift * s);
            }
            groundShift = snap ? targetShift : Mathf.Lerp(groundShift, targetShift, 1f - Mathf.Exp(-dt * GroundShiftRate));
            if (Mathf.Abs(groundShift) > 1e-6f)
            {
                Vector3 g = new Vector3(0f, groundShift, 0f);
                hipMid += g; rawShoulderMid += g; shoulderMid += g; ls += g; rs += g; lh += g; rh += g;
                lElbow += g; lWrist += g; lHand += g; rElbow += g; rWrist += g; rHand += g;
                lKnee += g; lAnkle += g; lShoe += g; rKnee += g; rAnkle += g; rShoe += g;
            }
            if (hasFloor)
            {
                PlantFoot(0, lh, lLegSeen && !airborne, s, dt, ref lKnee, ref lAnkle, ref lShoe);
                PlantFoot(1, rh, rLegSeen && !airborne, s, dt, ref rKnee, ref rAnkle, ref rShoe);
            }
            lastSoleL = lShoe - new Vector3(0f, SoleDrop * s, 0f); lastSoleR = rShoe - new Vector3(0f, SoleDrop * s, 0f);
            lastHipL = lh; lastHipR = rh; lastElbowL = lElbow - ls; lastElbowR = rElbow - rs;
            drawnShoulder[0] = ls; drawnShoulder[1] = rs; drawnElbow[0] = lElbow; drawnElbow[1] = rElbow; drawnWrist[0] = lWrist; drawnWrist[1] = rWrist; lastAnkleL = lAnkle; lastAnkleR = rAnkle; lastKneeL = lKnee; lastKneeR = rKnee;

            // Head sits snugly on top of the shoulders (no floating gap); nose and ears only tilt/turn it.
            Vector3 headUp = up;
            if (JointAvailable((int)PoseJoint.Nose))
            {
                Vector3 toNose = J((int)PoseJoint.Nose) - rawShoulderMid;
                Vector2 toNose2D = new Vector2(toNose.x, toNose.y);
                if (toNose2D.sqrMagnitude > .001f)
                {
                    float tilt = Mathf.Clamp(Vector2.SignedAngle(clampedUp2D, toNose2D), -25f, 25f);
                    Vector2 hu2D = Quaternion.Euler(0f, 0f, tilt) * clampedUp2D;
                    headUp = new Vector3(hu2D.x, hu2D.y, 0f).normalized;
                }
            }
            float headDia = HeadSize * s;
            Vector3 headCenter = shoulderMid + headUp * (headDia * .42f);

            Quaternion targetTorsoRot = Quaternion.LookRotation(forward, up);
            smoothTorsoRot = snap || torsoFiltered ? targetTorsoRot : Quaternion.Slerp(smoothTorsoRot, targetTorsoRot, 1f - Mathf.Exp(-dt * 14f));

            float rollDeg = Mathf.Atan2(headUp.y, headUp.x) * Mathf.Rad2Deg - 90f;
            float yawDeg = 0f;
            if (JointAvailable((int)PoseJoint.LeftEar) && JointAvailable((int)PoseJoint.RightEar))
            {
                Vector3 lEar = J((int)PoseJoint.LeftEar);
                Vector3 rEar = J((int)PoseJoint.RightEar);
                Vector3 earSpan = rEar - lEar;
                if (earSpan.sqrMagnitude > .01f)
                {
                    float earRoll = Mathf.Atan2(earSpan.y, earSpan.x) * Mathf.Rad2Deg;
                    rollDeg = Mathf.LerpAngle(rollDeg, earRoll, .5f);
                    if (JointAvailable((int)PoseJoint.Nose))
                    {
                        float earCenterX = (lEar.x + rEar.x) * .5f;
                        float noseOffset = (J((int)PoseJoint.Nose).x - earCenterX) / Mathf.Max(.15f, Mathf.Abs(earSpan.x));
                        yawDeg = Mathf.Clamp(-noseOffset * 48f, -30f, 30f);
                    }
                }
            }
            rollDeg = Mathf.Clamp(Mathf.DeltaAngle(0f, rollDeg), -30f, 30f);
            float pitchDeg = smoothHeadPitch;
            Quaternion targetHeadRot = Quaternion.Euler(pitchDeg, yawDeg, rollDeg);
            smoothHeadRot = snap ? targetHeadRot : Quaternion.Slerp(smoothHeadRot, targetHeadRot, 1f - Mathf.Exp(-dt * 14f));
            if (torsoFiltered && HeadFrame(smoothTorsoRot, out Quaternion filteredHead))
            {
                // Kalman mode: head is a full frame in stage space; its up also places the head on the shoulders.
                smoothHeadRot = filteredHead;
                headUp = filteredHead * Vector3.up;
                headCenter = shoulderMid + headUp * (headDia * .42f);
            }
            Quaternion limitedHead = LimitHead(smoothTorsoRot, smoothHeadRot);
            if (Quaternion.Angle(limitedHead, smoothHeadRot) > .5f)
            {
                smoothHeadRot = limitedHead;
                headUp = limitedHead * Vector3.up;
                headCenter = shoulderMid + headUp * (headDia * .42f);
            }

            Vector3 torsoMid = hipMid + up * (TorsoLen * .5f * s);
            float torsoYawDeg = smoothTorsoRot.eulerAngles.y;
            float shownYawL = ShownFootYaw(0, hasFootYaw[0] ? footYaw[0] : torsoYawDeg + 14f, dt);
            float shownYawR = ShownFootYaw(1, hasFootYaw[1] ? footYaw[1] : torsoYawDeg - 14f, dt);
            if (activeCharacter == AvatarCharacter.Chibi && chibiRig != null)
            {
                var rigPose = new RigPose
                {
                    hipMid = hipMid, torso = smoothTorsoRot, head = smoothHeadRot,
                    ls = ls, le = lElbow, lw = lWrist, lhand = lHand, rs = rs, re = rElbow, rw = rWrist, rhand = rHand,
                    lh = lh, lk = lKnee, la = lAnkle, rh = rh, rk = rKnee, ra = rAnkle,
                    footYawL = shownYawL, footYawR = shownYawR, legLength = (ThighLen + ShinLen) * s,
                    // Standing height of the shared skeleton: ankle to the top of its head.
                    figureHeight = (ThighLen + ShinLen + TorsoLen + HeadSize * .92f) * s,
                };
                chibiRig.Pose(rigPose, dt, Profile.boneSmoothing);
                // What you see is what touches: stars and rocks test the chibi's own hands, feet and head.
                lHand = chibiRig.HandL; rHand = chibiRig.HandR; lShoe = chibiRig.FootL; rShoe = chibiRig.FootR;
                headCenter = chibiRig.HeadCenter;
            }
            else
            {
                torsoRoot.localPosition = torsoMid;
                torsoRoot.localRotation = smoothTorsoRot;
                torsoRoot.localScale = new Vector3((ShoulderHalf * 2f + .16f) * s, TorsoLen * 1.06f * s, s * .58f);

                headRoot.localPosition = headCenter;
                headRoot.localRotation = smoothHeadRot;
                headRoot.localScale = Vector3.one * headDia;

                float armR = ArmRadius * s;
                PlaceArm(leftArm, ls, lElbow, lWrist, lHand, lHandDir, armR, forward, hasPalm[0] ? palmNormal[0] : Vector3.zero);
                PlaceArm(rightArm, rs, rElbow, rWrist, rHand, rHandDir, armR, forward, hasPalm[1] ? palmNormal[1] : Vector3.zero);

                float legR = LegRadius * s;
                PlaceLeg(leftLeg, lh, lKnee, lAnkle, lShoe, legR, shownYawL);
                PlaceLeg(rightLeg, rh, rKnee, rAnkle, rShoe, legR, shownYawR);
            }

            // Record projected 2D canvas positions for Touches() and tests.
            headCanvasPos = ProjectCanvas(headCenter);
            torsoCanvasPos = ProjectCanvas(torsoMid);
            leftHandCanvasPos = ProjectCanvas(lHand);
            rightHandCanvasPos = ProjectCanvas(rHand);
            leftShoeCanvasPos = ProjectCanvas(lShoe);
            rightShoeCanvasPos = ProjectCanvas(rShoe);
        }

        // True when a 3D hand or shoe projected onto the screen overlaps a circle at uv with the given canvas radius.
        public override bool Touches(Vector2 uv, float radius)
        {
            if (!hasDisplay) return false;
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW, h = size.y > 1f ? size.y : RefH;
            Vector2 p = new Vector2(uv.x * w, uv.y * h);
            float handR = bodyScalePx * HandSize * .45f, shoeR = bodyScalePx * ShoeW * .4f;
            return Vector2.Distance(leftHandCanvasPos, p) <= handR + radius
                || Vector2.Distance(rightHandCanvasPos, p) <= handR + radius
                || Vector2.Distance(leftShoeCanvasPos, p) <= shoeR + radius
                || Vector2.Distance(rightShoeCanvasPos, p) <= shoeR + radius;
        }

        void PlaceArm(ArmRig arm, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 hand, Vector3 handDir, float r, Vector3 forward, Vector3 palm)
        {
            Vector3 sleeveEnd = Vector3.Lerp(shoulder, elbow, .46f);
            PlaceBall(arm.shoulderBall, shoulder, r * 1.24f);
            PlaceSegment(arm.upperSleeve, shoulder, sleeveEnd, r * 1.18f);
            PlaceSegment(arm.upperSkin, sleeveEnd, elbow, r * .92f);
            PlaceBall(arm.elbowBall, elbow, r * .92f);
            PlaceSegment(arm.forearm, elbow, wrist, r * .86f);
            PlaceBall(arm.wristBall, wrist, r * .82f);

            Vector3 handUp = handDir.sqrMagnitude > 1e-4f ? handDir.normalized : Vector3.down;
            Vector3 handFwd = Vector3.Cross(Vector3.Cross(handUp, forward), handUp);
            // The palm faces local -Z, so local +Z (handFwd) points out of the back of the hand.
            if (palm.sqrMagnitude > 1e-4f)
            {
                Vector3 back = -palm - handUp * Vector3.Dot(-palm, handUp);
                if (back.sqrMagnitude > 1e-3f) handFwd = back;
            }
            if (handFwd.sqrMagnitude < 1e-4f) handFwd = Vector3.forward;
            arm.handRoot.localPosition = hand;
            arm.handRoot.localRotation = Quaternion.LookRotation(handFwd.normalized, handUp);
            arm.handRoot.localScale = Vector3.one * (r * 2.6f);
        }

        void PlaceLeg(LegRig leg, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 shoe, float r, float shoeYawDeg)
        {
            Vector3 shortEnd = Vector3.Lerp(hip, knee, .72f);
            Vector3 sockTop = Vector3.Lerp(knee, ankle, .72f);
            PlaceBall(leg.hipBall, hip, r * 1.18f);
            PlaceSegment(leg.upperShorts, hip, shortEnd, r * 1.16f);
            PlaceSegment(leg.upperSkin, shortEnd, knee, r * .90f);
            PlaceBall(leg.kneeBall, knee, r * .90f);
            PlaceSegment(leg.lowerSkin, knee, sockTop, r * .85f);
            PlaceSegment(leg.lowerSock, sockTop, ankle, r * .92f);
            PlaceBall(leg.ankleBall, ankle, r * .88f);

            leg.shoeRoot.localPosition = shoe;
            leg.shoeRoot.localRotation = Quaternion.Euler(0f, shoeYawDeg, 0f);
            leg.shoeRoot.localScale = Vector3.one * (r * 2.9f);
        }

        // Fixed-length cartoon 3D bone from `from`, pointing along (rawFrom -> rawTo).
        static Vector3 Bone(Vector3 from, Vector3 rawFrom, Vector3 rawTo, bool hasTo, float len, Vector3 fallbackDir)
        {
            Vector3 d = rawTo - rawFrom;
            float m = d.magnitude;
            if (!hasTo || !IsFinite(d) || m < 1e-3f) return from + fallbackDir.normalized * len;
            return from + (d / m) * Mathf.Clamp(m, len * .65f, len);
        }

        void ResolveArm(int side, Vector3 shoulder, Vector3 rawShoulder, Vector3 up, Vector3 right, Vector3 forward, float s,
            System.Func<int, Vector3> jPos, System.Func<Vector2, float, Vector3> toWorld2D,
            out Vector3 elbow, out Vector3 wrist, out Vector3 hand, out Vector3 handDir)
        {
            int elbowIdx = side < 0 ? (int)PoseJoint.LeftElbow : (int)PoseJoint.RightElbow;
            int wristIdx = side < 0 ? (int)PoseJoint.LeftWrist : (int)PoseJoint.RightWrist;
            int handIdx = side < 0 ? PoseResult.LeftHand : PoseResult.RightHand;

            bool hasElbow = JointAvailable(elbowIdx), hasWrist = JointAvailable(wristIdx);
            Vector3 sideVec = right * side;
            float upper = UpperArmLen * s, fore = ForearmLen * s;
            Vector3 relaxed = -up + sideVec * .35f - forward * .08f;

            if (hasElbow)
            {
                elbow = Bone(shoulder, rawShoulder, jPos(elbowIdx), true, upper, relaxed);
                wrist = Bone(elbow, jPos(elbowIdx), hasWrist ? jPos(wristIdx) : Vector3.zero, hasWrist, fore, -up + sideVec * .1f - forward * .06f);
            }
            else if (hasWrist)
            {
                Vector3 reach = Bone(shoulder, rawShoulder, jPos(wristIdx), true, upper + fore, relaxed);
                elbow = shoulder + (reach - shoulder) * (upper / (upper + fore)) + sideVec * (.05f * s);
                wrist = Bone(elbow, elbow, reach, true, fore, -up);
            }
            else
            {
                elbow = shoulder + relaxed.normalized * upper;
                wrist = elbow + (-up + sideVec * .1f - forward * .06f).normalized * fore;
            }

            // Kalman bone directions (camera-aligned world frame = stage frame) replace the screen-based guess.
            int bu = side < 0 ? BoneLUpperArm : BoneRUpperArm;
            if (BoneLive(bu))
            {
                Vector3 oldFore = wrist - elbow;
                elbow = shoulder + boneDisplay[bu] * upper;
                wrist = elbow + (BoneLive(bu + 1) ? boneDisplay[bu + 1] : (oldFore.sqrMagnitude > 1e-6f ? oldFore.normalized : -up)) * fore;
            }
            else if (BoneLive(bu + 1)) wrist = elbow + boneDisplay[bu + 1] * fore;

            handDir = (wrist - elbow).sqrMagnitude > 1e-4f ? (wrist - elbow).normalized : -up;
            if (hasWrist && LimbAvailable(handIdx))
            {
                Vector3 d = toWorld2D(displayLimbs[handIdx], 0f) - jPos(wristIdx);
                if (d.sqrMagnitude > 1e-4f && IsFinite(d)) handDir = Vector3.Lerp(handDir, d.normalized, .5f).normalized;
            }
            hand = wrist + handDir * (HandSize * .34f * s);
        }

        // Lock a resting foot on the floor; release it when the tracked foot moves away or lifts.
        void PlantFoot(int i, Vector3 hip, bool seen, float s, float dt, ref Vector3 knee, ref Vector3 ankle, ref Vector3 shoe)
        {
            Vector3 offsetNow = shoe - ankle;
            float sole = shoe.y - SoleDrop * s - floorY;
            float speed = hasPrevAnkle[i] && dt > 1e-4f ? (ankle - prevAnkle[i]).magnitude / dt : 0f;
            prevAnkle[i] = ankle; hasPrevAnkle[i] = true;
            if (!seen) planted[i] = false;
            else if (planted[i])
            {
                float off = (ankle - plantAnkle[i]).magnitude;
                if (off > ReleaseDist * s || sole > LiftGap * s) planted[i] = false;
                else if (stepping[i])
                {
                    // Glide to the new spot (exponential, about StepGlide seconds), then rest there again.
                    plantAnkle[i] = Vector3.Lerp(plantAnkle[i], ankle, 1f - Mathf.Exp(-dt / StepGlide));
                    plantOffset[i] = Vector3.Lerp(plantOffset[i], offsetNow, 1f - Mathf.Exp(-dt / StepGlide));
                    if ((ankle - plantAnkle[i]).magnitude < .01f * s) stepping[i] = false;
                }
                else if (off > StepBoundary * s)
                {
                    outsideTime[i] += dt;
                    if (outsideTime[i] >= StepHold) { stepping[i] = true; outsideTime[i] = 0f; }
                }
                else outsideTime[i] = 0f;
            }
            else if (sole < PlantGap * s && speed < PlantSpeed * s)
            {
                planted[i] = true; stepping[i] = false; outsideTime[i] = 0f;
                plantAnkle[i] = ankle; plantOffset[i] = offsetNow;
            }
            plantWeight[i] = Mathf.MoveTowards(plantWeight[i], planted[i] ? 1f : 0f, dt * PlantBlendRate);
            if (plantWeight[i] <= 0f) return;

            Vector3 target = plantAnkle[i];
            target.y = floorY + SoleDrop * s - plantOffset[i].y; // sole exactly on the floor
            float thigh = ThighLen * s, shin = ShinLen * s;
            Vector3 toTarget = target - hip;
            float d = toTarget.magnitude;
            if (d < 1e-4f) return;
            Vector3 dir = toTarget / d;
            // Near full extension a two-bone IK bends a lot for a tiny change in hip-to-foot distance, so a standing
            // leg wobbled. Within StraightMin..StretchMax of the leg length the leg is drawn straight (bones scaled
            // a little); it only bends below that, i.e. in a real squat, starting from straight with no jump.
            float k = Mathf.Clamp(d / (thigh + shin), StraightMin, StretchMax);
            thigh *= k; shin *= k;
            float reach = (thigh + shin) * .9999f;
            if (d > reach) { d = reach; target = hip + dir * d; }
            float a = (thigh * thigh - shin * shin + d * d) / (2f * d);
            float bendH = Mathf.Sqrt(Mathf.Max(0f, thigh * thigh - a * a));
            // Knees bend toward the camera and a little outward: a fixed direction, so they never flip side to side.
            Vector3 bend = Vector3.ProjectOnPlane(Vector3.back + (i == 0 ? Vector3.left : Vector3.right) * .25f, dir);
            if (bend.sqrMagnitude < 1e-8f) bend = Vector3.back;
            Vector3 plantedKnee = hip + dir * a + bend.normalized * bendH;
            float w = plantWeight[i];
            knee = Vector3.Lerp(knee, plantedKnee, w);
            ankle = Vector3.Lerp(ankle, target, w);
            shoe = ankle + Vector3.Lerp(offsetNow, plantOffset[i], w);
        }

        // Toe direction shown on screen: held while the foot is planted, eased otherwise.
        float ShownFootYaw(int i, float target, float dt)
        {
            if (!hasShownFootYaw[i]) { shownFootYaw[i] = target; hasShownFootYaw[i] = true; }
            else if (!planted[i] || stepping[i]) shownFootYaw[i] = Mathf.LerpAngle(shownFootYaw[i], target, 1f - Mathf.Exp(-dt * FootYawRate));
            return shownFootYaw[i];
        }

        // ---- Joint limits (JointLimitProfile). Angles between bones and the body's up / back, so they hold for any
        // model's bone axes and for a mirrored camera. ----

        /// <summary>Upper arm raise (from hanging) and elbow flexion limits; the forearm never bends backwards.</summary>
        void LimitArm(Vector3 shoulder, Vector3 up, Vector3 back, ref Vector3 elbow, ref Vector3 wrist, ref Vector3 hand)
        {
            var p = Profile;
            Vector3 u = elbow - shoulder;
            float upperLen = u.magnitude;
            if (upperLen < 1e-5f) return;
            if (Vector3.Angle(-up, u) > p.armRaiseMax)
            {
                Vector3 nu = Vector3.RotateTowards(-up, u / upperLen, p.armRaiseMax * Mathf.Deg2Rad, 0f) * upperLen;
                Quaternion q = Quaternion.FromToRotation(u, nu);
                Vector3 fore0 = wrist - elbow, hand0 = hand - wrist;
                elbow = shoulder + nu; wrist = elbow + q * fore0; hand = wrist + q * hand0;
                u = nu;
            }
            Vector3 f = wrist - elbow;
            float foreLen = f.magnitude;
            if (foreLen < 1e-5f) return;
            Vector3 un = u / upperLen, nf = f;
            // Bending backwards (hyperextension): drop the forearm's backward part. Not with the arm raised high,
            // where a bent forearm really goes behind.
            Vector3 perp = nf - un * Vector3.Dot(nf, un);
            float backward = Vector3.Dot(perp, back);
            if (backward > 0f && Vector3.Dot(un, up) < .5f) nf = (nf - back * backward).normalized * foreLen;
            if (Vector3.Angle(un, nf) > p.elbowFlexMax)
                nf = Vector3.RotateTowards(un, nf.normalized, p.elbowFlexMax * Mathf.Deg2Rad, 0f) * foreLen;
            if ((nf - f).sqrMagnitude < 1e-12f) return;
            Quaternion q2 = Quaternion.FromToRotation(f, nf);
            Vector3 handOff = hand - wrist;
            wrist = elbow + nf; hand = wrist + q2 * handOff;
        }

        /// <summary>Thigh raise (from hanging) and knee flexion limits; the shin never bends forwards.</summary>
        void LimitLeg(Vector3 hip, Vector3 up, Vector3 back, ref Vector3 knee, ref Vector3 ankle, ref Vector3 shoe)
        {
            var p = Profile;
            Vector3 t = knee - hip;
            float thighLen = t.magnitude;
            if (thighLen < 1e-5f) return;
            if (Vector3.Angle(-up, t) > p.hipFlexMax)
            {
                Vector3 nt = Vector3.RotateTowards(-up, t / thighLen, p.hipFlexMax * Mathf.Deg2Rad, 0f) * thighLen;
                Quaternion q = Quaternion.FromToRotation(t, nt);
                Vector3 shin0 = ankle - knee, shoe0 = shoe - ankle;
                knee = hip + nt; ankle = knee + q * shin0; shoe = ankle + q * shoe0;
                t = nt;
            }
            Vector3 sh = ankle - knee;
            float shinLen = sh.magnitude;
            if (shinLen < 1e-5f) return;
            Vector3 tn = t / thighLen, ns = sh;
            Vector3 perp = ns - tn * Vector3.Dot(ns, tn);
            float forwardPart = -Vector3.Dot(perp, back);
            if (forwardPart > 0f) ns = (ns + back * forwardPart).normalized * shinLen;
            if (Vector3.Angle(tn, ns) > p.kneeFlexMax)
                ns = Vector3.RotateTowards(tn, ns.normalized, p.kneeFlexMax * Mathf.Deg2Rad, 0f) * shinLen;
            if ((ns - sh).sqrMagnitude < 1e-12f) return;
            Vector3 shoeOff = shoe - ankle;
            ankle = knee + ns; shoe = ankle + shoeOff;
        }

        /// <summary>Head pitch / yaw / roll relative to the torso, within the profile.</summary>
        Quaternion LimitHead(Quaternion torso, Quaternion head)
        {
            var p = Profile;
            Vector3 e = (Quaternion.Inverse(torso) * head).eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, e.x), -p.headPitch, p.headPitch);
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, e.y), -p.headYaw, p.headYaw);
            float roll = Mathf.Clamp(Mathf.DeltaAngle(0f, e.z), -p.headRoll, p.headRoll);
            return torso * Quaternion.Euler(pitch, yaw, roll);
        }

        /// <summary>The leg's lower half is really tracked (ankle seen, or a live filtered shin).</summary>
        bool LegSeen(int side)
        {
            int ankleIdx = side < 0 ? (int)PoseJoint.LeftAnkle : (int)PoseJoint.RightAnkle;
            int shin = (side < 0 ? BoneLThigh : BoneRThigh) + 1;
            return JointAvailable(ankleIdx) || BoneLive(shin);
        }

        void ResolveLeg(int side, Vector3 hip, Vector3 rawHip, Vector3 up, Vector3 right, Vector3 forward, float s,
            System.Func<int, Vector3> jPos, out Vector3 knee, out Vector3 ankle, out Vector3 shoe)
        {
            int kneeIdx = side < 0 ? (int)PoseJoint.LeftKnee : (int)PoseJoint.RightKnee;
            int ankleIdx = side < 0 ? (int)PoseJoint.LeftAnkle : (int)PoseJoint.RightAnkle;

            bool hasKnee = JointAvailable(kneeIdx), hasAnkle = JointAvailable(ankleIdx);
            Vector3 sideVec = right * side;
            float thigh = ThighLen * s, shin = ShinLen * s;
            Vector3 standing = -up + sideVec * .06f - forward * .06f;

            if (hasKnee)
            {
                knee = Bone(hip, rawHip, jPos(kneeIdx), true, thigh, standing);
                ankle = Bone(knee, jPos(kneeIdx), hasAnkle ? jPos(ankleIdx) : Vector3.zero, hasAnkle, shin, -up + forward * .04f);
            }
            else if (hasAnkle)
            {
                Vector3 reach = Bone(hip, rawHip, jPos(ankleIdx), true, thigh + shin, standing);
                knee = hip + (reach - hip) * (thigh / (thigh + shin)) + sideVec * (.03f * s) - forward * (.06f * s);
                ankle = Bone(knee, knee, reach, true, shin, -up);
            }
            else
            {
                // Not seen: stand straight down (world down, not the torso's lean) with a small stance.
                Vector3 down = (Vector3.down + sideVec * .05f).normalized;
                knee = hip + down * thigh;
                ankle = knee + Vector3.down * shin;
            }
            int bt = side < 0 ? BoneLThigh : BoneRThigh;
            if (BoneLive(bt))
            {
                Vector3 oldShin = ankle - knee;
                knee = hip + boneDisplay[bt] * thigh;
                ankle = knee + (BoneLive(bt + 1) ? boneDisplay[bt + 1] : (oldShin.sqrMagnitude > 1e-6f ? oldShin.normalized : -up)) * shin;
            }
            else if (BoneLive(bt + 1)) ankle = knee + boneDisplay[bt + 1] * shin;
            shoe = ankle + (sideVec * .08f - up * .09f - forward * .05f) * s;
        }

        static void PlaceBall(Transform tr, Vector3 pos, float radius)
        {
            tr.localPosition = pos;
            tr.localScale = Vector3.one * (radius * 2f);
        }

        static void PlaceSegment(Transform tr, Vector3 a, Vector3 b, float radius)
        {
            Vector3 dir = a - b;
            float len = Mathf.Max(.01f, dir.magnitude);
            tr.localPosition = (a + b) * .5f;
            tr.localRotation = Quaternion.FromToRotation(Vector3.up, dir / len);
            tr.localScale = new Vector3(radius * 2f, len, radius * 2f);
        }

        static float DeadZone(float v, float zone) => Mathf.Abs(v) <= zone ? 0f : v - Mathf.Sign(v) * zone;

        static bool IsFinite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y);
        static bool IsFinite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        void OnEnable() { if (stageRoot != null) stageRoot.SetActive(true); }
        void OnDisable() { if (stageRoot != null) stageRoot.SetActive(false); }

        void OnDestroy()
        {
            CharacterSwitcher.Changed -= OnCharacterChanged;
            if (studioCamera != null) studioCamera.targetTexture = null;
            if (renderTexture != null)
            {
                renderTexture.Release();
                Destroy(renderTexture);
                renderTexture = null;
            }
            if (stageRoot != null)
            {
                Destroy(stageRoot);
                stageRoot = null;
            }
        }
    }
}

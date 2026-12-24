using UnityEngine;
using UnityEngine.UI;

namespace FamilyAdventure.Presentation
{
    // Pose-driven skeleton: lines between the tracked joints and dots on them, drawn where the camera sees them
    // (no cartoon proportions), so it shows exactly what the pose model reports. Joints are smoothed with
    // OneEuroFilter from the 12.5 Hz pose to 60 FPS; a joint that jumps unrealistically far from its parent is
    // pulled back to a plausible bone length; procedural motion is used when no pose is active.
    public sealed class PoseSkeleton : PoseAvatar
    {
        const float RefW = 1440f, RefH = 900f;
        const float HoldTime = .6f;
        const float SmoothRate = 22f;
        const float ScaleSmoothRate = 6f;
        // Longest plausible bone, in units of the shoulder-to-hip distance seen by the camera.
        const float MaxArmBone = .95f, MaxLegBone = 1.25f, MaxNeck = .9f;
        static readonly Color BodyColor = new Color(1f, 1f, 1f, .95f);
        static readonly Color LeftColor = new Color(.35f, .85f, 1f);
        static readonly Color RightColor = new Color(1f, .62f, .25f);
        static readonly Color HappyColor = new Color(1f, .86f, .3f), OopsColor = new Color(1f, .4f, .35f);

        // Bones between joints (indices into PoseJoint), drawn back to front.
        static readonly int[,] Bones =
        {
            { (int)PoseJoint.LeftShoulder, (int)PoseJoint.RightShoulder }, { (int)PoseJoint.LeftHip, (int)PoseJoint.RightHip },
            { (int)PoseJoint.LeftShoulder, (int)PoseJoint.LeftHip }, { (int)PoseJoint.RightShoulder, (int)PoseJoint.RightHip },
            { (int)PoseJoint.LeftHip, (int)PoseJoint.LeftKnee }, { (int)PoseJoint.LeftKnee, (int)PoseJoint.LeftAnkle },
            { (int)PoseJoint.RightHip, (int)PoseJoint.RightKnee }, { (int)PoseJoint.RightKnee, (int)PoseJoint.RightAnkle },
            { (int)PoseJoint.LeftShoulder, (int)PoseJoint.LeftElbow }, { (int)PoseJoint.LeftElbow, (int)PoseJoint.LeftWrist },
            { (int)PoseJoint.RightShoulder, (int)PoseJoint.RightElbow }, { (int)PoseJoint.RightElbow, (int)PoseJoint.RightWrist },
        };
        // Parent of each joint for the bone-length limit (-1 = root of the chain).
        static readonly int[] Parent = { -1, 0, 0, -1, -1, 3, 4, 5, 6, -1, -1, 9, 10, 11, 12 };

        RectTransform canvasRect;
        readonly Image[] boneLines = new Image[12];
        readonly Image[] jointDots = new Image[PoseResult.JointCount];
        Image neckLine, head, leftHand, rightHand, leftFoot, rightFoot;
        static Sprite dotSprite;

        readonly OneEuroFilter[] jointFilterX = new OneEuroFilter[PoseResult.JointCount];
        readonly OneEuroFilter[] jointFilterY = new OneEuroFilter[PoseResult.JointCount];
        readonly Vector2[] filteredJoints = new Vector2[PoseResult.JointCount];
        readonly Vector2[] displayJoints = new Vector2[PoseResult.JointCount];
        readonly bool[] hasSeenJoint = new bool[PoseResult.JointCount];
        readonly float[] jointUnseenAge = new float[PoseResult.JointCount];

        readonly OneEuroFilter[] limbFilterX = new OneEuroFilter[4];
        readonly OneEuroFilter[] limbFilterY = new OneEuroFilter[4];
        readonly Vector2[] filteredLimbs = new Vector2[4];
        readonly Vector2[] displayLimbs = new Vector2[4];
        readonly bool[] hasSeenLimb = new bool[4];
        readonly float[] limbUnseenAge = new float[4];

        float lastPoseTime = -1f;
        float bodyScalePx = 150f;
        bool hasDisplay;
        bool hasLivePose;
        float animClock;
        float prevCenterU = .5f;
        Vector2 headPos, torsoPos, leftHandPos, rightHandPos, leftFootPos, rightFootPos;
        bool leftFootShown, rightFootShown;

        AvatarExpression expression = AvatarExpression.Normal;
        float expressionTimer;

        public override bool HasLivePose => hasLivePose;
        public override AvatarExpression CurrentExpression => expression;
        public override Vector2 HeadPosition => headPos;
        public override Vector2 TorsoPosition => torsoPos;
        public override Vector2 LeftHandPosition => leftHandPos;
        public override Vector2 RightHandPosition => rightHandPos;

        public static PoseSkeleton Create(Transform parent)
        {
            var go = new GameObject("Avatar", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var avatar = go.AddComponent<PoseSkeleton>();
            avatar.Build(rt);
            return avatar;
        }

        void Build(RectTransform root)
        {
            canvasRect = root;
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                jointFilterX[i] = new OneEuroFilter(1.6f, .015f, 1f);
                jointFilterY[i] = new OneEuroFilter(1.6f, .015f, 1f);
            }
            for (int i = 0; i < 4; i++)
            {
                limbFilterX[i] = new OneEuroFilter(1.6f, .015f, 1f);
                limbFilterY[i] = new OneEuroFilter(1.6f, .015f, 1f);
            }
            for (int b = 0; b < boneLines.Length; b++) boneLines[b] = Line(root, "Bone " + b, BoneColor(b));
            neckLine = Line(root, "Neck", BodyColor);
            for (int i = 0; i < jointDots.Length; i++)
                jointDots[i] = Dot(root, "Joint " + (PoseJoint)i, i == (int)PoseJoint.Nose ? BodyColor : SideColor(i));
            head = Dot(root, "Head", new Color(1f, 1f, 1f, .25f));
            head.transform.SetSiblingIndex(0);
            leftHand = Dot(root, "LeftHand", LeftColor); rightHand = Dot(root, "RightHand", RightColor);
            leftFoot = Dot(root, "LeftFoot", LeftColor); rightFoot = Dot(root, "RightFoot", RightColor);
        }

        static Color SideColor(int joint)
        {
            var name = ((PoseJoint)joint).ToString();
            return name.StartsWith("Left") ? LeftColor : name.StartsWith("Right") ? RightColor : BodyColor;
        }
        static Color BoneColor(int b)
        {
            int a = Bones[b, 0], c = Bones[b, 1];
            var ca = SideColor(a); return ca == SideColor(c) ? ca : BodyColor;
        }

        static Image Line(Transform parent, string name, Color color)
        {
            var r = UiKit.Rect(name, parent);
            r.anchorMin = r.anchorMax = Vector2.zero; r.pivot = new Vector2(.5f, .5f);
            var img = r.gameObject.AddComponent<Image>(); img.color = color; img.raycastTarget = false;
            var outline = r.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(0f, 0f, 0f, .45f); outline.effectDistance = new Vector2(2f, -2f);
            return img;
        }

        static Image Dot(Transform parent, string name, Color color)
        {
            var img = Line(parent, name, color);
            img.sprite = DotSprite(); img.preserveAspect = true;
            return img;
        }

        // A soft-edged white circle, made once.
        static Sprite DotSprite()
        {
            if (dotSprite != null) return dotSprite;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(size * .5f, size * .5f));
                    byte a = (byte)(Mathf.Clamp01(size * .5f - d) * 255);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px); tex.Apply();
            dotSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100);
            return dotSprite;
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
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                hasSeenJoint[i] = false;
                jointUnseenAge[i] = 0f;
                jointFilterX[i].Reset();
                jointFilterY[i].Reset();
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
                for (int i = 0; i < PoseResult.JointCount; i++)
                {
                    if (pose.jointSeen[i] && IsFinite(pose.joints[i]))
                    {
                        if (!hasSeenJoint[i] || jointUnseenAge[i] > HoldTime)
                        {
                            jointFilterX[i].Reset();
                            jointFilterY[i].Reset();
                        }
                        float fx = jointFilterX[i].Filter(pose.joints[i].x * RefW, poseTimestamp);
                        float fy = jointFilterY[i].Filter(pose.joints[i].y * RefH, poseTimestamp);
                        filteredJoints[i] = new Vector2(fx / RefW, fy / RefH);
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

            // Smooth toward filtered joints at 60 FPS; snap on the very first pose frame.
            bool snap = !hasDisplay;
            float alpha = snap ? 1f : 1f - Mathf.Exp(-dt * SmoothRate);
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                if (!JointAvailable(i)) continue;
                displayJoints[i] = snap || (jointUnseenAge[i] == 0f && displayJoints[i].sqrMagnitude < 1e-6f)
                    ? filteredJoints[i]
                    : Vector2.Lerp(displayJoints[i], filteredJoints[i], alpha);
            }
            for (int i = 0; i < 4; i++)
            {
                if (!LimbAvailable(i)) continue;
                displayLimbs[i] = snap || (limbUnseenAge[i] == 0f && displayLimbs[i].sqrMagnitude < 1e-6f)
                    ? filteredLimbs[i]
                    : Vector2.Lerp(displayLimbs[i], filteredLimbs[i], alpha);
            }
            hasDisplay = true;

            RenderPose(dt, snap, 1f);
        }

        public override void ApplySynthetic(float centerU, float jumpRise, bool ducking, float dt)
        {
            dt = Mathf.Max(0f, dt);
            hasLivePose = false;
            animClock += dt;
            UpdateExpression(dt);

            float safeCenter = Mathf.Clamp(centerU, .12f, .88f);
            float vx = dt > .001f ? Mathf.Clamp((safeCenter - prevCenterU) / dt, -1.5f, 1.5f) : 0f;
            prevCenterU = safeCenter;

            float moveMag = Mathf.Clamp01(Mathf.Abs(vx) * 2.2f);
            float stepWave = Mathf.Sin(animClock * 11f) * moveMag;
            float idleBob = Mathf.Sin(animClock * 2.5f) * .006f;

            float riseUv = Mathf.Clamp(jumpRise, -.45f, .5f) * .34f;
            float duckAmount = ducking ? .16f : Mathf.Max(0f, -riseUv);
            float liftAmount = Mathf.Max(0f, riseUv);
            bool jumping = jumpRise > .06f;

            float lean = -vx * .035f;
            float ankleBase = .12f + liftAmount;
            float lLift = Mathf.Max(0f, stepWave) * .035f + (jumping ? .03f : 0f);
            float rLift = Mathf.Max(0f, -stepWave) * .035f + (jumping ? .03f : 0f);

            float hipY = .42f + idleBob + liftAmount - duckAmount;
            float kneeY = .27f + liftAmount * 1.15f - duckAmount * .55f;
            float shoulderY = .62f + idleBob * 1.3f + liftAmount - duckAmount * 1.05f;
            float noseY = .725f + idleBob * 1.4f + liftAmount - duckAmount * 1.08f;

            float kneeFlare = ducking ? .045f : (jumping ? .02f : 0f);

            var target = new Vector2[PoseResult.JointCount];
            target[(int)PoseJoint.Nose] = new Vector2(safeCenter + lean * 1.2f, noseY);
            target[(int)PoseJoint.LeftEar] = new Vector2(safeCenter + lean * 1.2f - .04f, noseY + .005f);
            target[(int)PoseJoint.RightEar] = new Vector2(safeCenter + lean * 1.2f + .04f, noseY + .005f);

            target[(int)PoseJoint.LeftShoulder] = new Vector2(safeCenter + lean - .065f, shoulderY);
            target[(int)PoseJoint.RightShoulder] = new Vector2(safeCenter + lean + .065f, shoulderY);

            if (jumping)
            {
                target[(int)PoseJoint.LeftElbow] = new Vector2(safeCenter - .13f, shoulderY + .07f);
                target[(int)PoseJoint.RightElbow] = new Vector2(safeCenter + .13f, shoulderY + .07f);
                target[(int)PoseJoint.LeftWrist] = new Vector2(safeCenter - .17f, shoulderY + .17f);
                target[(int)PoseJoint.RightWrist] = new Vector2(safeCenter + .17f, shoulderY + .17f);
            }
            else if (ducking)
            {
                target[(int)PoseJoint.LeftElbow] = new Vector2(safeCenter - .11f, shoulderY - .06f);
                target[(int)PoseJoint.RightElbow] = new Vector2(safeCenter + .11f, shoulderY - .06f);
                target[(int)PoseJoint.LeftWrist] = new Vector2(safeCenter - .07f, shoulderY + .03f);
                target[(int)PoseJoint.RightWrist] = new Vector2(safeCenter + .07f, shoulderY + .03f);
            }
            else
            {
                float armSwing = stepWave * .03f;
                target[(int)PoseJoint.LeftElbow] = new Vector2(safeCenter + lean * .6f - .105f, shoulderY - .095f + armSwing);
                target[(int)PoseJoint.RightElbow] = new Vector2(safeCenter + lean * .6f + .105f, shoulderY - .095f - armSwing);
                target[(int)PoseJoint.LeftWrist] = new Vector2(safeCenter + lean * .4f - .12f, shoulderY - .195f + armSwing * 1.4f);
                target[(int)PoseJoint.RightWrist] = new Vector2(safeCenter + lean * .4f + .12f, shoulderY - .195f - armSwing * 1.4f);
            }

            target[(int)PoseJoint.LeftHip] = new Vector2(safeCenter - .045f, hipY);
            target[(int)PoseJoint.RightHip] = new Vector2(safeCenter + .045f, hipY);
            target[(int)PoseJoint.LeftKnee] = new Vector2(safeCenter - .048f - kneeFlare, kneeY + lLift * .6f);
            target[(int)PoseJoint.RightKnee] = new Vector2(safeCenter + .048f + kneeFlare, kneeY + rLift * .6f);
            target[(int)PoseJoint.LeftAnkle] = new Vector2(safeCenter - .048f, ankleBase + lLift);
            target[(int)PoseJoint.RightAnkle] = new Vector2(safeCenter + .048f, ankleBase + rLift);

            bool snap = !hasDisplay;
            float alpha = snap ? 1f : 1f - Mathf.Exp(-dt * 18f);
            for (int i = 0; i < PoseResult.JointCount; i++)
            {
                hasSeenJoint[i] = true;
                jointUnseenAge[i] = 0f;
                displayJoints[i] = snap ? target[i] : Vector2.Lerp(displayJoints[i], target[i], alpha);
            }
            hasSeenLimb[PoseResult.LeftHand] = true;
            hasSeenLimb[PoseResult.RightHand] = true;
            limbUnseenAge[PoseResult.LeftHand] = 0f;
            limbUnseenAge[PoseResult.RightHand] = 0f;
            displayLimbs[PoseResult.LeftHand] = displayJoints[(int)PoseJoint.LeftWrist] + (displayJoints[(int)PoseJoint.LeftWrist] - displayJoints[(int)PoseJoint.LeftElbow]).normalized * .022f;
            displayLimbs[PoseResult.RightHand] = displayJoints[(int)PoseJoint.RightWrist] + (displayJoints[(int)PoseJoint.RightWrist] - displayJoints[(int)PoseJoint.RightElbow]).normalized * .022f;
            hasSeenLimb[PoseResult.LeftFoot] = false;
            hasSeenLimb[PoseResult.RightFoot] = false;
            hasDisplay = true;

            float shadowScale = Mathf.Clamp(1f - liftAmount * 2.2f, .55f, 1.15f);
            RenderPose(dt, snap, shadowScale);
        }

        bool JointAvailable(int index) => hasSeenJoint[index] && jointUnseenAge[index] <= HoldTime;
        bool LimbAvailable(int index) => hasSeenLimb[index] && limbUnseenAge[index] <= HoldTime;

        // Happy and oops flash the head (the skeleton has no face).
        void UpdateExpression(float dt)
        {
            if (expression != AvatarExpression.Normal && expressionTimer > 0f)
            {
                expressionTimer -= dt;
                if (expressionTimer <= 0f) expression = AvatarExpression.Normal;
            }
            if (head != null)
                head.color = expression == AvatarExpression.Happy ? new Color(HappyColor.r, HappyColor.g, HappyColor.b, .7f)
                    : expression == AvatarExpression.Oops ? new Color(OopsColor.r, OopsColor.g, OopsColor.b, .7f) : new Color(1f, 1f, 1f, .25f);
        }

        void RenderPose(float dt, bool snap, float shadowScaleHint)
        {
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW, h = size.y > 1f ? size.y : RefH;
            var p = new Vector2[PoseResult.JointCount];
            var ok = new bool[PoseResult.JointCount];
            for (int i = 0; i < p.Length; i++)
            {
                ok[i] = JointAvailable(i) && IsFinite(displayJoints[i]);
                p[i] = ok[i] ? new Vector2(displayJoints[i].x * w, displayJoints[i].y * h) : Vector2.zero;
            }
            int ls = (int)PoseJoint.LeftShoulder, rs = (int)PoseJoint.RightShoulder, lh = (int)PoseJoint.LeftHip, rh = (int)PoseJoint.RightHip;
            bool shoulders = ok[ls] || ok[rs], hips = ok[lh] || ok[rh];
            Vector2 shoulderMid = ok[ls] && ok[rs] ? (p[ls] + p[rs]) * .5f : ok[ls] ? p[ls] : p[rs];
            Vector2 hipMid = ok[lh] && ok[rh] ? (p[lh] + p[rh]) * .5f : ok[lh] ? p[lh] : p[rh];

            // Body scale: shoulder-to-hip distance (smoothed); sets line widths and the bone-length limit.
            float rawScale = bodyScalePx;
            if (shoulders && hips) rawScale = Vector2.Distance(shoulderMid, hipMid);
            else if (ok[ls] && ok[rs]) rawScale = Vector2.Distance(p[ls], p[rs]) * 1.45f;
            rawScale = Mathf.Clamp(rawScale, 50f, 420f);
            bodyScalePx = snap ? rawScale : Mathf.Lerp(bodyScalePx, rawScale, 1f - Mathf.Exp(-dt * ScaleSmoothRate));
            float s = bodyScalePx;

            // Outlier joints (far beyond a plausible bone from their parent) are pulled back along the bone.
            for (int i = 0; i < p.Length; i++)
            {
                int parent = Parent[i];
                if (!ok[i] || parent < 0 || !ok[parent]) continue;
                bool leg = i >= (int)PoseJoint.LeftKnee, ear = i == (int)PoseJoint.LeftEar || i == (int)PoseJoint.RightEar;
                float max = (leg ? MaxLegBone : ear ? .5f : MaxArmBone) * s;
                Vector2 d = p[i] - p[parent];
                if (d.magnitude > max) p[i] = p[parent] + d.normalized * max;
            }
            Vector2 neckTop = ok[(int)PoseJoint.Nose] ? p[(int)PoseJoint.Nose] : shoulderMid + Vector2.up * s * .5f;
            if (shoulders && (neckTop - shoulderMid).magnitude > MaxNeck * s) neckTop = shoulderMid + (neckTop - shoulderMid).normalized * MaxNeck * s;
            if (ok[(int)PoseJoint.Nose]) p[(int)PoseJoint.Nose] = neckTop;

            float line = Mathf.Clamp(s * .075f, 5f, 22f), dot = line * 1.9f;
            for (int b = 0; b < boneLines.Length; b++)
            {
                int a = Bones[b, 0], c = Bones[b, 1];
                bool show = ok[a] && ok[c];
                Show(boneLines[b], show);
                if (show) PlaceLine(boneLines[b], p[a], p[c], line);
            }
            Show(neckLine, shoulders);
            if (shoulders) PlaceLine(neckLine, shoulderMid, neckTop, line);
            for (int i = 0; i < jointDots.Length; i++)
            {
                bool show = ok[i] && i != (int)PoseJoint.LeftEar && i != (int)PoseJoint.RightEar;
                Show(jointDots[i], show);
                if (show) PlaceDot(jointDots[i], p[i], i == (int)PoseJoint.Nose ? dot * .8f : dot);
            }
            // Head: a circle around the nose sized by the ear span (or the body).
            float headSize = s * .75f;
            int le = (int)PoseJoint.LeftEar, re = (int)PoseJoint.RightEar;
            if (ok[le] && ok[re]) headSize = Mathf.Clamp(Vector2.Distance(p[le], p[re]) * 1.9f, s * .45f, s * 1.1f);
            Show(head, shoulders || ok[(int)PoseJoint.Nose]);
            PlaceDot(head, neckTop, headSize);

            // Hands: finger tips when seen, else the wrist. Feet: the ankles.
            leftHandPos = HandPoint(PoseResult.LeftHand, (int)PoseJoint.LeftWrist, (int)PoseJoint.LeftElbow, p, ok, w, h, s);
            rightHandPos = HandPoint(PoseResult.RightHand, (int)PoseJoint.RightWrist, (int)PoseJoint.RightElbow, p, ok, w, h, s);
            Show(leftHand, ok[(int)PoseJoint.LeftWrist]); PlaceDot(leftHand, leftHandPos, dot * 1.5f);
            Show(rightHand, ok[(int)PoseJoint.RightWrist]); PlaceDot(rightHand, rightHandPos, dot * 1.5f);
            leftFootShown = ok[(int)PoseJoint.LeftAnkle]; rightFootShown = ok[(int)PoseJoint.RightAnkle];
            leftFootPos = p[(int)PoseJoint.LeftAnkle]; rightFootPos = p[(int)PoseJoint.RightAnkle];
            Show(leftFoot, leftFootShown); PlaceDot(leftFoot, leftFootPos, dot * 1.5f);
            Show(rightFoot, rightFootShown); PlaceDot(rightFoot, rightFootPos, dot * 1.5f);
            headPos = neckTop;
            torsoPos = shoulders && hips ? (shoulderMid + hipMid) * .5f : shoulders ? shoulderMid - Vector2.up * s * .5f : hips ? hipMid + Vector2.up * s * .5f : new Vector2(w * .5f, h * .5f);
        }

        Vector2 HandPoint(int limb, int wrist, int elbow, Vector2[] p, bool[] ok, float w, float h, float s)
        {
            if (!ok[wrist]) return p[wrist];
            if (LimbAvailable(limb) && IsFinite(displayLimbs[limb]))
            {
                var tip = new Vector2(displayLimbs[limb].x * w, displayLimbs[limb].y * h);
                Vector2 d = tip - p[wrist];
                return d.magnitude > s * .35f ? p[wrist] + d.normalized * s * .35f : tip;
            }
            Vector2 dir = ok[elbow] && (p[wrist] - p[elbow]).sqrMagnitude > 4f ? (p[wrist] - p[elbow]).normalized : Vector2.down;
            return p[wrist] + dir * s * .12f;
        }

        // True when a hand or foot of the drawn skeleton overlaps a circle at uv (normalized screen) with the given
        // radius in canvas units: games use this so a star is caught only when the skeleton touches it.
        public override bool Touches(Vector2 uv, float radius)
        {
            if (!hasDisplay) return false;
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW, h = size.y > 1f ? size.y : RefH;
            Vector2 at = new Vector2(uv.x * w, uv.y * h);
            float reach = bodyScalePx * .16f;
            bool Hit(Image img, Vector2 pos) => img.gameObject.activeSelf && Vector2.Distance(pos, at) <= reach + radius;
            return Hit(leftHand, leftHandPos) || Hit(rightHand, rightHandPos) || Hit(leftFoot, leftFootPos) || Hit(rightFoot, rightFootPos);
        }

        static void Show(Image img, bool show) { if (img.gameObject.activeSelf != show) img.gameObject.SetActive(show); }

        static void PlaceLine(Image img, Vector2 a, Vector2 b, float width)
        {
            Vector2 d = b - a;
            var rt = img.rectTransform;
            rt.anchoredPosition = (a + b) * .5f;
            rt.sizeDelta = new Vector2(width, Mathf.Max(1f, d.magnitude));
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg - 90f);
        }

        static void PlaceDot(Image img, Vector2 at, float size)
        {
            var rt = img.rectTransform;
            rt.anchoredPosition = at; rt.sizeDelta = new Vector2(size, size); rt.localRotation = Quaternion.identity;
        }

        static bool IsFinite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y);
    }
}

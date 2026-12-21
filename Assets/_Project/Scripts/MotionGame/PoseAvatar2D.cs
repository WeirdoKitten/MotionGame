using UnityEngine;
using UnityEngine.UI;

namespace FamilyAdventure.Presentation
{
    // Pose-driven articulated 2D cartoon character built on UI Images.
    // Smooths 12.5 Hz ONNX pose landmarks to 60 FPS with OneEuroFilter, synthesizes occluded parts,
    // clamps segment lengths against outlier keypoints, and falls back to procedural motion when no pose is active.
    public sealed class PoseAvatar2D : PoseAvatar
    {
        const float RefW = 1440f, RefH = 900f;
        const float HoldTime = .6f;
        const float SmoothRate = 22f;
        const float ScaleSmoothRate = 6f;

        RectTransform canvasRect;
        Image shadow;
        Image leftUpperLeg, rightUpperLeg, leftLowerLeg, rightLowerLeg, leftShoe, rightShoe;
        Image leftUpperArm, rightUpperArm, leftForearm, rightForearm, leftHand, rightHand;
        Image torso, head;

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
        float headAngle;

        AvatarExpression expression = AvatarExpression.Normal;
        float expressionTimer;
        float blinkTimer = 3.2f;
        float blinkRemaining;
        AvatarExpression appliedHeadMode = (AvatarExpression)(-1);
        bool appliedBlink;

        public override bool HasLivePose => hasLivePose;
        public override AvatarExpression CurrentExpression => expression;
        public override Vector2 HeadPosition => head != null ? head.rectTransform.anchoredPosition : Vector2.zero;
        public override Vector2 TorsoPosition => torso != null ? torso.rectTransform.anchoredPosition : Vector2.zero;
        public override Vector2 LeftHandPosition => leftHand != null ? leftHand.rectTransform.anchoredPosition : Vector2.zero;
        public override Vector2 RightHandPosition => rightHand != null ? rightHand.rectTransform.anchoredPosition : Vector2.zero;

        public static PoseAvatar2D Create(Transform parent)
        {
            var go = new GameObject("Avatar", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var avatar = go.AddComponent<PoseAvatar2D>();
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

            // Back-to-front draw order: shadow -> legs/shoes -> arms/hands -> torso -> head.
            shadow = Part(root, "Shadow", "shadow");
            leftUpperLeg = Part(root, "LeftUpperLeg", "upper-leg", true);
            rightUpperLeg = Part(root, "RightUpperLeg", "upper-leg", true);
            leftLowerLeg = Part(root, "LeftLowerLeg", "lower-leg", true);
            rightLowerLeg = Part(root, "RightLowerLeg", "lower-leg", true);
            leftShoe = Part(root, "LeftShoe", "shoe");
            rightShoe = Part(root, "RightShoe", "shoe");
            leftUpperArm = Part(root, "LeftUpperArm", "upper-arm", true);
            rightUpperArm = Part(root, "RightUpperArm", "upper-arm", true);
            leftForearm = Part(root, "LeftForearm", "forearm", true);
            rightForearm = Part(root, "RightForearm", "forearm", true);
            leftHand = Part(root, "LeftHand", "hand");
            rightHand = Part(root, "RightHand", "hand");
            torso = Part(root, "Torso", "torso");
            head = Part(root, "Head", "head-normal");

            rightHand.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            leftShoe.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            ApplyHeadSprite(false);
        }

        static Image Part(Transform parent, string name, string spriteName, bool sliced = false)
        {
            var r = UiKit.Rect(name, parent);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.zero;
            r.pivot = new Vector2(.5f, .5f);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = AvatarArt.Get(spriteName);
            img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            img.preserveAspect = !sliced;
            img.raycastTarget = false;
            return img;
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

            if (appliedHeadMode != expression || appliedBlink != blink) ApplyHeadSprite(blink);
        }

        void ApplyHeadSprite(bool blink)
        {
            appliedHeadMode = expression;
            appliedBlink = blink;
            string spriteName = expression switch
            {
                AvatarExpression.Happy => "head-happy",
                AvatarExpression.Oops => "head-oops",
                _ => blink ? "head-blink" : "head-normal"
            };
            head.sprite = AvatarArt.Get(spriteName);
        }

        // Child proportions in units of the tracked torso (shoulder-to-hip distance seen by the camera). The pose
        // only gives each bone its direction; lengths come from here, so every joint stays connected and the
        // character keeps a small child's shape: big head, short chubby limbs, round body.
        const float TorsoLen = 1f, ShoulderHalf = .32f, HipHalf = .19f;
        const float UpperArmLen = .48f, ForearmLen = .42f, ThighLen = .58f, ShinLen = .54f;
        const float ArmWidth = .27f, LegWidth = .31f, HeadSize = 1.4f, HandSize = .3f;
        const float ShoeW = .44f, ShoeH = .27f;
        // Visible head half-height as a fraction of the head sprite size (face ellipse 59 px of 192).
        const float HeadHalfVisible = .31f;

        void RenderPose(float dt, bool snap, float shadowScaleHint)
        {
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW;
            float h = size.y > 1f ? size.y : RefH;
            Vector2 Px(int jointIndex) => new Vector2(displayJoints[jointIndex].x * w, displayJoints[jointIndex].y * h);
            Vector2 LimbPx(int limbIndex) => new Vector2(displayLimbs[limbIndex].x * w, displayLimbs[limbIndex].y * h);

            bool hasLS = JointAvailable((int)PoseJoint.LeftShoulder);
            bool hasRS = JointAvailable((int)PoseJoint.RightShoulder);
            bool hasLH = JointAvailable((int)PoseJoint.LeftHip);
            bool hasRH = JointAvailable((int)PoseJoint.RightHip);

            Vector2 rawLS = hasLS ? Px((int)PoseJoint.LeftShoulder) : Vector2.zero;
            Vector2 rawRS = hasRS ? Px((int)PoseJoint.RightShoulder) : Vector2.zero;
            Vector2 rawLH = hasLH ? Px((int)PoseJoint.LeftHip) : Vector2.zero;
            Vector2 rawRH = hasRH ? Px((int)PoseJoint.RightHip) : Vector2.zero;

            Vector2 hipMid;
            if (hasLH && hasRH) hipMid = (rawLH + rawRH) * .5f;
            else if (hasLH) hipMid = rawLH + new Vector2(bodyScalePx * .2f, 0f);
            else if (hasRH) hipMid = rawRH - new Vector2(bodyScalePx * .2f, 0f);
            else if (hasLS && hasRS) hipMid = (rawLS + rawRS) * .5f - new Vector2(0f, bodyScalePx);
            else if (hasLS) hipMid = rawLS + new Vector2(bodyScalePx * .3f, -bodyScalePx);
            else if (hasRS) hipMid = rawRS + new Vector2(-bodyScalePx * .3f, -bodyScalePx);
            else hipMid = new Vector2(w * .5f, h * .42f);

            Vector2 rawShoulderMid;
            if (hasLS && hasRS) rawShoulderMid = (rawLS + rawRS) * .5f;
            else if (hasLS) rawShoulderMid = rawLS + new Vector2(bodyScalePx * .3f, 0f);
            else if (hasRS) rawShoulderMid = rawRS - new Vector2(bodyScalePx * .3f, 0f);
            else rawShoulderMid = hipMid + new Vector2(0f, bodyScalePx);

            float rawScale = bodyScalePx;
            if ((hasLS || hasRS) && (hasLH || hasRH)) rawScale = Vector2.Distance(rawShoulderMid, hipMid);
            else if (hasLS && hasRS) rawScale = Vector2.Distance(rawLS, rawRS) * 1.45f;
            rawScale = Mathf.Clamp(rawScale, 70f, 260f);
            bodyScalePx = snap ? rawScale : Mathf.Lerp(bodyScalePx, rawScale, 1f - Mathf.Exp(-dt * ScaleSmoothRate));
            float s = bodyScalePx;

            Vector2 torsoVec = rawShoulderMid - hipMid;
            Vector2 up = torsoVec.sqrMagnitude > 25f ? torsoVec.normalized : Vector2.up;
            // Keep the body mostly upright: a child leaning far is usually a tracking glitch.
            float lean = Mathf.Clamp(Vector2.SignedAngle(Vector2.up, up), -35f, 35f);
            up = Quaternion.Euler(0f, 0f, lean) * Vector2.up;
            Vector2 right = new Vector2(up.y, -up.x);

            Vector2 shoulderMid = hipMid + up * (TorsoLen * s);
            Vector2 ls = shoulderMid - right * (ShoulderHalf * s) - up * (.07f * s);
            Vector2 rs = shoulderMid + right * (ShoulderHalf * s) - up * (.07f * s);
            Vector2 lh = hipMid - right * (HipHalf * s) + up * (.05f * s);
            Vector2 rh = hipMid + right * (HipHalf * s) + up * (.05f * s);

            ResolveArm(-1, ls, hasLS ? rawLS : ls, up, right, s, Px, LimbPx, out Vector2 lElbow, out Vector2 lWrist, out Vector2 lHand, out Vector2 lHandDir);
            ResolveArm(1, rs, hasRS ? rawRS : rs, up, right, s, Px, LimbPx, out Vector2 rElbow, out Vector2 rWrist, out Vector2 rHand, out Vector2 rHandDir);
            ResolveLeg(-1, lh, hasLH ? rawLH : lh, up, right, s, Px, out Vector2 lKnee, out Vector2 lAnkle, out Vector2 lShoe);
            ResolveLeg(1, rh, hasRH ? rawRH : rh, up, right, s, Px, out Vector2 rKnee, out Vector2 rAnkle, out Vector2 rShoe);

            // Legs & shoes (behind the body).
            float legWidth = LegWidth * s;
            PlaceLimb(leftUpperLeg, lh, lKnee, legWidth);
            PlaceLimb(rightUpperLeg, rh, rKnee, legWidth);
            PlaceLimb(leftLowerLeg, lKnee, lAnkle, legWidth * .9f);
            PlaceLimb(rightLowerLeg, rKnee, rAnkle, legWidth * .9f);
            PlaceShoe(leftShoe, lShoe, s);
            PlaceShoe(rightShoe, rShoe, s);

            float groundY = Mathf.Min(lShoe.y, rShoe.y) - s * ShoeH * .45f;
            shadow.rectTransform.anchoredPosition = new Vector2((lShoe.x + rShoe.x) * .5f, groundY);
            shadow.rectTransform.sizeDelta = new Vector2(s * 1.1f * shadowScaleHint, s * .3f * shadowScaleHint);

            // Arms & hands (behind the body, so the shoulders tuck under the shirt).
            float armWidth = ArmWidth * s;
            PlaceLimb(leftUpperArm, ls, lElbow, armWidth);
            PlaceLimb(rightUpperArm, rs, rElbow, armWidth);
            PlaceLimb(leftForearm, lElbow, lWrist, armWidth * .9f);
            PlaceLimb(rightForearm, rElbow, rWrist, armWidth * .9f);
            PlaceHand(leftHand, lHand, lHandDir, s);
            PlaceHand(rightHand, rHand, rHandDir, s);

            // Body: the torso sprite's visible shape spans 54..62 of 96 half-width and 172 of 224 height; size it
            // so it covers both shoulder and hip joints with a little overlap.
            float torsoAngle = Mathf.Atan2(up.y, up.x) * Mathf.Rad2Deg - 90f;
            float top = TorsoLen + .1f, bottom = -.13f;
            torso.rectTransform.anchoredPosition = hipMid + up * ((top + bottom) * .5f * s);
            torso.rectTransform.sizeDelta = new Vector2((ShoulderHalf + .1f) * s * 96f / 54f, (top - bottom) * s * 224f / 172f);
            torso.rectTransform.localRotation = Quaternion.Euler(0f, 0f, torsoAngle);

            // Head sits on the shoulders (chin overlapping the collar); the nose and ears only tilt it.
            float headPx = HeadSize * s;
            Vector2 headUp = up;
            if (JointAvailable((int)PoseJoint.Nose))
            {
                Vector2 toNose = Px((int)PoseJoint.Nose) - rawShoulderMid;
                if (toNose.sqrMagnitude > 25f)
                {
                    float tilt = Mathf.Clamp(Vector2.SignedAngle(up, toNose), -25f, 25f);
                    headUp = Quaternion.Euler(0f, 0f, tilt) * up;
                }
            }
            Vector2 headCenter = shoulderMid + headUp * (HeadHalfVisible * headPx * .78f);

            float targetHeadAngle = Mathf.Atan2(headUp.y, headUp.x) * Mathf.Rad2Deg - 90f;
            if (JointAvailable((int)PoseJoint.LeftEar) && JointAvailable((int)PoseJoint.RightEar))
            {
                Vector2 earSpan = Px((int)PoseJoint.RightEar) - Px((int)PoseJoint.LeftEar);
                if (earSpan.sqrMagnitude > 64f)
                    targetHeadAngle = Mathf.LerpAngle(targetHeadAngle, Mathf.Atan2(earSpan.y, earSpan.x) * Mathf.Rad2Deg, .5f);
            }
            targetHeadAngle = Mathf.Clamp(Mathf.DeltaAngle(0f, targetHeadAngle), -30f, 30f);
            headAngle = snap ? targetHeadAngle : Mathf.LerpAngle(headAngle, targetHeadAngle, 1f - Mathf.Exp(-dt * 14f));
            if (float.IsNaN(headAngle)) headAngle = 0f;

            head.rectTransform.anchoredPosition = headCenter;
            head.rectTransform.sizeDelta = new Vector2(headPx, headPx);
            head.rectTransform.localRotation = Quaternion.Euler(0f, 0f, headAngle);
        }

        // True when a hand or shoe of the drawn character overlaps a circle at uv (normalized screen) with the
        // given radius in canvas units: games use this so a star is caught only when the character touches it.
        public override bool Touches(Vector2 uv, float radius)
        {
            if (!hasDisplay) return false;
            Vector2 size = canvasRect != null ? canvasRect.rect.size : Vector2.zero;
            float w = size.x > 1f ? size.x : RefW, h = size.y > 1f ? size.y : RefH;
            Vector2 p = new Vector2(uv.x * w, uv.y * h);
            float hand = bodyScalePx * HandSize * .45f, shoe = bodyScalePx * ShoeW * .4f;
            bool Hit(Image img, float r) => Vector2.Distance(img.rectTransform.anchoredPosition, p) <= r + radius;
            return Hit(leftHand, hand) || Hit(rightHand, hand) || Hit(leftShoe, shoe) || Hit(rightShoe, shoe);
        }

        // A bone of fixed cartoon length from `from`, pointing the way the camera sees it (rawFrom -> rawTo).
        // Foreshortened bones shrink a little so reaching toward the camera still reads.
        static Vector2 Bone(Vector2 from, Vector2 rawFrom, Vector2 rawTo, bool hasTo, float len, Vector2 fallbackDir)
        {
            Vector2 d = rawTo - rawFrom;
            float m = d.magnitude;
            if (!hasTo || !IsFinite(d) || m < 1e-3f) return from + fallbackDir.normalized * len;
            return from + d / m * Mathf.Clamp(m, len * .6f, len);
        }

        void ResolveArm(int side, Vector2 shoulder, Vector2 rawShoulder, Vector2 up, Vector2 right, float s,
            System.Func<int, Vector2> px, System.Func<int, Vector2> limbPx,
            out Vector2 elbow, out Vector2 wrist, out Vector2 hand, out Vector2 handDir)
        {
            int elbowIdx = side < 0 ? (int)PoseJoint.LeftElbow : (int)PoseJoint.RightElbow;
            int wristIdx = side < 0 ? (int)PoseJoint.LeftWrist : (int)PoseJoint.RightWrist;
            int handIdx = side < 0 ? PoseResult.LeftHand : PoseResult.RightHand;
            bool hasElbow = JointAvailable(elbowIdx), hasWrist = JointAvailable(wristIdx);
            Vector2 sideVec = right * side;
            float upper = UpperArmLen * s, fore = ForearmLen * s;
            Vector2 relaxed = -up + sideVec * .35f;

            if (hasElbow)
            {
                elbow = Bone(shoulder, rawShoulder, px(elbowIdx), true, upper, relaxed);
                wrist = Bone(elbow, px(elbowIdx), hasWrist ? px(wristIdx) : Vector2.zero, hasWrist, fore, -up + sideVec * .1f);
            }
            else if (hasWrist)
            {
                Vector2 reach = Bone(shoulder, rawShoulder, px(wristIdx), true, upper + fore, relaxed);
                elbow = shoulder + (reach - shoulder) * (upper / (upper + fore)) + sideVec * (.05f * s);
                wrist = Bone(elbow, elbow, reach, true, fore, -up);
            }
            else
            {
                elbow = shoulder + relaxed.normalized * upper;
                wrist = elbow + (-up + sideVec * .1f).normalized * fore;
            }

            handDir = (wrist - elbow).sqrMagnitude > 4f ? (wrist - elbow).normalized : -up;
            if (hasWrist && LimbAvailable(handIdx))
            {
                Vector2 d = limbPx(handIdx) - px(wristIdx);
                if (d.sqrMagnitude > 4f && IsFinite(d)) handDir = Vector2.Lerp(handDir, d.normalized, .5f).normalized;
            }
            hand = wrist + handDir * (HandSize * .32f * s);
        }

        void ResolveLeg(int side, Vector2 hip, Vector2 rawHip, Vector2 up, Vector2 right, float s,
            System.Func<int, Vector2> px, out Vector2 knee, out Vector2 ankle, out Vector2 shoe)
        {
            int kneeIdx = side < 0 ? (int)PoseJoint.LeftKnee : (int)PoseJoint.RightKnee;
            int ankleIdx = side < 0 ? (int)PoseJoint.LeftAnkle : (int)PoseJoint.RightAnkle;
            bool hasKnee = JointAvailable(kneeIdx), hasAnkle = JointAvailable(ankleIdx);
            Vector2 sideVec = right * side;
            float thigh = ThighLen * s, shin = ShinLen * s;
            Vector2 standing = -up + sideVec * .06f;

            if (hasKnee)
            {
                knee = Bone(hip, rawHip, px(kneeIdx), true, thigh, standing);
                ankle = Bone(knee, px(kneeIdx), hasAnkle ? px(ankleIdx) : Vector2.zero, hasAnkle, shin, -up);
            }
            else if (hasAnkle)
            {
                Vector2 reach = Bone(hip, rawHip, px(ankleIdx), true, thigh + shin, standing);
                knee = hip + (reach - hip) * (thigh / (thigh + shin)) + sideVec * (.03f * s);
                ankle = Bone(knee, knee, reach, true, shin, -up);
            }
            else
            {
                knee = hip + standing.normalized * thigh;
                ankle = knee - up * shin;
            }
            shoe = ankle + (sideVec * .1f - up * .08f) * s;
        }

        static void PlaceLimb(Image img, Vector2 startPx, Vector2 endPx, float boxWidth)
        {
            Vector2 dir = startPx - endPx;
            float len = Mathf.Max(2f, dir.magnitude);
            float safeWidth = Mathf.Max(8f, boxWidth);
            var rt = img.rectTransform;
            rt.anchoredPosition = (startPx + endPx) * .5f;
            rt.sizeDelta = new Vector2(safeWidth, len + safeWidth);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
            img.pixelsPerUnitMultiplier = 64f / safeWidth;
        }

        static void PlaceHand(Image img, Vector2 handPx, Vector2 dir, float scalePx)
        {
            float s = scalePx * HandSize;
            var rt = img.rectTransform;
            rt.anchoredPosition = handPx;
            rt.sizeDelta = new Vector2(s, s);
            float angle = dir.sqrMagnitude > 4f ? Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f : 180f;
            rt.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        static void PlaceShoe(Image img, Vector2 shoePx, float scalePx)
        {
            var rt = img.rectTransform;
            rt.anchoredPosition = shoePx;
            rt.sizeDelta = new Vector2(scalePx * ShoeW, scalePx * ShoeH);
            rt.localRotation = Quaternion.identity;
        }

        static bool IsFinite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y);
    }
}

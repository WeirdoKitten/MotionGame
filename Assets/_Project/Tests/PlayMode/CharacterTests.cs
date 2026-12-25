using System.Collections;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace FamilyAdventure.PlayTests
{
    // CH_ChibiBoy next to the original kid: humanoid binding, switching, mirror side, joint limits.
    public sealed class CharacterTests
    {
        AvatarCharacter previousCharacter; bool previousVideo;
        BoneFilterMode previousFilter;
        GameObject canvasGo;
        PoseAvatar3D avatar;
        PoseResult pose;
        float t;

        [SetUp] public void SetUp()
        {
            previousCharacter = CharacterSwitcher.Current; previousVideo = CharacterSwitcher.Video;
            previousFilter = PoseAvatar3D.Filter;
            PoseAvatar3D.Filter = BoneFilterMode.Raw; // no smoothing or locks: each sample shows at once
            CharacterSwitcher.Current = AvatarCharacter.Chibi;
            canvasGo = new GameObject("CharacterCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            avatar = PoseAvatar3D.Create(canvasGo.transform);
            pose = new PoseResult();
            t = .1f;
        }

        [TearDown] public void TearDown()
        {
            Object.Destroy(canvasGo);
            CharacterSwitcher.Current = previousCharacter; CharacterSwitcher.Video = previousVideo;
            PoseAvatar3D.Filter = previousFilter;
        }

        void Set(PoseJoint j, Vector3 world)
        {
            pose.joints[(int)j] = new Vector2(.5f + world.x * .3f, .45f + world.y * .4f);
            pose.jointSeen[(int)j] = true; pose.world[(int)j] = world;
            pose.visibility[(int)j] = pose.presence[(int)j] = .99f;
        }

        // Standing pose; the viewer-left arm and leg can be replaced.
        void Fill(Vector3? lElbow = null, Vector3? lWrist = null, Vector3? lKnee = null, Vector3? lAnkle = null)
        {
            pose.Clear(); pose.found = true; pose.hasWorld = true;
            Set(PoseJoint.Nose, new Vector3(0, .62f, -.08f)); Set(PoseJoint.LeftEar, new Vector3(-.07f, .64f, 0)); Set(PoseJoint.RightEar, new Vector3(.07f, .64f, 0));
            Set(PoseJoint.LeftShoulder, new Vector3(-.17f, .45f, 0)); Set(PoseJoint.RightShoulder, new Vector3(.17f, .45f, 0));
            Set(PoseJoint.LeftElbow, lElbow ?? new Vector3(-.2f, .2f, 0)); Set(PoseJoint.LeftWrist, lWrist ?? new Vector3(-.22f, -.03f, 0));
            Set(PoseJoint.RightElbow, new Vector3(.2f, .2f, 0)); Set(PoseJoint.RightWrist, new Vector3(.22f, -.03f, 0));
            Set(PoseJoint.LeftHip, new Vector3(-.1f, 0, 0)); Set(PoseJoint.RightHip, new Vector3(.1f, 0, 0));
            Set(PoseJoint.LeftKnee, lKnee ?? new Vector3(-.1f, -.42f, 0)); Set(PoseJoint.RightKnee, new Vector3(.1f, -.42f, 0));
            Set(PoseJoint.LeftAnkle, lAnkle ?? new Vector3(-.1f, -.82f, 0)); Set(PoseJoint.RightAnkle, new Vector3(.1f, -.82f, 0));
            pose.hips = new Vector2(.5f, .45f);
        }

        IEnumerator Run(float seconds)
        {
            for (float e = 0; e < seconds; e += .08f) { t += .08f; avatar.ApplyPose(pose, t, .08f); yield return null; }
        }

        // Direction of a chibi bone (bone -> child) in stage space.
        Vector3 StageDir(HumanBodyBones from, HumanBodyBones to)
        {
            var rig = avatar.ChibiRig;
            return rig.Root.parent.InverseTransformDirection(rig.Bone(to).position - rig.Bone(from).position).normalized;
        }

        [UnityTest] public IEnumerator Chibi_LoadsAsHumanoidWithAllBonesAndMatteUrpMaterials()
        {
            yield return null;
            var rig = avatar.ChibiRig;
            Assert.That(rig, Is.Not.Null, "CH_ChibiBoy loads from Resources");
            Assert.That(avatar.ActiveCharacter, Is.EqualTo(AvatarCharacter.Chibi));
            Assert.That(rig.IsHuman, Is.True, "a Humanoid avatar (imported or built at runtime)");
            foreach (var b in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
                HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes })
            {
                Assert.That(rig.Bone(b), Is.Not.Null, b + " is mapped");
                Assert.That(rig.Animator.GetBoneTransform(b), Is.SameAs(rig.Bone(b)), b + " through the avatar");
            }
            var renderers = rig.Root.GetComponentsInChildren<Renderer>(true);
            Assert.That(renderers.Length, Is.GreaterThan(10));
            int textured = 0;
            foreach (var r in renderers)
                foreach (var m in r.sharedMaterials)
                {
                    Assert.That(m, Is.Not.Null);
                    Assert.That(m.shader.isSupported && m.shader.name.StartsWith("Universal Render Pipeline"), Is.True, m.name + " uses a URP shader (no magenta)");
                    if (m.HasProperty("_Smoothness")) Assert.That(m.GetFloat("_Smoothness"), Is.LessThan(.2f), "matte");
                    if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) textured++;
                }
            Assert.That(textured, Is.GreaterThanOrEqualTo(3), "iris, head skin and shoe textures are on");
            Assert.That(rig.Root.gameObject.layer, Is.EqualTo(rig.Root.parent.gameObject.layer));
            var profile = avatar.Profile;
            Assert.That(profile.name, Is.EqualTo("JointLimits_Chibi"), "the editable asset is used, not code defaults");
            Assert.That(profile.elbowFlexMax, Is.EqualTo(135f));
        }

        [UnityTest] public IEnumerator Chibi_SwitchingBackAndForthKeepsTheRestPose()
        {
            Fill(); yield return Run(.8f);
            var rig = avatar.ChibiRig;
            var bones = new[] { HumanBodyBones.Spine, HumanBodyBones.Head, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot };
            var before = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++) before[i] = rig.Bone(bones[i]).localRotation;
            for (int k = 0; k < 6; k++)
            {
                CharacterSwitcher.Next();
                Fill(new Vector3(-.43f, .45f, 0), new Vector3(-.43f, .69f, 0)); // something else in between
                yield return Run(.24f);
            }
            Assert.That(avatar.ActiveCharacter, Is.EqualTo(AvatarCharacter.Chibi));
            Assert.That(rig.Root.gameObject.activeSelf, Is.True);
            Fill(); yield return Run(.8f);
            for (int i = 0; i < bones.Length; i++)
                Assert.That(Quaternion.Angle(before[i], rig.Bone(bones[i]).localRotation), Is.LessThan(1f), bones[i] + " ends where it started");

            CharacterSwitcher.Current = AvatarCharacter.Kid;
            yield return null;
            Assert.That(avatar.ActiveCharacter, Is.EqualTo(AvatarCharacter.Kid));
            Assert.That(rig.Root.gameObject.activeSelf, Is.False, "only one character is shown");
            Assert.That(avatar.Profile.name, Is.EqualTo("JointLimits_Kid"));
        }

        [UnityTest] public IEnumerator Chibi_RaisedHandIsOnTheSameScreenSideAndTouches()
        {
            // The child's left arm straight up: in the mirror view that hand is on the viewer's left.
            Fill(new Vector3(-.2f, .7f, 0), new Vector3(-.21f, .92f, 0));
            yield return Run(.8f);
            Vector2 left = avatar.LeftHandPosition, right = avatar.RightHandPosition;
            Assert.That(left.y, Is.GreaterThan(right.y + 40f), "the raised hand is the drawn hand on that side");
            Assert.That(left.x, Is.LessThan(right.x));
            Vector3 upper = StageDir(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);
            Assert.That(Vector3.Dot(upper, Vector3.up), Is.GreaterThan(.5f), "the chibi bone on that side points up");
            Vector2 size = ((RectTransform)canvasGo.transform).rect.size;
            Assert.That(avatar.Touches(new Vector2(left.x / size.x, left.y / size.y), 10f), Is.True, "touches use the chibi's own hand");
        }

        [UnityTest] public IEnumerator Chibi_JointLimitsStopBrokenElbowsKneesAndArmsThroughTheHead()
        {
            // Forearm bent backwards (away from the camera) with the arm out to the side: no hyperextension.
            Fill(new Vector3(-.43f, .45f, 0), new Vector3(-.6f, .45f, .22f));
            yield return Run(.8f);
            Vector3 fore = StageDir(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            Assert.That(fore.z, Is.LessThan(.05f), "the elbow does not bend backwards");

            // Wrist folded back onto the shoulder: elbow flexion stops at the profile's 135.
            Fill(new Vector3(-.43f, .45f, 0), new Vector3(-.2f, .47f, -.02f));
            yield return Run(.8f);
            float flex = Vector3.Angle(StageDir(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), StageDir(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand));
            Assert.That(flex, Is.LessThan(137f), "elbow flexion is limited");

            // Arm straight up beside the big head: raise stops at 140 from hanging.
            Fill(new Vector3(-.17f, .75f, 0), new Vector3(-.17f, 1f, 0));
            yield return Run(.8f);
            float raise = Vector3.Angle(Vector3.down, StageDir(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm));
            Assert.That(raise, Is.LessThan(142f), "the upper arm stays out of the head");

            // Shin bent forwards (toward the camera): the knee does not hyperextend.
            Fill(lKnee: new Vector3(-.1f, -.42f, 0), lAnkle: new Vector3(-.1f, -.7f, -.25f));
            yield return Run(.8f);
            Vector3 shin = StageDir(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            Assert.That(shin.z, Is.GreaterThan(-.05f), "the knee does not bend forwards");
        }
    }
}

using UnityEngine;

namespace FamilyAdventure.Presentation
{
    // Which 3D character draws the child. Kid = the original character built from shapes in PoseAvatar3D;
    // Chibi = the CH_ChibiBoy humanoid model (Resources/Characters/CH_ChibiBoy).
    public enum AvatarCharacter { Kid, Chibi }

    // Anatomical joint limits and smoothing for one character, in degrees. They are applied to the shared 3D
    // skeleton (bone directions in stage space) before either character is posed, so they do not depend on how
    // a model's bone axes were exported, and they hold for a mirrored camera too (they use angles between bones
    // and the body's own up/front, never raw Euler axes of a bone).
    // Edit in the Inspector: Assets/_Project/Resources/Characters/JointLimits_Kid.asset and JointLimits_Chibi.asset.
    [CreateAssetMenu(menuName = "Motion Game/Joint Limit Profile", fileName = "JointLimits")]
    public sealed class JointLimitProfile : ScriptableObject
    {
        [Header("Tracking")]
        [Tooltip("Landmarks below this BlazePose visibility (and presence) are ignored; the joint is held for a moment.")]
        [Range(0f, 1f)] public float minVisibility = .5f;
        [Tooltip("Extra slerp on the model's bone rotations, per second (0 = off). Only used by rigged models.")]
        [Range(0f, 40f)] public float boneSmoothing = 0f;

        [Header("Arms")]
        [Tooltip("Elbow flexion, 0 = straight. The forearm never bends backwards (hyperextension).")]
        [Range(0f, 180f)] public float elbowFlexMax = 150f;
        [Tooltip("Upper arm raise, measured from hanging straight down (90 = sideways, 180 = straight up).")]
        [Range(0f, 180f)] public float armRaiseMax = 180f;

        [Header("Legs")]
        [Tooltip("Knee flexion, 0 = straight. The shin never bends forwards.")]
        [Range(0f, 180f)] public float kneeFlexMax = 150f;
        [Tooltip("Thigh raise, measured from hanging straight down.")]
        [Range(0f, 180f)] public float hipFlexMax = 120f;

        [Header("Head (relative to the torso)")]
        [Range(0f, 90f)] public float headPitch = 25f;
        [Range(0f, 90f)] public float headYaw = 40f;
        [Range(0f, 90f)] public float headRoll = 30f;

        [Header("Torso")]
        [Tooltip("Forward/side lean of the torso from upright.")]
        [Range(0f, 90f)] public float torsoLean = 35f;
        [Tooltip("Twist of the shoulders against the hips (and the body against the camera).")]
        [Range(0f, 90f)] public float torsoTwist = 70f;

        // Values for one character when its asset is missing (and the starting values of the shipped assets).
        public static JointLimitProfile Defaults(AvatarCharacter character)
        {
            var p = CreateInstance<JointLimitProfile>();
            p.name = "JointLimits_" + character + " (defaults)";
            if (character == AvatarCharacter.Chibi)
            {
                // Big head, short arms: limits from CH_ChibiBoy joint_limits.json, so poses never break or clip
                // the head (arm raise 140 keeps the hands out of the cheeks and hair).
                p.boneSmoothing = 30f;
                p.elbowFlexMax = 135f; p.armRaiseMax = 140f;
                p.kneeFlexMax = 130f; p.hipFlexMax = 105f;
                p.headPitch = 20f; p.headYaw = 40f; p.headRoll = 18f;
                p.torsoLean = 25f; p.torsoTwist = 25f;
            }
            return p;
        }

        public static JointLimitProfile Load(AvatarCharacter character)
        {
            var asset = Resources.Load<JointLimitProfile>("Characters/JointLimits_" + character);
            return asset != null ? asset : Defaults(character);
        }
    }
}

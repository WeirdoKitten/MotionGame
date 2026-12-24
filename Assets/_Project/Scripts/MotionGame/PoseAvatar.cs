using UnityEngine;

namespace FamilyAdventure.Presentation
{
    public enum AvatarExpression { Normal, Happy, Oops }

    // Shared base for 2D and 3D pose-driven avatars rendered inside MotionGame.
    public abstract class PoseAvatar : MonoBehaviour
    {
        public abstract bool HasLivePose { get; }
        public abstract AvatarExpression CurrentExpression { get; }
        public abstract Vector2 HeadPosition { get; }
        public abstract Vector2 TorsoPosition { get; }
        public abstract Vector2 LeftHandPosition { get; }
        public abstract Vector2 RightHandPosition { get; }

        public abstract void SetExpression(AvatarExpression next, float duration = .9f);
        public abstract void ResetTracking();
        public abstract void ApplyPose(PoseResult pose, float poseTimestamp, float dt);
        public abstract void ApplySynthetic(float centerU, float jumpRise, bool ducking, float dt);
        public abstract bool Touches(Vector2 uv, float radius);
        // Still phase of the game's calibration (used by the 3D bone filter to measure pose noise).
        public virtual void BeginStillCalibration() { }
        public virtual void AddStillSample(PoseResult pose, float timestamp) { }
        public virtual void EndStillCalibration() { }
    }
}

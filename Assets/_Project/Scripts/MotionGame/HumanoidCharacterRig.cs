using System.Collections.Generic;
using UnityEngine;

namespace FamilyAdventure.Presentation
{
    // The shared 3D skeleton of PoseAvatar3D, in stage space, after filtering, floor/planting and joint limits.
    // "L" and "R" are the viewer's left and right (the character is a mirror image of the child).
    public struct RigPose
    {
        public Vector3 hipMid;
        public Quaternion torso, head;       // stage-space rotations; identity = upright, facing the camera
        public Vector3 ls, le, lw, lhand;    // viewer-left shoulder, elbow, wrist, hand tip
        public Vector3 rs, re, rw, rhand;
        public Vector3 lh, lk, la;           // viewer-left hip, knee, ankle
        public Vector3 rh, rk, ra;
        public float footYawL, footYawR;     // degrees about stage up, as for the built-in shoes
        public float legLength;              // hip to ankle of the shared skeleton (stage units)
    }

    // A Humanoid character model posed from the shared skeleton by rotations only (retargeting): each limb bone is
    // turned to point along the matching skeleton bone, the torso and head take the skeleton's frames, and the model
    // is scaled once so its legs match the skeleton's legs. Bone lengths stay the model's own, so chibi proportions
    // never stretch. Every frame starts again from the model's own rest pose (cached per character at load), so
    // switching characters any number of times cannot accumulate rotations.
    public sealed class HumanoidCharacterRig
    {
        public const string ChibiResource = "Characters/CH_ChibiBoy/CH_ChibiBoy_Unity";
        const string TextureFolder = "Characters/CH_ChibiBoy/textures/";

        // CH_ChibiBoy bone names (Blender export) for the 21 humanoid bones.
        static readonly (string name, HumanBodyBones bone)[] BoneMap =
        {
            ("Hips", HumanBodyBones.Hips), ("Spine", HumanBodyBones.Spine), ("Chest", HumanBodyBones.Chest),
            ("Neck", HumanBodyBones.Neck), ("Head", HumanBodyBones.Head),
            ("Shoulder.L", HumanBodyBones.LeftShoulder), ("UpperArm.L", HumanBodyBones.LeftUpperArm),
            ("LowerArm.L", HumanBodyBones.LeftLowerArm), ("Hand.L", HumanBodyBones.LeftHand),
            ("Shoulder.R", HumanBodyBones.RightShoulder), ("UpperArm.R", HumanBodyBones.RightUpperArm),
            ("LowerArm.R", HumanBodyBones.RightLowerArm), ("Hand.R", HumanBodyBones.RightHand),
            ("UpperLeg.L", HumanBodyBones.LeftUpperLeg), ("LowerLeg.L", HumanBodyBones.LeftLowerLeg),
            ("Foot.L", HumanBodyBones.LeftFoot), ("Toe.L", HumanBodyBones.LeftToes),
            ("UpperLeg.R", HumanBodyBones.RightUpperLeg), ("LowerLeg.R", HumanBodyBones.RightLowerLeg),
            ("Foot.R", HumanBodyBones.RightFoot), ("Toe.R", HumanBodyBones.RightToes),
        };

        // Bones posed each frame, parents before children.
        static readonly HumanBodyBones[] Driven =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        // The model faces +Z; the stage camera looks at it from -Z, so the model is turned around once.
        static readonly Quaternion Face = Quaternion.Euler(0f, 180f, 0f);

        public readonly Transform Root;
        public readonly Animator Animator;
        readonly Dictionary<HumanBodyBones, Transform> bones = new Dictionary<HumanBodyBones, Transform>();
        readonly Dictionary<HumanBodyBones, Quaternion> restLocal = new Dictionary<HumanBodyBones, Quaternion>();
        readonly Dictionary<HumanBodyBones, Quaternion> restRel = new Dictionary<HumanBodyBones, Quaternion>();
        readonly Dictionary<HumanBodyBones, Quaternion> smoothLocal = new Dictionary<HumanBodyBones, Quaternion>();
        readonly Vector3 restHips;          // Hips position in the model's root space (model units)
        readonly float restLegLength;       // hip to ankle, model units
        readonly Vector3 handAxisL, handAxisR; // hand bone's pointing direction in its own space (forearm -> hand)
        bool hasSmooth;

        // Last posed points in stage space, for touches and tests ("L" = viewer-left).
        public Vector3 HandL { get; private set; }
        public Vector3 HandR { get; private set; }
        public Vector3 FootL { get; private set; }
        public Vector3 FootR { get; private set; }
        public Vector3 HeadCenter { get; private set; }
        public float Scale { get; private set; } = 1f;
        public bool IsHuman => Animator != null && Animator.avatar != null && Animator.avatar.isHuman;
        public Transform Bone(HumanBodyBones b) => bones.TryGetValue(b, out var t) ? t : null;

        public static HumanoidCharacterRig LoadChibi(Transform parent, int layer)
        {
            var prefab = Resources.Load<GameObject>(ChibiResource);
            if (prefab == null) return null;
            var instance = Object.Instantiate(prefab, parent, false);
            instance.name = "CH_ChibiBoy";
            var rig = new HumanoidCharacterRig(instance.transform);
            if (rig.Bone(HumanBodyBones.Hips) == null || rig.restLegLength < 1e-4f) { Object.Destroy(instance); return null; }
            SetLayer(instance.transform, layer);
            ClayMaterials(instance);
            return rig;
        }

        HumanoidCharacterRig(Transform root)
        {
            Root = root;
            Root.localPosition = Vector3.zero; Root.localRotation = Quaternion.identity; Root.localScale = Vector3.one;
            Animator = root.GetComponentInChildren<Animator>();
            if (Animator == null) Animator = root.gameObject.AddComponent<Animator>();
            Animator.enabled = false; // posed by code, never by animation

            // Bones by name inside the Hips subtree (a mesh object is also called "Head").
            Transform hips = FindBone(root, "Hips");
            if (hips == null) return;
            foreach (var (name, bone) in BoneMap)
            {
                var t = name == "Hips" ? hips : FindBone(hips, name);
                if (t != null) bones[bone] = t;
            }
            // A Humanoid avatar for this model: the FBX import cannot make one because a mesh and a bone share the
            // name "Head", so other objects with a bone's name are renamed and the avatar is built here.
            if (!IsHuman) BuildHumanAvatar(root, hips);
            if (IsHuman)
                foreach (var (_, bone) in BoneMap)
                {
                    var t = Animator.GetBoneTransform(bone);
                    if (t != null) bones[bone] = t;
                }

            foreach (var kv in bones)
            {
                restLocal[kv.Key] = kv.Value.localRotation;
                restRel[kv.Key] = Quaternion.Inverse(root.rotation) * kv.Value.rotation;
            }
            restHips = root.InverseTransformPoint(hips.position);
            float Leg(HumanBodyBones up, HumanBodyBones low, HumanBodyBones foot)
            {
                var a = Bone(up); var b = Bone(low); var c = Bone(foot);
                if (a == null || b == null || c == null) return 0f;
                return Vector3.Distance(root.InverseTransformPoint(a.position), root.InverseTransformPoint(b.position))
                     + Vector3.Distance(root.InverseTransformPoint(b.position), root.InverseTransformPoint(c.position));
            }
            restLegLength = (Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot)
                           + Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot)) * .5f;
            handAxisL = HandAxis(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            handAxisR = HandAxis(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        }

        Vector3 HandAxis(HumanBodyBones lower, HumanBodyBones hand)
        {
            var a = Bone(lower); var h = Bone(hand);
            if (a == null || h == null) return Vector3.up;
            Vector3 d = h.position - a.position;
            return d.sqrMagnitude > 1e-8f ? h.InverseTransformDirection(d.normalized) : Vector3.up;
        }

        static Transform FindBone(Transform under, string name)
        {
            foreach (var t in under.GetComponentsInChildren<Transform>(true))
                if (t.name == name && t.GetComponent<Renderer>() == null) return t;
            return null;
        }

        void BuildHumanAvatar(Transform root, Transform hips)
        {
            var boneSet = new HashSet<Transform>(bones.Values);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (!boneSet.Contains(t) && t != root)
                    foreach (var (name, _) in BoneMap)
                        if (t.name == name) { t.name = name + "_Mesh"; break; }

            var human = new List<HumanBone>();
            foreach (var (name, bone) in BoneMap)
                if (bones.ContainsKey(bone))
                    human.Add(new HumanBone { boneName = name, humanName = HumanTrait.BoneName[(int)bone], limit = new HumanLimit { useDefaultValues = true } });
            var skeleton = new List<SkeletonBone>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                skeleton.Add(new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale });
            var description = new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton.ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(root.gameObject, description);
            if (avatar != null && avatar.isValid && avatar.isHuman) { avatar.name = "CH_ChibiBoy (runtime)"; Animator.avatar = avatar; }
        }

        // Matte clay look on URP: the imported materials (or URP Lit copies if a shader is missing) without gloss
        // and reflections; the three textures are put back by material name if the embedded ones did not come in.
        static void ClayMaterials(GameObject instance)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.materials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                    Color color = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                    bool broken = m.shader == null || !m.shader.isSupported || !m.shader.name.StartsWith("Universal Render Pipeline");
                    if (broken && lit != null) { m = new Material(lit) { name = mats[i].name }; mats[i] = m; }
                    if (tex == null) tex = TextureFor(m.name);
                    if (m.HasProperty("_BaseMap") && tex != null) m.SetTexture("_BaseMap", tex);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                    if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .12f);
                    if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                    if (m.HasProperty("_SpecularHighlights")) { m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); }
                    if (m.HasProperty("_EnvironmentReflections")) { m.SetFloat("_EnvironmentReflections", 0f); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); }
                }
                r.materials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
            }
        }

        static Texture TextureFor(string material)
        {
            string n = material.ToLowerInvariant();
            string file = n.Contains("eyeiris") ? "tex_eye_iris" : n.Contains("skinhead") ? "tex_skin_head" : n.Contains("shoeupper") ? "tex_shoe_upper" : null;
            return file != null ? Resources.Load<Texture2D>(TextureFolder + file) : null;
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayer(c, layer);
        }

        public void ResetToRest()
        {
            foreach (var kv in restLocal) bones[kv.Key].localRotation = kv.Value;
            hasSmooth = false;
        }

        public void Pose(in RigPose p, float dt, float smoothing)
        {
            Transform stage = Root.parent;
            Scale = Mathf.Clamp(p.legLength / restLegLength, .01f, 1000f);
            Root.localRotation = Face;
            Root.localScale = Vector3.one * Scale;
            Root.localPosition = p.hipMid - Face * (restHips * Scale);
            foreach (var kv in restLocal) bones[kv.Key].localRotation = kv.Value;

            Quaternion W(Quaternion q) => stage.rotation * q * Face;
            void Frame(HumanBodyBones b, Quaternion q) { if (bones.TryGetValue(b, out var t)) t.rotation = W(q) * restRel[b]; }
            Vector3 Dir(Vector3 from, Vector3 to) => stage.TransformDirection(to - from);
            void Aim(HumanBodyBones b, HumanBodyBones child, Vector3 dir)
            {
                if (!bones.TryGetValue(b, out var t) || !bones.TryGetValue(child, out var c) || dir.sqrMagnitude < 1e-10f) return;
                Vector3 cur = c.position - t.position;
                if (cur.sqrMagnitude < 1e-10f) return;
                t.rotation = Quaternion.FromToRotation(cur, dir) * t.rotation;
            }
            void AimHand(HumanBodyBones b, Vector3 axis, Vector3 dir)
            {
                if (!bones.TryGetValue(b, out var t) || dir.sqrMagnitude < 1e-10f) return;
                t.rotation = Quaternion.FromToRotation(t.TransformDirection(axis), dir) * t.rotation;
            }

            // Torso and head take the skeleton's frames, spread over the spine so it bends smoothly.
            Frame(HumanBodyBones.Hips, Quaternion.Slerp(Quaternion.identity, p.torso, .3f));
            Frame(HumanBodyBones.Spine, Quaternion.Slerp(Quaternion.identity, p.torso, .65f));
            Frame(HumanBodyBones.Chest, p.torso);
            Frame(HumanBodyBones.Neck, Quaternion.Slerp(p.torso, p.head, .5f));
            Frame(HumanBodyBones.Head, p.head);

            // Limbs: the model faces the camera, so the viewer-left skeleton side drives the model's Right bones.
            Aim(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, Dir(p.ls, p.le));
            Aim(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, Dir(p.le, p.lw));
            AimHand(HumanBodyBones.RightHand, handAxisR, Dir(p.lw, p.lhand));
            Aim(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, Dir(p.rs, p.re));
            Aim(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, Dir(p.re, p.rw));
            AimHand(HumanBodyBones.LeftHand, handAxisL, Dir(p.rw, p.rhand));
            Aim(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, Dir(p.lh, p.lk));
            Aim(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, Dir(p.lk, p.la));
            Aim(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, Dir(p.rh, p.rk));
            Aim(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, Dir(p.rk, p.ra));
            // Feet stay flat on the floor, turned like the built-in shoes.
            Frame(HumanBodyBones.RightFoot, Quaternion.Euler(0f, p.footYawL, 0f));
            Frame(HumanBodyBones.LeftFoot, Quaternion.Euler(0f, p.footYawR, 0f));

            if (smoothing > 0f)
            {
                float a = hasSmooth ? 1f - Mathf.Exp(-dt * smoothing) : 1f;
                foreach (var b in Driven)
                {
                    if (!bones.TryGetValue(b, out var t)) continue;
                    Quaternion target = t.localRotation;
                    Quaternion s = hasSmooth && smoothLocal.TryGetValue(b, out var prev) ? Quaternion.Slerp(prev, target, a) : target;
                    smoothLocal[b] = s;
                    t.localRotation = s;
                }
                hasSmooth = true;
            }

            Vector3 S(Vector3 world) => stage.InverseTransformPoint(world);
            Vector3 Tip(HumanBodyBones hand, Vector3 axis)
            {
                var t = Bone(hand);
                return t == null ? Vector3.zero : S(t.position + t.TransformDirection(axis) * (.05f * Scale));
            }
            Vector3 Foot(HumanBodyBones foot, HumanBodyBones toe)
            {
                var f = Bone(foot); var t = Bone(toe);
                return f == null ? Vector3.zero : S(t != null ? Vector3.Lerp(f.position, t.position, .6f) : f.position);
            }
            HandL = Tip(HumanBodyBones.RightHand, handAxisR);
            HandR = Tip(HumanBodyBones.LeftHand, handAxisL);
            FootL = Foot(HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
            FootR = Foot(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
            var head = Bone(HumanBodyBones.Head);
            HeadCenter = head != null ? S(head.position + W(p.head) * Vector3.up * (.17f * Scale)) : p.hipMid;
        }
    }
}

using UnityEngine;
using UnityEngine.UI;
namespace FamilyAdventure.Presentation
{
    // Mapping screen guide: a child-shaped T-pose silhouette over the camera picture: an outline with a thin
    // see-through fill, and the outside dimmed. Each body part (outline and fill) turns green when the matching pose
    // joints are inside it, and a hint tells the child what to fix (step closer/back, spread the arms...). While the
    // child holds still the fill pulses gently.
    // The figure is designed in "template pixels" and always drawn with its own aspect ratio, scaled to fit the
    // screen, so it is never stretched. Pose points are mapped camera -> screen -> template to be checked.
    public sealed class CalibrationGuide
    {
        public enum Part { Head, Torso, LeftArm, RightArm, LeftLeg, RightLeg }
        public const int PartCount = 6;
        const float Stroke = 7f, Shadow = 5f, Blend = 24f;
        // Figure height as a share of the screen height, and the screen height of the figure's centre.
        const float FigureHeightShare = .8f, FigureWidthShare = .94f, FigureCenterY = .49f; // .09 to .89: above the still bar (.015-.05), under the hint text

        // Template (child proportions: big head, short legs; wingspan about equal to height). "Left" is the
        // screen-left side, which is the child's own left in the mirrored picture.
        public static readonly Vector2 HeadCenter = new Vector2(720, 730);
        public const float HeadRadius = 72;
        static readonly Vector2 TorsoCenter = new Vector2(720, 510), TorsoHalf = new Vector2(88, 130);
        const float TorsoRound = 46;
        static readonly Vector2 NeckA = new Vector2(720, 620), NeckB = new Vector2(720, 676);
        const float NeckRadius = 28;
        public static readonly Vector2 LeftShoulder = new Vector2(640, 612), RightShoulder = new Vector2(800, 612);
        public static readonly Vector2 LeftHip = new Vector2(670, 392), RightHip = new Vector2(770, 392);
        public static readonly Vector2 LeftArmA = new Vector2(640, 610), LeftArmB = new Vector2(355, 610);
        public static readonly Vector2 RightArmA = new Vector2(800, 610), RightArmB = new Vector2(1085, 610);
        const float ArmRadius = 30;
        public static readonly Vector2 LeftLegA = new Vector2(676, 390), LeftLegB = new Vector2(652, 100);
        public static readonly Vector2 RightLegA = new Vector2(764, 390), RightLegB = new Vector2(788, 100);
        const float LegRadius = 38;
        public static float TemplateTorsoLength => LeftShoulder.y - LeftHip.y;
        // Box around the figure (template pixels) and the larger box covered by the dim layer.
        static readonly Rect Figure = Rect.MinMaxRect(300, 30, 1140, 830);
        static readonly Rect DimArea = Rect.MinMaxRect(-2700, -2400, 4140, 3260);

        static readonly Color Idle = new Color(1f, 1f, 1f, .95f);
        static readonly Color Good = new Color(.35f, .95f, .45f, 1f);
        // Fill inside each part: light enough that the child still sees their body through it, stronger once it fits.
        public const float IdleFillAlpha = .18f, GoodFillAlpha = .3f;
        static readonly Color IdleFill = new Color(1f, 1f, 1f, IdleFillAlpha);
        static readonly Color GoodFill = new Color(.35f, .95f, .45f, GoodFillAlpha);

        static Texture2D[] partTextures, fillTextures;
        static Rect[] partRects;
        static Texture2D dimTexture;

        readonly RawImage[] parts = new RawImage[PartCount], fills = new RawImage[PartCount];
        // Set by the game while the still count runs: the fill pulses.
        public bool Holding;
        float pulseClock;
        public Color FillColor(Part p) => fills[(int)p].color;
        readonly bool[] fit = new bool[PartCount];
        // Seconds each fitting part has been out of shape: a part stays green for a short grace time so one noisy
        // landmark frame does not break the fit.
        readonly float[] lost = new float[PartCount];
        public const float FitGrace = .4f;
        readonly RectTransform figure;
        float scale = 1f; Vector2 origin; // template -> root-local pixels: origin + (t - Figure.min) * scale
        public RectTransform Root { get; private set; }
        public bool PartFits(Part p) => fit[(int)p];
        public bool AllFit { get; private set; }
        public string Hint { get; private set; } = "";

        public CalibrationGuide(Transform parent)
        {
            EnsureTextures();
            Root = UiKit.Rect("Calibration", parent); UiKit.Anchor(Root, 0, 0, 1, 1);
            figure = UiKit.Rect("Figure", Root);
            figure.anchorMin = figure.anchorMax = new Vector2(.5f, 0f); figure.pivot = new Vector2(.5f, .5f);
            RawImage Layer(string name, Texture tex, Rect r)
            {
                var img = UiKit.Rect(name, figure).gameObject.AddComponent<RawImage>();
                img.rectTransform.anchorMin = new Vector2((r.xMin - Figure.xMin) / Figure.width, (r.yMin - Figure.yMin) / Figure.height);
                img.rectTransform.anchorMax = new Vector2((r.xMax - Figure.xMin) / Figure.width, (r.yMax - Figure.yMin) / Figure.height);
                img.rectTransform.offsetMin = img.rectTransform.offsetMax = Vector2.zero;
                img.texture = tex; img.raycastTarget = false;
                return img;
            }
            Layer("Dim", dimTexture, DimArea);
            // Fills under the outlines.
            for (int i = 0; i < PartCount; i++) { fills[i] = Layer(((Part)i) + " fill", fillTextures[i], partRects[i]); fills[i].color = IdleFill; }
            for (int i = 0; i < PartCount; i++) { parts[i] = Layer(((Part)i).ToString(), partTextures[i], partRects[i]); parts[i].color = Idle; }
            // The screen size is not known yet when the guide is built: lay it out again whenever the size changes.
            Root.gameObject.AddComponent<RelayoutOnResize>().Bind(Layout);
            Layout();
        }

        public void Reset()
        {
            for (int i = 0; i < PartCount; i++) { fit[i] = false; lost[i] = 0; parts[i].color = Idle; fills[i].color = IdleFill; }
            AllFit = false; Hint = ""; Holding = false;
        }

        // Screen area (0..1) showing the camera picture; the figure always fits inside it, so every part can be reached.
        public Rect Area = new Rect(0, 0, 1, 1);
        // Fits the figure to the current screen without stretching it: up to 80% of the screen height between the still
        // bar and the hint text, and inside the camera picture.
        public void Layout()
        {
            Vector2 size = Root.rect.size;
            if (size.x < 1f || size.y < 1f) size = new Vector2(1440f, 900f);
            float bottom = Mathf.Max(FigureCenterY - FigureHeightShare * .5f, Area.yMin + .02f);
            float top = Mathf.Min(FigureCenterY + FigureHeightShare * .5f, Area.yMax - .02f);
            float width = Mathf.Min(FigureWidthShare, Area.width - .04f);
            scale = Mathf.Min(size.y * (top - bottom) / Figure.height, size.x * width / Figure.width);
            float centerY = (bottom + top) * .5f;
            figure.sizeDelta = Figure.size * scale;
            figure.anchoredPosition = new Vector2(0f, size.y * centerY);
            origin = new Vector2(size.x * .5f, size.y * centerY) - Figure.size * scale * .5f;
        }

        Vector2 RootSize { get { var s = Root.rect.size; return s.x < 1f || s.y < 1f ? new Vector2(1440f, 900f) : s; } }
        public Vector2 TemplateToScreen01(Vector2 t) => Div(origin + (t - Figure.min) * scale, RootSize);
        public Vector2 Screen01ToTemplate(Vector2 s) => Figure.min + (Vector2.Scale(s, RootSize) - origin) / scale;
        static Vector2 Div(Vector2 a, Vector2 b) => new Vector2(a.x / b.x, a.y / b.y);

        // Where each joint of a perfectly fitting child would be (template pixels), e.g. for tests.
        public static Vector2 TemplateJoint(PoseJoint j)
        {
            switch (j)
            {
                case PoseJoint.Nose: return HeadCenter + new Vector2(0, -8);
                case PoseJoint.LeftEar: return HeadCenter + new Vector2(-50, 0);
                case PoseJoint.RightEar: return HeadCenter + new Vector2(50, 0);
                case PoseJoint.LeftShoulder: return LeftShoulder;
                case PoseJoint.RightShoulder: return RightShoulder;
                case PoseJoint.LeftElbow: return Vector2.Lerp(LeftArmA, LeftArmB, .5f);
                case PoseJoint.RightElbow: return Vector2.Lerp(RightArmA, RightArmB, .5f);
                case PoseJoint.LeftWrist: return Vector2.Lerp(LeftArmA, LeftArmB, .9f);
                case PoseJoint.RightWrist: return Vector2.Lerp(RightArmA, RightArmB, .9f);
                case PoseJoint.LeftHip: return LeftHip;
                case PoseJoint.RightHip: return RightHip;
                case PoseJoint.LeftKnee: return Vector2.Lerp(LeftLegA, LeftLegB, .5f);
                case PoseJoint.RightKnee: return Vector2.Lerp(RightLegA, RightLegB, .5f);
                case PoseJoint.LeftAnkle: return Vector2.Lerp(LeftLegA, LeftLegB, .95f);
                default: return Vector2.Lerp(RightLegA, RightLegB, .95f);
            }
        }

        // Checks the pose against the T-pose shape, sets the hint and recolours the parts. cameraToScreen maps pose
        // points (camera uv) to screen 0..1. Each part is judged by the child's own body (torso length as the unit,
        // body centre as the origin), not by fixed spots in the silhouette, so a taller or shorter child, or one
        // standing a little off the middle, still fits. A fitting part gets extra slack and a short grace time so
        // landmark noise does not make it flicker.
        public bool Check(PoseResult pose, System.Func<Vector2, Vector2> cameraToScreen, float dt)
        {
            Layout();
            Vector2 P(PoseJoint j) => Screen01ToTemplate(cameraToScreen(pose.joints[(int)j]));
            bool S(PoseJoint j) => pose.jointSeen[(int)j];
            // Below-limits grow and above-limits shrink by the slack once a part fits.
            float Max(Part p, float limit) => fit[(int)p] ? limit * 1.25f : limit;
            float Min(Part p, float limit) => fit[(int)p] ? limit * .8f : limit;

            bool torsoSeen = S(PoseJoint.LeftShoulder) && S(PoseJoint.RightShoulder) && S(PoseJoint.LeftHip) && S(PoseJoint.RightHip);
            Vector2 shoulders = torsoSeen ? (P(PoseJoint.LeftShoulder) + P(PoseJoint.RightShoulder)) * .5f : Vector2.zero;
            Vector2 hips = torsoSeen ? (P(PoseJoint.LeftHip) + P(PoseJoint.RightHip)) * .5f : Vector2.zero;
            float torsoLen = shoulders.y - hips.y, cx = (shoulders.x + hips.x) * .5f;
            float unit = Mathf.Max(torsoLen, 1f);
            bool sized = torsoSeen && torsoLen > TemplateTorsoLength * MinSize && torsoLen < TemplateTorsoLength * MaxSize;

            bool[] now = new bool[PartCount];
            now[(int)Part.Torso] = sized && Mathf.Abs(cx - HeadCenter.x) < Max(Part.Torso, MaxOffCentre);
            now[(int)Part.Head] = sized && S(PoseJoint.Nose) && P(PoseJoint.Nose).y > shoulders.y
                && Mathf.Abs(P(PoseJoint.Nose).x - cx) < Max(Part.Head, .8f) * unit;
            bool Arm(Part p, PoseJoint shoulder, PoseJoint elbow, PoseJoint wrist)
            {
                if (!sized || !S(elbow) || !S(wrist)) return false;
                Vector2 s = P(shoulder), e = P(elbow), w = P(wrist);
                // Roughly level with the shoulder, and reaching out to the side (either side, so a swapped
                // left/right landmark does not matter), not hanging down by the body.
                return Mathf.Abs(w.y - s.y) < Max(p, .6f) * unit && Mathf.Abs(e.y - s.y) < Max(p, .55f) * unit
                    && Mathf.Abs(w.x - cx) - Mathf.Abs(s.x - cx) > Min(p, .6f) * unit;
            }
            now[(int)Part.LeftArm] = Arm(Part.LeftArm, PoseJoint.LeftShoulder, PoseJoint.LeftElbow, PoseJoint.LeftWrist);
            now[(int)Part.RightArm] = Arm(Part.RightArm, PoseJoint.RightShoulder, PoseJoint.RightElbow, PoseJoint.RightWrist);
            bool Leg(Part p, PoseJoint knee, PoseJoint ankle)
            {
                if (!sized || !S(knee) || !S(ankle)) return false;
                Vector2 k = P(knee), a = P(ankle);
                // Standing: knee under the hips, ankle under the knee, feet not far out to the side.
                return hips.y - k.y > Min(p, .3f) * unit && k.y - a.y > Min(p, .3f) * unit
                    && Mathf.Abs(a.x - cx) < Max(p, 1.2f) * unit;
            }
            now[(int)Part.LeftLeg] = Leg(Part.LeftLeg, PoseJoint.LeftKnee, PoseJoint.LeftAnkle);
            now[(int)Part.RightLeg] = Leg(Part.RightLeg, PoseJoint.RightKnee, PoseJoint.RightAnkle);

            AllFit = true;
            for (int i = 0; i < PartCount; i++) { Settle(i, now[i], dt); AllFit &= fit[i]; }

            // One hint at a time, most important first.
            if (AllFit) Hint = "";
            else if (!torsoSeen) Hint = "Berdiri di tengah, di dalam garis ya!";
            else if (torsoLen > TemplateTorsoLength * MaxSize) Hint = "Mundur sedikit!";
            else if (torsoLen < TemplateTorsoLength * MinSize) Hint = "Maju sedikit!";
            else if (!S(PoseJoint.LeftAnkle) || !S(PoseJoint.RightAnkle)) Hint = "Mundur sedikit sampai kakimu kelihatan!";
            else if (!fit[(int)Part.Torso] || !fit[(int)Part.Head]) Hint = "Geser sedikit ke tengah ya!";
            else if (!fit[(int)Part.LeftArm] || !fit[(int)Part.RightArm]) Hint = "Rentangkan tangan seperti pesawat!";
            else Hint = "Berdiri tegak ya!";

            Recolor(dt);
            return AllFit;
        }

        // Torso length allowed, as a share of the silhouette's, and how far (template pixels) the body centre may be
        // from the silhouette's middle.
        public const float MinSize = .6f, MaxSize = 1.5f, MaxOffCentre = 220f;

        // A part turns green at once, but only turns white after FitGrace seconds out of shape.
        void Settle(int i, bool now, float dt)
        {
            if (now) { fit[i] = true; lost[i] = 0; }
            else if (fit[i] && (lost[i] += dt) < FitGrace) { }
            else { fit[i] = false; lost[i] = 0; }
        }

        // No pose found: after the grace time every part goes back to white and the child is asked to show the whole
        // body (one dropped model frame does not break the fit).
        public bool NoPose(float dt)
        {
            AllFit = true;
            for (int i = 0; i < PartCount; i++) { Settle(i, false, dt); AllFit &= fit[i]; }
            if (!AllFit) { Holding = false; Hint = "Berdiri di tengah sampai seluruh badanmu kelihatan!"; }
            Recolor(dt);
            return AllFit;
        }

        public static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        // ---- Procedural textures (built once, shared) ----

        static float Capsule(Vector2 p, Vector2 a, Vector2 b, float r) => SegmentDistance(p, a, b) - r;
        static float RoundBox(Vector2 p, Vector2 c, Vector2 half, float r)
        {
            Vector2 q = new Vector2(Mathf.Abs(p.x - c.x), Mathf.Abs(p.y - c.y)) - half + new Vector2(r, r);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }
        static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(.5f + .5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        static float PartDistance(int part, Vector2 p)
        {
            switch ((Part)part)
            {
                case Part.Head: return (p - HeadCenter).magnitude - HeadRadius;
                case Part.Torso: return Mathf.Min(RoundBox(p, TorsoCenter, TorsoHalf, TorsoRound), Capsule(p, NeckA, NeckB, NeckRadius));
                case Part.LeftArm: return Capsule(p, LeftArmA, LeftArmB, ArmRadius);
                case Part.RightArm: return Capsule(p, RightArmA, RightArmB, ArmRadius);
                case Part.LeftLeg: return Capsule(p, LeftLegA, LeftLegB, LegRadius);
                default: return Capsule(p, RightLegA, RightLegB, LegRadius);
            }
        }

        // Smooth union of all parts; nearest tells which part a point belongs to.
        public static float Silhouette(Vector2 p, out int nearest)
        {
            float best = float.MaxValue, union = 0f; nearest = 0;
            for (int i = 0; i < PartCount; i++)
            {
                float d = PartDistance(i, p);
                union = i == 0 ? d : SmoothMin(union, d, Blend);
                if (d < best) { best = d; nearest = i; }
            }
            return union;
        }

        static Rect PartBounds(int part)
        {
            switch ((Part)part)
            {
                case Part.Head: return Rect.MinMaxRect(HeadCenter.x - HeadRadius, HeadCenter.y - HeadRadius, HeadCenter.x + HeadRadius, HeadCenter.y + HeadRadius);
                case Part.Torso: return Rect.MinMaxRect(TorsoCenter.x - TorsoHalf.x, TorsoCenter.y - TorsoHalf.y, TorsoCenter.x + TorsoHalf.x, NeckB.y + NeckRadius);
                case Part.LeftArm: return Rect.MinMaxRect(LeftArmB.x - ArmRadius, LeftArmA.y - ArmRadius, LeftArmA.x, LeftArmA.y + ArmRadius);
                case Part.RightArm: return Rect.MinMaxRect(RightArmA.x, RightArmA.y - ArmRadius, RightArmB.x + ArmRadius, RightArmA.y + ArmRadius);
                case Part.LeftLeg: return Rect.MinMaxRect(LeftLegB.x - LegRadius, LeftLegB.y - LegRadius, LeftLegA.x + LegRadius, LeftLegA.y);
                default: return Rect.MinMaxRect(RightLegA.x - LegRadius, RightLegB.y - LegRadius, RightLegB.x + LegRadius, RightLegA.y);
            }
        }

        // Outline and fill of each part ease toward white (not fitting) or green (fitting); the green fill pulses while
        // the child holds still.
        void Recolor(float dt)
        {
            float k = 1f - Mathf.Exp(-dt * 12f);
            pulseClock = Holding ? pulseClock + dt : 0f;
            float pulse = Holding ? .12f * (.5f + .5f * Mathf.Sin(pulseClock * 2f * Mathf.PI * 1.2f)) : 0f;
            for (int i = 0; i < PartCount; i++)
            {
                parts[i].color = Color.Lerp(parts[i].color, fit[i] ? Good : Idle, k);
                var fill = fit[i] ? GoodFill : IdleFill;
                if (fit[i]) fill.a += pulse;
                fills[i].color = Color.Lerp(fills[i].color, fill, k);
            }
        }

        static void EnsureTextures()
        {
            if (partTextures != null && fillTextures != null && dimTexture != null && System.Array.TrueForAll(partTextures, t => t != null)
                && System.Array.TrueForAll(fillTextures, t => t != null)) return;
            partTextures = new Texture2D[PartCount]; fillTextures = new Texture2D[PartCount]; partRects = new Rect[PartCount];
            float pad = Stroke + Shadow + Blend;
            for (int part = 0; part < PartCount; part++)
            {
                Rect b = PartBounds(part);
                Rect r = Rect.MinMaxRect(Mathf.Floor(b.xMin - pad), Mathf.Floor(b.yMin - pad), Mathf.Ceil(b.xMax + pad), Mathf.Ceil(b.yMax + pad));
                int w = (int)r.width, h = (int)r.height;
                var px = new Color32[w * h]; var fillPx = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        var p = new Vector2(r.xMin + x + .5f, r.yMin + y + .5f);
                        float d = Silhouette(p, out int nearest);
                        if (nearest != part) continue;
                        // Fill: solid white inside the part (tinted by the layer colour), soft by one pixel at the edge.
                        float inside = Mathf.Clamp01(.5f - d);
                        if (inside > 0f) fillPx[y * w + x] = new Color32(255, 255, 255, (byte)(255f * inside));
                        // White stroke centred on the edge, soft dark shadow just outside it.
                        float stroke = Mathf.Clamp01(Stroke * .5f + .75f - Mathf.Abs(d));
                        float shadow = Mathf.Clamp01((Stroke * .5f + Shadow - d) / Shadow) * (d > 0f ? .55f : 0f);
                        float a = stroke + shadow * (1f - stroke);
                        if (a <= 0f) continue;
                        byte c = (byte)(255f * stroke / Mathf.Max(a, 1e-4f));
                        px[y * w + x] = new Color32(c, c, c, (byte)(255f * a));
                    }
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Guide " + (Part)part, hideFlags = HideFlags.DontSave };
                tex.SetPixels32(px); tex.Apply(false, true);
                partTextures[part] = tex; partRects[part] = r;
                var fillTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Guide fill " + (Part)part, hideFlags = HideFlags.DontSave };
                fillTex.SetPixels32(fillPx); fillTex.Apply(false, true);
                fillTextures[part] = fillTex;
            }
            const int dw = 512, dh = 384;
            var dim = new Color32[dw * dh];
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    var p = new Vector2(DimArea.xMin + (x + .5f) * DimArea.width / dw, DimArea.yMin + (y + .5f) * DimArea.height / dh);
                    float d = Silhouette(p, out _);
                    dim[y * dw + x] = new Color32(0, 0, 0, (byte)(255f * .5f * Mathf.SmoothStep(0f, 1f, (d - 8f) / 50f)));
                }
            dimTexture = new Texture2D(dw, dh, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Guide dim", hideFlags = HideFlags.DontSave };
            dimTexture.SetPixels32(dim); dimTexture.Apply(false, true);
        }
    }

    // Calls back whenever its RectTransform changes size (the canvas scaler sets the real size after the first frame).
    sealed class RelayoutOnResize : MonoBehaviour
    {
        System.Action layout;
        public void Bind(System.Action onResize) => layout = onResize;
        void OnRectTransformDimensionsChange() => layout?.Invoke();
        void OnEnable() => layout?.Invoke();
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace FamilyAdventure.Presentation
{
    // Procedural storybook-style 2D sprites (originally for the 2D character; the 3D rig still uses the shadow), matching the rounded outlines and warm palette
    // of the Family Adventure motion games. Any part can also be overridden by placing a PNG in
    // Resources/Motion/Avatar/<name>.png.
    internal static class AvatarArt
    {
        static readonly Color Outline = new Color32(70, 42, 22, 255);
        static readonly Color Skin = new Color32(255, 207, 168, 255);
        static readonly Color SkinShade = new Color32(236, 173, 134, 255);
        static readonly Color Cheek = new Color32(246, 142, 138, 255);
        static readonly Color Hair = new Color32(107, 63, 34, 255);
        static readonly Color HairLight = new Color32(146, 92, 54, 255);
        static readonly Color Shirt = new Color32(255, 251, 242, 255);
        static readonly Color ShirtShade = new Color32(228, 222, 212, 255);
        static readonly Color StarGold = new Color32(255, 201, 56, 255);
        static readonly Color StarRim = new Color32(219, 146, 28, 255);
        static readonly Color Shorts = new Color32(46, 70, 117, 255);
        static readonly Color ShortsShade = new Color32(34, 53, 92, 255);
        static readonly Color ShoeBlue = new Color32(58, 134, 217, 255);
        static readonly Color ShoeShade = new Color32(39, 98, 173, 255);
        static readonly Color ShoeWhite = new Color32(250, 250, 252, 255);
        static readonly Color EyeDark = new Color32(48, 28, 16, 255);
        static readonly Color MouthDark = new Color32(124, 46, 40, 255);
        static readonly Color Tongue = new Color32(236, 118, 126, 255);

        static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        public static Sprite Get(string name)
        {
            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            var custom = Resources.Load<Texture2D>("Motion/Avatar/" + name);
            if (custom != null)
            {
                Vector4 customBorder = IsSlicedLimb(name) ? new Vector4(0, custom.height * .25f, 0, custom.height * .25f) : Vector4.zero;
                var customSprite = Sprite.Create(custom, new Rect(0, 0, custom.width, custom.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, customBorder);
                Cache[name] = customSprite;
                return customSprite;
            }

            Sprite generated = name switch
            {
                "head-normal" => BuildHead(0),
                "head-happy" => BuildHead(1),
                "head-oops" => BuildHead(2),
                "head-blink" => BuildHead(3),
                "torso" => BuildTorso(),
                "upper-arm" => BuildLimb(LimbKind.UpperArm),
                "forearm" => BuildLimb(LimbKind.Forearm),
                "upper-leg" => BuildLimb(LimbKind.UpperLeg),
                "lower-leg" => BuildLimb(LimbKind.LowerLeg),
                "hand" => BuildHand(),
                "shoe" => BuildShoe(),
                "shadow" => BuildShadow(),
                _ => null
            };

            if (generated != null) Cache[name] = generated;
            return generated;
        }

        static bool IsSlicedLimb(string name) =>
            name == "upper-arm" || name == "forearm" || name == "upper-leg" || name == "lower-leg";

        enum LimbKind { UpperArm, Forearm, UpperLeg, LowerLeg }

        static Sprite MakeSprite(int w, int h, Color32[] pixels, Vector4 border = default)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(false);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, border);
        }

        static Color BlendOver(Color dst, Color src)
        {
            float sa = src.a;
            if (sa <= .0001f) return dst;
            float da = dst.a;
            float outA = sa + da * (1f - sa);
            if (outA <= .0001f) return Color.clear;
            float inv = 1f / outA;
            return new Color(
                (src.r * sa + dst.r * da * (1f - sa)) * inv,
                (src.g * sa + dst.g * da * (1f - sa)) * inv,
                (src.b * sa + dst.b * da * (1f - sa)) * inv,
                outA);
        }

        static Color FillAndStroke(Color dst, float sd, Color fill, Color strokeColor, float strokeWidth = 3.5f)
        {
            float outer = Mathf.Clamp01(.5f - sd);
            if (outer <= .0001f) return dst;
            float inner = Mathf.Clamp01(.5f - (sd + strokeWidth));
            Color shape = Color.Lerp(strokeColor, fill, inner);
            shape.a *= outer;
            return BlendOver(dst, shape);
        }

        static float SdCircle(Vector2 p, Vector2 c, float r) => Vector2.Distance(p, c) - r;

        static float SdEllipse(Vector2 p, Vector2 c, float rx, float ry)
        {
            Vector2 q = new Vector2((p.x - c.x) / rx, (p.y - c.y) / ry);
            float d = q.magnitude;
            if (d <= 1e-5f) return -Mathf.Min(rx, ry);
            float k = new Vector2(q.x / rx, q.y / ry).magnitude;
            return (d - 1f) * d / Mathf.Max(1e-5f, k);
        }

        static float SdSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-5f, Vector2.Dot(ba, ba)));
            return Vector2.Distance(pa, ba * h);
        }

        static float SdRoundBox(Vector2 p, Vector2 c, Vector2 halfSize, float radius)
        {
            Vector2 d = new Vector2(Mathf.Abs(p.x - c.x), Mathf.Abs(p.y - c.y)) - (halfSize - new Vector2(radius, radius));
            return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f) - radius;
        }

        static float SdStar5(Vector2 p, Vector2 c, float ro, float ri)
        {
            Vector2 d = p - c;
            float r = d.magnitude;
            if (r < 1e-5f) return -ri;
            float a = Mathf.Atan2(d.x, d.y);
            const float sector = Mathf.PI * 2f / 5f;
            float local = Mathf.Abs(Mathf.Repeat(a + sector * .5f, sector) - sector * .5f);
            Vector2 pt = new Vector2(r * Mathf.Sin(local), r * Mathf.Cos(local));
            Vector2 tip = new Vector2(0f, ro);
            Vector2 valley = new Vector2(ri * Mathf.Sin(Mathf.PI / 5f), ri * Mathf.Cos(Mathf.PI / 5f));
            Vector2 edge = valley - tip;
            float t = Mathf.Clamp01(Vector2.Dot(pt - tip, edge) / Vector2.Dot(edge, edge));
            float dist = Vector2.Distance(pt, tip + edge * t);
            float cross = edge.x * (pt.y - tip.y) - edge.y * (pt.x - tip.x);
            return cross < 0f ? -dist : dist;
        }

        static Sprite BuildHead(int mode)
        {
            const int W = 192, H = 192;
            var px = new Color32[W * H];
            Vector2 center = new Vector2(96f, 92f);

            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f);
                    Color c = Color.clear;

                    // Side ears behind the head.
                    float sdEars = Mathf.Min(SdCircle(p, new Vector2(33f, 88f), 14f), SdCircle(p, new Vector2(159f, 88f), 14f));
                    c = FillAndStroke(c, sdEars, SkinShade, Outline, 3.5f);

                    // Head base with soft shading.
                    float sdHead = SdEllipse(p, center, 63f, 59f);
                    float shadeT = Mathf.Clamp01((138f - p.y) / 110f * .55f + (p.x - 56f) / 160f * .2f);
                    Color skinFill = Color.Lerp(Skin, SkinShade, shadeT * .42f);
                    c = FillAndStroke(c, sdHead, skinFill, Outline, 4f);

                    if (sdHead < -3f)
                    {
                        // Rosy cheeks.
                        for (int side = -1; side <= 1; side += 2)
                        {
                            float cd = Vector2.Distance(p, new Vector2(96f + side * 40f, 68f));
                            if (cd < 17f)
                            {
                                float ca = Mathf.Pow(1f - cd / 17f, 1.5f) * .55f;
                                c = BlendOver(c, new Color(Cheek.r, Cheek.g, Cheek.b, ca));
                            }
                        }

                        // Eyes & eyebrows.
                        c = DrawEyes(c, p, mode);

                        // Small nose dot & mouth.
                        float sdNose = SdEllipse(p, new Vector2(96f, 76f), 3.6f, 2.4f);
                        if (sdNose < .5f) c = BlendOver(c, new Color(SkinShade.r * .85f, SkinShade.g * .78f, SkinShade.b * .74f, Mathf.Clamp01(.5f - sdNose) * .75f));

                        c = DrawMouth(c, p, mode);
                    }

                    // Hair cap + front bangs tufts + glossy highlight.
                    float hairDome = SdEllipse(p, new Vector2(96f, 134f), 68f, 44f);
                    float tuftL = SdEllipse(p, new Vector2(64f, 132f), 26f, 18f);
                    float tuftM = SdEllipse(p, new Vector2(98f, 128f), 28f, 17f);
                    float tuftR = SdEllipse(p, new Vector2(130f, 133f), 25f, 17f);
                    float topCurl = SdEllipse(p, new Vector2(102f, 166f), 26f, 14f);
                    float hairBack = Mathf.Min(hairDome, topCurl);
                    float bangs = Mathf.Min(tuftL, Mathf.Min(tuftM, tuftR));
                    float sdHair = Mathf.Min(hairBack, bangs);
                    // Trim hair dome at the forehead curve while preserving tufts & side hair.
                    float browCut = 128f - Mathf.Pow((p.x - 96f) / 62f, 2f) * 28f;
                    if (p.y < browCut) sdHair = bangs;
                    // Sideburns framing the ears.
                    float sideL = SdRoundBox(p, new Vector2(36f, 112f), new Vector2(10f, 20f), 8f);
                    float sideR = SdRoundBox(p, new Vector2(156f, 112f), new Vector2(10f, 20f), 8f);
                    sdHair = Mathf.Min(sdHair, Mathf.Min(sideL, sideR));

                    float hairHi = Mathf.Clamp01(1f - Vector2.Distance(p, new Vector2(82f, 152f)) / 38f);
                    Color hairFill = Color.Lerp(Hair, HairLight, hairHi * .65f);
                    c = FillAndStroke(c, sdHair, hairFill, Outline, 3.8f);

                    px[y * W + x] = c;
                }
            return MakeSprite(W, H, px);
        }

        static Color DrawEyes(Color c, Vector2 p, int mode)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 ec = new Vector2(96f + side * 25f, 89f);
                // Eyebrow arc.
                float browY = mode == 2 ? 113f : 109f;
                float sdBrow = SdSegment(p, new Vector2(ec.x - 9f * side, browY - 1f), new Vector2(ec.x + 8f * side, browY + 2f)) - 2f;
                if (sdBrow < .5f) c = BlendOver(c, new Color(Hair.r, Hair.g, Hair.b, Mathf.Clamp01(.5f - sdBrow)));

                if (mode == 1) // Happy ^ ^
                {
                    float dRing = Mathf.Abs(Vector2.Distance(p, new Vector2(ec.x, ec.y - 3f)) - 11f) - 2.6f;
                    if (p.y >= ec.y - 3f && dRing < .5f)
                        c = BlendOver(c, new Color(EyeDark.r, EyeDark.g, EyeDark.b, Mathf.Clamp01(.5f - dRing)));
                }
                else if (mode == 3) // Blink
                {
                    float dRing = Mathf.Abs(Vector2.Distance(p, new Vector2(ec.x, ec.y + 4f)) - 11f) - 2.4f;
                    if (p.y <= ec.y + 4f && dRing < .5f)
                        c = BlendOver(c, new Color(EyeDark.r, EyeDark.g, EyeDark.b, Mathf.Clamp01(.5f - dRing)));
                }
                else if (mode == 2) // Oops: wide eyes
                {
                    float sdWhite = SdCircle(p, ec, 13.5f);
                    c = FillAndStroke(c, sdWhite, Color.white, Outline, 2.2f);
                    float sdPupil = SdCircle(p, ec, 6.5f);
                    if (sdPupil < .5f) c = BlendOver(c, new Color(EyeDark.r, EyeDark.g, EyeDark.b, Mathf.Clamp01(.5f - sdPupil)));
                    float sdSpec = SdCircle(p, ec + new Vector2(2.2f, 2.6f), 2f);
                    if (sdSpec < .5f) c = BlendOver(c, new Color(1f, 1f, 1f, Mathf.Clamp01(.5f - sdSpec)));
                }
                else // Normal friendly eyes
                {
                    // Big round child eyes with two sparkles.
                    float sdEye = SdEllipse(p, ec, 10.5f, 13f);
                    if (sdEye < .5f) c = BlendOver(c, new Color(EyeDark.r, EyeDark.g, EyeDark.b, Mathf.Clamp01(.5f - sdEye)));
                    float sdSpec = SdCircle(p, ec + new Vector2(3.2f, 4.4f), 3.8f);
                    if (sdSpec < .5f) c = BlendOver(c, new Color(1f, 1f, 1f, Mathf.Clamp01(.5f - sdSpec)));
                    float sdSpec2 = SdCircle(p, ec + new Vector2(-3.4f, -4.6f), 1.8f);
                    if (sdSpec2 < .5f) c = BlendOver(c, new Color(1f, 1f, 1f, Mathf.Clamp01(.5f - sdSpec2) * .85f));
                }
            }
            return c;
        }

        static Color DrawMouth(Color c, Vector2 p, int mode)
        {
            Vector2 mc = new Vector2(96f, 62f);
            if (mode == 1) // Open happy D grin
            {
                float sdD = Mathf.Max(SdCircle(p, new Vector2(mc.x, mc.y + 3f), 14f), p.y - (mc.y + 3f));
                Color fill = MouthDark;
                if (SdCircle(p, new Vector2(mc.x, mc.y - 6f), 7.5f) < 0f) fill = Tongue;
                c = FillAndStroke(c, sdD, fill, Outline, 2.2f);
            }
            else if (mode == 2) // Surprised O
            {
                float sdO = SdEllipse(p, new Vector2(mc.x, mc.y - 2f), 6.5f, 8f);
                c = FillAndStroke(c, sdO, MouthDark, Outline, 2.2f);
            }
            else // Gentle smile arc
            {
                float arcCenterY = mc.y + 8f;
                float dArc = Mathf.Abs(Vector2.Distance(p, new Vector2(mc.x, arcCenterY)) - 13f) - 2f;
                if (p.y <= arcCenterY - 2f && Mathf.Abs(p.x - mc.x) <= 12f && dArc < .5f)
                    c = BlendOver(c, new Color(Outline.r, Outline.g, Outline.b, Mathf.Clamp01(.5f - dArc)));
            }
            return c;
        }

        static Sprite BuildTorso()
        {
            const int W = 192, H = 224;
            var px = new Color32[W * H];

            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f);
                    // Taper slightly from shoulders down to shorts.
                    float v = Mathf.Clamp01((p.y - 24f) / 172f);
                    float halfW = Mathf.Lerp(56f, 54f, v);
                    float sdBody = SdRoundBox(p, new Vector2(96f, 112f), new Vector2(halfW, 86f), 40f);

                    Color c = Color.clear;
                    if (sdBody < 1.5f)
                    {
                        bool isShorts = p.y < 72f;
                        float sideShade = Mathf.Clamp01((p.x - 105f) / 60f) * .45f + Mathf.Clamp01((52f - p.y) / 40f) * .25f;
                        Color fill = isShorts
                            ? Color.Lerp(Shorts, ShortsShade, sideShade)
                            : Color.Lerp(Shirt, ShirtShade, sideShade);

                        // Crew collar rim & neckline skin peek at top center.
                        float sdNeck = SdEllipse(p, new Vector2(96f, 194f), 24f, 16f);
                        if (sdNeck < 4f && p.y > 175f)
                        {
                            fill = sdNeck < 0f ? SkinShade : ShirtShade;
                        }

                        c = FillAndStroke(c, sdBody, fill, Outline, 4.2f);

                        // Waist seam line between white shirt and navy shorts.
                        if (sdBody < -4f)
                        {
                            float seam = Mathf.Abs(p.y - 72f) - 1.8f;
                            if (seam < .5f) c = BlendOver(c, new Color(Outline.r, Outline.g, Outline.b, Mathf.Clamp01(.5f - seam)));

                            // Golden 5-point star on the chest.
                            float sdStar = SdStar5(p, new Vector2(96f, 134f), 31f, 13.5f);
                            c = FillAndStroke(c, sdStar, StarGold, StarRim, 2.5f);
                        }
                    }

                    px[y * W + x] = c;
                }
            return MakeSprite(W, H, px);
        }

        static Sprite BuildLimb(LimbKind kind)
        {
            const int W = 64, H = 128;
            var px = new Color32[W * H];
            Vector2 top = new Vector2(32f, 96f), bot = new Vector2(32f, 32f);
            const float radius = 25f;

            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f);
                    float sd = SdSegment(p, bot, top) - radius;
                    Color c = Color.clear;
                    if (sd < 1.5f)
                    {
                        float sideShade = Mathf.Clamp01((p.x - 32f) / radius) * .4f;
                        Color baseFill, shadedFill;
                        switch (kind)
                        {
                            case LimbKind.UpperArm:
                                bool sleeve = p.y >= 62f;
                                baseFill = sleeve ? Shirt : Skin;
                                shadedFill = sleeve ? ShirtShade : SkinShade;
                                break;
                            case LimbKind.UpperLeg:
                                baseFill = Shorts;
                                shadedFill = ShortsShade;
                                break;
                            case LimbKind.LowerLeg:
                                bool sock = p.y <= 32f;
                                baseFill = sock ? ShoeWhite : Skin;
                                shadedFill = sock ? ShirtShade : SkinShade;
                                break;
                            default:
                                baseFill = Skin;
                                shadedFill = SkinShade;
                                break;
                        }

                        Color fill = Color.Lerp(baseFill, shadedFill, sideShade);
                        c = FillAndStroke(c, sd, fill, Outline, 3.6f);

                        if (sd < -3.6f)
                        {
                            if (kind == LimbKind.UpperArm)
                            {
                                float cuff = Mathf.Abs(p.y - 62f) - 1.5f;
                                if (cuff < .5f) c = BlendOver(c, new Color(Outline.r, Outline.g, Outline.b, Mathf.Clamp01(.5f - cuff)));
                            }
                            else if (kind == LimbKind.LowerLeg)
                            {
                                float cuff = Mathf.Abs(p.y - 31f) - 1.5f;
                                if (cuff < .5f) c = BlendOver(c, new Color(ShoeBlue.r, ShoeBlue.g, ShoeBlue.b, Mathf.Clamp01(.5f - cuff)));
                            }
                        }
                    }
                    px[y * W + x] = c;
                }

            return MakeSprite(W, H, px, new Vector4(0f, 32f, 0f, 32f));
        }

        static Sprite BuildHand()
        {
            const int W = 96, H = 96;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f);
                    float palm = SdCircle(p, new Vector2(46f, 46f), 25f);
                    float thumb = SdSegment(p, new Vector2(56f, 48f), new Vector2(70f, 61f)) - 10f;
                    float sd = Mathf.Min(palm, thumb);
                    float shade = Mathf.Clamp01((50f - p.y) / 40f) * .35f;
                    Color fill = Color.Lerp(Skin, SkinShade, shade);
                    px[y * W + x] = FillAndStroke(Color.clear, sd, fill, Outline, 3.6f);
                }
            return MakeSprite(W, H, px);
        }

        static Sprite BuildShoe()
        {
            const int W = 128, H = 80;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f);
                    // Sneaker facing +X with rounded heel, arched top, and flat sole.
                    float sole = SdRoundBox(p, new Vector2(64f, 22f), new Vector2(46f, 8f), 6f);
                    float upper = SdRoundBox(p, new Vector2(56f, 38f), new Vector2(36f, 18f), 16f);
                    float toe = SdCircle(p, new Vector2(90f, 32f), 17f);
                    float sd = Mathf.Min(sole, Mathf.Min(upper, toe));
                    if (p.y < 14f) sd = Mathf.Max(sd, 14f - p.y);

                    Color c = Color.clear;
                    if (sd < 1.5f)
                    {
                        Color fill;
                        if (p.y < 24f) fill = ShoeWhite;
                        else if (p.x > 84f && p.y < 42f) fill = ShoeWhite;
                        else fill = Color.Lerp(ShoeBlue, ShoeShade, Mathf.Clamp01((38f - p.y) / 24f) * .45f);

                        c = FillAndStroke(c, sd, fill, Outline, 3.6f);

                        if (sd < -3.6f)
                        {
                            float soleLine = Mathf.Abs(p.y - 24f) - 1.3f;
                            if (soleLine < .5f) c = BlendOver(c, new Color(Outline.r, Outline.g, Outline.b, Mathf.Clamp01(.5f - soleLine)));
                            // Two white lace dashes on top of the shoe.
                            float lace1 = SdSegment(p, new Vector2(64f, 47f), new Vector2(71f, 52f)) - 2f;
                            float lace2 = SdSegment(p, new Vector2(73f, 42f), new Vector2(80f, 47f)) - 2f;
                            float sdLace = Mathf.Min(lace1, lace2);
                            if (sdLace < .5f) c = BlendOver(c, new Color(1f, 1f, 1f, Mathf.Clamp01(.5f - sdLace)));
                        }
                    }
                    px[y * W + x] = c;
                }
            return MakeSprite(W, H, px);
        }

        static Sprite BuildShadow()
        {
            const int W = 128, H = 64;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float dx = (x + .5f - 64f) / 56f;
                    float dy = (y + .5f - 32f) / 24f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * .32f;
                    px[y * W + x] = new Color(.06f, .12f, .08f, a);
                }
            return MakeSprite(W, H, px);
        }
    }
}

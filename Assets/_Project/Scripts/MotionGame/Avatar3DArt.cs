using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FamilyAdventure.Presentation
{
    // Cached procedural 3D meshes and URP Lit materials for PoseAvatar3D.
    // All assets use null-safe caching so Enter Play Mode without Domain Reload stays safe.
    internal static class Avatar3DArt
    {
        static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        public static Mesh Sphere() => CachedMesh("sphere", () => BuildSphere(24, 16));
        public static Mesh Cylinder() => CachedMesh("cylinder", () => BuildCylinder(20));
        public static Mesh Star3D() => CachedMesh("star3d", () => BuildStar3D(.5f, .22f, .14f));
        public static Mesh SmileArc() => CachedMesh("smile", () => BuildArcTube(.17f, .026f, 210f, 330f, 14, 10));
        public static Mesh HappyEyeArc() => CachedMesh("happy-eye", () => BuildArcTube(.095f, .024f, 25f, 155f, 12, 10));
        public static Mesh Quad() => CachedMesh("quad", BuildQuad);

        public static Material Mat(string name)
        {
            if (Materials.TryGetValue(name, out var cached) && cached != null) return cached;

            Material mat;
            switch (name)
            {
                case "skin": mat = CreateLit(new Color32(255, 207, 168, 255), .24f, 0f, .26f); break;
                case "skin-shade": mat = CreateLit(new Color32(242, 182, 145, 255), .22f, 0f, .24f); break;
                case "cheek": mat = CreateLit(new Color32(248, 146, 142, 255), .18f, 0f, .28f); break;
                case "hair": mat = CreateLit(new Color32(107, 63, 34, 255), .38f, 0f, .18f); break;
                case "hair-light": mat = CreateLit(new Color32(138, 84, 46, 255), .45f, 0f, .20f); break;
                case "shirt": mat = CreateLit(new Color32(255, 251, 242, 255), .20f, 0f, .26f); break;
                case "shirt-trim": mat = CreateLit(new Color32(226, 220, 208, 255), .18f, 0f, .22f); break;
                case "star": mat = CreateLit(new Color32(255, 204, 54, 255), .72f, .35f, .36f); break;
                case "shorts": mat = CreateLit(new Color32(46, 72, 122, 255), .22f, 0f, .20f); break;
                case "shoe-blue": mat = CreateLit(new Color32(58, 134, 217, 255), .36f, 0f, .22f); break;
                case "shoe-white": mat = CreateLit(new Color32(250, 250, 252, 255), .28f, 0f, .26f); break;
                case "eye-dark": mat = CreateLit(new Color32(44, 26, 16, 255), .85f, .05f, .08f); break;
                case "eye-white": mat = CreateLit(Color.white, .65f, 0f, .45f); break;
                case "mouth": mat = CreateLit(new Color32(126, 44, 38, 255), .30f, 0f, .16f); break;
                case "tongue": mat = CreateLit(new Color32(240, 122, 130, 255), .35f, 0f, .24f); break;
                case "shadow": mat = CreateShadowMat(); break;
                default: mat = CreateLit(Color.white, .25f, 0f, .22f); break;
            }

            Materials[name] = mat;
            return mat;
        }

        static Material CreateLit(Color color, float smoothness, float metallic, float emissionFactor)
        {
            Material mat;
            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp != null && rp.defaultMaterial != null)
            {
                mat = new Material(rp.defaultMaterial);
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                    ?? Shader.Find("Standard");
                mat = new Material(shader);
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionFactor);
            }
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return mat;
        }

        static Material CreateShadowMat()
        {
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var mat = new Material(shader);
            var shadowSprite = AvatarArt.Get("shadow");
            if (shadowSprite != null) mat.mainTexture = shadowSprite.texture;
            mat.color = new Color(1f, 1f, 1f, 1f);
            return mat;
        }

        static Mesh CachedMesh(string key, System.Func<Mesh> builder)
        {
            if (Meshes.TryGetValue(key, out var cached) && cached != null) return cached;
            var mesh = builder();
            mesh.name = "Avatar3D_" + key;
            Meshes[key] = mesh;
            return mesh;
        }

        static Mesh BuildSphere(int lon, int lat)
        {
            int vertCount = (lon + 1) * (lat + 1);
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[lon * lat * 6];

            int v = 0;
            for (int y = 0; y <= lat; y++)
            {
                float fy = (float)y / lat;
                float phi = Mathf.PI * fy;
                float sp = Mathf.Sin(phi), cp = Mathf.Cos(phi);
                for (int x = 0; x <= lon; x++)
                {
                    float fx = (float)x / lon;
                    float theta = Mathf.PI * 2f * fx;
                    Vector3 n = new Vector3(sp * Mathf.Cos(theta), cp, sp * Mathf.Sin(theta));
                    verts[v] = n * .5f;
                    norms[v] = n;
                    uvs[v] = new Vector2(fx, 1f - fy);
                    v++;
                }
            }

            int t = 0;
            int stride = lon + 1;
            for (int y = 0; y < lat; y++)
            {
                for (int x = 0; x < lon; x++)
                {
                    int v00 = y * stride + x;
                    int v01 = v00 + 1;
                    int v10 = v00 + stride;
                    int v11 = v10 + 1;
                    tris[t++] = v00; tris[t++] = v01; tris[t++] = v10;
                    tris[t++] = v01; tris[t++] = v11; tris[t++] = v10;
                }
            }

            var m = new Mesh { vertices = verts, normals = norms, uv = uvs, triangles = tris };
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildCylinder(int segs)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            // Side wall (top y=+0.5, bottom y=-0.5, radius 0.5).
            for (int i = 0; i <= segs; i++)
            {
                float a = Mathf.PI * 2f * i / segs;
                float cx = Mathf.Cos(a), sz = Mathf.Sin(a);
                Vector3 n = new Vector3(cx, 0f, sz);
                verts.Add(new Vector3(cx * .5f, .5f, sz * .5f)); norms.Add(n);
                verts.Add(new Vector3(cx * .5f, -.5f, sz * .5f)); norms.Add(n);
            }
            for (int i = 0; i < segs; i++)
            {
                int t0 = i * 2, b0 = t0 + 1, t1 = t0 + 2, b1 = t0 + 3;
                tris.Add(t0); tris.Add(t1); tris.Add(b0);
                tris.Add(t1); tris.Add(b1); tris.Add(b0);
            }

            // Top cap (+Y).
            int topCenter = verts.Count;
            verts.Add(new Vector3(0f, .5f, 0f)); norms.Add(Vector3.up);
            for (int i = 0; i <= segs; i++)
            {
                float a = Mathf.PI * 2f * i / segs;
                verts.Add(new Vector3(Mathf.Cos(a) * .5f, .5f, Mathf.Sin(a) * .5f));
                norms.Add(Vector3.up);
            }
            for (int i = 0; i < segs; i++)
            {
                tris.Add(topCenter); tris.Add(topCenter + 2 + i); tris.Add(topCenter + 1 + i);
            }

            // Bottom cap (-Y).
            int botCenter = verts.Count;
            verts.Add(new Vector3(0f, -.5f, 0f)); norms.Add(Vector3.down);
            for (int i = 0; i <= segs; i++)
            {
                float a = Mathf.PI * 2f * i / segs;
                verts.Add(new Vector3(Mathf.Cos(a) * .5f, -.5f, Mathf.Sin(a) * .5f));
                norms.Add(Vector3.down);
            }
            for (int i = 0; i < segs; i++)
            {
                tris.Add(botCenter); tris.Add(botCenter + 1 + i); tris.Add(botCenter + 2 + i);
            }

            var m = new Mesh { vertices = verts.ToArray(), normals = norms.ToArray(), triangles = tris.ToArray() };
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildStar3D(float ro, float ri, float thickness)
        {
            const int pts = 10;
            float hz = thickness * .5f;
            var ring = new Vector2[pts];
            for (int i = 0; i < pts; i++)
            {
                float r = (i % 2 == 0) ? ro : ri;
                float a = Mathf.PI * 2f * i / pts;
                ring[i] = new Vector2(Mathf.Sin(a) * r, Mathf.Cos(a) * r);
            }

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            // Front face (-Z) with a slight dome at center for nicer light catch.
            int fc = verts.Count;
            verts.Add(new Vector3(0f, 0f, -hz * 1.25f)); norms.Add(Vector3.back);
            for (int i = 0; i < pts; i++) { verts.Add(new Vector3(ring[i].x, ring[i].y, -hz)); norms.Add(Vector3.back); }
            for (int i = 0; i < pts; i++)
            {
                int a = fc + 1 + i, b = fc + 1 + (i + 1) % pts;
                tris.Add(fc); tris.Add(a); tris.Add(b);
            }

            // Back face (+Z).
            int bc = verts.Count;
            verts.Add(new Vector3(0f, 0f, hz)); norms.Add(Vector3.forward);
            for (int i = 0; i < pts; i++) { verts.Add(new Vector3(ring[i].x, ring[i].y, hz)); norms.Add(Vector3.forward); }
            for (int i = 0; i < pts; i++)
            {
                int a = bc + 1 + i, b = bc + 1 + (i + 1) % pts;
                tris.Add(bc); tris.Add(b); tris.Add(a);
            }

            // Side faces.
            for (int i = 0; i < pts; i++)
            {
                Vector2 p0 = ring[i], p1 = ring[(i + 1) % pts];
                Vector2 e = p1 - p0;
                Vector3 n = new Vector3(-e.y, e.x, 0f).normalized;
                int s = verts.Count;
                verts.Add(new Vector3(p0.x, p0.y, -hz)); norms.Add(n);
                verts.Add(new Vector3(p1.x, p1.y, -hz)); norms.Add(n);
                verts.Add(new Vector3(p0.x, p0.y, hz)); norms.Add(n);
                verts.Add(new Vector3(p1.x, p1.y, hz)); norms.Add(n);
                tris.Add(s); tris.Add(s + 2); tris.Add(s + 1);
                tris.Add(s + 2); tris.Add(s + 3); tris.Add(s + 1);
            }

            var m = new Mesh { vertices = verts.ToArray(), normals = norms.ToArray(), triangles = tris.ToArray() };
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildArcTube(float arcRadius, float tubeRadius, float startDeg, float endDeg, int segs, int sides)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            int ringStride = sides + 1;
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                float a = Mathf.Lerp(startDeg, endDeg, t) * Mathf.Deg2Rad;
                Vector3 center = new Vector3(Mathf.Cos(a) * arcRadius, Mathf.Sin(a) * arcRadius, 0f);
                Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                // Taper slightly at the tips for a friendly cartoon stroke.
                float tipScale = Mathf.Lerp(.65f, 1f, Mathf.Sin(t * Mathf.PI));
                float r = tubeRadius * tipScale;
                for (int j = 0; j <= sides; j++)
                {
                    float b = Mathf.PI * 2f * j / sides;
                    Vector3 n = radial * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    verts.Add(center + n * r);
                    norms.Add(n);
                }
            }

            for (int i = 0; i < segs; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    int v00 = i * ringStride + j;
                    int v01 = v00 + 1;
                    int v10 = v00 + ringStride;
                    int v11 = v10 + 1;
                    tris.Add(v00); tris.Add(v10); tris.Add(v01);
                    tris.Add(v10); tris.Add(v11); tris.Add(v01);
                }
            }

            var m = new Mesh { vertices = verts.ToArray(), normals = norms.ToArray(), triangles = tris.ToArray() };
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildQuad()
        {
            var m = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-.5f, -.5f, 0f), new Vector3(.5f, -.5f, 0f),
                    new Vector3(.5f, .5f, 0f), new Vector3(-.5f, .5f, 0f)
                },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            m.RecalculateBounds();
            return m;
        }
    }
}

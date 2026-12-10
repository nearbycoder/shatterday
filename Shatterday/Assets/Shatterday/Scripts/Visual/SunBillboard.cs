using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The sun as something you can see: a warm disc with a soft halo and slow-turning rays, hung far out in
    /// the sky along the key light. During a Sun Sneeze it inhales (dims, flickers), then swells, flares
    /// orange and spins its rays, so the event reads in the world instead of as a white-out.
    /// </summary>
    public class SunBillboard : MonoBehaviour
    {
        public static SunBillboard Instance { get; private set; }
        /// <summary>0..1: how far into the sneeze's "inhale" we are (warning phase).</summary>
        public float Inhale;
        /// <summary>0..1: the sneeze burst (active phase).</summary>
        public float Burst;

        const float Distance = 2400f;
        // The disc is 17% of the mesh radius. Until pass 75 a misused Mathf.SmoothStep (it interpolates between
        // its first two arguments; it is not GLSL's edge-edge-x smoothstep) held the whole mesh at ~85% alpha, so
        // the halo showed as one flat beige disc and the size kept being raised to compensate (230, 330, 500).
        // With the halo falling off, the real disc needs the mesh this big to read: about 28 px at 900p.
        const float BaseSize = 1100f;
        Transform _disc, _rays, _flames;
        Material _discMat, _raysMat, _flameMat;
        static readonly int TintId = Shader.PropertyToID("_Tint");
        float _spin;

        public static SunBillboard Make(Transform parent)
        {
            var go = new GameObject("SunBillboard");
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<SunBillboard>();
            s.Build();
            Instance = s;
            return s;
        }

        void Build()
        {
            // Vertex-coloured meshes with alpha falloff, no textures: they read the same under additive or
            // alpha blending, so the sun can never show up as a hard-edged square.
            _discMat = Additive(null);
            _raysMat = Additive(null);
            _flameMat = Additive(null);
            _rays = Quad("Rays", _raysMat, RaysMesh());
            _flames = Quad("Flames", _flameMat, FlamesMesh());
            _disc = Quad("Disc", _discMat, DiscMesh());
            Debug.Log($"[SHATTERDAY] sun: shader={_discMat.shader.name} supported={_discMat.shader.isSupported} " +
                      $"blend={_discMat.GetFloat("_SrcBlend")}/{_discMat.GetFloat("_DstBlend")} queue={_discMat.renderQueue}");
        }

        Transform Quad(string name, Material m, Mesh mesh)
        {
            var q = new GameObject(name);
            q.transform.SetParent(transform, false);
            q.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = q.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return q.transform;
        }

        /// <summary>An additive FX material that takes its shape from vertex alpha (SrcAlpha, One).</summary>
        internal static Material Additive(Texture2D tex)
        {
            var sh = Shader.Find("Shatterday/FX");
            var m = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
            if (tex) m.mainTexture = tex;
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.One);
            m.renderQueue = 2990;   // before the transparent pass: rock and ghosts draw over it
            return m;
        }

        /// <summary>
        /// A disc of rings in a unit quad (radius 0.5), coloured by a radial profile: rgb is the colour, alpha the
        /// strength (gamma'd, so it falls off like the old sRGB texture did).
        /// </summary>
        internal static Mesh RadialMesh(string name, float[] radii, int segs, System.Func<float, Color> profile)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            verts.Add(Vector3.zero); cols.Add(Gamma(profile(0f)));
            for (int ri = 0; ri < radii.Length; ri++)
            {
                float r = radii[ri];
                var c = Gamma(profile(r));
                for (int i = 0; i < segs; i++)
                {
                    float a = i * Mathf.PI * 2f / segs;
                    verts.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a)) * (r * 0.5f));
                    cols.Add(c);
                }
                int ring = 1 + ri * segs;
                for (int i = 0; i < segs; i++)
                {
                    int j = (i + 1) % segs;
                    if (ri == 0) { tris.Add(0); tris.Add(ring + j); tris.Add(ring + i); }
                    else
                    {
                        int prev = ring - segs;
                        tris.Add(prev + i); tris.Add(prev + j); tris.Add(ring + j);
                        tris.Add(prev + i); tris.Add(ring + j); tris.Add(ring + i);
                    }
                }
            }
            var m = new Mesh { name = name };
            m.SetVertices(verts); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.SetUVs(0, new Vector2[verts.Count]);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }

        /// <summary>GLSL-style smoothstep: 0 below e0, 1 above e1.</summary>
        internal static float Smooth(float e0, float e1, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e0, e1, x));

        static Color Gamma(Color c) => new Color(c.r, c.g, c.b, Mathf.Pow(Mathf.Clamp01(c.a), 2.2f));

        static Mesh DiscMesh()
        {
            var radii = new[] { 0.05f, 0.1f, 0.13f, 0.15f, 0.16f, 0.17f, 0.18f, 0.19f, 0.2f, 0.22f, 0.25f, 0.3f, 0.36f, 0.44f, 0.54f, 0.66f, 0.8f, 0.9f, 1f };
            return RadialMesh("SunDisc", radii, 72, r =>
            {
                float core = 1f - Smooth(0.155f, 0.172f, r);                   // the crisp toon disc
                // a corona: a bright warm ring hugging the disc, then a wide soft glow
                float corona = Mathf.Exp(-Mathf.Max(0f, r - 0.17f) * 14f) * 0.85f * (1f - core);
                float halo = Mathf.Exp(-r * 5f) * 0.8f + Mathf.Exp(-r * 2.1f) * 0.35f;
                halo *= 1f - Smooth(0.8f, 1f, r);
                // a white-hot centre shading to yolk yellow and a deep orange limb, inside a saturated corona
                // (one flat pale colour across the disc read as "a flat beige disc", eval15)
                var inner = r < 0.07f ? Color.Lerp(new Color(1f, 0.99f, 0.94f), new Color(1f, 0.88f, 0.45f), r / 0.07f)
                                      : Color.Lerp(new Color(1f, 0.88f, 0.45f), new Color(1f, 0.56f, 0.16f), Mathf.Clamp01((r - 0.07f) / 0.095f));
                var c = Color.Lerp(new Color(1f, 0.5f, 0.22f), inner, core);
                halo += corona;
                c.a = Mathf.Clamp01(core + halo);
                return c;
            });
        }

        /// <summary>A crown of 26 short flame tongues licking off the disc's rim, hot orange at the root, red at the tip.</summary>
        static Mesh FlamesMesh()
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            const int steps = 6, n = 26;
            var rng = new System.Random(17);
            for (int k = 0; k < n; k++)
            {
                float ang = (k + (float)rng.NextDouble() * 0.4f) * Mathf.PI * 2f / n;
                float len = 0.05f + (float)rng.NextDouble() * 0.06f, w0 = 0.075f + (float)rng.NextDouble() * 0.03f;
                float curl = ((float)rng.NextDouble() - 0.5f) * 0.5f;       // tongues lean a little, like they're flickering
                int start = verts.Count;
                for (int st = 0; st <= steps; st++)
                {
                    float t = st / (float)steps;
                    float a = ang + curl * t * t;
                    var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a));
                    var side = new Vector3(-dir.y, dir.x);
                    float r = 0.155f + len * t;
                    float w = w0 * (1f - 0.85f * t);
                    var hot = Color.Lerp(new Color(1f, 0.62f, 0.2f), new Color(1f, 0.28f, 0.14f), t);
                    var c = hot; c.a = Mathf.Pow(0.95f * (1f - t * t), 1.2f);
                    var edge = hot; edge.a = 0f;
                    var centre = dir * (r * 0.5f);
                    verts.Add(centre - side * (w * 0.5f)); cols.Add(edge);
                    verts.Add(centre); cols.Add(c);
                    verts.Add(centre + side * (w * 0.5f)); cols.Add(edge);
                    if (st == 0) continue;
                    int b = start + (st - 1) * 3, nn = start + st * 3;
                    for (int e = 0; e < 2; e++)
                    {
                        tris.Add(b + e); tris.Add(nn + e); tris.Add(nn + e + 1);
                        tris.Add(b + e); tris.Add(nn + e + 1); tris.Add(b + e + 1);
                    }
                }
            }
            var m = new Mesh { name = "SunFlames" };
            m.SetVertices(verts); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.SetUVs(0, new Vector2[verts.Count]);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }

        /// <summary>10 chunky storybook rays, alternating long and short, as tapered soft-edged strips.</summary>
        static Mesh RaysMesh()
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            const int steps = 8;
            for (int k = 0; k < 20; k++)
            {
                bool longRay = k % 2 == 0;
                float ang = k * Mathf.PI / 10f;
                float len = longRay ? 1f : 0.62f, strength = longRay ? 1f : 0.7f, w0 = longRay ? 0.11f : 0.075f;
                var dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang));
                var side = new Vector3(-dir.y, dir.x);
                int start = verts.Count;
                for (int s = 0; s <= steps; s++)
                {
                    float t = s / (float)steps;
                    float r = Mathf.Lerp(0.14f, len, t);
                    float w = w0 * (1f - 0.8f * t);
                    float a = 0.6f * strength * (1f - t) * (1f - t) * Smooth(0f, 0.25f, t);
                    var centre = dir * (r * 0.5f);
                    // warm gold (a paler cream read as beige spikes over the purple sky)
                    var c = new Color(1f, 0.66f, 0.28f, Mathf.Pow(a, 1.3f));
                    var edge = new Color(1f, 0.66f, 0.28f, 0f);
                    verts.Add(centre - side * (w * 0.5f)); cols.Add(edge);
                    verts.Add(centre); cols.Add(c);
                    verts.Add(centre + side * (w * 0.5f)); cols.Add(edge);
                    if (s == 0) continue;
                    int b = start + (s - 1) * 3, n = start + s * 3;
                    for (int e = 0; e < 2; e++)
                    {
                        tris.Add(b + e); tris.Add(n + e); tris.Add(n + e + 1);
                        tris.Add(b + e); tris.Add(n + e + 1); tris.Add(b + e + 1);
                    }
                }
            }
            var m = new Mesh { name = "SunRays" };
            m.SetVertices(verts); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.SetUVs(0, new Vector2[verts.Count]);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("SunBillboard.LateUpdate");
            var cam = Camera.main;
            if (!cam) return;
            var dir = -SceneDressing.SunDir;
            var pos = cam.transform.position + dir * Distance;
            transform.position = pos;
            transform.rotation = Quaternion.LookRotation(pos - cam.transform.position, cam.transform.up);

            float flicker = Inhale > 0f ? Mathf.Sin(Time.time * 23f) * 0.08f * Inhale : 0f;
            // the sneeze is the sun's to perform: it swells far bigger, so the event reads in the sky, not as a tint
            float size = BaseSize * (1f - 0.18f * Inhale + 1.4f * Burst + flicker);
            _disc.localScale = Vector3.one * size;
            _rays.localScale = Vector3.one * size * (1.5f + 0.9f * Burst);
            _spin += Time.deltaTime * (4f + 70f * Burst);
            _rays.localRotation = Quaternion.Euler(0f, 0f, _spin);
            // the flames sit on the rim, breathing and turning the other way so the rim never looks static
            float breathe = 1f + 0.04f * Mathf.Sin(Time.time * 2.3f) + 0.25f * Burst;
            _flames.localScale = Vector3.one * size * breathe;
            _flames.localRotation = Quaternion.Euler(0f, 0f, -_spin * 0.6f);

            var hot = Color.Lerp(Color.white, new Color(1f, 0.7f, 0.45f), Burst);
            _discMat.SetColor(TintId, hot * (1f - 0.35f * Inhale + 0.5f * Burst));
            _raysMat.SetColor(TintId, hot * (1.5f - 0.6f * Inhale + 1.3f * Burst));
            _flameMat.SetColor(TintId, hot * (1.2f - 0.4f * Inhale + 0.8f * Burst));
        }
    }
}

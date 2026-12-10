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
        const float BaseSize = 500f;      // (230, then 330, still read as "a flat beige disc")
        Transform _disc, _rays;
        Material _discMat, _raysMat;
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
            _rays = Quad("Rays", _raysMat, RaysMesh());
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

        static Color Gamma(Color c) => new Color(c.r, c.g, c.b, Mathf.Pow(Mathf.Clamp01(c.a), 2.2f));

        static Mesh DiscMesh()
        {
            var radii = new[] { 0.05f, 0.1f, 0.13f, 0.15f, 0.16f, 0.17f, 0.18f, 0.19f, 0.2f, 0.22f, 0.25f, 0.3f, 0.36f, 0.44f, 0.54f, 0.66f, 0.8f, 0.9f, 1f };
            return RadialMesh("SunDisc", radii, 72, r =>
            {
                float core = 1f - Mathf.SmoothStep(0.15f, 0.19f, r);           // the crisp toon disc
                // a corona: a bright warm ring hugging the disc, then a wide soft glow
                float corona = Mathf.Exp(-Mathf.Max(0f, r - 0.17f) * 14f) * 0.85f * (1f - core);
                float halo = Mathf.Exp(-r * 5f) * 0.7f + Mathf.Exp(-r * 2.1f) * 0.32f;
                halo *= 1f - Mathf.SmoothStep(0.8f, 1f, r);
                // a white-hot core in a saturated orange corona (a pale core alone read as beige)
                var c = Color.Lerp(new Color(1f, 0.5f, 0.22f), new Color(1f, 0.97f, 0.88f), core);
                halo += corona;
                c.a = Mathf.Clamp01(core + halo);
                return c;
            });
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
                    float a = strength * (1f - t) * (1f - t) * Mathf.SmoothStep(0f, 0.25f, t);
                    var centre = dir * (r * 0.5f);
                    var c = new Color(1f, 0.78f, 0.5f, Mathf.Pow(a, 1.3f));
                    var edge = new Color(1f, 0.78f, 0.5f, 0f);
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
            _rays.localScale = Vector3.one * size * (1.9f + 0.9f * Burst);
            _spin += Time.deltaTime * (4f + 70f * Burst);
            _rays.localRotation = Quaternion.Euler(0f, 0f, _spin);

            var hot = Color.Lerp(Color.white, new Color(1f, 0.7f, 0.45f), Burst);
            _discMat.SetColor(TintId, hot * (1f - 0.35f * Inhale + 0.5f * Burst));
            _raysMat.SetColor(TintId, hot * (1.5f - 0.6f * Inhale + 1.3f * Burst));
        }
    }
}

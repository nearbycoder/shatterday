using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The sun as something you can see, hung far out in the sky along the key light and drawn in layers, like a
    /// storybook sun: a crisp toon disc (white-hot heart, yolk, an orange limb and a bright limb line), a wavy corona
    /// in three cel bands that turns slowly, a soft outer glow, a fine shimmer of thin glints, and a dozen broad soft
    /// shafts that stay faint until the Sun Sneeze. Then it inhales (shrinks, dims, flickers, the shafts draw in),
    /// swells, flares orange, blazes its shafts out across the sky and pulses shock rings, so the event reads in
    /// the world instead of as a white-out. Every layer sits on the far plane (<c>_SkyDepth</c>), so no ray is ever
    /// clipped. (Pass 89: twenty hard-edged spikes and a crown of flame tongues read as "a clip-art spiky sprite",
    /// and the sneeze's rays were cut along a straight line by the far plane, eval19 01b_sun, 13, 14.)
    /// </summary>
    public class SunBillboard : MonoBehaviour
    {
        public static SunBillboard Instance { get; private set; }
        /// <summary>0..1: how far into the sneeze's "inhale" we are (warning phase).</summary>
        public float Inhale;
        /// <summary>0..1: the sneeze burst (active phase).</summary>
        public float Burst;

        const float Distance = 2400f;
        // Mesh units: r = 1 is the edge of a unit quad (radius 0.5). The disc is r 0.17, so at this size it is about
        // 28 px across at 900p.
        const float BaseSize = 1100f;
        Transform _disc, _halo, _glow, _glints, _shafts, _ring;
        Material _discMat, _haloMat, _glowMat, _glintMat, _shaftMat, _ringMat;
        static readonly int TintId = Shader.PropertyToID("_Tint");
        float _spin, _haloSpin;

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
            _discMat = Sky(); _haloMat = Sky(); _glowMat = Sky(); _glintMat = Sky(); _shaftMat = Sky(); _ringMat = Sky();
            _glow = Quad("Glow", _glowMat, GlowMesh());
            _shafts = Quad("Shafts", _shaftMat, StreakMesh("SunShafts", 12, 5, 0.19f, new[] { 1f, 0.68f }, new[] { 0.05f, 0.038f }, 0.35f,
                new[] { 0.5f, 0.36f }, new Color(1f, 0.76f, 0.38f), new Color(1f, 0.5f, 0.36f), 0.04f, 31));
            _glints = Quad("Glints", _glintMat, StreakMesh("SunGlints", 32, 3, 0.2f, new[] { 0.78f, 0.46f, 0.62f, 0.34f }, new[] { 0.014f, 0.009f },
                0.2f, new[] { 0.2f, 0.11f, 0.16f, 0.09f }, new Color(1f, 0.9f, 0.66f), new Color(1f, 0.72f, 0.46f), 0.35f, 7));
            _halo = Quad("Corona", _haloMat, CoronaMesh());
            _ring = Quad("ShockRing", _ringMat, RingMesh());
            _ring.gameObject.SetActive(false);
            _disc = Quad("Disc", _discMat, DiscMesh());
            Debug.Log($"[SHATTERDAY] sun: shader={_discMat.shader.name} supported={_discMat.shader.isSupported} " +
                      $"blend={_discMat.GetFloat("_SrcBlend")}/{_discMat.GetFloat("_DstBlend")} queue={_discMat.renderQueue}");
        }

        /// <summary>The sun's own additive material: drawn on the far plane, behind everything, never clipped by it.</summary>
        static Material Sky()
        {
            var m = Additive(null);
            m.SetFloat("_SkyDepth", 1f);
            return m;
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

        static Color Lin(Color c, float a) => new Color(c.r, c.g, c.b, a);

        /// <summary>The disc: a crisp toon disc, white-hot at the heart, yolk, then a deep orange limb, ringed by a
        /// thin bright limb line. Round and still: the corona round it does the moving.</summary>
        static Mesh DiscMesh()
        {
            var radii = new[] { 0.03f, 0.06f, 0.09f, 0.12f, 0.145f, 0.158f, 0.166f, 0.17f, 0.176f, 0.184f, 0.19f };
            return RadialMesh("SunDisc", radii, 72, r =>
            {
                var heart = new Color(1f, 0.99f, 0.94f);
                var yolk = new Color(1f, 0.86f, 0.42f);
                var limb = new Color(1f, 0.58f, 0.18f);
                var c = r < 0.07f ? Color.Lerp(heart, yolk, r / 0.07f) : Color.Lerp(yolk, limb, Mathf.Clamp01((r - 0.07f) / 0.095f));
                if (r <= 0.168f) return Lin(c, 1f);
                // the limb line: a crisp pale-gold ring hugging the disc, gone by r 0.19
                return Lin(new Color(1f, 0.84f, 0.52f), r <= 0.182f ? 0.95f : 0f);
            });
        }

        /// <summary>
        /// The corona: three cel bands stepping down from gold to coral, each edge crisp and gently wavy (two slow
        /// wobbles, so it turns like a hand-cut paper sun rather than a bullseye), then a short soft tail.
        /// </summary>
        static Mesh CoronaMesh()
        {
            const float e = 0.004f;
            var radii = new[] { 0.168f, 0.25f - e, 0.25f + e, 0.335f - e, 0.335f + e, 0.45f - e, 0.45f + e, 0.52f, 0.6f, 0.7f };
            System.Func<float, Color> profile = r =>
            {
                if (r < 0.25f) return Lin(new Color(1f, 0.84f, 0.42f), 0.5f);
                if (r < 0.335f) return Lin(new Color(1f, 0.68f, 0.36f), 0.26f);
                if (r < 0.45f) return Lin(new Color(1f, 0.56f, 0.42f), 0.12f);
                return Lin(new Color(1f, 0.54f, 0.44f), 0.06f * Mathf.Pow(1f - Mathf.InverseLerp(0.45f, 0.7f, r), 2f));
            };
            return RingsMesh("SunCorona", radii, 120, profile, a => 1f + 0.022f * Mathf.Sin(a * 9f) + 0.014f * Mathf.Sin(a * 14f + 1.3f));
        }

        /// <summary>A wide, faint warm glow the whole sun sits in, so it lights the sky round it.</summary>
        static Mesh GlowMesh()
        {
            var radii = new[] { 0.2f, 0.3f, 0.42f, 0.56f, 0.7f, 0.85f, 1f };
            System.Func<float, Color> profile = r => Lin(new Color(1f, 0.66f, 0.46f), 0.28f * Mathf.Exp(-r * 3.4f) * (1f - Smooth(0.75f, 1f, r)));
            return RingsMesh("SunGlow", radii, 64, profile, null, 0f);
        }

        /// <summary>The sneeze's shock ring: a bright thin rim with a soft wash inside it.</summary>
        static Mesh RingMesh()
        {
            var radii = new[] { 0.55f, 0.7f, 0.8f, 0.87f, 0.91f, 0.94f, 0.97f, 1f };
            System.Func<float, Color> profile = r =>
            {
                float rim = Smooth(0.8f, 0.93f, r) * (1f - Smooth(0.94f, 1f, r));
                float wash = Smooth(0.55f, 0.9f, r) * 0.25f;
                return Lin(new Color(1f, 0.8f, 0.5f), Mathf.Max(rim, wash));
            };
            return RingsMesh("SunShockRing", radii, 96, profile, null, -1f);
        }

        /// <summary>
        /// Concentric rings (r = 1 is the quad's edge) coloured by a radial profile, alpha linear. With a
        /// <paramref name="wobble"/> every ring's radius is scaled by the same function of angle, so rings never cross.
        /// <paramref name="centre"/> &gt;= 0 fills the middle with a centre vertex of that alpha; -1 leaves it open.
        /// </summary>
        static Mesh RingsMesh(string name, float[] radii, int segs, System.Func<float, Color> profile, System.Func<float, float> wobble, float centre = -1f)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            bool fill = centre >= 0f;
            if (fill) { verts.Add(Vector3.zero); var c0 = profile(0f); c0.a = centre; cols.Add(c0); }
            int baseIdx = verts.Count;
            for (int ri = 0; ri < radii.Length; ri++)
            {
                float r = radii[ri];
                var c = profile(r);
                for (int i = 0; i < segs; i++)
                {
                    float a = i * Mathf.PI * 2f / segs;
                    float w = wobble != null ? wobble(a) : 1f;
                    verts.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a)) * (r * 0.5f * w));
                    cols.Add(c);
                }
                int ring = baseIdx + ri * segs;
                for (int i = 0; i < segs; i++)
                {
                    int j = (i + 1) % segs;
                    if (ri == 0) { if (fill) { tris.Add(0); tris.Add(ring + j); tris.Add(ring + i); } }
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

        /// <summary>
        /// Soft rays fanning out from <paramref name="r0"/>: each a strip with a soft cross-section (<paramref name="across"/>
        /// vertices, 0 at both edges), tapering to <paramref name="tipW"/> of its width, rising in over the first fifth and
        /// fading out toward a rounded tip, coloured from <paramref name="root"/> to <paramref name="tip"/>. Lengths, widths
        /// and peaks cycle through their arrays; <paramref name="jitter"/> scatters the angles (fraction of a step).
        /// </summary>
        static Mesh StreakMesh(string name, int count, int across, float r0, float[] lens, float[] widths, float tipW, float[] peaks,
            Color root, Color tip, float jitter, int seed)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            const int steps = 10;
            var rng = new System.Random(seed);
            for (int k = 0; k < count; k++)
            {
                float ang = (k + ((float)rng.NextDouble() - 0.5f) * jitter) * Mathf.PI * 2f / count;
                float len = lens[k % lens.Length] * (0.9f + 0.2f * (float)rng.NextDouble());
                float w0 = widths[k % widths.Length], peak = peaks[k % peaks.Length];
                var dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang));
                var side = new Vector3(-dir.y, dir.x);
                int start = verts.Count;
                for (int s = 0; s <= steps; s++)
                {
                    float t = s / (float)steps;
                    float r = Mathf.Lerp(r0, len, t);
                    float w = w0 * Mathf.Lerp(1f, tipW, t);
                    float a = peak * Smooth(0f, 0.2f, t) * Mathf.Pow(1f - t, 1.4f);
                    var c = Color.Lerp(root, tip, t);
                    var centre = dir * (r * 0.5f);
                    for (int x = 0; x < across; x++)
                    {
                        float u = across == 1 ? 0f : x / (float)(across - 1) * 2f - 1f;     // -1..1 across the ray
                        float prof = Mathf.Exp(-u * u * 2.6f) * (1f - u * u);              // soft, 0 at both edges
                        verts.Add(centre + side * (u * w * 0.5f));
                        cols.Add(Lin(c, a * prof));
                    }
                    if (s == 0) continue;
                    int b = start + (s - 1) * across, n = start + s * across;
                    for (int e = 0; e < across - 1; e++)
                    {
                        tris.Add(b + e); tris.Add(n + e); tris.Add(n + e + 1);
                        tris.Add(b + e); tris.Add(n + e + 1); tris.Add(b + e + 1);
                    }
                }
            }
            var m = new Mesh { name = name };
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

            float t = Time.time, dt = Time.deltaTime;
            float flicker = Inhale > 0f ? Mathf.Sin(t * 23f) * 0.08f * Inhale : 0f;
            // the sneeze is the sun's to perform: it swells far bigger, so the event reads in the sky, not as a tint
            float size = BaseSize * (1f - 0.18f * Inhale + 1.4f * Burst + flicker);
            _disc.localScale = Vector3.one * size;
            // the corona breathes and turns slowly (faster in the burst), so its wavy bands never sit still
            _haloSpin += dt * (2.5f + 40f * Burst);
            float breathe = 1f + 0.03f * Mathf.Sin(t * 1.9f) + 0.2f * Burst;
            _halo.localScale = Vector3.one * size * breathe;
            _halo.localRotation = Quaternion.Euler(0f, 0f, _haloSpin);
            _glow.localScale = Vector3.one * size * (1.25f + 0.5f * Burst);
            // glints and shafts turn opposite ways; inhaling draws the shafts in, the burst flings them out
            _spin += dt * (3f + 60f * Burst);
            _glints.localScale = Vector3.one * size * (1.55f + 0.5f * Burst) * (1f - 0.25f * Inhale);
            _glints.localRotation = Quaternion.Euler(0f, 0f, _spin);
            _shafts.localScale = Vector3.one * size * (1.2f + 1.3f * Burst) * (1f - 0.4f * Inhale);
            _shafts.localRotation = Quaternion.Euler(0f, 0f, -_spin * 0.55f);
            // shock rings roll out every 0.9 s while it sneezes
            bool ringOn = Burst > 0.01f;
            if (_ring.gameObject.activeSelf != ringOn) _ring.gameObject.SetActive(ringOn);
            float ph = Mathf.Repeat(t / 0.9f, 1f);
            if (ringOn) _ring.localScale = Vector3.one * size * (0.45f + 2.1f * ph);

            var hot = Color.Lerp(Color.white, new Color(1f, 0.7f, 0.45f), Burst);
            _discMat.SetColor(TintId, hot * (1.2f - 0.35f * Inhale + 0.5f * Burst));
            _haloMat.SetColor(TintId, hot * (1f - 0.4f * Inhale + 0.9f * Burst));
            _glowMat.SetColor(TintId, hot * (1f + 1.4f * Burst));
            _glintMat.SetColor(TintId, hot * (1f - 0.5f * Inhale + 0.8f * Burst + Mathf.Abs(flicker) * 3f));
            _shaftMat.SetColor(TintId, hot * (0.55f + 0.25f * Inhale + 2.0f * Burst));
            if (ringOn) _ringMat.SetColor(TintId, hot * (Burst * 1.4f * (1f - ph) * (1f - ph)));
        }
    }
}

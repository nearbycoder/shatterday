using System.Collections.Generic;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The win, staged: what's left of the Big Grumble bursts into tumbling rock and festival confetti behind a flash
    /// and a shockwave, and one tiny, happy pebble with the Grumble's eyes and a little crown floats where it used to
    /// be. Pure set dressing: spawned once, animates itself, cleans up its own meshes.
    /// </summary>
    public class Finale : MonoBehaviour
    {
        class Bit { public Transform t; public Vector3 v, spin; public float life, born, size; public bool confetti, streamer; }
        readonly List<Bit> _bits = new List<Bit>();
        readonly List<Object> _owned = new List<Object>();
        Transform _pebble;
        Vector3 _centre;
        float _t0, _radius;
        // the bang: a flash in front of the rock, a shock ring round its silhouette, a tilted ring, a glowing core, and
        // the light inside pouring out between the shards (two fans of rays at the core, counter-turning)
        Transform _flash, _shock, _shock2, _core, _rays, _rays2;
        Material _flashMat, _shockMat, _shock2Mat, _coreMat, _raysMat;
        Vector3 _shock2Normal;
        static readonly int TintId = Shader.PropertyToID("_Tint");

        public static Finale Burst(Transform parent, Vector3 centre, float radius)
        {
            var go = new GameObject("Finale");
            go.transform.SetParent(parent, false);
            var f = go.AddComponent<Finale>();
            f._centre = centre;
            f._radius = radius;
            f._t0 = Time.unscaledTime;
            f.Build(radius);
            return f;
        }

        T Own<T>(T o) where T : Object { _owned.Add(o); return o; }

        void Build(float radius)
        {
            var rng = new System.Random(90);
            float R() => (float)rng.NextDouble();
            Vector3 Sphere() { var d = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1); return d.sqrMagnitude < 1e-4f ? Vector3.up : d.normalized; }

            var vmat = Own(Mats.VertexToon());
            vmat.name = "Finale (vertex toon)";
            vmat.SetFloat("_OutlineWidth", 0f);

            // chunks of the Grumble: lumpy rocks in its crust colours, most with one flat broken face glowing like
            // the shards' molten core (they were flat-shaded octahedra, "diamonds", eval16)
            var crusts = new List<Color>();
            for (byte m = VoxelMaterials.FirstRock; m <= VoxelMaterials.LastRock; m++) crusts.Add(VoxelMaterials.DisplayColor(m));
            var rockMeshes = new Mesh[10];
            for (int i = 0; i < rockMeshes.Length; i++) rockMeshes[i] = Own(RockMesh(rng, crusts[i % crusts.Count], i % 5 != 4));
            for (int i = 0; i < 70; i++)
            {
                var d = Sphere();
                var go = new GameObject("Chunk");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = rockMeshes[i % rockMeshes.Length];
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = vmat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                float size = Mathf.Lerp(2.2f, 7f, R() * R());
                go.transform.position = _centre + d * radius * Mathf.Lerp(0.1f, 0.45f, R());
                go.transform.rotation = Random.rotationUniform;
                go.transform.localScale = Vector3.one * size;
                _bits.Add(new Bit { t = go.transform, v = d * Mathf.Lerp(18f, 55f, R()), spin = Sphere() * Mathf.Lerp(30f, 160f, R()), life = Mathf.Lerp(5f, 8f, R()), born = 0f, size = size });
            }
            // and its ore: glowing crystals spinning out with the rock
            for (int i = 0; i < 18; i++)
            {
                byte ore = (byte)(VoxelMaterials.FirstOre + i % (VoxelMaterials.Voidberry - VoxelMaterials.FirstOre + 1));
                Color c = VoxelMaterials.DisplayColor(ore); c.a = 1f;
                var d = Sphere();
                var go = new GameObject("Crystal");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = GrumbleFace.CrystalMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = Mats.Toon(c, c * 0.55f);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                float size = Mathf.Lerp(2.5f, 5.5f, R());
                go.transform.position = _centre + d * radius * Mathf.Lerp(0.2f, 0.5f, R());
                go.transform.rotation = Random.rotationUniform;
                go.transform.localScale = Vector3.one * size;
                _bits.Add(new Bit { t = go.transform, v = d * Mathf.Lerp(16f, 40f, R()), spin = Sphere() * Mathf.Lerp(40f, 150f, R()), life = Mathf.Lerp(5.5f, 8f, R()), born = 0.1f, size = size });
            }

            // festival confetti, a beat after the burst: curled paper strips, puffy stars, cupped dots and curly
            // streamers, each two-toned front and back, plus gold foil that glints (flat quads read as "flat quads")
            // (alpha is the glow mask: 0 for paper, a little for the gold foil; at 1 the paper burned out to white)
            Color[] colours =
            {
                new Color(1f, 0.5f, 0.66f, 0f), new Color(1f, 0.82f, 0.3f, 0f), new Color(0.36f, 0.88f, 0.78f, 0f), new Color(0.66f, 0.54f, 1f, 0f),
                new Color(0.52f, 0.86f, 0.4f, 0f), new Color(1f, 0.62f, 0.36f, 0f), new Color(1f, 0.78f, 0.25f, 0.3f),
            };
            var strips = new Mesh[colours.Length]; var stars = new Mesh[colours.Length];
            var dots = new Mesh[colours.Length]; var streamers = new Mesh[colours.Length];
            for (int i = 0; i < colours.Length; i++)
            {
                var front = colours[i];
                var back = Color.Lerp(colours[i], Color.white, 0.4f); back.a = front.a;
                strips[i] = Own(StripMesh(front, back, 0.35f + 0.5f * (i % 3) / 2f));
                stars[i] = Own(StarMesh(front));
                dots[i] = Own(DotMesh(front, back));
                streamers[i] = Own(StreamerMesh(front, back));
            }
            // two waves: a burst off the surface right after the break (seen round the parting shards), then a festival
            // puff from the middle as the pebble pops in (the one round the pebble on the ending card)
            for (int i = 0; i < 270; i++)
            {
                var d = Sphere();
                bool burst = i < 140;
                float pick = R();
                int col = i % colours.Length;
                bool streamer = pick > 0.86f;
                Mesh mesh = streamer ? streamers[col] : pick > 0.7f ? stars[col] : pick > 0.56f ? dots[col] : strips[col];
                var go = new GameObject(streamer ? "Streamer" : "Confetti");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = vmat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                float size = streamer ? Mathf.Lerp(2.2f, 3.6f, R()) : Mathf.Lerp(1.1f, 2.3f, R());
                go.transform.position = _centre + d * (burst ? radius * 0.9f : 4f);
                go.transform.rotation = Random.rotationUniform;
                go.transform.localScale = Vector3.zero;
                float spin = streamer ? Mathf.Lerp(40f, 120f, R()) : Mathf.Lerp(120f, 420f, R());
                _bits.Add(new Bit
                {
                    t = go.transform, v = d * (burst ? Mathf.Lerp(10f, 30f, R()) : Mathf.Lerp(12f, 40f, R())), spin = Sphere() * spin,
                    // the burst is gone before the card: by then it is round the camera, and paper at the lens reads as slabs
                    life = burst ? Mathf.Lerp(3.2f, 4.6f, R()) : Mathf.Lerp(5.5f, 8f, R()),
                    born = burst ? 0.15f + R() * 0.35f : 2.2f + R() * 0.4f,
                    size = size, confetti = true, streamer = streamer,
                });
            }

            // the bang (vertex-alpha glows, no textures: the FX quad textures showed as squares in the GL player)
            _flashMat = Own(SunBillboard.Additive(null));
            _flash = Glow("Flash", _flashMat, Own(SunBillboard.RadialMesh("FinaleFlash", new[] { 0.1f, 0.25f, 0.45f, 0.65f, 0.85f, 1f }, 48,
                r => new Color(1f, 0.95f, 0.85f, Mathf.Pow(1f - r, 1.6f)))));
            _flashMat.renderQueue = 3010;
            var ringMesh = Own(SunBillboard.RadialMesh("ShockRing", new[] { 0.55f, 0.7f, 0.8f, 0.86f, 0.9f, 0.93f, 0.96f, 1f }, 96, r =>
            {
                // a crisp hot band at 0.9 with a soft haze trailing inside it
                float band = Mathf.Exp(-Mathf.Pow((r - 0.9f) / 0.035f, 2f));
                float haze = SunBillboard.Smooth(0.55f, 0.9f, r) * (1f - SunBillboard.Smooth(0.9f, 1f, r)) * 0.3f;
                return new Color(1f, 0.92f, 0.78f, Mathf.Clamp01(band + haze));
            }));
            _shockMat = Own(SunBillboard.Additive(null));
            _shockMat.renderQueue = 3005;
            _shock = Glow("Shock", _shockMat, ringMesh);
            _shock2Mat = Own(SunBillboard.Additive(null));
            _shock2Mat.renderQueue = 3005;
            _shock2 = Glow("Shock2", _shock2Mat, ringMesh);
            _shock2Normal = Quaternion.AngleAxis(25f, Vector3.right) * Vector3.up;
            _coreMat = Own(SunBillboard.Additive(null));
            // white-hot at the heart, warming to gold at the rim: an orange core behind orange cut faces only made the
            // break more orange (pass 96)
            _core = Glow("Core", _coreMat, Own(SunBillboard.RadialMesh("FinaleCore", new[] { 0.2f, 0.45f, 0.7f, 1f }, 40,
                r => new Color(1f, Mathf.Lerp(0.97f, 0.7f, r), Mathf.Lerp(0.88f, 0.36f, r), Mathf.Pow(1f - r, 1.3f)))));
            // the light inside: long rays from the core. They sit at the middle, behind every shard, so they show only
            // in the gaps as the rock parts: light pouring through the cracks (eval19: "an ending shatter that is just
            // bulging orange lumps ... make the ending a real fracture with ... light pouring through the cracks")
            _raysMat = Own(SunBillboard.Additive(null));
            _raysMat.renderQueue = 2991;
            _rays = Glow("Rays", _raysMat, Own(RayMesh(rng, 22, 0.55f)));
            _rays2 = Glow("Rays2", _raysMat, Own(RayMesh(rng, 15, 0.8f)));
            StepGlows(0f);

            _pebble = HappyPebble(transform);
            _pebble.position = _centre;
            _pebble.localScale = Vector3.zero;
        }

        Transform Glow(string name, Material m, Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        /// <summary>
        /// The flash fills the view for a moment from just in front of the rock; the shock ring hugs the silhouette and
        /// swells for three seconds; a second ring races out at a tilt; the core glows through the gaps as the shards
        /// part (the white flash at the centre used to be hidden inside the rock, so the frames showed no bang at all).
        /// </summary>
        void StepGlows(float t)
        {
            var cam = Camera.main;
            if (!cam) return;
            var cp = cam.transform.position;
            var toCam = cp - _centre;
            float dist = toCam.magnitude;
            toCam = dist > 1e-3f ? toCam / dist : Vector3.back;
            var face = Quaternion.LookRotation(-toCam, cam.transform.up);
            float R = _radius;

            float fl = 0.9f * Mathf.Exp(-t * 2.8f);
            _flash.gameObject.SetActive(fl > 0.01f);
            _flash.SetPositionAndRotation(_centre + toCam * Mathf.Min(R + 10f, dist * 0.6f), face);
            _flash.localScale = Vector3.one * R * 5f;
            _flashMat.SetColor(TintId, new Color(fl, fl, fl, fl));

            float sh = 1.1f * (1f - SunBillboard.Smooth(1.2f, 4.2f, t)) * Mathf.Clamp01(t * 6f);
            _shock.gameObject.SetActive(sh > 0.01f);
            float rr = R * (1.04f + 0.22f * (1f - Mathf.Exp(-t * 1.2f)));
            _shock.SetPositionAndRotation(_centre + toCam * R * 0.4f, face);
            _shock.localScale = Vector3.one * rr * 2f / 0.9f;
            _shockMat.SetColor(TintId, new Color(sh, sh * 0.95f, sh * 0.85f, sh));

            float s2 = 0.8f * (1f - SunBillboard.Smooth(0.3f, 2.8f, t)) * Mathf.Clamp01(t * 5f);
            _shock2.gameObject.SetActive(s2 > 0.01f);
            float r2 = R * (1.1f + 1.4f * (1f - Mathf.Exp(-t * 0.9f)));
            _shock2.SetPositionAndRotation(_centre, Quaternion.LookRotation(_shock2Normal, Vector3.forward));
            _shock2.localScale = Vector3.one * r2 * 2f / 0.9f;
            _shock2Mat.SetColor(TintId, new Color(s2, s2 * 0.85f, s2 * 0.7f, s2));

            // (brighter and longer than it was: it is the light the gaps show, so it has to outshine the cut faces)
            float co = 1.7f * (1f - SunBillboard.Smooth(2.2f, 5.5f, t));
            _core.gameObject.SetActive(co > 0.01f);
            _core.SetPositionAndRotation(_centre, face);
            _core.localScale = Vector3.one * R * 2.6f;
            _coreMat.SetColor(TintId, new Color(co, co, co, co));

            // the rays swell as the rock parts, then fade as the pebble arrives
            float ry = 1.5f * SunBillboard.Smooth(0f, 0.35f, t) * (1f - SunBillboard.Smooth(2.4f, 5f, t));
            _rays.gameObject.SetActive(ry > 0.01f);
            _rays2.gameObject.SetActive(ry > 0.01f);
            _rays.SetPositionAndRotation(_centre, face * Quaternion.Euler(0f, 0f, t * 9f));
            _rays2.SetPositionAndRotation(_centre, face * Quaternion.Euler(0f, 0f, 17f - t * 6f));
            float reach = R * Mathf.Lerp(2.6f, 4.2f, SunBillboard.Smooth(0f, 2.5f, t));
            _rays.localScale = Vector3.one * reach;
            _rays2.localScale = Vector3.one * reach * 0.8f;
            _raysMat.SetColor(TintId, new Color(ry, ry * 0.92f, ry * 0.78f, ry));
        }

        /// <summary>A fan of <paramref name="count"/> tapering rays from the middle of a unit quad, white-hot at the root
        /// and fading to nothing at the tip (vertex alpha is the strength).</summary>
        static Mesh RayMesh(System.Random rng, int count, float width)
        {
            float R() => (float)rng.NextDouble();
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            for (int i = 0; i < count; i++)
            {
                float a = (i + R() * 0.7f) * Mathf.PI * 2f / count;
                float len = Mathf.Lerp(0.3f, 0.5f, R());
                float w = Mathf.Lerp(0.5f, 1.2f, R()) * width * Mathf.PI / count;
                Vector3 Dir(float ang) => new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                int k = v.Count;
                v.Add(Dir(a - w) * 0.04f); v.Add(Dir(a + w) * 0.04f);
                v.Add(Dir(a - w * 0.6f) * len * 0.45f); v.Add(Dir(a + w * 0.6f) * len * 0.45f);
                v.Add(Dir(a) * len);
                var root = new Color(1f, 0.95f, 0.84f, 0.95f); var midc = new Color(1f, 0.86f, 0.6f, 0.45f); var tip = new Color(1f, 0.72f, 0.4f, 0f);
                c.Add(root); c.Add(root); c.Add(midc); c.Add(midc); c.Add(tip);
                t.Add(k); t.Add(k + 2); t.Add(k + 1); t.Add(k + 1); t.Add(k + 2); t.Add(k + 3);
                t.Add(k + 2); t.Add(k + 4); t.Add(k + 3);
            }
            var m = new Mesh { name = "FinaleRays" };
            m.SetVertices(v); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Finale.Update");
            float t = Time.unscaledTime - _t0;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            StepGlows(t);
            foreach (var b in _bits)
            {
                if (!b.t) continue;
                float age = t - b.born;
                if (age < 0f) continue;
                if (age > b.life) { if (b.t.gameObject.activeSelf) b.t.gameObject.SetActive(false); continue; }
                float drag = b.streamer ? 2.0f : b.confetti ? 1.6f : 0.35f;
                b.v *= Mathf.Exp(-drag * dt);
                if (b.confetti) b.v += new Vector3(Mathf.Sin(t * 3f + b.size * 7f), -0.6f, Mathf.Cos(t * 2.3f + b.size * 5f)) * 2.2f * dt;   // flutter
                b.t.position += b.v * dt;
                b.t.Rotate(b.spin * dt, Space.Self);
                float grow = b.confetti ? Mathf.Clamp01(age / 0.2f) : 1f;
                float fade = Mathf.Clamp01((b.life - age) / 1.2f);
                b.t.localScale = Vector3.one * b.size * grow * Mathf.Lerp(0.2f, 1f, fade);
            }
            // the little pebble pops in once the dust settles, and bobs
            if (_pebble)
            {
                float k = Mathf.Clamp01((t - 2.2f) / 0.5f);
                float pop = k < 1f ? Mathf.Sin(k * Mathf.PI * 0.5f) * (1f + 0.25f * Mathf.Sin(k * Mathf.PI)) : 1f;
                _pebble.localScale = Vector3.one * 10f * pop;
                _pebble.position = _centre + Vector3.up * Mathf.Sin(t * 1.6f) * 1.2f;
                _pebble.rotation = Quaternion.Euler(Mathf.Sin(t * 1.1f) * 8f, 180f + Mathf.Sin(t * 0.7f) * 18f, Mathf.Sin(t * 1.3f) * 6f);
            }
        }

        void OnDestroy()
        {
            foreach (var o in _owned) if (o) Destroy(o);
            _owned.Clear();
        }

        /// <summary>
        /// A small rounded rock facing +Z (toward the menu camera): the Grumble, shrunk and happy. It keeps the big face's
        /// cyan eyes and wears a little crown of the same gems, so it reads as the Grumble and not a new character.
        /// </summary>
        internal static Transform HappyPebble(Transform parent)
        {
            var root = new GameObject("HappyPebble").transform;
            root.SetParent(parent, false);
            var body = Placeholders.Prim(PrimitiveType.Sphere, root, Vector3.zero, new Vector3(1f, 0.82f, 0.9f), Mats.Toon(new Color(0.78f, 0.62f, 0.66f)));
            body.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var white = Mats.Toon(Color.white, new Color(0.3f, 0.3f, 0.3f));
            var iris = Mats.Toon(new Color(0.2f, 0.82f, 0.88f), new Color(0.05f, 0.25f, 0.28f));
            var ink = Mats.Toon(new Color(0.08f, 0.06f, 0.1f));
            var blush = Mats.Toon(new Color(1f, 0.55f, 0.65f), new Color(0.4f, 0.15f, 0.2f));
            foreach (float s in new[] { -1f, 1f })
            {
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.2f * s, 0.1f, -0.4f), new Vector3(0.2f, 0.24f, 0.1f), white);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.2f * s, 0.085f, -0.44f), new Vector3(0.14f, 0.17f, 0.06f), iris);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.2f * s, 0.08f, -0.468f), new Vector3(0.075f, 0.09f, 0.04f), ink);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.17f * s, 0.12f, -0.492f), new Vector3(0.045f, 0.045f, 0.02f), white);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.32f * s, -0.08f, -0.36f), new Vector3(0.12f, 0.06f, 0.04f), blush);
            }
            // smile: a few beads on an arc
            for (int i = 0; i < 7; i++)
            {
                float a = Mathf.Lerp(-0.9f, 0.9f, i / 6f);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(Mathf.Sin(a) * 0.12f, -0.1f - Mathf.Cos(a) * 0.06f + 0.06f, -0.43f), Vector3.one * 0.045f, ink);
            }
            // the crown, in the big Grumble's gem colours
            (byte ore, float x, float h, float lean)[] crown =
            {
                (VoxelMaterials.Sugarglass, -0.15f, 0.3f, 26f), (VoxelMaterials.Frostcandy, 0f, 0.42f, -4f), (VoxelMaterials.Starjam, 0.15f, 0.32f, -28f),
            };
            foreach (var g in crown)
            {
                Color c = VoxelMaterials.Get(g.ore).color; c.a = 1f;
                var gem = new GameObject("CrownGem");
                gem.transform.SetParent(root, false);
                gem.transform.localPosition = new Vector3(g.x, 0.36f - Mathf.Abs(g.x) * 0.35f, 0.04f);
                gem.transform.localRotation = Quaternion.Euler(-8f, 0f, g.lean);
                gem.transform.localScale = new Vector3(g.h * 0.4f, g.h, g.h * 0.4f);
                gem.AddComponent<MeshFilter>().sharedMesh = GrumbleFace.CrystalMesh;
                // a softer glow than the big crown's: up close the bloom fogged the little gems into a pink haze
                gem.AddComponent<MeshRenderer>().sharedMaterial = Mats.Toon(c, c * 0.2f);
            }
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            return root;
        }

        // ─────────── procedural pieces (vertex colours: rgb = albedo in sRGB, a = glow) ───────────

        static void Tri(List<Vector3> v, List<Color> c, List<int> t, Vector3 a, Vector3 b, Vector3 d, Color col, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, d - a), outward) < 0f) { var x = b; b = d; d = x; }
            int k = v.Count;
            v.Add(a); v.Add(b); v.Add(d);
            c.Add(col); c.Add(col); c.Add(col);
            t.Add(k); t.Add(k + 1); t.Add(k + 2);
        }

        static Mesh Finish(string name, List<Vector3> v, List<Color> c, List<int> t)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// A lumpy rock about a metre across: a jittered, squashed icosphere, flat-shaded with a little per-face shade
        /// jitter in the crust colour; when <paramref name="broken"/>, one side is sheared off flat and glows as hot core.
        /// </summary>
        internal static Mesh RockMesh(System.Random rng, Color crust, bool broken, Vector3? cutNormal = null)
        {
            float R() => (float)rng.NextDouble();
            float g = (1f + Mathf.Sqrt(5f)) / 2f;
            var p = new List<Vector3>
            {
                new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
                new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
                new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1),
            };
            for (int i = 0; i < p.Count; i++) p[i] = p[i].normalized;
            int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                        3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            // one subdivision: 80 faces, enough to read as a lump and not a gem
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(key, out int i)) return i;
                p.Add(((p[a] + p[b]) * 0.5f).normalized);
                return mid[key] = p.Count - 1;
            }
            var faces = new List<int>();
            for (int i = 0; i < f.Length; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                faces.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            var stretch = new Vector3(1f, Mathf.Lerp(0.65f, 0.95f, R()), Mathf.Lerp(0.55f, 0.85f, R()));
            for (int i = 0; i < p.Count; i++) p[i] = Vector3.Scale(p[i] * Mathf.Lerp(0.8f, 1.12f, R()), stretch) * 0.5f;
            // the break: everything past a plane is pressed flat onto it
            var n = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1);
            n = n.sqrMagnitude < 1e-3f ? Vector3.up : n.normalized;
            if (cutNormal.HasValue) n = cutNormal.Value.normalized;   // (GrumbleBites: the break faces back at its notch)
            float cut = Mathf.Lerp(0.05f, 0.22f, R());
            var onCut = new bool[p.Count];
            if (broken)
                for (int i = 0; i < p.Count; i++)
                {
                    float d = Vector3.Dot(p[i], n) - cut;
                    if (d >= 0f) { p[i] -= n * d; onCut[i] = true; }
                }
            var v = new List<Vector3>(); var col = new List<Color>(); var t = new List<int>();
            for (int i = 0; i < faces.Count; i += 3)
            {
                int a = faces[i], b = faces[i + 1], c = faces[i + 2];
                var A = p[a]; var B = p[b]; var C = p[c];
                if (Vector3.Cross(B - A, C - A).sqrMagnitude < 1e-10f) continue;
                bool core = onCut[a] && onCut[b] && onCut[c];
                Color k;
                if (core)
                {
                    k = Color.Lerp(new Color(1f, 0.5f, 0.16f), new Color(1f, 0.84f, 0.42f), R());
                    k.a = 0.5f;
                }
                else
                {
                    k = crust * Mathf.Lerp(0.86f, 1.06f, R());
                    k.a = 0f;
                }
                Tri(v, col, t, A, B, C, k, core ? n : (A + B + C));
            }
            return Finish("FinaleRock", v, col, t);
        }

        /// <summary>A paper strip curled along its length, coloured differently on its two sides.</summary>
        static Mesh StripMesh(Color front, Color back, float curl)
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            const int Segs = 6;
            Vector3 P(float u, float w) { float x = (u - 0.5f); return new Vector3(x, w, curl * (x * x * 2f - 0.15f)); }
            for (int i = 0; i < Segs; i++)
            {
                float u0 = i / (float)Segs, u1 = (i + 1) / (float)Segs;
                Vector3 a = P(u0, -0.17f), b = P(u1, -0.17f), d = P(u1, 0.17f), e = P(u0, 0.17f);
                var up = Vector3.Cross(b - a, e - a);
                Tri(v, c, t, a, b, d, front, -up); Tri(v, c, t, a, d, e, front, -up);
                Tri(v, c, t, a, b, d, back, up); Tri(v, c, t, a, d, e, back, up);
            }
            return Finish("ConfettiStrip", v, c, t);
        }

        /// <summary>A puffy five-pointed star (raised in the middle on both faces), so it catches the light as it turns.</summary>
        static Mesh StarMesh(Color col)
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            var rim = new Vector3[10];
            for (int i = 0; i < 10; i++)
            {
                float a = i * Mathf.PI / 5f + Mathf.PI / 2f;
                float r = i % 2 == 0 ? 0.5f : 0.22f;
                rim[i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
            }
            var top = new Vector3(0, 0, -0.12f); var bot = new Vector3(0, 0, 0.12f);
            var lit = Color.Lerp(col, Color.white, 0.25f); lit.a = col.a;
            for (int i = 0; i < 10; i++)
            {
                var a = rim[i]; var b = rim[(i + 1) % 10];
                Tri(v, c, t, top, a, b, i % 2 == 0 ? col : lit, Vector3.back + (a + b) * 0.5f);
                Tri(v, c, t, bot, a, b, i % 2 == 0 ? lit : col, Vector3.forward + (a + b) * 0.5f);
            }
            return Finish("ConfettiStar", v, c, t);
        }

        /// <summary>A round paper dot, slightly cupped, two-toned.</summary>
        static Mesh DotMesh(Color front, Color back)
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            const int Segs = 10;
            var mid = new Vector3(0, 0, -0.07f);
            for (int i = 0; i < Segs; i++)
            {
                float a0 = i * Mathf.PI * 2f / Segs, a1 = (i + 1) * Mathf.PI * 2f / Segs;
                var a = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0) * 0.36f;
                var b = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0) * 0.36f;
                var up = Vector3.Cross(a - mid, b - mid);
                Tri(v, c, t, mid, a, b, front, up); Tri(v, c, t, mid, a, b, back, -up);
            }
            return Finish("ConfettiDot", v, c, t);
        }

        /// <summary>A curly ribbon: a narrow strip wound two and a half times round its length.</summary>
        static Mesh StreamerMesh(Color front, Color back)
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            const int Segs = 36;
            const float Turns = 2.5f, Len = 1.6f, Rad = 0.14f, W = 0.07f;
            Vector3 Centre(float u) { float a = u * Turns * Mathf.PI * 2f; return new Vector3((u - 0.5f) * Len, Mathf.Cos(a) * Rad, Mathf.Sin(a) * Rad); }
            for (int i = 0; i < Segs; i++)
            {
                float u0 = i / (float)Segs, u1 = (i + 1) / (float)Segs;
                var c0 = Centre(u0); var c1 = Centre(u1);
                var w = Vector3.right * W;
                Vector3 a = c0 - w, b = c1 - w, d = c1 + w, e = c0 + w;
                var radial = new Vector3(0, c0.y, c0.z);
                Tri(v, c, t, a, b, d, front, radial); Tri(v, c, t, a, d, e, front, radial);
                Tri(v, c, t, a, b, d, back, -radial); Tri(v, c, t, a, d, e, back, -radial);
            }
            return Finish("ConfettiStreamer", v, c, t);
        }
    }
}

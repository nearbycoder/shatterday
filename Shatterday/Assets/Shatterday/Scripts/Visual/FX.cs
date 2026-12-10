using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// Pooled chunky particle effects: rock debris, ore sparkles, blasts, cannon streaks.
    /// Debris renders as small faceted rock chips with the vertex-colour toon material so it
    /// matches the terrain (vertex alpha drives emission, so ore bits glow). Chips fall toward
    /// the asteroid (a force field at its centre), slow down with drag, and are thinned out
    /// near the camera so a blast never fills the screen with giant blocks.
    /// </summary>
    public class FX : MonoBehaviour
    {
        static FX _i;
        public static FX I
        {
            get
            {
                if (_i == null) _i = new GameObject("FX").AddComponent<FX>();
                return _i;
            }
        }

        ParticleSystem _debris, _sparks, _puffs, _glow, _gems, _boulders, _digChunks, _streakSparks;
        readonly List<Streak> _streaks = new List<Streak>();
        Mesh[] _chips;
        ParticleSystemForceField _pull;
        Camera _cam;

        class Streak { public LineRenderer lr; public Vector3 a, b; public float t, dur, smoke; public System.Action done; public Color c; public Transform head; }
        readonly List<Transform> _rocks = new List<Transform>();

        void Awake()
        {
            _i = this;
            for (int k = 0; k < ScarCount; k++) _scarT[k] = -999f;
            Shader.SetGlobalVectorArray(DigScarId, _scar);      // fixes the arrays' size for the shader
            Shader.SetGlobalVectorArray(DigScarSId, _scarS);
            _chips = new[] { RockChip(11), RockChip(23), RockChip(37) };
            // chips flying at the lens shrink into their own centre before they turn into frame-filling slabs (they
            // used to dissolve in a screen-door dither, which read as "checker quads" and "dark dithered blocks",
            // eval16/eval17; ShrinkStreams hands the shader each particle's centre and size)
            var chipMat = new Material(Mats.ParticleVertex) { name = "Debris (near shrink)" };
            chipMat.SetFloat("_NearFade", 1.8f);
            chipMat.SetFloat("_NearShrink", 1f);
            _debris = MakeSystem("Debris", chipMat, true, 900);
            var pullGo = new GameObject("DebrisPull");
            pullGo.transform.SetParent(transform, false);
            _pull = pullGo.AddComponent<ParticleSystemForceField>();
            _pull.shape = ParticleSystemForceFieldShape.Sphere;
            _pull.startRange = 0f;
            _pull.endRange = 600f;
            _pull.gravity = 0f;
            _pull.gravityFocus = 0f;
            var ext = _debris.externalForces;
            ext.enabled = true;
            ext.influenceFilter = ParticleSystemGameObjectFilter.List;
            ext.AddInfluence(_pull);
            // blasts throw a few real boulders: big, slow-tumbling, bouncing off the ground, casting shadows
            _boulders = MakeSystem("Boulders", chipMat, true, 80);
            var bext = _boulders.externalForces;
            bext.enabled = true;
            bext.influenceFilter = ParticleSystemGameObjectFilter.List;
            bext.AddInfluence(_pull);
            var blv = _boulders.limitVelocityOverLifetime; blv.drag = 0.35f;
            var bcol = _boulders.collision;
            bcol.enabled = true;
            bcol.type = ParticleSystemCollisionType.World;
            bcol.mode = ParticleSystemCollisionMode.Collision3D;
            bcol.quality = ParticleSystemCollisionQuality.Medium;
            bcol.bounce = 0.35f;
            bcol.dampen = 0.45f;
            bcol.radiusScale = 0.45f;
            var bsol = _boulders.sizeOverLifetime;
            bsol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(0.8f, 1f), new Keyframe(1, 0)));
            var brr = _boulders.GetComponent<ParticleSystemRenderer>();
            brr.shadowCastingMode = ShadowCastingMode.On;
            // the chunks a hit knocks out: the boulders' look, but no world collision. They fire on nearly every
            // hit, and colliding particles against chunk colliders that re-bake as you dig stalled whole frames
            // (eval11: three 2 s bursts of 100-600 ms frames per run, none before pass 46). They burst out,
            // air-brake, and shrink away in about a second, before gravity brings them back to the ground.
            _digChunks = MakeSystem("DigChunks", chipMat, true, 60);
            var dext = _digChunks.externalForces;
            dext.enabled = true;
            dext.influenceFilter = ParticleSystemGameObjectFilter.List;
            dext.AddInfluence(_pull);
            _sparks = MakeSystem("Sparks", Mats.FxGlow, false, 600);
            _glow = MakeSystem("Glow", Mats.FxGlow, false, 200);
            // white-hot shards that streak off a strike: stretched along their motion, so a pick hit or a blast reads
            // as a bright, fast burst even in a still (round glow sparks read as "a soft blurry glow", eval14)
            _streakSparks = MakeSystem("SparkStreaks", Mats.FxGlow, false, 500);
            var ssr = _streakSparks.GetComponent<ParticleSystemRenderer>();
            ssr.renderMode = ParticleSystemRenderMode.Stretch;
            ssr.velocityScale = 0.05f;
            ssr.lengthScale = 1.5f;
            var sslv = _streakSparks.limitVelocityOverLifetime;
            sslv.enabled = true; sslv.limit = 200f; sslv.dampen = 0f; sslv.drag = 3f;
            sslv.multiplyDragByParticleSize = false; sslv.multiplyDragByParticleVelocity = false;
            _puffs = MakeSystem("Puffs", Mats.ParticleSoft, false, 300);
            // ore gems: little glowing crystals that tumble from the vein into Pip's pouch
            // (they dissolve at the lens: a bank toss from Pip to the Teacup used to sail past the camera as
            // frame-filling flat cream slabs)
            var gemMat = new Material(Mats.ParticleVertex) { name = "Gems (near shrink)" };
            gemMat.SetFloat("_NearFade", 2.4f);
            gemMat.SetFloat("_NearShrink", 1f);
            _gems = MakeSystem("Gems", gemMat, true, 400);
            ShrinkStreams(_debris); ShrinkStreams(_boulders); ShrinkStreams(_digChunks); ShrinkStreams(_gems);
            var gr = _gems.GetComponent<ParticleSystemRenderer>();
            gr.SetMeshes(new[] { GemMesh() });
            var glv = _gems.limitVelocityOverLifetime; glv.enabled = false;
            var gsol = _gems.sizeOverLifetime;
            gsol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.4f), new Keyframe(0.15f, 1.15f), new Keyframe(0.75f, 1f), new Keyframe(1, 0.15f)));
        }

        // Mesh particles are baked in world space, so the Toon shader's near-shrink (mode 1) needs each particle's
        // centre and size per vertex in TEXCOORD2, where props carry their anchor. UV..UV4 fill TEXCOORD0-1 (unused by
        // these materials) so Center lands in TEXCOORD2.xyz and Size.x in TEXCOORD2.w.
        static readonly List<ParticleSystemVertexStream> ShrinkStreamList = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.UV2, ParticleSystemVertexStream.UV3, ParticleSystemVertexStream.UV4,
            ParticleSystemVertexStream.Center, ParticleSystemVertexStream.SizeX,
        };

        static void ShrinkStreams(ParticleSystem ps)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.enableGPUInstancing = false;      // the CPU-baked path is the one that carries custom streams
            r.SetActiveVertexStreams(ShrinkStreamList);
        }

        /// <summary>A long hexagonal bipyramid, about one unit tall: an ore gem.</summary>
        static Mesh GemMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            const int n = 6;
            var top = new Vector3(0, 0.5f, 0); var bot = new Vector3(0, -0.5f, 0);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                var r0 = new Vector3(Mathf.Cos(a0) * 0.32f, 0.08f, Mathf.Sin(a0) * 0.32f);
                var r1 = new Vector3(Mathf.Cos(a1) * 0.32f, 0.08f, Mathf.Sin(a1) * 0.32f);
                int v = verts.Count;
                verts.Add(top); verts.Add(r1); verts.Add(r0);
                verts.Add(bot); verts.Add(r0); verts.Add(r1);
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                tris.Add(v + 3); tris.Add(v + 4); tris.Add(v + 5);
            }
            var m = new Mesh { name = "Gem" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Ore gems popping out of the vein and arcing into the pouch (<paramref name="to"/>).</summary>
        public static void Gems(Vector3 pos, Vector3 to, Vector3 up, Color32 color, int count)
        {
            Telemetry.Count("fx");
            var ps = I._gems;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            color.a = 210;
            // a toss whose arc passes close to the lens: fewer, smaller gems, so it never fills the frame
            var cam = I.Cam;
            float sizeMul = 1f;
            if (cam)
            {
                var c = cam.transform.position;
                var ab = to - pos;
                float u = Mathf.Clamp01(Vector3.Dot(c - pos, ab) / Mathf.Max(0.01f, ab.sqrMagnitude));
                float miss = Vector3.Distance(c, pos + ab * u);
                float near = Mathf.InverseLerp(3.5f, 1.2f, miss);
                if (near > 0f) { count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.3f, near))); sizeMul = Mathf.Lerp(1f, 0.55f, near); }
            }
            for (int k = 0; k < count; k++)
            {
                var p = pos + Random.insideUnitSphere * 0.25f;
                float t = Random.Range(0.45f, 0.7f);
                // straight-line flight that lands on Pip after t, kicked up and sideways a little so it reads as a toss
                ep.position = p;
                ep.velocity = (to - p) / t + up * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.9f;
                ep.startSize = Random.Range(0.16f, 0.26f) * sizeMul;
                ep.startLifetime = t;
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        ParticleSystem MakeSystem(string name, Material mat, bool meshes, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0;
            main.startLifetime = 1;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.enabled = false;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(0.7f, 0.85f), new Keyframe(1, 0)));
            var rol = ps.rotationOverLifetime;
            rol.enabled = meshes;
            rol.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (meshes)
            {
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.SetMeshes(_chips);
                r.meshDistribution = ParticleSystemMeshDistribution.UniformRandom;
                // air-brake: chips burst out, then slow and settle instead of drifting forever
                var lv = ps.limitVelocityOverLifetime;
                lv.enabled = true;
                lv.limit = 200f;
                lv.dampen = 0f;
                lv.drag = 2.2f;
                lv.multiplyDragByParticleSize = false;
                lv.multiplyDragByParticleVelocity = false;
                rol.separateAxes = true;
                rol.x = new ParticleSystem.MinMaxCurve(-5f, 5f);
                rol.y = new ParticleSystem.MinMaxCurve(-3f, 3f);
                rol.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
                main.startRotation3D = true;
                main.startRotationX = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
                main.startRotationY = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
                main.startRotationZ = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
            }
            else r.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            return ps;
        }

        static bool Reduced => Settings.Current.reduceFlashing;

        /// <summary>
        /// Point the debris "gravity" at the asteroid's centre (call when a shift starts).
        /// strength 0 turns it off (hub / title).
        /// </summary>
        public static void SetGravity(Vector3 center, float strength)
        {
            I._pull.transform.position = center;
            I._pull.gravity = strength;
            I._center = center;
            I._hasCenter = strength > 0f;
        }

        Vector3 _center;
        bool _hasCenter;

        // ─────────────────────────── world pulses ───────────────────────────
        // Rings drawn by the Toon shader on every surface they cross (Toon.shader Pulses): the scanner sweep and a
        // blast's shockwave show on whatever is in view, and the rock glows warm where the tool bites.
        static readonly int Pulse0Id = Shader.PropertyToID("_Pulse0"), PulseCol0Id = Shader.PropertyToID("_PulseCol0");
        static readonly int Pulse1Id = Shader.PropertyToID("_Pulse1"), PulseCol1Id = Shader.PropertyToID("_PulseCol1");
        static readonly int DigGlowId = Shader.PropertyToID("_DigGlow"), DigGlowColId = Shader.PropertyToID("_DigGlowCol");

        struct Pulse { public Vector3 c; public float range, dur, t, strength; public Color col; public bool on, linear; }
        Pulse _scanPulse, _blastPulse;
        Vector3 _digPos;
        Color _digCol;
        float _digStrength;
        bool _digOn;

        /// <summary>A ring of light sweeping out from c to range metres over dur seconds, on every surface it crosses.</summary>
        public static void ScanPulse(Vector3 c, float range, Color col, float dur)
            => I._scanPulse = new Pulse { c = c, range = range, dur = Mathf.Max(0.1f, dur), col = col, strength = 0.9f, on = true, linear = true };

        /// <summary>A blast's shockwave ring (see <see cref="ScanPulse"/>).</summary>
        public static void BlastPulse(Vector3 c, float range, Color col, float dur)
            => I._blastPulse = new Pulse { c = c, range = range, dur = Mathf.Max(0.1f, dur), col = col, strength = 0.8f, on = true };

        /// <summary>The rock glows warm around a fresh bite for a moment (strength ~0.5-1).</summary>
        // ─────────────────────────── fresh cuts ───────────────────────────
        // The rock round a recent bite keeps a darker hollow with a pale chipped lip for about half a minute
        // (Toon: _DigScar / _DigScarS), so every hit leaves a mark on the face instead of vanishing into the
        // facets (eval10: "new holes vanish into the flat-shaded pastel facets"). Noise hairlines round the rim
        // were tried and dropped: wherever bites clustered they netted the ground in dark veins.
        public const int ScarCount = 12;
        public const float ScarLife = 30f;
        static readonly int DigScarId = Shader.PropertyToID("_DigScar"), DigScarSId = Shader.PropertyToID("_DigScarS");
        // the strongest new-bite flare (0 = none): the Toon shader skips its 12-scar loop on every terrain pixel when 0
        static readonly int DigFlareOnId = Shader.PropertyToID("_DigFlareOn");
        readonly Vector4[] _scar = new Vector4[ScarCount], _scarS = new Vector4[ScarCount];
        readonly float[] _scarT = new float[ScarCount];
        bool _scarsLive;

        /// <summary>Mark a fresh cut of <paramref name="radius"/> at <paramref name="p"/> (merges with a recent one there).</summary>
        public static void DigScar(Vector3 p, float radius)
        {
            var i = I; if (!i) return;
            int slot = -1; float oldest = float.MaxValue;
            for (int k = 0; k < ScarCount; k++)
            {
                var sc = i._scar[k];
                if (sc.w > 0f && ((Vector3)sc - p).sqrMagnitude < radius * radius * 0.64f) { slot = k; break; }
                if (i._scarT[k] < oldest) { oldest = i._scarT[k]; slot = k; }
            }
            float r = Mathf.Max(radius, i._scar[slot].w > 0f && ((Vector3)i._scar[slot] - p).sqrMagnitude < radius * radius ? i._scar[slot].w : 0f);
            i._scar[slot] = new Vector4(p.x, p.y, p.z, Mathf.Min(r * 1.04f, radius * 1.6f));
            i._scarT[slot] = Time.time;
            i._scarsLive = true;
        }

        public static void ClearScars()
        {
            var i = I; if (!i) return;
            for (int k = 0; k < ScarCount; k++) { i._scar[k] = Vector4.zero; i._scarS[k] = Vector4.zero; i._scarT[k] = -999f; }
            i._scarsLive = false;
            Shader.SetGlobalVectorArray(DigScarId, i._scar);
            Shader.SetGlobalVectorArray(DigScarSId, i._scarS);
            Shader.SetGlobalFloat(DigFlareOnId, 0f);
        }

        void StepScars()
        {
            if (!_scarsLive) return;
            bool any = false;
            float flare = 0f;
            for (int k = 0; k < ScarCount; k++)
            {
                if (_scar[k].w <= 0f) { _scarS[k].x = 0f; continue; }
                float age = Time.time - _scarT[k];
                float st = Mathf.Clamp01((ScarLife - age) / (ScarLife * 0.6f));
                if (st <= 0f) { _scar[k] = Vector4.zero; _scarS[k].x = 0f; continue; }
                // a fresh bite flares bright for a beat, then settles to the paler inside rock
                _scarS[k].x = st * st * (3f - 2f * st);
                _scarS[k].y = Mathf.Clamp01(1f - age / 0.5f);
                flare = Mathf.Max(flare, _scarS[k].y);
                any = true;
            }
            Shader.SetGlobalVectorArray(DigScarId, _scar);
            Shader.SetGlobalVectorArray(DigScarSId, _scarS);
            Shader.SetGlobalFloat(DigFlareOnId, flare);
            _scarsLive = any;
        }

        float _lastChunks = -10f;

        /// <summary>A few real stones knocked out of the face by a bite: they tumble out, bounce and settle,
        /// in the rock's own colour (throttled, so a fast drill doesn't flood the ground).</summary>
        public static void Chunks(Vector3 pos, Vector3 normal, Color32 color, int count, float size)
        {
            var i = I; if (!i) return;
            if (Time.time - i._lastChunks < 0.14f) return;
            var cam = i.Cam;
            if (cam && (cam.transform.position - pos).sqrMagnitude < 2.2f * 2.2f) return;
            i._lastChunks = Time.time;
            Telemetry.Count("fx");
            var ps = i._digChunks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            color.a = 0;
            for (int k = 0; k < count; k++)
            {
                var dir = (normal * 1.2f + Random.insideUnitSphere * 0.8f).normalized;
                ep.position = pos + normal * 0.25f + Random.insideUnitSphere * 0.15f;
                ep.velocity = dir * Random.Range(2.2f, 4.6f);
                ep.startSize = size * Random.Range(0.7f, 1.25f);
                ep.startLifetime = Random.Range(0.75f, 1.1f);
                var c = color; float shade = Random.Range(0.62f, 0.9f);
                c.r = (byte)(c.r * shade); c.g = (byte)(c.g * shade); c.b = (byte)(c.b * shade);
                ep.startColor = c;
                ps.Emit(ep, 1);
            }
        }

        public static void DigGlow(Vector3 p, Color col, float strength)
        {
            var i = I;
            i._digPos = p; i._digCol = col; i._digOn = true;
            i._digStrength = Mathf.Min(1.1f, Mathf.Max(i._digStrength, strength));
        }

        static void StepPulse(ref Pulse p, int posId, int colId, float dt)
        {
            if (!p.on) return;
            p.t += dt;
            float k = Mathf.Clamp01(p.t / p.dur);
            if (k >= 1f) { p.on = false; Shader.SetGlobalColor(colId, Color.clear); return; }
            float ease = p.linear ? k : 1f - (1f - k) * (1f - k);          // a sonar ping travels at a steady speed
            Shader.SetGlobalVector(posId, new Vector4(p.c.x, p.c.y, p.c.z, p.range * ease));
            var c = p.col; c.a = p.strength * Mathf.Pow(1f - k, 0.9f) * Mathf.Clamp01(k * 15f);
            Shader.SetGlobalColor(colId, c);
        }

        void StepPulses(float dt)
        {
            StepPulse(ref _scanPulse, Pulse0Id, PulseCol0Id, dt);
            StepPulse(ref _blastPulse, Pulse1Id, PulseCol1Id, dt);
            if (_digOn)
            {
                _digStrength = Mathf.MoveTowards(_digStrength, 0f, dt * 1.5f);
                Shader.SetGlobalVector(DigGlowId, new Vector4(_digPos.x, _digPos.y, _digPos.z, 1.15f));
                var c = _digCol; c.a = _digStrength;
                Shader.SetGlobalColor(DigGlowColId, c);
                if (_digStrength <= 0f) _digOn = false;
            }
        }

        void OnDisable()
        {
            Shader.SetGlobalColor(PulseCol0Id, Color.clear);
            Shader.SetGlobalColor(PulseCol1Id, Color.clear);
            Shader.SetGlobalColor(DigGlowColId, Color.clear);
            for (int k = 0; k < ScarCount; k++) { _scar[k] = Vector4.zero; _scarS[k] = Vector4.zero; }
            Shader.SetGlobalVectorArray(DigScarId, _scar);
            Shader.SetGlobalVectorArray(DigScarSId, _scarS);
            Shader.SetGlobalFloat(DigFlareOnId, 0f);
            _scarsLive = false;
        }

        // ─────────────────────────── waves ───────────────────────────
        // A glowing band that races out across the ground from a point, hugging the asteroid's curve:
        // the scanner's sweep, a blast's shockwave. Vertex-coloured (no textures), additive.
        class WaveFx
        {
            public GameObject go; public Mesh mesh; public MeshRenderer mr; public Vector3[] verts;
            public Vector3 origin, center, up, t1, t2; public float range, dur, t, height, baseR; public Color c; public bool active;
        }
        readonly List<WaveFx> _waves = new List<WaveFx>();
        MaterialPropertyBlock _waveMpb;
        Material _waveMat;
        const int WaveSegs = 96;
        // rows across the band: offset from the ground (in band heights) and strength
        static readonly float[] WaveRowH = { -0.9f, -0.35f, 0f, 0.22f, 0.55f, 1f };
        static readonly float[] WaveRowA = { 0f, 0.5f, 1f, 0.75f, 0.32f, 0f };

        /// <summary>
        /// A glowing band that sweeps out from origin to range metres over dur seconds, following the curve of a
        /// body centred on SetGravity's centre (flat when there is none). height is the band's height in metres.
        /// </summary>
        public static void Wave(Vector3 origin, Vector3 up, float range, Color color, float dur, float height)
        {
            if (range < 0.5f) return;
            Telemetry.Count("fx");
            var w = I.GetWave();
            w.origin = origin; w.up = up.normalized; w.range = range; w.dur = Mathf.Max(0.05f, dur); w.t = 0f;
            w.height = height; w.c = color; w.active = true;
            w.center = I._hasCenter ? I._center : origin - w.up * 5000f;
            w.baseR = Vector3.Distance(origin, w.center);
            var radial = (origin - w.center).normalized;
            if (Vector3.Dot(radial, w.up) > 0.5f) w.up = radial;
            w.t1 = Vector3.Cross(w.up, Mathf.Abs(w.up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            w.t2 = Vector3.Cross(w.up, w.t1);
            w.go.SetActive(true);
            I.StepWave(w, 0f);
        }

        WaveFx GetWave()
        {
            foreach (var free in _waves) if (!free.active) return free;
            var go = new GameObject("Wave");
            go.transform.SetParent(transform, false);
            var mesh = new Mesh { name = "Wave" };
            mesh.MarkDynamic();
            int rows = WaveRowH.Length, n = (WaveSegs + 1) * rows;
            var verts = new Vector3[n];
            var cols = new Color[n];
            for (int r = 0; r < rows; r++)
            for (int k = 0; k <= WaveSegs; k++)
                cols[r * (WaveSegs + 1) + k] = new Color(1f, 1f, 1f, Mathf.Pow(WaveRowA[r], 2.2f));
            var tris = new List<int>();
            for (int r = 0; r < rows - 1; r++)
            for (int k = 0; k < WaveSegs; k++)
            {
                int a = r * (WaveSegs + 1) + k, b = a + 1, c = a + WaveSegs + 1, d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.SetTriangles(tris, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (_waveMat == null)
            {
                _waveMat = SunBillboard.Additive(null);
                _waveMat.renderQueue = 3005;
            }
            mr.sharedMaterial = _waveMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var w = new WaveFx { go = go, mesh = mesh, mr = mr, verts = verts };
            _waves.Add(w);
            return w;
        }

        void StepWave(WaveFx w, float dt)
        {
            w.t += dt;
            float k = Mathf.Clamp01(w.t / w.dur);
            if (k >= 1f) { w.active = false; w.go.SetActive(false); return; }
            float ease = 1f - (1f - k) * (1f - k);                         // fast out, slowing as it spreads
            float dist = Mathf.Max(0.3f, w.range * ease);
            float h = w.height * Mathf.Lerp(1f, 0.6f, k);
            float theta = dist / Mathf.Max(1f, w.baseR);                 // arc length → angle around the body
            float ct = Mathf.Cos(theta), st = Mathf.Sin(theta);
            int rows = WaveRowH.Length;
            for (int r = 0; r < rows; r++)
            {
                float rr = w.baseR + WaveRowH[r] * h;
                for (int s = 0; s <= WaveSegs; s++)
                {
                    float a = s * Mathf.PI * 2f / WaveSegs;
                    var d = w.t1 * Mathf.Cos(a) + w.t2 * Mathf.Sin(a);
                    w.verts[r * (WaveSegs + 1) + s] = w.center + (w.up * ct + d * st) * rr;
                }
            }
            w.mesh.vertices = w.verts;
            w.mesh.RecalculateBounds();
            _waveMpb ??= new MaterialPropertyBlock();
            var c = w.c; c.a *= Mathf.Pow(1f - k, 0.9f) * Mathf.Clamp01(k * 12f);
            _waveMpb.SetColor("_Tint", c);
            _waveMpb.SetFloat("_Boost", 2.2f);
            w.mr.SetPropertyBlock(_waveMpb);
        }

        /// <summary>Largest chip a single dig may throw (m). Blasts may go a little bigger.</summary>
        public const float MaxChip = 0.34f, MaxBlastChip = 0.46f;

        Camera Cam
        {
            get
            {
                if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
                return _cam;
            }
        }

        /// <summary>Faceted rock chips flying out of a dig.</summary>
        public static void Debris(Vector3 pos, Vector3 normal, Color32 color, int count, float speed = 3.5f, float size = 0.16f)
            => EmitChips(pos, normal, color, count, speed, Mathf.Min(size, MaxChip));

        static void EmitChips(Vector3 pos, Vector3 normal, Color32 color, int count, float speed, float size)
        {
            Telemetry.Count("fx");
            var ps = I._debris;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = I.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + normal * 1000f;
            float camDist = (pos - camPos).magnitude;
            // right in front of the lens: fewer, smaller chips, thrown away from the camera
            float near = Mathf.InverseLerp(6f, 2f, camDist);
            if (near > 0f)
            {
                count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.25f, near)));
                size *= Mathf.Lerp(1f, 0.55f, near);
            }
            var ep = new ParticleSystem.EmitParams();
            color.a = 0;
            for (int k = 0; k < count; k++)
            {
                var p = pos + Random.insideUnitSphere * 0.25f;
                var toCam = camPos - p;
                if (toCam.sqrMagnitude < 1.6f * 1.6f) continue;
                var dir = (normal + Random.insideUnitSphere * 0.9f).normalized;
                if (near > 0f)
                {
                    var tc = toCam.normalized;
                    float d = Vector3.Dot(dir, tc);
                    if (d > 0f) dir = (dir - tc * d * 1.6f).normalized;
                }
                ep.position = p;
                ep.velocity = dir * speed * Random.Range(0.4f, 1.1f);
                ep.startSize = size * Random.Range(0.55f, 1.2f);
                ep.startLifetime = Random.Range(0.6f, 1.1f);
                var c = color; float shade = Random.Range(0.5f, 0.82f);    // stone, not paper: pale ores' chips were flat white
                c.r = (byte)Mathf.Clamp(c.r * shade, 0, 255); c.g = (byte)Mathf.Clamp(c.g * shade, 0, 255); c.b = (byte)Mathf.Clamp(c.b * shade, 0, 255);
                ep.startColor = c;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>
        /// A small flat-shaded rock chip (pentagonal bipyramid with a jittered rim), about one unit across,
        /// so particle startSize is roughly the chip's width in metres.
        /// </summary>
        static Mesh RockChip(int seed)
        {
            var rnd = new System.Random(seed);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            const int n = 5;
            var rim = new Vector3[n];
            float spin = R(0f, 6.28f);
            for (int i = 0; i < n; i++)
            {
                float a = spin + i * Mathf.PI * 2f / n + R(-0.25f, 0.25f);
                float r = R(0.38f, 0.52f);
                rim[i] = new Vector3(Mathf.Cos(a) * r, R(-0.08f, 0.08f), Mathf.Sin(a) * r);
            }
            var top = new Vector3(R(-0.1f, 0.1f), R(0.26f, 0.36f), R(-0.1f, 0.1f));
            var bot = new Vector3(R(-0.1f, 0.1f), -R(0.18f, 0.28f), R(-0.1f, 0.1f));
            var verts = new List<Vector3>();
            var tris = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
            }
            for (int i = 0; i < n; i++)
            {
                var a = rim[i]; var b = rim[(i + 1) % n];
                Tri(top, b, a);
                Tri(bot, a, b);
            }
            var m = new Mesh { name = "RockChip" + seed };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Glowing ore bits that zip toward a target (Pip) — "you got it!" feedback.</summary>
        public static void OreSparks(Vector3 pos, Vector3 towards, Color32 color, int count)
        {
            Telemetry.Count("fx");
            var ps = I._sparks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            color.a = 255;
            for (int k = 0; k < count; k++)
            {
                ep.position = pos + Random.insideUnitSphere * 0.3f;
                var to = (towards - pos);
                float t = Random.Range(0.35f, 0.55f);
                ep.velocity = to / t + Random.insideUnitSphere * 1.2f;
                ep.startSize = Random.Range(0.22f, 0.34f);
                ep.startLifetime = t;
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>
        /// Hot sparks that spin off a turning bit: thrown out from the face along the normal and swept round the
        /// axis, so a drill's bite reads as a grinding spiral rather than the hammer's puff.
        /// </summary>
        public static void Swirl(Vector3 pos, Vector3 axis, Color32 color, int count, float speed, float swirl)
        {
            Telemetry.Count("fx");
            var ps = I._sparks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var t = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(axis, t);
            var ep = new ParticleSystem.EmitParams();
            color.a = 255;
            for (int k = 0; k < count; k++)
            {
                float a = Random.value * Mathf.PI * 2f;
                var radial = t * Mathf.Cos(a) + b * Mathf.Sin(a);
                var tangent = Vector3.Cross(axis, radial);
                ep.position = pos + radial * 0.12f;
                ep.velocity = axis * speed * Random.Range(0.3f, 0.8f) + radial * speed * Random.Range(0.4f, 1f) + tangent * swirl;
                ep.startSize = Random.Range(0.09f, 0.16f);
                ep.startLifetime = Random.Range(0.18f, 0.32f);
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Soft round puffs: blasts, landing dust, jetpack.</summary>
        public static void Puff(Vector3 pos, Color color, int count, float radius, float speed, float size = 0.8f, float life = 0.9f)
        {
            Telemetry.Count("fx");
            var ps = I._puffs;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var dir = Random.onUnitSphere;
                ep.position = pos + dir * radius * Random.Range(0f, 0.6f);
                ep.velocity = dir * speed * Random.Range(0.3f, 1f);
                ep.startSize = size * Random.Range(0.6f, 1.3f);
                ep.startLifetime = life * Random.Range(0.7f, 1.2f);
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Big blast: debris + puff ring + optional flash.</summary>
        public static void Blast(Vector3 pos, Vector3 up, float radius, Color32 rock)
        {
            var cam = I.Cam;
            float camDist = cam ? Vector3.Distance(cam.transform.position, pos) : 100f;
            // close to the lens a blast is mostly dust in your face: thin the dust and the glare, keep the rocks
            float near = Mathf.InverseLerp(radius * 5f, radius * 1.5f, camDist);
            EmitChips(pos, up, rock, Mathf.Clamp((int)(radius * 10), 10, 90), radius * 2.2f, Mathf.Min(0.25f + radius * 0.03f, MaxBlastChip));
            Boulders(pos, up, rock, Mathf.Clamp(Mathf.RoundToInt(radius * 2.2f), 4, 14), radius);
            Color rc = rock;
            var dust = Color.Lerp(rc, new Color(0.96f, 0.92f, 0.86f), 0.6f); dust.a = Mathf.Lerp(0.62f, 0.2f, near);
            Puff(pos + up * radius * 0.3f, dust, Mathf.RoundToInt(Mathf.Clamp(radius * 4f, 6f, 40f) * Mathf.Lerp(1f, 0.3f, near)), radius, radius * Mathf.Lerp(1.4f, 0.75f, near), radius * 0.45f, 1.1f);
            Ring(pos, up, radius * 2.2f, new Color(dust.r, dust.g, dust.b, Mathf.Lerp(0.7f, 0.35f, near)), Mathf.Clamp((int)(radius * 8), 12, 36));
            // the shockwave: a hot bright band that punches out across the ground
            if (!Reduced)
            {
                Wave(pos, up, radius * 3.8f, new Color(1f, 0.62f, 0.32f, Mathf.Lerp(0.6f, 0.25f, near)), 0.75f, Mathf.Max(1.4f, radius * 0.65f));
                BlastPulse(pos, radius * 4.5f, new Color(1f, 0.5f, 0.2f), 0.8f);   // (strength set in BlastPulse)
            }
            if (!Reduced) Flash(pos + up * radius * 0.4f, new Color(1f, 0.62f, 0.25f, Mathf.Lerp(1f, 0.45f, near)), radius * Mathf.Lerp(1.5f, 0.9f, near), 0.16f);
            if (!Reduced) Fireball(pos, up, radius, near);
            DigScar(pos, radius * 0.9f);       // a blast crater keeps its fresh, cracked rim too
            Blasted?.Invoke(pos, radius);
        }

        /// <summary>
        /// A blast's fireball and a spray of hot sparks. The flash is over in a sixth of a second; these hang around
        /// for half a second or more, so a blast reads as fire and not just dust (and still reads in a still).
        /// </summary>
        static void Fireball(Vector3 pos, Vector3 up, float radius, float near)
        {
            var ps = I._glow;
            var ep = new ParticleSystem.EmitParams();
            float a = Mathf.Lerp(1f, 0.5f, near);
            // a billowing fireball a good deal bigger than the crater (one crater-wide puff read as a glow)
            for (int k = 0; k < 6; k++)
            {
                float t = k / 5f;
                ep.position = pos + up * radius * (0.35f + 0.45f * t) + Random.insideUnitSphere * radius * 0.4f;
                ep.velocity = (up * 1.0f + Random.insideUnitSphere * 0.45f) * radius * 0.8f;
                ep.startSize = radius * Random.Range(1.1f, 1.6f) * Mathf.Lerp(1f, 0.6f, near);
                ep.startLifetime = Random.Range(0.6f, 0.95f);
                ep.startColor = Color.Lerp(new Color(1f, 0.8f, 0.42f, 0.8f * a), new Color(1f, 0.36f, 0.12f, 0.65f * a), t);
                ps.Emit(ep, 1);
            }
            // hot shards fanning out: stretched streaks, so the burst has direction and speed in a still
            ps = I._streakSparks;
            int sparks = Mathf.RoundToInt(Mathf.Clamp(radius * 9f, 16f, 40f) * Core.GraphicsTier.ParticleScale * Mathf.Lerp(1f, 0.4f, near));
            for (int k = 0; k < sparks; k++)
            {
                var dir = (up * 0.9f + Random.insideUnitSphere).normalized;
                ep.position = pos + up * radius * 0.3f;
                ep.velocity = dir * Random.Range(9f, 20f) * Mathf.Sqrt(Mathf.Max(0.5f, radius / 2.5f));
                ep.startSize = Random.Range(0.12f, 0.2f);
                ep.startLifetime = Random.Range(0.4f, 0.75f);
                ep.startColor = new Color(1f, Random.Range(0.7f, 0.92f), 0.45f, 1f);
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A strike's spray of white-hot shards, thrown off the face along <paramref name="normal"/>.</summary>
        public static void HotStreaks(Vector3 pos, Vector3 normal, int count, float speed, float size = 0.07f)
        {
            Telemetry.Count("fx");
            var ps = I._streakSparks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var dir = (normal + Random.insideUnitSphere * 0.85f).normalized;
                ep.position = pos + dir * 0.05f;
                ep.velocity = dir * speed * Random.Range(0.55f, 1f);
                ep.startSize = size * Random.Range(0.75f, 1.25f);
                ep.startLifetime = Random.Range(0.16f, 0.3f);
                ep.startColor = new Color(1f, Random.Range(0.78f, 0.95f), 0.58f, 1f);
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A rising smoke puff (a crash site's plume): drifts up along <paramref name="up"/>.</summary>
        public static void Smoke(Vector3 pos, Vector3 up, Color color, float size, float life, float rise)
        {
            var ps = I._puffs;
            var ep = new ParticleSystem.EmitParams
            {
                position = pos + Random.insideUnitSphere * 0.3f,
                velocity = up * rise * Random.Range(0.75f, 1.2f) + Random.insideUnitSphere * 0.35f,
                startSize = size * Random.Range(0.8f, 1.25f),
                startLifetime = life * Random.Range(0.8f, 1.2f),
                startColor = color,
            };
            ps.Emit(ep, 1);
        }

        /// <summary>A rock mesh for props elsewhere (the chunks the Grumble sheds).</summary>
        public static Mesh SharedRock(int i) => I._chips[Mathf.Abs(i) % I._chips.Length];

        /// <summary>A handful of big rocks lobbed out of a blast: they arc, tumble, bounce and settle.</summary>
        public static void Boulders(Vector3 pos, Vector3 up, Color32 color, int count, float radius)
        {
            Telemetry.Count("fx");
            var ps = I._boulders;
            count = Mathf.Max(2, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            color.a = 0;
            for (int k = 0; k < count; k++)
            {
                var dir = (up * 1.3f + Random.insideUnitSphere).normalized;
                ep.position = pos + dir * radius * 0.4f;
                ep.velocity = dir * Random.Range(5f, 9f) * Mathf.Sqrt(radius / 2.5f);
                ep.startSize = Random.Range(0.45f, 0.95f) * Mathf.Clamp(radius / 2.5f, 0.8f, 1.6f);
                ep.startLifetime = Random.Range(1.8f, 2.6f);
                var c = color; float shade = Random.Range(0.75f, 1f);
                c.r = (byte)(c.r * shade); c.g = (byte)(c.g * shade); c.b = (byte)(c.b * shade);
                ep.startColor = c;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A flat ring of dust racing outward along the ground (shockwaves, scanner pulses).</summary>
        public static void Ring(Vector3 pos, Vector3 up, float radius, Color color, int count)
        {
            Telemetry.Count("fx");
            var ps = I._puffs;
            count = Mathf.Max(6, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var t = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(up, t);
            var ep = new ParticleSystem.EmitParams();
            float life = 0.55f;
            for (int k = 0; k < count; k++)
            {
                float a = (k + Random.value * 0.5f) / count * Mathf.PI * 2f;
                var d = t * Mathf.Cos(a) + b * Mathf.Sin(a);
                ep.position = pos + up * 0.3f + d * radius * 0.15f;
                ep.velocity = d * radius / life + up * 0.4f;
                ep.startSize = Mathf.Clamp(radius * 0.28f, 0.5f, 2.4f) * Random.Range(0.8f, 1.2f);
                ep.startLifetime = life * Random.Range(0.85f, 1.15f);
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Raised after every blast (poppers, cannons): the Grumble flinches, the camera shakes.</summary>
        public static event System.Action<Vector3, float> Blasted;

        /// <summary>A short additive glow (muzzle flashes, impacts, crits).</summary>
        public static void Flash(Vector3 pos, Color color, float size, float life)
        {
            Telemetry.Count("fx");
            var ep = new ParticleSystem.EmitParams { position = pos, velocity = Vector3.zero, startSize = size, startLifetime = life, startColor = color };
            I._glow.Emit(ep, 1);
        }

        /// <summary>A glowing line from a to b that travels over dur seconds, then calls done.</summary>
        public static void Shot(Vector3 a, Vector3 b, Color c, float dur, float width, System.Action done)
        {
            Telemetry.Count("fx");
            var s = I.GetStreak();
            s.a = a; s.b = b; s.t = 0; s.dur = Mathf.Max(0.02f, dur); s.done = done; s.c = c;
            s.lr.startWidth = width; s.lr.endWidth = width * 0.4f;
            s.lr.startColor = c; s.lr.endColor = new Color(c.r, c.g, c.b, 0f);
            s.lr.enabled = true;
            s.lr.SetPosition(0, a); s.lr.SetPosition(1, a);
        }

        /// <summary>A falling pebble: a glowing toon rock with a hot streak and a puffing smoke trail.</summary>
        public static void Meteor(Vector3 a, Vector3 b, Color c, float dur, float size, System.Action done)
        {
            // the streak stays slim however big the rock (a 1.8 m wide line passing the lens was "a yellow smear")
            Shot(a, b, c, dur, Mathf.Min(size * 0.55f, 0.6f), done);
            var s = I._streaks[I._lastStreak];
            s.head = I.GetRock(c);
            s.head.localScale = Vector3.one * size;
            s.head.position = a;
            s.head.rotation = Random.rotationUniform;
            s.head.gameObject.SetActive(true);
            s.smoke = 0f;
        }

        Transform GetRock(Color c)
        {
            foreach (var r in _rocks) if (!r.gameObject.activeSelf) return r;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.name = "Pebble";
            go.transform.SetParent(transform, false);
            var mf = go.GetComponent<MeshFilter>();
            mf.sharedMesh = PebbleMesh();
            var mr = go.GetComponent<MeshRenderer>();
            // (its own copy: dissolves at the lens like the other loose rocks, never a flat slab across the view)
            var pm = new Material(Mats.Toon(new Color(0.62f, 0.5f, 0.44f), new Color(1f, 0.45f, 0.18f) * 0.9f)) { name = "Pebble" };
            pm.SetFloat("_NearFade", 4f);
            pm.SetFloat("_NearShrink", 2f);
            mr.sharedMaterial = pm;
            mr.shadowCastingMode = ShadowCastingMode.On;
            _rocks.Add(go.transform);
            return go.transform;
        }

        static Mesh _pebbleMesh;
        static Mesh PebbleMesh()
        {
            if (_pebbleMesh) return _pebbleMesh;
            // a lumpy faceted rock: an octahedron with jittered, flat-shaded faces
            var rng = new System.Random(11);
            Vector3[] v = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            for (int i = 0; i < v.Length; i++) v[i] *= 0.8f + (float)rng.NextDouble() * 0.45f;
            int[] f = { 0, 4, 3, 0, 3, 5, 0, 5, 2, 0, 2, 4, 1, 3, 4, 1, 5, 3, 1, 2, 5, 1, 4, 2 };
            var verts = new Vector3[f.Length]; var tris = new int[f.Length];
            for (int i = 0; i < f.Length; i++) { verts[i] = v[f[i]] * 0.5f; tris[i] = i; }
            _pebbleMesh = new Mesh { name = "Pebble", vertices = verts, triangles = tris };
            _pebbleMesh.RecalculateNormals();
            _pebbleMesh.RecalculateBounds();
            return _pebbleMesh;
        }

        int _lastStreak;

        Streak GetStreak()
        {
            for (int i = 0; i < _streaks.Count; i++) if (!_streaks[i].lr.enabled) { _lastStreak = i; _streaks[i].head = null; return _streaks[i]; }
            _lastStreak = _streaks.Count;
            var go = new GameObject("Streak");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.sharedMaterial = Mats.FxLine;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 2;
            var st = new Streak { lr = lr };
            _streaks.Add(st);
            return st;
        }

        // ── landing markers: a bright ring on the ground that tightens onto the spot as something falls toward it ──
        class MarkerFx { public GameObject go; public MeshRenderer mr; public float t, dur, radius; public Color c; public bool active; }
        readonly List<MarkerFx> _markers = new List<MarkerFx>();
        static Mesh _ringMesh;
        Material _markerMat;

        /// <summary>
        /// A target ring that closes in on <paramref name="pos"/> over <paramref name="dur"/> seconds and brightens
        /// as it goes: where a pebble will land, read before it arrives (a soft red glow read as a blur).
        /// </summary>
        public static void Marker(Vector3 pos, Vector3 normal, float radius, Color color, float dur)
        {
            Telemetry.Count("fx");
            var f = I.GetMarker();
            f.go.transform.SetPositionAndRotation(pos + normal * 0.12f, Quaternion.LookRotation(normal) );
            f.t = 0f; f.dur = Mathf.Max(0.1f, dur); f.radius = radius; f.c = color; f.active = true;
            f.go.SetActive(true);
            I.StepMarker(f, 0f);
        }

        MarkerFx GetMarker()
        {
            foreach (var m in _markers) if (!m.active) return m;
            if (_ringMesh == null)
            {
                var radii = new[] { 0.5f, 0.62f, 0.7f, 0.76f, 0.8f, 0.84f, 0.88f, 0.94f, 1f };
                _ringMesh = SunBillboard.RadialMesh("TargetRing", radii, 40, r =>
                {
                    // a crisp bright band at 0.8 with a soft inner haze: reads as a ring, not a blob
                    float band = Mathf.Exp(-Mathf.Pow((r - 0.8f) / 0.05f, 2f));
                    float haze = Mathf.SmoothStep(0.45f, 0.8f, r) * (1f - Mathf.SmoothStep(0.8f, 1f, r)) * 0.25f;
                    return new Color(1f, 1f, 1f, Mathf.Clamp01(band + haze));
                });
            }
            if (_markerMat == null) { _markerMat = SunBillboard.Additive(null); _markerMat.renderQueue = 3004; }
            var go = new GameObject("Marker");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _ringMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _markerMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var f = new MarkerFx { go = go, mr = mr };
            _markers.Add(f);
            return f;
        }

        void StepMarker(MarkerFx f, float dt)
        {
            f.t += dt;
            float k = Mathf.Clamp01(f.t / f.dur);
            if (k >= 1f) { f.active = false; f.go.SetActive(false); return; }
            f.go.transform.localScale = Vector3.one * f.radius * 2f * Mathf.Lerp(1.7f, 0.55f, k * k);
            f.go.transform.Rotate(0f, 0f, 90f * dt, Space.Self);
            _waveMpb ??= new MaterialPropertyBlock();
            var c = f.c; c.a *= Mathf.Lerp(0.35f, 1f, k) * Mathf.Clamp01(f.t * 8f);
            _waveMpb.SetColor("_Tint", c);
            _waveMpb.SetFloat("_Boost", 2.4f);
            f.mr.SetPropertyBlock(_waveMpb);
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("FX.Update");
            float dt = Time.deltaTime;
            for (int i = 0; i < _waves.Count; i++) if (_waves[i].active) StepWave(_waves[i], Time.unscaledDeltaTime);
            for (int i = 0; i < _markers.Count; i++) if (_markers[i].active) StepMarker(_markers[i], dt);
            StepPulses(Time.unscaledDeltaTime);
            StepScars();
            foreach (var s in _streaks)
            {
                if (!s.lr.enabled) continue;
                s.t += dt;
                float k = Mathf.Clamp01(s.t / s.dur);
                var head = Vector3.Lerp(s.a, s.b, k);
                var tail = Vector3.Lerp(s.a, s.b, Mathf.Max(0, k - 0.35f));
                // a falling rock trails a short fiery tail, not a beam from the top of the sky (a 20 m line read as
                // "yellow laser columns" and the rock at its foot went unnoticed: "no pebbles in frame", eval14)
                if (s.head)
                {
                    var back = tail - head; float bl = back.magnitude, cap = s.head.localScale.x * 5f + 2f;
                    if (bl > cap) tail = head + back * (cap / bl);
                }
                s.lr.SetPosition(0, head);
                s.lr.SetPosition(1, tail);
                if (s.head)
                {
                    s.head.position = head;
                    s.head.Rotate(220f * dt, 140f * dt, 0f, Space.Self);
                    s.smoke -= dt;
                    if (s.smoke <= 0f)
                    {
                        s.smoke = 0.06f;
                        Puff(head, new Color(0.85f, 0.78f, 0.74f, 0.5f), 1, 0.1f, 0.3f, 0.55f, 0.7f);
                        // the rock burns as it falls: a hot halo round the head
                        Flash(head, new Color(1f, 0.6f, 0.28f, 0.7f), s.head.localScale.x * 2.2f, 0.12f);
                    }
                }
                if (k >= 1f)
                {
                    s.lr.enabled = false;
                    if (s.head) { s.head.gameObject.SetActive(false); s.head = null; }
                    var d = s.done; s.done = null;
                    d?.Invoke();
                }
            }
        }
    }
}

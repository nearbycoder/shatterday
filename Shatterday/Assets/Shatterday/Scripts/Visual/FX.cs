using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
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
    public partial class FX : MonoBehaviour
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

        ParticleSystem _debris, _sparks, _puffs, _glow, _gems, _boulders, _digChunks, _streakSparks, _dust, _shards, _smoke;
        readonly List<Streak> _streaks = new List<Streak>();
        Mesh[] _chips;
        ParticleSystemForceField _pull;
        Camera _cam;

        class Streak
        {
            public LineRenderer lr; public Vector3 a, b; public float t, dur, smoke; public System.Action done; public Color c; public Transform head; public bool hold;
            // pass 101: 0 a falling pebble, 1 a cannon shell; where the trail last left a puff
            public int kind; public Vector3 trailAt; public bool trailFire;
        }
        readonly List<Transform> _rocks = new List<Transform>();

        void Awake()
        {
            _i = this;
            for (int k = 0; k < ScarCount; k++) _scarT[k] = -999f;
            Shader.SetGlobalVectorArray(DigScarId, _scar);      // fixes the arrays' size for the shader
            Shader.SetGlobalVectorArray(DigScarSId, _scarS);
            ClearMarks();                                        // (fixes the scorch arrays' size too)
            _chips = new[] { RockChip(11), RockChip(23), RockChip(37) };
            // chips flying at the lens shrink into their own centre before they turn into frame-filling slabs (they
            // used to dissolve in a screen-door dither, which read as "checker quads" and "dark dithered blocks",
            // eval16/eval17; ShrinkStreams hands the shader each particle's centre and size)
            var chipMat = new Material(Mats.ParticleVertex) { name = "Debris (near shrink)" };
            chipMat.SetFloat("_NearFade", 1.8f);
            chipMat.SetFloat("_NearShrink", 1f);
            // lit like the rock round it: sky fill, the full lamp and the dig glow (pass 83: in shade the chips had only
            // the sun and a third of the lamp, and rendered near-black beside the tool, eval18)
            chipMat.SetFloat("_Debris", 1f);
            // particle colours arrive already linear: the shader converted them a second time, and every chip came out
            // in its rock colour squared (mid-tone rock near-black). This, more than the lighting, was eval18's black debris.
            chipMat.SetFloat("_LinearVertexColor", 1f);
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

            // rock dust: a puff in the rock's colour that billows out, slows and hangs for a second or so, so a hit still
            // shows in a still taken half a second later (a 0.7 s puff that shrank as it went never landed in the film)
            _dust = MakeSystem("Dust", Mats.ParticleSoft, false, 260);
            var dsol = _dust.sizeOverLifetime;
            dsol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.35f), new Keyframe(0.25f, 0.85f), new Keyframe(1, 1.3f)));
            var dcol = _dust.colorOverLifetime;
            dcol.enabled = true;
            var dg = new Gradient();
            dg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0f, 1f) });
            dcol.color = dg;
            var dlv = _dust.limitVelocityOverLifetime;
            dlv.enabled = true; dlv.limit = 100f; dlv.dampen = 0f; dlv.drag = 2.6f;
            dlv.multiplyDragByParticleSize = false; dlv.multiplyDragByParticleVelocity = false;
            // dark smoke that rolls up out of a blast: a dark mass behind the fire, so the blast has layers and not one
            // soft orange glow (eval18 07a_popper_blast)
            _smoke = MakeSystem("Smoke", Mats.ParticleSoft, false, 120);
            var smsol = _smoke.sizeOverLifetime;
            smsol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.4f), new Keyframe(0.3f, 0.9f), new Keyframe(1, 1.45f)));
            var smcol = _smoke.colorOverLifetime;
            smcol.enabled = true;
            smcol.color = dg;
            var smlv = _smoke.limitVelocityOverLifetime;
            smlv.enabled = true; smlv.limit = 100f; smlv.dampen = 0f; smlv.drag = 1.4f;
            smlv.multiplyDragByParticleSize = false; smlv.multiplyDragByParticleVelocity = false;
            // ore shards: a vein breaking open throws glowing splinters of crystal in its own colour; they burst out,
            // air-brake and fall back (pooled, gem mesh, the debris pull)
            var shardMat = new Material(gemMat) { name = "Shards (near shrink)" };
            shardMat.SetFloat("_LinearVertexColor", 1f);
            shardMat.SetFloat("_VertexEmission", 1.7f);
            _shards = MakeSystem("Shards", shardMat, true, 240);
            ShrinkStreams(_shards);
            _shards.GetComponent<ParticleSystemRenderer>().SetMeshes(new[] { GemMesh() });
            var shext = _shards.externalForces;
            shext.enabled = true;
            shext.influenceFilter = ParticleSystemGameObjectFilter.List;
            shext.AddInfluence(_pull);
            // rubble that bounces and settles, toon dust puffs, impact stars, landing shadows (pass 95, FXImpact.cs)
            AwakeImpact(chipMat);
            // drawn cartoon smoke, dust and fire, crisp sparks (pass 101, FXToon.cs)
            AwakeToon();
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
        // The rock round a recent bite keeps a darker hollow for a few seconds, and a hot heart that cools to a red
        // ember over a second (Toon: DigScars, _DigScar / _DigScarS), so every hit leaves a mark on the face that a
        // still taken a moment later still shows (eval18: "none of that lands in the frames"). Noise hairlines round
        // the rim were tried and dropped: wherever bites clustered they netted the ground in dark veins. A pale lip at
        // the rim was tried twice and dropped: recent rims stacked into "ring smears" (eval12/13, pass 83).
        public const int ScarCount = 12;
        // (the hot heart is brief, 0.6 s: at 1.1 s two or three cooling embers sat on the wall in most stills of a dig and
        // read as "a blurry orange glow", eval19 d1_s020; pass 95's stones, puffs and stars carry the hit now)
        public const float ScarLife = 3.5f, ScarHot = 0.6f;
        static readonly int DigScarId = Shader.PropertyToID("_DigScar"), DigScarSId = Shader.PropertyToID("_DigScarS");
        // the strongest new-bite flare (0 = none): the Toon shader skips its 12-scar loop on every terrain pixel when 0
        static readonly int DigFlareOnId = Shader.PropertyToID("_DigFlareOn");
        // a sphere round every live scar: terrain pixels outside it skip the loop
        static readonly int DigScarBoundId = Shader.PropertyToID("_DigScarBound");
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
            i.ClearMarks();
        }

        void StepScars()
        {
            if (!_scarsLive) return;
            bool any = false;
            float flare = 0f;
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            for (int k = 0; k < ScarCount; k++)
            {
                if (_scar[k].w <= 0f) { _scarS[k].x = 0f; continue; }
                float age = Time.time - _scarT[k];
                float st = Mathf.Clamp01((ScarLife - age) / (ScarLife * 0.7f));
                if (st <= 0f) { _scar[k] = Vector4.zero; _scarS[k].x = 0f; _scarS[k].y = 0f; continue; }
                // fresh: holds, then eases out over the last 70% of its life; hot: a flare for the first beat
                _scarS[k].x = st * st * (3f - 2f * st);
                _scarS[k].y = Mathf.Clamp01(1f - age / ScarHot);
                flare = Mathf.Max(flare, _scarS[k].x);
                any = true;
                var c = (Vector3)_scar[k]; float r = _scar[k].w + 0.3f;   // (the shader reads a scar out to w + 0.3)
                lo = Vector3.Min(lo, c - new Vector3(r, r, r)); hi = Vector3.Max(hi, c + new Vector3(r, r, r));
            }
            Shader.SetGlobalVectorArray(DigScarId, _scar);
            Shader.SetGlobalVectorArray(DigScarSId, _scarS);
            Shader.SetGlobalFloat(DigFlareOnId, flare);
            if (any) { var mid = (lo + hi) * 0.5f; Shader.SetGlobalVector(DigScarBoundId, new Vector4(mid.x, mid.y, mid.z, (hi - mid).magnitude)); }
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
                ep.startColor = Shade(color, Random.Range(0.86f, 1.06f));
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A chip's colour: the rock's own, a touch lighter or darker per stone.</summary>
        static Color32 Shade(Color32 c, float k)
            => new Color32((byte)Mathf.Clamp(c.r * k, 0, 255), (byte)Mathf.Clamp(c.g * k, 0, 255), (byte)Mathf.Clamp(c.b * k, 0, 255), 0);

        /// <summary>
        /// The rock's colour as the mesher painted it at <paramref name="p"/> (its province tint and wear included), from
        /// the nearest surface cell of the latest remesh; <paramref name="fallback"/> where there is none. Chips took the
        /// bare palette colour, a shade or two darker than the face they flew from.
        /// </summary>
        public static Color32 RockTint(VoxelWorld w, Vector3 p, Color32 fallback) => RockTint(w, p, fallback, out _);

        /// <param name="ao">that cell's baked openness, as the terrain shader lights it (open ground about 1, a crease
        /// 0.6, a tunnel 0.2); 1 where there is no cell</param>
        public static Color32 RockTint(VoxelWorld w, Vector3 p, Color32 fallback, out float ao)
        {
            ao = 1f;
            if (w == null || !w.IsReady || w.Chunks == null) return fallback;
            var v = w.WorldToVoxel(p);
            int bx = Mathf.FloorToInt(v.x), by = Mathf.FloorToInt(v.y), bz = Mathf.FloorToInt(v.z);
            int cpa = w.chunksPerAxis, size = w.Size;
            const int CS = VoxelWorld.ChunkSize, CN = SurfaceNetsJob.CN;
            float best = float.MaxValue; var col = fallback; bool found = false;
            var chunks = w.Chunks;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = bx + dx, y = by + dy, z = bz + dz;     // the cell's cube starts at this voxel
                if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) continue;
                int ccx = x / CS, ccy = y / CS, ccz = z / CS;
                int chi = (ccz * cpa + ccy) * cpa + ccx;
                if (chi < 0 || chi >= chunks.Count) continue;
                var ch = chunks[chi];
                if (!ch || !ch.CellValid.IsCreated || !ch.CellColors.IsCreated) continue;
                int ci = ((z - ccz * CS + 1) * CN + (y - ccy * CS + 1)) * CN + (x - ccx * CS + 1);
                if (ci < 0 || ci >= ch.CellValid.Length || ch.CellValid[ci] == 0) continue;
                float d = (new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - v).sqrMagnitude;
                if (d < best) { best = d; col = ch.CellColors[ci]; found = true; ao = ch.CellAO.IsCreated ? ch.CellAO[ci] : 1f; }
            }
            if (found) col.a = 0;
            return col;
        }

        /// <summary>Rock dust that billows out of a hit, slows and hangs a moment (alpha-blended, unlit, rock-tinted).</summary>
        public static void Dust(Vector3 pos, Vector3 normal, Color color, int count, float size, float life, float speed = 1.2f)
        {
            if (I.ToonReady)
            {
                // drawn dust (pass 101): the soft haze was a blur behind the billows. The colour arrives lit.
                var dc = color; dc.a = 1f;
                ToonPuffs(pos, normal, dc, Mathf.Max(1, Mathf.CeilToInt(count * 0.6f)), size * 1.25f, speed, life * 0.9f, 0.75f, false, false);
                return;
            }
            Telemetry.Count("fx");
            var ps = I._dust;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = I.Cam;
            // a cloud between the lens and Pip turns the hero into a ghost: thinner and smaller close to the lens
            float near = cam ? Mathf.InverseLerp(4.5f, 1.8f, Vector3.Distance(cam.transform.position, pos)) : 0f;
            color.a *= Mathf.Lerp(1f, 0.35f, near);
            size *= Mathf.Lerp(1f, 0.6f, near);
            // the soft-particle shader decodes vertex colours from sRGB a second time (they arrive linear), which squares
            // them: a tan dust came out a saturated orange-brown. Hand it the colour pre-encoded so it shows as given.
            var shown = color.gamma;
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var dir = (normal * 0.9f + Random.insideUnitSphere * 0.75f).normalized;
                ep.position = pos + dir * Random.Range(0.05f, 0.3f);
                ep.velocity = dir * speed * Random.Range(0.5f, 1.2f);
                ep.startSize = size * Random.Range(0.75f, 1.25f);
                ep.startLifetime = life * Random.Range(0.8f, 1.2f);
                ep.startColor = shown;
                ep.rotation = Random.Range(0f, 360f);
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Glowing crystal splinters thrown out of a breaking vein (or a geode) in its own colour.</summary>
        public static void Shards(Vector3 pos, Vector3 normal, Color32 color, int count, float speed, float size, float spread = 0.8f)
        {
            Telemetry.Count("fx");
            var ps = I._shards;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = I.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + normal * 1000f;
            var ep = new ParticleSystem.EmitParams();
            color.a = (byte)Mathf.Max((int)color.a, 150);
            for (int k = 0; k < count; k++)
            {
                var dir = (normal + Random.insideUnitSphere * spread).normalized;
                var p = pos + dir * 0.15f;
                if ((camPos - p).sqrMagnitude < 1.6f * 1.6f) continue;
                ep.position = p;
                ep.velocity = dir * speed * Random.Range(0.5f, 1.15f);
                ep.startSize = size * Random.Range(0.7f, 1.3f);
                ep.startLifetime = Random.Range(0.7f, 1.15f);
                ep.startColor = color;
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
            ClearMarks();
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
                // the rock's own colour, a stone lighter or darker. (0.5-0.82 on top of an already dark palette colour,
                // lit by a third of the lamp, made near-black chips: eval18. Pale chips are lit now, not flat white.)
                ep.startColor = Shade(color, Random.Range(0.84f, 1.08f));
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

        /// <summary>
        /// Fine grit sprayed off a turning bit: small lit chips thrown out of the face in a cone and swept round the axis,
        /// so a drill's bite reads as a grinding spiral (the pick's chips burst straight out; the hammer's are big).
        /// </summary>
        public static void Grit(Vector3 pos, Vector3 axis, Color32 color, int count, float speed, float swirl, float size)
        {
            Telemetry.Count("fx");
            var ps = I._debris;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = I.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + axis * 1000f;
            var t = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(axis, t);
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                float a = Random.value * Mathf.PI * 2f;
                var radial = t * Mathf.Cos(a) + b * Mathf.Sin(a);
                var p = pos + radial * 0.18f;
                if ((camPos - p).sqrMagnitude < 1.6f * 1.6f) continue;
                ep.position = p;
                ep.velocity = axis * speed * Random.Range(0.45f, 0.9f) + radial * speed * Random.Range(0.3f, 0.7f) + Vector3.Cross(axis, radial) * swirl;
                ep.startSize = size * Random.Range(0.6f, 1.3f);
                ep.startLifetime = Random.Range(0.5f, 0.9f);
                ep.startColor = Shade(color, Random.Range(0.84f, 1.08f));
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Soft round puffs: blasts, landing dust, jetpack.</summary>
        public static void Puff(Vector3 pos, Color color, int count, float radius, float speed, float size = 0.8f, float life = 0.9f)
        {
            if (I.ToonReady && I._hasCenter && size < 2.8f)
            {
                // drawn puffs in a shift (pass 101); the hub's and the ending's big ones stay soft. A warm colour is a
                // thruster's or a fuse's flame, the rest dust (they were drawn squared: keep that tone)
                bool fire = IsFire(color);
                var pc = Squared(color); pc.a = 1f;
                if (fire) ToonFire(pos, Random.onUnitSphere, size * 1.2f, count, speed * 0.6f, life * 1.1f, Lit(new Color(0.42f, 0.38f, 0.42f), SpotLight(pos)));
                else ToonPuffs(pos, Random.onUnitSphere, pc, count, size * 1.2f, speed * 0.6f, life * 1.15f, 1.6f);
                return;
            }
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

        /// <summary>
        /// A layered blast (pass 83): a white-hot flash, a crisp shock ring racing out, a short fireball with dark smoke
        /// rolling up behind it, chunky lit rock in the ground's colour (chips and bouncing boulders), a rock-dust
        /// cloud that hangs, and the shockwave light sweeping the ground. Each layer has its own colour and timing, so
        /// a still shows a blast and not "a soft orange glow blob" (eval18 07a_popper_blast).
        /// </summary>
        public static void Blast(Vector3 pos, Vector3 up, float radius, Color32 rock)
        {
            TestProbe(true);   // (-fx-shots only)
            var cam = I.Cam;
            float camDist = cam ? Vector3.Distance(cam.transform.position, pos) : 100f;
            // close to the lens a blast is mostly dust in your face: thin the dust and the glare, keep the rocks
            float near = Mathf.InverseLerp(radius * 5f, radius * 1.5f, camDist);
            EmitChips(pos, up, rock, Mathf.Clamp((int)(radius * 12), 12, 100), radius * 2.4f, Mathf.Min(0.27f + radius * 0.035f, MaxBlastChip));
            Boulders(pos, up, rock, Mathf.Clamp(Mathf.RoundToInt(radius * 2.6f), 5, 16), radius);
            Color rc = rock;
            // rock dust: the ground's own colour a touch paler, billowing out and hanging a second and a half (Dust shows
            // it as given; the ring below goes through the old squaring path, so it keeps its own pale lift)
            var dust = Color.Lerp(rc, new Color(0.93f, 0.89f, 0.84f), 0.15f); dust.a = Mathf.Lerp(0.7f, 0.25f, near);
            if (I.ToonReady) { var dl = SpotLight(pos + up * radius * 0.5f); dust = new Color(dust.r * dl.r, dust.g * dl.g, dust.b * dl.b, dust.a); }
            Dust(pos + up * radius * 0.25f, up, dust, Mathf.RoundToInt(Mathf.Clamp(radius * 3f, 6f, 30f) * Mathf.Lerp(1f, 0.35f, near)), radius * 0.75f, 1.6f, radius * 1.3f);
            var rd = Color.Lerp(rc, new Color(0.93f, 0.89f, 0.84f), 0.45f);
            Ring(pos, up, radius * 2.2f, new Color(rd.r, rd.g, rd.b, Mathf.Lerp(0.6f, 0.3f, near)), Mathf.Clamp((int)(radius * 8), 12, 36));
            if (!Reduced)
            {
                // the shock: a crisp white ring racing out across the ground, and the hot light sweeping the rock
                ShockRing(pos + up * 0.25f, up, radius * 0.6f, radius * 4.2f, new Color(1f, 0.93f, 0.8f, Mathf.Lerp(1f, 0.5f, near)), 0.5f);
                ShockRing(pos + up * 0.4f, up, radius * 0.4f, radius * 2.6f, new Color(1f, 0.6f, 0.3f, Mathf.Lerp(0.8f, 0.4f, near)), 0.75f);
                // (a faint band now: at full strength its glow was most of the "soft orange blob", eval18)
                Wave(pos, up, radius * 3.8f, new Color(1f, 0.78f, 0.55f, Mathf.Lerp(0.2f, 0.08f, near)), 0.6f, Mathf.Max(0.9f, radius * 0.35f));
                BlastPulse(pos, radius * 4.5f, new Color(1f, 0.55f, 0.25f), 0.8f);   // (strength set in BlastPulse)
                // a white-hot core, over in a tenth of a second, inside a wider warm flash
                Flash(pos + up * radius * 0.4f, new Color(1f, 0.97f, 0.9f, Mathf.Lerp(1f, 0.5f, near)), radius * Mathf.Lerp(0.9f, 0.6f, near), 0.1f);
                Flash(pos + up * radius * 0.4f, new Color(1f, 0.62f, 0.25f, Mathf.Lerp(0.8f, 0.35f, near)), radius * Mathf.Lerp(1.6f, 0.9f, near), 0.2f);
                Fireball(pos, up, radius, near);
            }
            DigScar(pos, radius * 0.9f);       // a blast crater gets the fresh mark too
            ImpactMark(pos, up, radius * 1.05f, 5f);   // and a scorch with cracks running out of it (pass 101)
            Blasted?.Invoke(pos, radius);
        }

        /// <summary>
        /// A blast's fireball, the dark smoke rolling up behind it and a spray of hot sparks. The flash is over in a tenth
        /// of a second; these hang around for half a second or more, so a blast reads as fire and smoke in a still.
        /// </summary>
        static void Fireball(Vector3 pos, Vector3 up, float radius, float near)
        {
            var ps = I._glow;
            var ep = new ParticleSystem.EmitParams();
            if (I.ToonReady)
            {
                // drawn fire (pass 101): flame puffs that burn down to glowing hearts in dark smoke as they roll up, and
                // a dark drawn cloud behind them, so a blast is a cartoon explosion and not "a soft orange glow blob"
                var sl = SpotLight(pos + up * radius * 0.6f);
                var smoke = new Color(0.4f * sl.r, 0.36f * sl.g, 0.4f * sl.b, 1f);
                ToonFire(pos + up * radius * 0.3f, up, radius * 1.05f, Mathf.RoundToInt(Mathf.Clamp(radius * 2.4f, 4f, 11f)), radius * 1.3f, 1.6f, smoke);
                ToonPuffs(pos + up * radius * 0.7f, up, smoke, Mathf.RoundToInt(Mathf.Clamp(radius * 1.6f, 3f, 10f) * Mathf.Lerp(1f, 0.5f, near)),
                    radius * 1.1f, radius * 0.7f, 2.2f, 0.9f, false, false, true);
                // one white-hot core flash under it all, over in a tenth of a second
                ep.position = pos + up * radius * 0.4f; ep.velocity = Vector3.zero;
                ep.startSize = radius * 1.2f * Mathf.Lerp(1f, 0.6f, near); ep.startLifetime = 0.12f;
                ep.startColor = new Color(1f, 0.9f, 0.7f, 0.8f * Mathf.Lerp(1f, 0.5f, near));
                ps.Emit(ep, 1);
                HotStreaks(pos + up * radius * 0.3f, up, Mathf.RoundToInt(Mathf.Clamp(radius * 9f, 16f, 40f) * Mathf.Lerp(1f, 0.4f, near)),
                    14f * Mathf.Sqrt(Mathf.Max(0.5f, radius / 2.5f)), 0.16f);
                return;
            }
            float a = Mathf.Lerp(1f, 0.5f, near);
            // a tight, hot fireball (six crater-wide glow puffs piled into one soft orange blob, eval18)
            for (int k = 0; k < 4; k++)
            {
                float t = k / 3f;
                ep.position = pos + up * radius * (0.3f + 0.4f * t) + Random.insideUnitSphere * radius * 0.3f;
                ep.velocity = (up * 1.0f + Random.insideUnitSphere * 0.45f) * radius * 0.9f;
                ep.startSize = radius * Random.Range(0.7f, 1.0f) * Mathf.Lerp(1f, 0.6f, near);
                ep.startLifetime = Random.Range(0.4f, 0.6f);
                ep.startColor = Color.Lerp(new Color(1f, 0.85f, 0.5f, 0.85f * a), new Color(1f, 0.38f, 0.1f, 0.7f * a), t);
                ps.Emit(ep, 1);
            }
            // dark smoke billowing up behind the fire: a dark mass gives the bright layers something to stand against
            ps = I._smoke;
            int puffs = Mathf.RoundToInt(Mathf.Clamp(radius * 2.2f, 5f, 16f) * Mathf.Lerp(1f, 0.4f, near) * Core.GraphicsTier.ParticleScale);
            for (int k = 0; k < puffs; k++)
            {
                var dir = (up * 1.2f + Random.insideUnitSphere).normalized;
                ep.position = pos + up * radius * 0.4f + dir * radius * Random.Range(0.1f, 0.5f);
                ep.velocity = dir * radius * Random.Range(0.9f, 1.8f) + up * radius * 0.4f;
                ep.startSize = radius * Random.Range(0.7f, 1.1f) * Mathf.Lerp(1f, 0.6f, near);
                ep.startLifetime = Random.Range(1.4f, 2.1f);
                float g = Random.Range(0.2f, 0.32f);
                // (.gamma: the FX shader linearises a particle colour Unity already made linear, so a dark grey
                // would come out black; this lands it on the grey meant)
                var sc = new Color(g * 1.05f, g * 0.95f, g * 1.1f).gamma; sc.a = Mathf.Lerp(0.75f, 0.3f, near);
                ep.startColor = sc;
                ps.Emit(ep, 1);
            }
            // hot shards fanning out: stretched streaks, so the burst has direction and speed in a still
            ps = I._streakSparks;
            int sparks = Mathf.RoundToInt(Mathf.Clamp(radius * 10f, 18f, 44f) * Core.GraphicsTier.ParticleScale * Mathf.Lerp(1f, 0.4f, near));
            for (int k = 0; k < sparks; k++)
            {
                var dir = (up * 0.9f + Random.insideUnitSphere).normalized;
                ep.position = pos + up * radius * 0.3f;
                ep.velocity = dir * Random.Range(9f, 20f) * Mathf.Sqrt(Mathf.Max(0.5f, radius / 2.5f));
                ep.startSize = Random.Range(0.12f, 0.22f);
                ep.startLifetime = Random.Range(0.45f, 0.85f);
                ep.startColor = new Color(1f, Random.Range(0.7f, 0.92f), 0.45f, 1f);
                ps.Emit(ep, 1);
            }
        }

        // ── shock rings: a crisp bright band (the target ring's mesh) racing outward, flat on the ground ──
        class ShockFx { public GameObject go; public MeshRenderer mr; public float t, dur, r0, r1; public Color c; public bool active; }
        readonly List<ShockFx> _shocks = new List<ShockFx>();

        /// <summary>A crisp ring that races out from r0 to r1 metres over dur seconds, flat across <paramref name="up"/>.</summary>
        public static void ShockRing(Vector3 pos, Vector3 up, float r0, float r1, Color color, float dur)
        {
            Telemetry.Count("fx");
            var i = I;
            ShockFx f = null;
            foreach (var x in i._shocks) if (!x.active) { f = x; break; }
            if (f == null)
            {
                i.EnsureRingMesh();
                var go = new GameObject("Shock");
                go.transform.SetParent(i.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _ringMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = i._markerMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                f = new ShockFx { go = go, mr = mr };
                i._shocks.Add(f);
            }
            f.go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(up.normalized));
            f.t = 0f; f.dur = Mathf.Max(0.05f, dur); f.r0 = r0; f.r1 = r1; f.c = color; f.active = true;
            f.go.SetActive(true);
            i.StepShock(f, 0f);
        }

        void StepShock(ShockFx f, float dt)
        {
            f.t += dt;
            float k = Mathf.Clamp01(f.t / f.dur);
            if (k >= 1f) { f.active = false; f.go.SetActive(false); return; }
            float ease = 1f - (1f - k) * (1f - k) * (1f - k);
            // (the mesh's bright band sits at 0.8 of its radius)
            f.go.transform.localScale = Vector3.one * Mathf.Lerp(f.r0, f.r1, ease) / 0.8f;
            _waveMpb ??= new MaterialPropertyBlock();
            var c = f.c; c.a *= (1f - k) * (1f - k) * Mathf.Clamp01(f.t * 30f);
            _waveMpb.SetColor("_Tint", c);
            _waveMpb.SetFloat("_Boost", 2.6f);
            f.mr.SetPropertyBlock(_waveMpb);
        }

        // ── light pillars: a beam of light standing over a jackpot for a few seconds ──
        /// <summary>A soft column of light from a to b that holds, then fades over dur seconds.</summary>
        public static void Pillar(Vector3 a, Vector3 b, Color c, float width, float dur)
        {
            Telemetry.Count("fx");
            var s = I.GetStreak();
            s.a = a; s.b = b; s.t = 0; s.dur = Mathf.Max(0.05f, dur); s.done = null; s.c = c; s.hold = true;
            s.lr.startWidth = width; s.lr.endWidth = width * 0.35f;
            s.lr.startColor = c; s.lr.endColor = new Color(c.r, c.g, c.b, 0f);
            s.lr.enabled = true;
            s.lr.SetPosition(0, a); s.lr.SetPosition(1, b);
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
            var i = I;
            if (i.ToonReady && i._hasCenter)
            {
                // a drawn puff that rises, billows and breaks up (pass 101). Warm colours are flame turning to smoke.
                var p = pos + Random.insideUnitSphere * 0.3f;
                var v = up * rise * Random.Range(0.75f, 1.2f) + Random.insideUnitSphere * 0.35f;
                if (IsFire(color))
                    i.EmitToon(i._toonFire, p, v, size * Random.Range(1.0f, 1.4f), life * Random.Range(0.9f, 1.25f), Lit(new Color(0.42f, 0.38f, 0.42f), SpotLight(pos)));
                else
                {
                    var c = Lit(Squared(color), SpotLight(pos)); c.a = 1f;
                    i.EmitToon(i._toonRise, p, v, size * Random.Range(1.05f, 1.45f), life * Random.Range(0.9f, 1.25f), c);
                }
                return;
            }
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
                ep.startColor = Shade(color, Random.Range(0.84f, 1.05f));
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A flat ring of dust racing outward along the ground (shockwaves, scanner pulses).</summary>
        public static void Ring(Vector3 pos, Vector3 up, float radius, Color color, int count)
        {
            if (I.ToonReady && I._hasCenter && radius < 30f)
            {
                // a drawn dust ring rolling out over the ground (pass 101); the ending's 60-90 m rings stay soft
                var rc = Squared(color); rc.a = 1f;
                ToonRing(pos + up * 0.2f, up, rc, Mathf.Clamp(Mathf.RoundToInt(count * 0.6f), 6, 20), Mathf.Clamp(radius * 0.34f, 0.6f, 2.6f), radius / 0.7f, 0.7f);
                return;
            }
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
            s.a = a; s.b = b; s.t = 0; s.dur = Mathf.Max(0.02f, dur); s.done = done; s.c = c; s.hold = false;
            s.lr.startWidth = width; s.lr.endWidth = width * 0.4f;
            s.lr.startColor = c; s.lr.endColor = new Color(c.r, c.g, c.b, 0f);
            s.lr.enabled = true;
            s.lr.SetPosition(0, a); s.lr.SetPosition(1, a);
        }

        /// <summary>A falling pebble: a glowing toon rock with a hot streak and a puffing smoke trail.</summary>
        public static void Meteor(Vector3 a, Vector3 b, Color c, float dur, float size, System.Action done)
        {
            // the streak stays slim however big the rock (a 1.8 m wide line passing the lens was "a yellow smear")
            TestProbe(false);
            // (thinner again under a drawn contrail, which carries the fall now: pass 101)
            Shot(a, b, c, dur, I.ToonReady ? Mathf.Min(size * 0.32f, 0.36f) : Mathf.Min(size * 0.55f, 0.6f), done);
            var s = I._streaks[I._lastStreak];
            s.head = I.GetRock(c);
            s.head.localScale = Vector3.one * size;
            s.head.position = a;
            s.head.rotation = Random.rotationUniform;
            s.head.gameObject.SetActive(true);
            s.smoke = 0f;
            s.trailAt = a;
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
            // (a lit rock with a warm glow, not a bright orange ball: at 0.9 it bloomed into a blob and no rock read)
            var pm = new Material(Mats.Toon(new Color(0.56f, 0.47f, 0.44f), new Color(1f, 0.45f, 0.18f) * 0.16f)) { name = "Pebble" };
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
            for (int i = 0; i < _streaks.Count; i++) if (!_streaks[i].lr.enabled) { _lastStreak = i; _streaks[i].head = null; _streaks[i].kind = 0; return _streaks[i]; }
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
            EnsureRingMesh();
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

        void EnsureRingMesh()
        {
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
        }

        void StepMarker(MarkerFx f, float dt)
        {
            f.t += dt;
            float k = Mathf.Clamp01(f.t / f.dur);
            if (k >= 1f) { f.active = false; f.go.SetActive(false); return; }
            // (closes from 1.25x, not 1.7x: a dozen 5 m rings swirling over the pit were eval19's "noisy orange rings")
            f.go.transform.localScale = Vector3.one * f.radius * 2f * Mathf.Lerp(1.25f, 0.55f, k * k);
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
            for (int i = 0; i < _shocks.Count; i++) if (_shocks[i].active) StepShock(_shocks[i], dt);
            StepPulses(Time.unscaledDeltaTime);
            StepScars();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            StepImpact(dt);
            StepMarks(dt);
            foreach (var s in _streaks)
            {
                if (!s.lr.enabled) continue;
                s.t += dt;
                float k = Mathf.Clamp01(s.t / s.dur);
                if (s.hold)
                {
                    // a standing beam: swells in, holds, fades out
                    float al = Mathf.Clamp01(s.t * 6f) * (1f - k * k);
                    var hc = s.c; hc.a *= al;
                    s.lr.startColor = hc; hc.a = 0f; s.lr.endColor = hc;
                    if (k >= 1f) { s.lr.enabled = false; s.hold = false; }
                    continue;
                }
                var head = Vector3.Lerp(s.a, s.b, k);
                var tail = Vector3.Lerp(s.a, s.b, Mathf.Max(0, k - 0.35f));
                // a falling rock trails a short fiery tail, not a beam from the top of the sky (a 20 m line read as
                // "yellow laser columns" and the rock at its foot went unnoticed: "no pebbles in frame", eval14)
                if (s.head)
                {
                    var back = tail - head; float bl = back.magnitude, cap = s.kind == 1 ? s.head.localScale.x * 3f + 1f : s.head.localScale.x * 5f + 2f;
                    if (bl > cap) tail = head + back * (cap / bl);
                }
                s.lr.SetPosition(0, head);
                s.lr.SetPosition(1, tail);
                if (s.head)
                {
                    s.head.position = head;
                    if (s.kind == 1)
                    {
                        // a shell flies nose first, spinning on its axis
                        var fl = s.b - s.a;
                        if (fl.sqrMagnitude > 1e-4f) s.head.rotation = Quaternion.LookRotation(fl) * Quaternion.Euler(0f, 0f, s.t * 900f);
                    }
                    else s.head.Rotate(220f * dt, 140f * dt, 0f, Space.Self);
                    if (ToonReady) Contrail(s, head);
                    else
                    {
                        s.smoke -= dt;
                        if (s.smoke <= 0f)
                        {
                            s.smoke = 0.045f;
                            float rs = s.head.localScale.x;
                            var bk = (s.a - s.b).normalized;
                            float bead = rs * 0.45f;
                            var lens = Cam;
                            if (lens) bead = Mathf.Min(bead, (head - lens.transform.position).magnitude * 0.028f);
                            PuffBalls(head + bk * rs * 0.6f, bk, new Color(0.8f, 0.74f, 0.72f), 1, bead, 0.5f, 0.75f, 0.25f, false);
                            Flash(head - bk * rs * 0.1f, new Color(1f, 0.62f, 0.3f, 0.55f), rs * 1.35f, 0.1f);
                        }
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
            Cost.Add(ref StepCost, t0);
        }
    }
}

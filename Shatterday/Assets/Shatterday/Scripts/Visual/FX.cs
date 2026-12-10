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

        ParticleSystem _debris, _sparks, _puffs, _glow;
        readonly List<Streak> _streaks = new List<Streak>();
        Mesh[] _chips;
        ParticleSystemForceField _pull;
        Camera _cam;

        class Streak { public LineRenderer lr; public Vector3 a, b; public float t, dur; public System.Action done; public Color c; }

        void Awake()
        {
            _i = this;
            _chips = new[] { RockChip(11), RockChip(23), RockChip(37) };
            _debris = MakeSystem("Debris", Mats.ParticleVertex, true, 900);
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
            _sparks = MakeSystem("Sparks", Mats.FxGlow, false, 600);
            _glow = MakeSystem("Glow", Mats.FxGlow, false, 200);
            _puffs = MakeSystem("Puffs", Mats.ParticleSoft, false, 300);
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
        }

        /// <summary>Largest chip a single dig may throw (m). Blasts may go a little bigger.</summary>
        public const float MaxChip = 0.28f, MaxBlastChip = 0.4f;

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
                var c = color; float shade = Random.Range(0.8f, 1.1f);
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

        /// <summary>Soft round puffs: blasts, landing dust, jetpack.</summary>
        public static void Puff(Vector3 pos, Color color, int count, float radius, float speed, float size = 0.8f, float life = 0.9f)
        {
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
            EmitChips(pos, up, rock, Mathf.Clamp((int)(radius * 10), 10, 90), radius * 2.2f, Mathf.Min(0.25f + radius * 0.03f, MaxBlastChip));
            Puff(pos, new Color(1f, 0.9f, 0.75f, 0.85f), Mathf.Clamp((int)(radius * 4), 6, 40), radius, radius * 1.4f, radius * 0.45f, 1.0f);
            if (!Reduced) Flash(pos, new Color(1f, 0.75f, 0.35f, 1f), radius * 1.6f, 0.22f);
            Blasted?.Invoke(pos, radius);
        }

        /// <summary>Raised after every blast (poppers, cannons): the Grumble flinches, the camera shakes.</summary>
        public static event System.Action<Vector3, float> Blasted;

        /// <summary>A short additive glow (muzzle flashes, impacts, crits).</summary>
        public static void Flash(Vector3 pos, Color color, float size, float life)
        {
            var ep = new ParticleSystem.EmitParams { position = pos, velocity = Vector3.zero, startSize = size, startLifetime = life, startColor = color };
            I._glow.Emit(ep, 1);
        }

        /// <summary>A glowing line from a to b that travels over dur seconds, then calls done.</summary>
        public static void Shot(Vector3 a, Vector3 b, Color c, float dur, float width, System.Action done)
        {
            var s = I.GetStreak();
            s.a = a; s.b = b; s.t = 0; s.dur = Mathf.Max(0.02f, dur); s.done = done; s.c = c;
            s.lr.startWidth = width; s.lr.endWidth = width * 0.4f;
            s.lr.startColor = c; s.lr.endColor = new Color(c.r, c.g, c.b, 0f);
            s.lr.enabled = true;
            s.lr.SetPosition(0, a); s.lr.SetPosition(1, a);
        }

        Streak GetStreak()
        {
            foreach (var s in _streaks) if (!s.lr.enabled) return s;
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

        void Update()
        {
            float dt = Time.deltaTime;
            foreach (var s in _streaks)
            {
                if (!s.lr.enabled) continue;
                s.t += dt;
                float k = Mathf.Clamp01(s.t / s.dur);
                var head = Vector3.Lerp(s.a, s.b, k);
                var tail = Vector3.Lerp(s.a, s.b, Mathf.Max(0, k - 0.35f));
                s.lr.SetPosition(0, head);
                s.lr.SetPosition(1, tail);
                if (k >= 1f)
                {
                    s.lr.enabled = false;
                    var d = s.done; s.done = null;
                    d?.Invoke();
                }
            }
        }
    }
}

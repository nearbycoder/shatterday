using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// Pass 101: effects with a shape language. Dust, smoke and fire are drawn cartoon clouds, not balls: camera-facing
    /// puffs cut from a lumpy cloud atlas by <c>Resources/Shaders/ToonSmoke.shader</c>, each with a crisp outline in
    /// ink, a two-tone fill that follows its lumps, and a life in which it pops out, billows up and is eaten away into
    /// wisps and holes (eval20: "Mining debris is untextured cotton-ball spheres… satellite smoke is stacked grey
    /// balls"). Fire burns down inside its puff to glowing hearts in dark smoke. Sparks are crisp white-hot needles.
    /// <para>The puffs are unlit quads, so each takes the light of the spot it is born in (<see cref="SpotLight"/>):
    /// the cell's openness and whether the sun reaches it, as the terrain shader lights the rock round it. In a tunnel
    /// a puff is dim violet and never glows (pass 83).</para>
    /// Everything is pooled and emitted through one reused <c>EmitParams</c>: nothing is allocated per hit.
    /// </summary>
    public partial class FX
    {
        static Shader _toonShader;
        static Texture2D _toonTex;
        ParticleSystem _toon, _toonRise, _toonFire, _toonTrail;
        Material _toonMat, _fireMat, _sparkMat, _trailMat;
        ParticleSystem.EmitParams _tep;

        /// <summary>Loaded before the scene, so GameRoot's shader warm-up compiles it (no stall on the first puff).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Preload()
        {
            _toonShader = Resources.Load<Shader>("Shaders/ToonSmoke");
            _toonTex = Resources.Load<Texture2D>("FX/toon_smoke");
        }

        // POSITION, COLOR, TEXCOORD0 = uv + age + stable random, TEXCOORD1 = centre + size (ToonSmoke.shader)
        static readonly List<ParticleSystemVertexStream> ToonStreamList = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.StableRandomX,
            ParticleSystemVertexStream.Center, ParticleSystemVertexStream.SizeX,
        };

        bool ToonReady => _toon != null;

        void AwakeToon()
        {
            ReadFxArgs();
            if (_fxClassic) { Debug.Log("[SHATTERDAY] fx: classic puffs (-fx-classic)"); return; }
            if (_toonShader == null) Preload();
            if (_toonShader == null || !_toonShader.isSupported || _toonTex == null)
            {
                Debug.LogWarning("[SHATTERDAY] toon smoke shader or atlas missing: soft puffs instead");
                return;
            }
            _toonMat = new Material(_toonShader) { name = "Toon smoke" };
            _toonMat.SetTexture("_MainTex", _toonTex);
            _toonMat.SetColor("_ShadeTint", new Color(0.72f, 0.66f, 0.84f));
            _toonMat.SetColor("_InkTint", new Color(0.36f, 0.27f, 0.42f));
            _toonMat.renderQueue = (int)RenderQueue.Transparent;
            // a trail's puffs keep their shape for most of their life and ink lighter: a contrail, not a dotted line
            _trailMat = new Material(_toonMat) { name = "Toon trail" };
            _trailMat.SetFloat("_Erode", 0.75f);
            _trailMat.SetFloat("_InkWidth", 0.075f);
            _trailMat.SetColor("_InkTint", new Color(0.5f, 0.44f, 0.56f));
            _fireMat = new Material(_toonMat) { name = "Toon fire" };
            _fireMat.SetFloat("_Mode", 1f);
            _fireMat.SetFloat("_Boost", 1.5f);
            _fireMat.renderQueue = (int)RenderQueue.Transparent + 1;
            _sparkMat = new Material(_toonShader) { name = "Toon sparks" };
            _sparkMat.SetFloat("_Mode", 2f);
            _sparkMat.SetFloat("_Boost", 2.2f);
            _sparkMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _sparkMat.SetFloat("_DstBlend", (float)BlendMode.One);
            _sparkMat.renderQueue = (int)RenderQueue.Transparent + 10;

            _toon = MakeToonSystem("ToonSmoke", _toonMat, 720,
                new AnimationCurve(new Keyframe(0, 0.42f), new Keyframe(0.12f, 0.9f), new Keyframe(0.5f, 1.06f), new Keyframe(1, 1.22f)), 1.4f);
            // smoke that rises: the same puffs with little air drag, so a column climbs metres, not one
            _toonRise = MakeToonSystem("ToonSmokeRise", _toonMat, 320,
                new AnimationCurve(new Keyframe(0, 0.42f), new Keyframe(0.12f, 0.9f), new Keyframe(0.5f, 1.12f), new Keyframe(1, 1.35f)), 0.3f);
            _toonTrail = MakeToonSystem("ToonTrail", _trailMat, 960,
                new AnimationCurve(new Keyframe(0, 0.55f), new Keyframe(0.1f, 1f), new Keyframe(0.6f, 1.4f), new Keyframe(1, 1.7f)), 0.9f);
            _toonFire = MakeToonSystem("ToonFire", _fireMat, 200,
                new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(0.08f, 1f), new Keyframe(1, 1.3f)), 1.8f);

            // crisp white-hot needles instead of stretched soft glows ("stretched sparks", eval20)
            var ssr = _streakSparks.GetComponent<ParticleSystemRenderer>();
            ssr.sharedMaterial = _sparkMat;
            ssr.velocityScale = 0.055f;
            ssr.lengthScale = 2.6f;
        }

        ParticleSystem MakeToonSystem(string name, Material mat, int max, AnimationCurve size, float drag)
        {
            var ps = MakeSystem(name, mat, false, max);
            var sol = ps.sizeOverLifetime;
            sol.size = new ParticleSystem.MinMaxCurve(1f, size);
            var lv = ps.limitVelocityOverLifetime;
            lv.enabled = true; lv.limit = 100f; lv.dampen = 0f; lv.drag = drag;
            lv.multiplyDragByParticleSize = false; lv.multiplyDragByParticleVelocity = false;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.enableGPUInstancing = false;
            r.SetActiveVertexStreams(ToonStreamList);
            r.sortMode = ParticleSystemSortMode.Distance;
            r.alignment = ParticleSystemRenderSpace.View;
            return ps;
        }

        // ─────────────────────────── light at the spot ───────────────────────────
        Vector3 _lightP = new Vector3(1e6f, 1e6f, 1e6f);
        float _lightT = -10f;
        Color _lightC = Color.white;

        /// <summary>
        /// The light on a puff at <paramref name="p"/> (it multiplies the puff's colour): the nearest rock cell's
        /// openness and one voxel ray toward the sun, as HitFx lights its dust. White off the rock (hub, title).
        /// Reused for 0.4 s within 1.5 m, so a smoking wreck or a fast drill costs one ray now and then.
        /// </summary>
        public static Color SpotLight(Vector3 p)
        {
            var i = I;
            if (!i._hasCenter || !i._world || !i._world.IsReady) return Color.white;
            if ((p - i._lightP).sqrMagnitude < 2.25f && Time.time - i._lightT < 0.4f) return i._lightC;
            RockTint(i._world, p, default, out float ao);
            bool sun = !i._world.RaycastVoxels(p, -SceneDressing.SunDir, 40f, out _, out _);
            i._lightP = p; i._lightT = Time.time; i._lightC = LightOf(ao, sun);
            return i._lightC;
        }

        /// <summary>The light for a cell openness <paramref name="ao"/> and sun or shade (see <see cref="SpotLight"/>).</summary>
        public static Color LightOf(float ao, bool sun)
        {
            float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.85f, ao));
            // (not as deep as the old billows' violet: the drawn puff's own shade side darkens it again)
            var shade = new Color(0.72f, 0.66f, 0.8f) * Mathf.Lerp(0.6f, 1f, open);
            return Color.Lerp(shade, new Color(1f, 0.97f, 0.93f), sun ? open : 0f);
        }

        /// <summary>Hand the light HitFx already worked out for a hit to the puffs it is about to throw (saves a ray).</summary>
        public static void PrimeLight(Vector3 p, Color light)
        {
            var i = I;
            i._lightP = p; i._lightT = Time.time; i._lightC = light;
        }

        static Color Lit(Color c, Color light) => new Color(c.r * light.r, c.g * light.g, c.b * light.b, c.a);

        /// <summary>A colour the old soft puffs drew squared (they decoded a linear colour a second time): the same look.</summary>
        static Color Squared(Color c) => new Color(c.r * c.r, c.g * c.g, c.b * c.b, c.a);

        /// <summary>Warm, saturated colours are fire (a thruster's or a fuse's puff), the rest smoke and dust.</summary>
        static bool IsFire(Color c) => c.r - c.b > 0.42f && c.g < 0.86f;

        // ─────────────────────────── emitters ───────────────────────────
        /// <summary>One toon puff (already lit). Size is the cloud's width in metres; it grows a fifth over its life.</summary>
        void EmitToon(ParticleSystem ps, Vector3 p, Vector3 v, float size, float life, Color c)
        {
            _tep.position = p;
            _tep.velocity = v;
            _tep.startSize = size;
            _tep.startLifetime = Mathf.Max(0.05f, life);
            _tep.startColor = c;
            ps.Emit(_tep, 1);
        }

        /// <summary>
        /// Cartoon smoke or dust: <paramref name="count"/> puffs thrown out along <paramref name="dir"/> (spread by
        /// <paramref name="spread"/>), lit by the spot. Thinner and smaller right at the lens.
        /// </summary>
        public static void ToonPuffs(Vector3 pos, Vector3 dir, Color color, int count, float size, float speed, float life,
            float spread = 0.7f, bool fire = false, bool lit = true, bool rise = false)
        {
            var i = I; if (!i || !i.ToonReady) return;
            Telemetry.Count("fx");
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + dir * 1000f;
            float near = Mathf.InverseLerp(4.5f, 1.8f, (pos - camPos).magnitude);
            if (near > 0f) { count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.4f, near))); size *= Mathf.Lerp(1f, 0.6f, near); }
            var c = lit && !fire ? Lit(color, SpotLight(pos)) : color;
            // opaque always: a see-through toon puff reads as a pink smear over the rock (smoke_t1/05); a faint
            // caller colour makes a smaller puff instead
            if (color.a > 0f && color.a < 1f) size *= Mathf.Lerp(0.7f, 1f, color.a);
            c.a = 1f;
            var ps = fire ? i._toonFire : rise ? i._toonRise : i._toon;
            Telemetry.Count(fire ? "toonFire" : "toonPuff", count);
            for (int k = 0; k < count; k++)
            {
                var d = (dir + Random.insideUnitSphere * spread).normalized;
                var p = pos + d * Random.Range(0.05f, 0.25f) * size;
                if ((camPos - p).sqrMagnitude < 1.5f * 1.5f) continue;
                i.EmitToon(ps, p, d * speed * Random.Range(0.5f, 1.1f), size * Random.Range(0.8f, 1.2f), life * Random.Range(0.85f, 1.2f), c);
            }
        }

        /// <summary>A ring of toon dust rolling out across a face (flat on <paramref name="face"/>).</summary>
        public static void ToonRing(Vector3 pos, Vector3 face, Color color, int count, float size, float speed, float life, bool lit = true)
        {
            var i = I; if (!i || !i.ToonReady) return;
            Telemetry.Count("fx");
            count = Mathf.Max(4, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + face * 1000f;
            var t = Vector3.Cross(face, Mathf.Abs(face.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(face, t);
            var c = lit ? Lit(color, SpotLight(pos)) : color;
            if (color.a > 0f && color.a < 1f) size *= Mathf.Lerp(0.7f, 1f, color.a);
            c.a = 1f;
            Telemetry.Count("toonPuff", count);
            float a0 = Random.value * Mathf.PI * 2f;
            for (int k = 0; k < count; k++)
            {
                float a = a0 + (k + Random.Range(-0.2f, 0.2f)) / count * Mathf.PI * 2f;
                var d = t * Mathf.Cos(a) + b * Mathf.Sin(a);
                var p = pos + d * size * 0.3f + face * size * 0.25f;
                if ((camPos - p).sqrMagnitude < 1.7f * 1.7f) continue;
                i.EmitToon(i._toon, p, (d + face * 0.25f) * speed * Random.Range(0.75f, 1.15f), size * Random.Range(0.8f, 1.15f),
                    life * Random.Range(0.85f, 1.15f), c);
            }
        }

        /// <summary>
        /// A toon fire burst: a hot flash of flame that burns down into dark smoke as it rises (a blast, a crash, a
        /// shell landing). <paramref name="smoke"/> is the colour it leaves (already lit).
        /// </summary>
        public static void ToonFire(Vector3 pos, Vector3 up, float size, int count, float speed, float life, Color smoke)
        {
            var i = I; if (!i || !i.ToonReady) return;
            Telemetry.Count("fx");
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + up * 1000f;
            float near = Mathf.InverseLerp(size * 3f, size * 1.1f, (pos - camPos).magnitude);
            if (near > 0f) { count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.4f, near))); size *= Mathf.Lerp(1f, 0.6f, near); }
            smoke.a = 1f;
            Telemetry.Count("toonFire", count);
            for (int k = 0; k < count; k++)
            {
                var d = (up * 1.1f + Random.insideUnitSphere * 0.8f).normalized;
                var p = pos + d * size * Random.Range(0.05f, 0.35f);
                if ((camPos - p).sqrMagnitude < 1.5f * 1.5f) continue;
                i.EmitToon(i._toonFire, p, d * speed * Random.Range(0.5f, 1.1f) + up * speed * 0.3f, size * Random.Range(0.75f, 1.15f),
                    life * Random.Range(0.85f, 1.2f), smoke);
            }
        }

        /// <summary>The light of the open sky, for puffs far off the rock (a pebble's or a shell's trail).</summary>
        public static readonly Color SkyLight = new Color(1f, 0.97f, 0.93f);

        // ─────────────────────────── the scan ───────────────────────────
        /// <summary>
        /// The scanner's ping: a sonar wave drawn on the ground itself (Toon.shader ScanWave: a white-cyan front with
        /// an ink line ahead of it, three ripples and a wash), racing out to <paramref name="range"/> over every bump
        /// it crosses, and a crisp ring snapping out at Pip's feet as it leaves.
        /// </summary>
        public static void ScanSweep(Vector3 pos, Vector3 up, float range)
        {
            Telemetry.Count("fx");
            Telemetry.Count("scanSweep");
            ScanPulse(pos, range, new Color(0.3f, 1f, 0.88f), Mathf.Clamp(range / 16f, 1.6f, 3.2f));
            ShockRing(pos + up * 0.15f, up, 0.3f, 3.4f, new Color(0.45f, 1f, 0.92f, 0.9f), 0.4f);
            if (_fxShotDir != null && _fxScans < 2)
            {
                _fxScans++;
                I.FxShot("scan" + _fxScans + "_a", 0.3f);
                I.FxShot("scan" + _fxScans + "_b", 0.9f);
            }
        }

        // ─────────────────────────── trails ───────────────────────────
        /// <summary>
        /// A falling pebble's or a shell's trail: drawn puffs laid along its path closer than their own width, so the
        /// trail is one lumpy contrail that billows and breaks up behind it, not a string of beads (eval20 12b), with
        /// a lick of flame right behind a burning pebble or a shell's motor.
        /// </summary>
        void Contrail(Streak s, Vector3 head)
        {
            var lens = Cam;
            float camD = lens ? (head - lens.transform.position).magnitude : 60f;
            if (camD > 90f) { s.trailAt = head; return; }
            float rs = s.head.localScale.x;
            var flight = s.b - s.a;
            var back = flight.sqrMagnitude > 1e-4f ? -flight.normalized : Vector3.up;
            bool shell = s.kind == 1;
            // a puff is at most ~1.9 degrees across, so the trail past the lens is never a wall of cloud
            float puff = Mathf.Min(shell ? rs * 0.85f : rs * 1.4f, camD * 0.045f);
            // (puffs are born at half size and pop out: at 0.6 of a puff apart a far trail was a dotted line, smoke_t4)
            float spacing = Mathf.Max(0.12f, puff * 0.36f);
            var seg = head - s.trailAt;
            float len = seg.magnitude;
            if (len < spacing) return;
            int n = Mathf.Min(6, Mathf.FloorToInt(len / spacing));
            var trail = shell ? new Color(0.93f, 0.92f, 0.94f) : new Color(0.84f, 0.77f, 0.75f);
            trail = new Color(trail.r * SkyLight.r, trail.g * SkyLight.g, trail.b * SkyLight.b, 1f);
            for (int k = 1; k <= n; k++)
            {
                var p = s.trailAt + seg * (k / (float)n) + back * rs * (shell ? 0.7f : 0.9f) + Random.insideUnitSphere * puff * 0.12f;
                EmitToon(_toonTrail, p, Random.insideUnitSphere * 0.3f + back * 0.4f, puff * Random.Range(0.85f, 1.15f),
                    (shell ? 0.8f : 1.1f) * Random.Range(0.85f, 1.15f), trail);
            }
            // flame: a burning pebble licks fire right behind it; a shell's motor spits a small hot puff
            s.trailFire = !s.trailFire;
            if (s.trailFire)
                EmitToon(_toonFire, head + back * rs * 0.45f, back * 1.2f + Random.insideUnitSphere * 0.3f,
                    Mathf.Min(rs * (shell ? 0.55f : 1.05f), camD * 0.036f), shell ? 0.2f : 0.34f, trail);
            s.trailAt = head;
        }

        // ─────────────────────────── cannon shells ───────────────────────────
        readonly List<Transform> _shellHeads = new List<Transform>();
        readonly List<MaterialPropertyBlock> _shellMpb = new List<MaterialPropertyBlock>();
        static Mesh _shellMesh;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor");

        /// <summary>
        /// A cannon shell flying from <paramref name="a"/> to <paramref name="b"/> over <paramref name="dur"/> seconds:
        /// a chunky inked slug in the cannon's colour, nose first and spinning, with a short tracer and a drawn
        /// contrail behind it, then <paramref name="done"/> (eval20: "the cannon shot is a green glowing capsule on a
        /// line"). <paramref name="size"/> is about the shell's length in metres.
        /// </summary>
        public static void Shell(Vector3 a, Vector3 b, Color c, float dur, float size, System.Action done)
        {
            var i = I;
            if (!i.ToonReady) { Shot(a, b, c, dur, Mathf.Clamp(size * 0.3f, 0.15f, 0.4f), done); return; }
            var tracer = Color.Lerp(c, Color.white, 0.35f);
            Shot(a, b, tracer, dur, Mathf.Clamp(size * 0.16f, 0.08f, 0.22f), done);
            var s = i._streaks[i._lastStreak];
            Telemetry.Count("shell");
            s.kind = 1;
            s.head = i.GetShellHead(c);
            s.head.localScale = Vector3.one * size;
            var fl = b - a;
            s.head.SetPositionAndRotation(a, fl.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fl) : Quaternion.identity);
            s.head.gameObject.SetActive(true);
            s.smoke = 0f;
            s.trailAt = a;
            if (_fxShotDir != null && _fxShells < 4 && size >= 0.9f)   // (only a shell steered into view is that big)
            {
                _fxShells++;
                i.FxShot("shell" + _fxShells + "_flight", dur * 0.6f);
                i.FxShot("shell" + _fxShells + "_land", dur + 0.15f);
            }
        }

        Transform GetShellHead(Color c)
        {
            int idx = -1;
            for (int k = 0; k < _shellHeads.Count; k++) if (!_shellHeads[k].gameObject.activeSelf) { idx = k; break; }
            if (idx < 0)
            {
                var go = new GameObject("Shell");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _shellMesh ??= ShellMesh();
                var mr = go.AddComponent<MeshRenderer>();
                // an inked toon prop, tinted per shell (the outline keeps it readable against the sky)
                mr.sharedMaterial = Mats.Toon(Color.white);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                _shellHeads.Add(go.transform);
                _shellMpb.Add(new MaterialPropertyBlock());
                idx = _shellHeads.Count - 1;
            }
            var mpb = _shellMpb[idx];
            mpb.SetColor(BaseColorId, Color.Lerp(c, Color.white, 0.15f));
            mpb.SetColor(EmissionId, c * 0.45f);
            _shellHeads[idx].GetComponent<MeshRenderer>().SetPropertyBlock(mpb);
            return _shellHeads[idx];
        }

        /// <summary>A round-nosed slug with a flat tail and a raised band, flat-shaded, about one unit long (+Z forward).</summary>
        static Mesh ShellMesh()
        {
            // the lathe profile: (z, radius) from the tail to the nose
            var prof = new[] { new Vector2(-0.5f, 0f), new Vector2(-0.5f, 0.3f), new Vector2(-0.38f, 0.36f), new Vector2(-0.3f, 0.36f),
                               new Vector2(-0.28f, 0.4f), new Vector2(-0.16f, 0.4f), new Vector2(-0.14f, 0.35f), new Vector2(0.12f, 0.35f),
                               new Vector2(0.3f, 0.3f), new Vector2(0.43f, 0.18f), new Vector2(0.5f, 0f) };
            const int sides = 8;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int k = 0; k < prof.Length - 1; k++)
            for (int j = 0; j < sides; j++)
            {
                float a0 = j * Mathf.PI * 2f / sides, a1 = (j + 1) * Mathf.PI * 2f / sides;
                Vector3 P(Vector2 pr, float a) => new Vector3(Mathf.Cos(a) * pr.y, Mathf.Sin(a) * pr.y, pr.x);
                var p00 = P(prof[k], a0); var p01 = P(prof[k], a1); var p10 = P(prof[k + 1], a0); var p11 = P(prof[k + 1], a1);
                int v = verts.Count;
                verts.Add(p00); verts.Add(p10); verts.Add(p11); verts.Add(p00); verts.Add(p11); verts.Add(p01);
                for (int t = 0; t < 6; t++) tris.Add(v + t);
            }
            var m = new Mesh { name = "Shell" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// A shell lands: a flash in its colour, a drawn fireball that burns down to smoke, a dust ring rolling out,
        /// crisp sparks, a starburst, stones, and a scorch with cracks round the crater.
        /// </summary>
        public static void ShellBurst(Vector3 at, Vector3 n, float rad, Color col, Color32 ground)
        {
            var i = I; if (!i) return;
            if (!i.ToonReady)
            {
                Flash(at + n * 0.4f, new Color(col.r, col.g, col.b, 1f), rad * 2.6f, 0.3f);
                Ring(at, n, rad * 1.3f, new Color(0.95f, 0.88f, 0.8f, 0.6f), 14);
                Smoke(at + n * 0.5f, n, new Color(0.88f, 0.82f, 0.78f, 0.55f), rad * 0.9f, 2.4f, 1.8f);
                return;
            }
            var light = SpotLight(at + n * 0.8f);
            var smoke = new Color(0.46f * light.r, 0.42f * light.g, 0.46f * light.b, 1f);
            float fb = Mathf.Clamp(rad * 0.8f, 0.9f, 2.6f);
            ToonFire(at + n * 0.3f, n, fb, Mathf.RoundToInt(Mathf.Clamp(rad * 2f, 3f, 7f)), fb * 1.4f, 1.3f, smoke);
            Color dust = DustOf(ground);
            ToonRing(at + n * 0.15f, n, new Color(dust.r * light.r, dust.g * light.g, dust.b * light.b, 1f),
                Mathf.RoundToInt(Mathf.Clamp(rad * 4f, 7f, 14f)), Mathf.Clamp(rad * 0.45f, 0.6f, 1.6f), rad * 2.4f, 0.85f, false);
            Flash(at + n * 0.4f, new Color(col.r, col.g, col.b, 0.85f), rad * 1.5f, 0.12f);
            Star(at + n * 0.5f, Color.Lerp(new Color(col.r, col.g, col.b, 0.95f), new Color(1f, 1f, 1f, 0.95f), 0.55f), Mathf.Clamp(rad * 0.9f, 1f, 2.2f), 0.12f);
            HotStreaks(at + n * 0.2f, n, 10, 10f, 0.1f);
            Rubble(at + n * 0.3f, n, n, ground, 3, 0.26f, 4.2f, 2.4f);
            ShockRing(at + n * 0.15f, n, 0.3f, rad * 2.2f, new Color(col.r, col.g, col.b, 0.6f), 0.4f);
            ImpactMark(at, n, Mathf.Clamp(rad * 0.95f, 0.9f, 3.5f), 4f);
        }

        // ─────────────────────────── scorch marks ───────────────────────────
        // A blast, a shell or a pebble leaves a scorch on the rock for a few seconds: a sooty disc with a wobbly, crisp
        // edge and a few jagged cracks running out of it (Toon.shader ImpactMarks). Only big impacts make one, never a
        // dig: noise cracks under every bite netted the ground in dark veins (pass 83).
        public const int MarkCount = 4;
        static readonly int ImpactId = Shader.PropertyToID("_Impact"), ImpactNId = Shader.PropertyToID("_ImpactN"),
            ImpactSId = Shader.PropertyToID("_ImpactS"), ImpactBoundId = Shader.PropertyToID("_ImpactBound"), ImpactOnId = Shader.PropertyToID("_ImpactOn");
        readonly Vector4[] _mark = new Vector4[MarkCount], _markN = new Vector4[MarkCount];
        readonly float[] _markT = new float[MarkCount], _markLife = new float[MarkCount];
        Vector4 _markS;
        bool _marksLive;

        /// <summary>A scorch of <paramref name="radius"/> at <paramref name="p"/> on ground facing <paramref name="n"/>, for about <paramref name="life"/> seconds.</summary>
        public static void ImpactMark(Vector3 p, Vector3 n, float radius, float life)
        {
            var i = I; if (!i || radius < 0.3f) return;
            Telemetry.Count("scorch");
            int slot = 0; float oldest = float.MaxValue;
            for (int k = 0; k < MarkCount; k++)
            {
                if (i._mark[k].w <= 0f) { slot = k; break; }
                if (i._markT[k] < oldest) { oldest = i._markT[k]; slot = k; }
            }
            n = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.up;
            i._mark[slot] = new Vector4(p.x, p.y, p.z, radius);
            i._markN[slot] = new Vector4(n.x, n.y, n.z, Random.Range(0f, 10f));
            i._markT[slot] = Time.time;
            i._markLife[slot] = Mathf.Max(0.5f, life);
            i._marksLive = true;
        }

        void ClearMarks()
        {
            for (int k = 0; k < MarkCount; k++) { _mark[k] = Vector4.zero; _markN[k] = Vector4.zero; _markT[k] = -999f; }
            _markS = Vector4.zero;
            _marksLive = false;
            Shader.SetGlobalVectorArray(ImpactId, _mark);
            Shader.SetGlobalVectorArray(ImpactNId, _markN);
            Shader.SetGlobalVector(ImpactSId, _markS);
            Shader.SetGlobalFloat(ImpactOnId, 0f);
        }

        void StepMarks(float dt)
        {
            if (_fxShotDir != null) StepProbe();
            if (!_marksLive) return;
            bool any = false;
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            for (int k = 0; k < MarkCount; k++)
            {
                if (_mark[k].w <= 0f) { _markS[k] = 0f; continue; }
                float age = Time.time - _markT[k];
                // pops in fast, holds, then fades over its last half
                float st = Mathf.Clamp01(age * 12f) * Mathf.Clamp01((_markLife[k] - age) / (_markLife[k] * 0.5f));
                if (st <= 0f) { _mark[k] = Vector4.zero; _markS[k] = 0f; continue; }
                _markS[k] = st;
                any = true;
                var c = (Vector3)_mark[k]; float r = _mark[k].w * 1.9f;
                lo = Vector3.Min(lo, c - new Vector3(r, r, r)); hi = Vector3.Max(hi, c + new Vector3(r, r, r));
            }
            Shader.SetGlobalVectorArray(ImpactId, _mark);
            Shader.SetGlobalVectorArray(ImpactNId, _markN);
            Shader.SetGlobalVector(ImpactSId, _markS);
            Shader.SetGlobalFloat(ImpactOnId, any ? 1f : 0f);
            if (any) { var mid = (lo + hi) * 0.5f; Shader.SetGlobalVector(ImpactBoundId, new Vector4(mid.x, mid.y, mid.z, (hi - mid).magnitude)); }
            _marksLive = any;
        }

        // ─────────────────────────── test hook ───────────────────────────
        // -fx-shots <dir>: the tour also photographs the world (no HUD) as the first few shells steered into view fly
        // and land and as the first scans run out: the tour's fixed shots catch these only by luck (pass 101's proof
        // frames). -fx-classic: the old soft puffs, to time the drawn ones against them under the same
        // load. Both are off unless given; neither runs in play.
        static string _fxShotDir;
        static bool _fxArgs, _fxClassic;
        static int _fxShells, _fxScans, _fxMeteors, _fxBlasts;
        static RenderTexture _fxRT;

        static void ReadFxArgs()
        {
            if (_fxArgs) return;
            _fxArgs = true;
            var a = System.Environment.GetCommandLineArgs();
            for (int k = 0; k < a.Length; k++)
            {
                if (a[k] == "-fx-classic") _fxClassic = true;
                if (a[k] == "-fx-shots" && k + 1 < a.Length) { _fxShotDir = a[k + 1]; System.IO.Directory.CreateDirectory(_fxShotDir); }
            }
        }

        static float _fxNextProbe = 20f;
        static int _fxProbes;
        bool _probing;

        /// <summary>Under <c>-fx-shots</c>, in play: a probe whenever 100 or more puffs are live, at most every 20 s.</summary>
        void StepProbe()
        {
            if (_probing || !ToonReady || !_hasCenter || Time.time < _fxNextProbe || _fxProbes >= 12) return;
            int live = _toon.particleCount + _toonRise.particleCount + _toonFire.particleCount + _toonTrail.particleCount;
            if (live < 100) return;
            _fxNextProbe = Time.time + 20f;
            _fxProbes++;
            StartCoroutine(ProbeLater("play" + _fxProbes, 0f));
        }

        /// <summary>Under <c>-fx-shots</c>: probe the drawn puffs' render cost after the first blast and mid-shower.</summary>
        public static void TestProbe(bool blast)
        {
            var i = I;
            if (_fxShotDir == null || !i || !i.ToonReady) return;
            if (blast ? ++_fxBlasts == 1 : ++_fxMeteors == 40) i.StartCoroutine(i.ProbeLater(blast ? "blast" : "shower", blast ? 1.4f : 0f));
        }

        /// <summary>
        /// The drawn puffs' render cost, measured as pass 97 timed its lamp: the same frame rendered at 1080p again
        /// and again, each render waited out (one pixel read back), in alternating blocks with the puffs' renderers on
        /// and off. Medians, so the other jobs on the shared GPU fall out. Logged with how many puffs were live.
        /// </summary>
        System.Collections.IEnumerator ProbeLater(string what, float delay)
        {
            float until = Time.time + delay;
            while (Time.time < until) yield return null;
            yield return new WaitForEndOfFrame();
            var cam = Cam;
            if (!cam || _probing) yield break;
            _probing = true;
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Core.GraphicsTier.Msaa };
            var px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var systems = new[] { _toon, _toonRise, _toonFire, _toonTrail, _streakSparks };
            int live = 0;
            foreach (var ps in systems) live += ps.particleCount;
            var on = new List<double>(); var off = new List<double>();
            var prev = cam.targetTexture;
            var keep = RenderTexture.active;
            for (int block = 0; block < 12; block++)
            {
                bool show = (block & 1) == 0;
                foreach (var ps in systems) ps.GetComponent<ParticleSystemRenderer>().enabled = show;
                for (int f = 0; f < 20; f++)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = prev;
                    RenderTexture.active = rt;
                    px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    RenderTexture.active = keep;
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (f >= 2) (show ? on : off).Add(ms);   // (the first two of a block settle the switch)
                }
            }
            foreach (var ps in systems) ps.GetComponent<ParticleSystemRenderer>().enabled = true;
            on.Sort(); off.Sort();
            double mOn = on[on.Count / 2], mOff = off[off.Count / 2];
            Debug.Log($"[SHATTERDAY] fx probe {what}: {live} puffs live, render {mOn:F2} ms with them, {mOff:F2} ms without, cost {mOn - mOff:F2} ms (medians of {on.Count}/{off.Count})");
            Destroy(px);
            rt.Release(); Destroy(rt);
            _probing = false;
            FxShot("probe_" + what, 0f);
        }

        /// <summary>Under <c>-fx-shots</c>, a world-only still named <paramref name="name"/> in <paramref name="delay"/> s.</summary>
        public static void TestShot(string name, float delay)
        {
            var i = I;
            if (_fxShotDir != null && i) i.FxShot(name, delay);
        }

        void FxShot(string name, float delay)
        {
            if (_fxShotDir != null) StartCoroutine(FxShotLater(name, delay));
        }

        System.Collections.IEnumerator FxShotLater(string name, float delay)
        {
            float until = Time.time + delay;
            while (Time.time < until) yield return null;
            yield return new WaitForEndOfFrame();
            var cam = Cam;
            if (!cam) yield break;
            if (_fxRT == null) _fxRT = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Core.GraphicsTier.Msaa };
            var prev = cam.targetTexture;
            cam.targetTexture = _fxRT;
            cam.Render();
            cam.targetTexture = prev;
            var keep = RenderTexture.active;
            RenderTexture.active = _fxRT;
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            RenderTexture.active = keep;
            var raw = tex.GetRawTextureData<byte>().ToArray();
            var fmt = tex.graphicsFormat;
            Destroy(tex);
            // encoded off the main thread: a PNG encode on it stalled the frame long enough under load that the scan's
            // wave (which runs on unscaled time) had finished before the stills were taken (smoke_t4/06)
            var path = System.IO.Path.Combine(_fxShotDir, name + ".png");
            System.Threading.Tasks.Task.Run(() => System.IO.File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(raw, fmt, 1600, 900)));
            Debug.Log($"[SHATTERDAY] fx shot {name} {cam.transform.position}");
        }
    }
}

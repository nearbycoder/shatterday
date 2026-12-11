using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The impact layer (pass 95): what makes a hit, a falling pebble or a crash read as rock breaking in a still.
    /// <list type="bullet">
    /// <item>Rubble: chunky lit stones in the face's own colour that arc out, bounce on the voxel rock and lie there a
    /// couple of seconds before they sink away. FX steps them itself (gravity toward the asteroid's centre, one density
    /// sample per stone per frame, a bounce off the rock's normal), so a still taken a second after a hit shows the
    /// stones the hit knocked loose round the hole. Molten slag (the laser) and an embedded pebble are rubble that glows
    /// and cools.</item>
    /// <item>Dust puffs: cel-shaded billows that pop out, roll along the face and shrink away, lit by the toon shader
    /// like the rock round them (a soft alpha puff read as "a blurry glow", eval19).</item>
    /// <item>Impact stars: a crisp comic starburst for a tenth of a second at the strike.</item>
    /// <item>Ground shadows: a dark disc that firms up under anything about to land on it.</item>
    /// </list>
    /// Everything is pooled and emitted through EmitParams: nothing is allocated per hit.
    /// </summary>
    public partial class FX
    {
        const int RubbleMax = 180, PuffBallMax = 480;
        ParticleSystem _rubble, _puffBalls;
        ParticleSystem.Particle[] _rubbleBuf;
        VoxelWorld _world;

        /// <summary>The voxel rock the rubble bounces on (call when a shift starts; HitFx and ShiftEvents pass it).</summary>
        public static void Bind(VoxelWorld w)
        {
            var i = I;
            if (i && w) i._world = w;
        }

        void AwakeImpact(Material chipMat)
        {
            // ── rubble: lit stones that bounce and settle (glowing ones are slag) ──
            var rubMat = new Material(chipMat) { name = "Rubble (near shrink)" };
            // (vertex alpha is the glow: rock rubble has none, slag and an embedded pebble cool from bright)
            rubMat.SetFloat("_VertexEmission", 2.6f);
            // (shrunk away within 3 m of the lens: a stone flying at the camera filled a fifth of the frame as an orange
            // block, pass 95's first bot film d1_s020)
            rubMat.SetFloat("_NearFade", 3.2f);
            _rubble = MakeSystem("Rubble", rubMat, true, RubbleMax);
            var rmain = _rubble.main;
            rmain.startSize3D = true;
            // FX steps the stones itself: no air brake, no spin module (a resting stone must stay put)
            var rlv = _rubble.limitVelocityOverLifetime; rlv.enabled = false;
            var rrol = _rubble.rotationOverLifetime; rrol.enabled = false;
            var rsol = _rubble.sizeOverLifetime;
            rsol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.7f), new Keyframe(0.06f, 1f), new Keyframe(0.84f, 1f), new Keyframe(1, 0)));
            var rcol = _rubble.colorOverLifetime;
            rcol.enabled = true;
            var rg = new Gradient();
            // the glow cools: hot for a beat, then fading over the first two thirds of its life (rock rubble has none)
            rg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.2f), new GradientAlphaKey(0.12f, 0.65f), new GradientAlphaKey(0f, 1f) });
            rcol.color = rg;
            var rr = _rubble.GetComponent<ParticleSystemRenderer>();
            rr.shadowCastingMode = ShadowCastingMode.On;        // a stone's shadow sits it on the ground
            ShrinkStreams(_rubble);
            _rubbleBuf = new ParticleSystem.Particle[RubbleMax];

            // ── toon dust puffs ──
            var puffMat = new Material(chipMat) { name = "Dust puffs (toon)" };
            puffMat.SetFloat("_NearFade", 2.6f);
            puffMat.SetFloat("_VertexEmission", 0f);
            _puffBalls = MakeSystem("PuffBalls", puffMat, true, PuffBallMax);
            _puffBalls.GetComponent<ParticleSystemRenderer>().SetMeshes(new[] { PuffMesh() });
            var psol = _puffBalls.sizeOverLifetime;
            // a cartoon puff: pops out and shrinks steadily to nothing (no fade: it's a solid billow). (Held at full size
            // for half its life, the billows hung round Pip as pale "snowballs", pass 95's final tour 05_mining.)
            psol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.3f), new Keyframe(0.12f, 1f), new Keyframe(0.45f, 0.7f), new Keyframe(1, 0f)));
            var plv = _puffBalls.limitVelocityOverLifetime;
            plv.enabled = true; plv.limit = 100f; plv.dampen = 0f; plv.drag = 3.4f;
            plv.multiplyDragByParticleSize = false; plv.multiplyDragByParticleVelocity = false;
            var prol = _puffBalls.rotationOverLifetime;
            prol.x = new ParticleSystem.MinMaxCurve(-1f, 1f); prol.y = new ParticleSystem.MinMaxCurve(-1f, 1f); prol.z = new ParticleSystem.MinMaxCurve(-1f, 1f);
            ShrinkStreams(_puffBalls);
        }

        // ─────────────────────────── rubble ───────────────────────────
        const float RubbleG = 9f, RubbleBounce = 0.3f, RubbleFriction = 0.55f;

        /// <summary>
        /// Chunky stones knocked out of the rock: they burst out along <paramref name="dir"/> and up, fall back toward the
        /// asteroid, bounce on the rock and settle, then lie a couple of seconds before they sink away.
        /// <paramref name="flat"/> under 1 makes slabs (the saw), <paramref name="glow"/> over 0 makes hot slag that cools.
        /// </summary>
        public static void Rubble(Vector3 pos, Vector3 dir, Vector3 up, Color32 color, int count, float size, float speed,
            float life = 2.6f, float glow = 0f, float flat = 1f, float side = 0.9f)
        {
            var i = I; if (!i || !i._rubble) return;
            Telemetry.Count("fx");
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + up * 1000f;
            Vector3 right = cam ? cam.transform.right : Vector3.Cross(up, dir);
            // right in front of the lens: fewer, smaller stones (a stone the size of the frame is no help)
            float near = Mathf.InverseLerp(5.5f, 2.2f, (pos - camPos).magnitude);
            if (near > 0f) { count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.4f, near))); size *= Mathf.Lerp(1f, 0.6f, near); }
            var toLens = cam ? (camPos - pos).normalized : Vector3.zero;
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                // out of the face, up, and to either side (a stone thrown straight back lands behind Pip, out of sight)
                var d = (dir * 0.9f + up * 0.85f + right * Random.Range(-side, side) + Random.insideUnitSphere * 0.35f).normalized;
                // never much toward the lens (the face's normal points at the tool, and the lens is behind the tool)
                float at = Vector3.Dot(d, toLens);
                if (at > 0.25f) d = (d - toLens * (at - 0.25f)).normalized;
                var p = pos + d * 0.18f + Random.insideUnitSphere * 0.08f;
                if ((camPos - p).sqrMagnitude < 2.2f * 2.2f) continue;
                ep.position = p;
                ep.velocity = d * speed * Random.Range(0.6f, 1.1f);
                float s = size * Random.Range(0.75f, 1.25f);
                ep.startSize3D = new Vector3(s, s * flat * Random.Range(0.85f, 1.15f), s);
                ep.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
                ep.angularVelocity3D = Random.insideUnitSphere * 520f;
                ep.startLifetime = life * Random.Range(0.8f, 1.2f);
                var c = Shade(color, Random.Range(0.86f, 1.06f));
                c.a = (byte)Mathf.Clamp(glow * 255f, 0f, 255f);
                ep.startColor = c;
                i._rubble.Emit(ep, 1);
            }
            Telemetry.Count("rubble", count);
        }

        /// <summary>One stone that starts at rest (or falls a little first): a pebble half-buried in its crater.</summary>
        public static void Embed(Vector3 pos, Vector3 down, Color32 color, float size, float glow, float life)
        {
            var i = I; if (!i || !i._rubble) return;
            var ep = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = down * 1.5f,
                startSize3D = new Vector3(size, size * 0.85f, size),
                rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                angularVelocity3D = Vector3.zero,
                startLifetime = life,
            };
            color.a = (byte)Mathf.Clamp(glow * 255f, 0f, 255f);
            ep.startColor = color;
            i._rubble.Emit(ep, 1);
        }

        void StepRubble(float dt)
        {
            if (!_rubble || !_world || !_world.IsReady || !_hasCenter || dt <= 0f) return;
            int n = _rubble.particleCount;
            if (n == 0) return;
            n = _rubble.GetParticles(_rubbleBuf, Mathf.Min(n, _rubbleBuf.Length));
            var w = _world;
            float iso = VoxelWorld.Iso;
            int frame = Time.frameCount;
            for (int k = 0; k < n; k++)
            {
                var pt = _rubbleBuf[k];
                var p = pt.position;
                var v = pt.velocity;
                var down = (_center - p).normalized;
                float r = pt.startSize3D.y * 0.3f;
                if (v.sqrMagnitude < 1e-6f)
                {
                    // at rest; if the rock under it is dug away, it falls again
                    if (((k + frame) & 7) == 0 && w.SampleDensity(p + down * (r + 0.3f)) < iso * 0.6f)
                    { pt.velocity = down * 0.6f; _rubbleBuf[k] = pt; }
                    continue;
                }
                v += down * (RubbleG * dt);
                if (w.SampleDensity(p + down * r) >= iso)
                {
                    // hit the rock: out along its normal, bounce (most of the push lost), slide a little, settle
                    var nrm = RockNormal(w, p);
                    if (nrm.sqrMagnitude < 0.5f) nrm = -down;
                    for (int s = 0; s < 6 && w.SampleDensity(p + down * r) >= iso; s++) p += nrm * 0.1f;
                    float vn = Vector3.Dot(v, nrm);
                    if (vn < 0f) v = (v - nrm * vn) * RubbleFriction - nrm * (vn * RubbleBounce);
                    if (v.sqrMagnitude < 1.4f * 1.4f) { v = Vector3.zero; pt.angularVelocity3D = Vector3.zero; }
                    else pt.angularVelocity3D *= 0.55f;
                    pt.position = p;
                }
                pt.velocity = v;
                _rubbleBuf[k] = pt;
            }
            _rubble.SetParticles(_rubbleBuf, n);
        }

        /// <summary>The rock's outward normal at <paramref name="p"/> (down the density slope), zero where it is flat.</summary>
        static Vector3 RockNormal(VoxelWorld w, Vector3 p)
        {
            const float h = 0.6f;
            var g = new Vector3(
                w.SampleDensity(p + new Vector3(h, 0f, 0f)) - w.SampleDensity(p - new Vector3(h, 0f, 0f)),
                w.SampleDensity(p + new Vector3(0f, h, 0f)) - w.SampleDensity(p - new Vector3(0f, h, 0f)),
                w.SampleDensity(p + new Vector3(0f, 0f, h)) - w.SampleDensity(p - new Vector3(0f, 0f, h)));
            return g.sqrMagnitude > 1e-3f ? -g.normalized : Vector3.zero;
        }

        // ─────────────────────────── toon dust puffs ───────────────────────────
        /// <summary>
        /// Cartoon dust billows: lit toon balls that pop out along <paramref name="dir"/>, slow and shrink away. Each
        /// billow is a lumpy cluster of three (<paramref name="cluster"/>, <see cref="EmitBillow"/>): one ball alone read
        /// as a pale bubble (pass 95's first build, 05_mining).
        /// </summary>
        public static void PuffBalls(Vector3 pos, Vector3 dir, Color color, int count, float size, float speed, float life, float spread = 0.8f, bool cluster = true)
        {
            var i = I; if (!i) return;
            if (i.ToonReady)
            {
                // a drawn cloud as wide as the old three-ball billow, lit by the spot (pass 101: the balls read as
                // "untextured cotton-ball spheres", eval20 d2_s040)
                ToonPuffs(pos, dir, color, count, size * (cluster ? 1.45f : 1.15f), speed, life * 1.25f, spread);
                return;
            }
            if (!i._puffBalls) return;
            Telemetry.Count("fx");
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + dir * 1000f;
            // a billow between the lens and Pip hides the hero: fewer and smaller close to the lens
            float near = Mathf.InverseLerp(4.5f, 1.8f, (pos - camPos).magnitude);
            if (near > 0f) { count = Mathf.Max(1, Mathf.RoundToInt(count * Mathf.Lerp(1f, 0.35f, near))); size *= Mathf.Lerp(1f, 0.55f, near); }
            Color32 c = color; c.a = 0;
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var d = (dir + Random.insideUnitSphere * spread).normalized;
                var p = pos + d * Random.Range(0.05f, 0.25f);
                if ((camPos - p).sqrMagnitude < 1.7f * 1.7f) continue;
                ep.position = p;
                ep.velocity = d * speed * Random.Range(0.5f, 1.1f);
                ep.startSize = size * Random.Range(0.75f, 1.3f);
                ep.startLifetime = life * Random.Range(0.8f, 1.2f);
                ep.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
                ep.startColor = Shade(c, Random.Range(0.92f, 1.05f));
                if (cluster) { ep.startSize *= 0.9f; i.EmitBillow(ref ep, d, camPos, c); }
                else i._puffBalls.Emit(ep, 1);
            }
        }

        /// <summary>
        /// One billow: a big ball with two smaller ones bulging off its sides, set across the lens's view so they show
        /// in silhouette. A bulge on a random side often hid behind its ball, and a ring of single balls read as grey
        /// balloons (bot_s6/film/d2_s033). All three ride together and shrink together.
        /// </summary>
        void EmitBillow(ref ParticleSystem.EmitParams ep, Vector3 d, Vector3 camPos, Color32 c)
        {
            var p = ep.position; float big = ep.startSize;
            _puffBalls.Emit(ep, 1);
            var view = p - camPos;
            var side = Vector3.Cross(d, view);
            if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(view, Vector3.up);
            if (side.sqrMagnitude < 1e-6f || view.sqrMagnitude < 1e-6f) return;
            side = Quaternion.AngleAxis(Random.Range(-35f, 35f), view.normalized) * side.normalized;
            ep.position = p + side * big * 0.5f - d * big * 0.08f;
            ep.startSize = big * Random.Range(0.58f, 0.7f);
            ep.startColor = Shade(c, Random.Range(0.86f, 0.98f));
            _puffBalls.Emit(ep, 1);
            ep.position = p - side * big * 0.42f - d * big * 0.18f;
            ep.startSize = big * Random.Range(0.45f, 0.58f);
            ep.startColor = Shade(c, Random.Range(0.82f, 0.94f));
            _puffBalls.Emit(ep, 1);
        }

        /// <summary>A ring of dust billows rolling out across a face from a slam (flat on <paramref name="face"/>).</summary>
        public static void PuffRing(Vector3 pos, Vector3 face, Color color, int count, float size, float speed, float life)
        {
            var i = I; if (!i) return;
            if (i.ToonReady) { ToonRing(pos, face, color, count, size * 1.35f, speed, life * 1.2f); return; }
            if (!i._puffBalls) return;
            Telemetry.Count("fx");
            count = Mathf.Max(3, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var cam = i.Cam;
            Vector3 camPos = cam ? cam.transform.position : pos + face * 1000f;
            var t = Vector3.Cross(face, Mathf.Abs(face.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(face, t);
            Color32 c = color; c.a = 0;
            var ep = new ParticleSystem.EmitParams();
            float a0 = Random.value * Mathf.PI * 2f;
            for (int k = 0; k < count; k++)
            {
                float a = a0 + (k + Random.Range(-0.2f, 0.2f)) / count * Mathf.PI * 2f;
                var d = t * Mathf.Cos(a) + b * Mathf.Sin(a);
                var p = pos + d * 0.3f + face * 0.15f;
                if ((camPos - p).sqrMagnitude < 1.7f * 1.7f) continue;
                ep.position = p;
                ep.velocity = (d + face * 0.3f) * speed * Random.Range(0.75f, 1.15f);
                ep.startSize = size * Random.Range(0.65f, 0.95f);
                ep.startLifetime = life * Random.Range(0.85f, 1.15f);
                ep.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
                ep.startColor = Shade(c, Random.Range(0.92f, 1.05f));
                i.EmitBillow(ref ep, d, camPos, c);
            }
        }

        /// <summary>The pale dust a rock throws up: its own colour, lifted toward a warm off-white.</summary>
        public static Color DustOf(Color rock) => Color.Lerp(rock, new Color(0.93f, 0.89f, 0.84f), 0.45f);

        /// <summary>A low icosphere (radius 0.5, smooth normals): the toon shader's bands make it a cartoon puff.</summary>
        static Mesh PuffMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            Vector3[] b =
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            foreach (var v in b) verts.Add(v.normalized);
            int[] f =
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var mid = new Dictionary<long, int>();
            int Mid(int a, int c)
            {
                long key = a < c ? ((long)a << 32) | (uint)c : ((long)c << 32) | (uint)a;
                if (mid.TryGetValue(key, out int m)) return m;
                verts.Add(((verts[a] + verts[c]) * 0.5f).normalized);
                mid[key] = verts.Count - 1;
                return verts.Count - 1;
            }
            for (int k = 0; k < f.Length; k += 3)
            {
                int a = f[k], c = f[k + 1], d = f[k + 2];
                int ab = Mid(a, c), bc = Mid(c, d), ca = Mid(d, a);
                tris.AddRange(new[] { a, ab, ca, c, bc, ab, d, ca, bc, ab, bc, ca });
            }
            for (int k = 0; k < verts.Count; k++) verts[k] *= 0.5f;
            var m2 = new Mesh { name = "DustPuff" };
            m2.SetVertices(verts);
            m2.SetTriangles(tris, 0);
            m2.RecalculateNormals();
            m2.RecalculateBounds();
            return m2;
        }

        // ─────────────────────────── impact stars ───────────────────────────
        class StarFx { public GameObject go; public MeshRenderer mr; public float t, dur, size, roll; public Color c; public bool active; }
        readonly List<StarFx> _stars = new List<StarFx>();
        static Mesh _starMesh;

        /// <summary>A crisp comic starburst at a strike: pops out and is gone in about a tenth of a second.</summary>
        public static void Star(Vector3 pos, Color color, float size, float dur = 0.11f)
        {
            var i = I; if (!i) return;
            Telemetry.Count("fx");
            if (Reduced) { size *= 0.6f; color.a *= 0.5f; }
            var cam = i.Cam;
            // never a star across the lens, and smaller close to it (a 2 m star 4 m out covered Pip: bot film d2_s038)
            if (cam)
            {
                float dc = (cam.transform.position - pos).magnitude;
                if (dc < 2f) return;
                size *= Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(2.5f, 8f, dc));
            }
            StarFx f = null;
            foreach (var x in i._stars) if (!x.active) { f = x; break; }
            if (f == null)
            {
                i.EnsureRingMesh();
                _starMesh ??= StarMesh();
                var go = new GameObject("Star");
                go.transform.SetParent(i.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _starMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = i._markerMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                f = new StarFx { go = go, mr = mr };
                i._stars.Add(f);
            }
            f.go.transform.position = pos;
            f.t = 0f; f.dur = Mathf.Max(0.04f, dur); f.size = size; f.c = color; f.roll = Random.Range(0f, 90f); f.active = true;
            f.go.SetActive(true);
            i.StepStar(f, 0f);
        }

        void StepStar(StarFx f, float dt)
        {
            f.t += dt;
            float k = f.t / f.dur;
            if (k >= 1f) { f.active = false; f.go.SetActive(false); return; }
            var cam = Cam;
            var pos = f.go.transform.position;
            if (cam) f.go.transform.rotation = Quaternion.LookRotation(pos - cam.transform.position, cam.transform.up) * Quaternion.Euler(0f, 0f, f.roll);
            // pops out past full size in the first quarter, then pulls in as it fades
            float s = k < 0.25f ? Mathf.Lerp(0.5f, 1.12f, k / 0.25f) : Mathf.Lerp(1.12f, 0.8f, (k - 0.25f) / 0.75f);
            f.go.transform.localScale = Vector3.one * f.size * s;
            _waveMpb ??= new MaterialPropertyBlock();
            var c = f.c; c.a *= 1f - k * k;
            _waveMpb.SetColor("_Tint", c);
            _waveMpb.SetFloat("_Boost", 2.2f);
            f.mr.SetPropertyBlock(_waveMpb);
        }

        /// <summary>Four long spikes and four short ones round a white-hot heart (unit radius, vertex alpha).</summary>
        static Mesh StarMesh()
        {
            const int n = 16;
            var verts = new Vector3[n + 1];
            var cols = new Color[n + 1];
            var tris = new int[n * 3];
            verts[0] = Vector3.zero; cols[0] = new Color(1f, 1f, 1f, 1f);
            for (int s = 0; s < n; s++)
            {
                float a = s * Mathf.PI * 2f / n;
                bool tip = (s & 1) == 0;
                float r = !tip ? 0.16f : (s % 4 == 0 ? 1f : 0.58f);
                verts[s + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * r;
                cols[s + 1] = new Color(1f, 1f, 1f, tip ? 0.55f : 0.95f);
                tris[s * 3] = 0; tris[s * 3 + 1] = 1 + (s + 1) % n; tris[s * 3 + 2] = 1 + s;
            }
            var m = new Mesh { name = "ImpactStar", vertices = verts, colors = cols, triangles = tris };
            m.uv = new Vector2[n + 1];
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            return m;
        }

        // ─────────────────────────── ground shadows ───────────────────────────
        class ShadowFx { public GameObject go; public MeshRenderer mr; public float t, dur, radius; public bool active; }
        readonly List<ShadowFx> _shadows = new List<ShadowFx>();
        static Mesh _shadowMesh;
        Material _shadowMat;

        /// <summary>
        /// A dark shadow on the ground where something will land in <paramref name="dur"/> seconds: faint and wide at
        /// first, tightening and darkening as it comes (the falling thing's own shadow, read before it arrives).
        /// </summary>
        public static void Shadow(Vector3 pos, Vector3 normal, float radius, float dur)
        {
            var i = I; if (!i) return;
            Telemetry.Count("fx");
            ShadowFx f = null;
            foreach (var x in i._shadows) if (!x.active) { f = x; break; }
            if (f == null)
            {
                if (_shadowMesh == null)
                    _shadowMesh = SunBillboard.RadialMesh("LandingShadow", new[] { 0.3f, 0.55f, 0.72f, 0.84f, 0.93f, 1f }, 28, r =>
                        new Color(0.05f, 0.03f, 0.08f, Mathf.Clamp01(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, r))) * 0.95f));
                if (i._shadowMat == null)
                {
                    var sh = Shader.Find("Shatterday/FX");
                    i._shadowMat = new Material(sh != null ? sh : Shader.Find("Sprites/Default")) { name = "Landing shadow" };
                    i._shadowMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    i._shadowMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    i._shadowMat.renderQueue = 2996;
                }
                var go = new GameObject("LandingShadow");
                go.transform.SetParent(i.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _shadowMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = i._shadowMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                f = new ShadowFx { go = go, mr = mr };
                i._shadows.Add(f);
            }
            f.go.transform.SetPositionAndRotation(pos + normal * 0.18f, Quaternion.LookRotation(normal));
            f.t = 0f; f.dur = Mathf.Max(0.1f, dur); f.radius = radius; f.active = true;
            f.go.SetActive(true);
            i.StepShadow(f, 0f);
        }

        void StepShadow(ShadowFx f, float dt)
        {
            f.t += dt;
            float k = Mathf.Clamp01(f.t / f.dur);
            // (holds a moment after the landing, under the dust)
            if (f.t > f.dur + 0.25f) { f.active = false; f.go.SetActive(false); return; }
            f.go.transform.localScale = Vector3.one * f.radius * 2f * Mathf.Lerp(1.6f, 0.9f, k);
            _waveMpb ??= new MaterialPropertyBlock();
            float a = Mathf.Lerp(0.12f, 0.7f, k * k) * (f.t > f.dur ? 1f - (f.t - f.dur) / 0.25f : 1f);
            _waveMpb.SetColor("_Tint", new Color(1f, 1f, 1f, a));
            _waveMpb.SetFloat("_Boost", 1f);
            f.mr.SetPropertyBlock(_waveMpb);
        }

        // ─────────────────────────── composite impacts ───────────────────────────
        /// <summary>
        /// A falling rock lands: stones and toon dust burst out of the fresh crater, a starburst, a dark scar, and the rock
        /// itself drops into its crater and lies there glowing for a few seconds while it cools.
        /// </summary>
        public static void Crater(Vector3 at, Vector3 n, Color32 ground, float rockSize, Color32 ember, bool near)
        {
            Rubble(at + n * 0.35f, n, n, ground, near ? 6 : 4, Mathf.Clamp(rockSize * 0.22f, 0.22f, 0.5f), 4.6f, 2.8f);
            var dust = DustOf(ground);
            // no bigger than the dig camera's billows close to the lens: an aimed pebble's crater 10 m out heaped up a
            // pile of metre-wide balls (bot_s4saw/film/d2_s028)
            var cam = I ? I.Cam : null;
            float cap = cam ? Mathf.Max(0.3f, (at - cam.transform.position).magnitude * 0.05f) : 1f;
            PuffRing(at + n * 0.2f, n, dust, near ? 6 : 4, Mathf.Min(cap, Mathf.Clamp(rockSize * 0.4f, 0.45f, 0.8f)), 3.2f, 0.8f);
            PuffBalls(at + n * 0.5f, n, dust, 2, Mathf.Min(cap, Mathf.Clamp(rockSize * 0.42f, 0.5f, 0.85f)), 2.4f, 1f, 0.45f);
            Star(at + n * 0.6f, new Color(1f, 0.86f, 0.6f, 0.95f), Mathf.Clamp(rockSize * 0.75f, 0.9f, 1.7f), 0.12f);
            // (a metre-wide pebble glowing at 0.7 read as an orange crystal: bot film d2_s033)
            Embed(at + n * 0.3f, -n, ember, Mathf.Clamp(rockSize * 0.32f, 0.35f, 0.6f), 0.4f, 3.6f);
            DigScar(at, 1.4f);
            ImpactMark(at, n, Mathf.Clamp(rockSize * 1.1f, 0.9f, 1.6f), 3.5f);
        }

        /// <summary>
        /// A fan of white-hot streaks thrown flat along <paramref name="along"/> off a spinning blade: the saw's
        /// "rooster tail", a sheet of sparks, not the pick's spray.
        /// </summary>
        public static void SparkFan(Vector3 pos, Vector3 normal, Vector3 along, int count, float speed, float size, Color color)
        {
            var i = I; if (!i) return;
            Telemetry.Count("fx");
            var ps = i._streakSparks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var dir = (along * 1.1f + normal * Random.Range(0.1f, 0.8f) + Random.insideUnitSphere * 0.12f).normalized;
                ep.position = pos + dir * 0.05f;
                ep.velocity = dir * speed * Random.Range(0.6f, 1.05f);
                ep.startSize = size * Random.Range(0.75f, 1.25f);
                ep.startLifetime = Random.Range(0.2f, 0.36f);
                var c = color; c.g *= Random.Range(0.85f, 1f);
                ep.startColor = c;
                ps.Emit(ep, 1);
            }
        }

        /// <summary>A spray of sparks in a chosen colour (a wreck's shorting wires, electric blue-white).</summary>
        public static void Sparks(Vector3 pos, Vector3 normal, int count, float speed, float size, Color color)
        {
            var i = I; if (!i) return;
            Telemetry.Count("fx");
            var ps = i._streakSparks;
            count = Mathf.Max(1, Mathf.RoundToInt(count * Core.GraphicsTier.ParticleScale));
            var ep = new ParticleSystem.EmitParams();
            for (int k = 0; k < count; k++)
            {
                var dir = (normal + Random.insideUnitSphere * 0.9f).normalized;
                ep.position = pos + dir * 0.05f;
                ep.velocity = dir * speed * Random.Range(0.5f, 1f);
                ep.startSize = size * Random.Range(0.75f, 1.25f);
                ep.startLifetime = Random.Range(0.18f, 0.34f);
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        void StepImpact(float dt)
        {
            for (int k = 0; k < _stars.Count; k++) if (_stars[k].active) StepStar(_stars[k], dt);
            for (int k = 0; k < _shadows.Count; k++) if (_shadows[k].active) StepShadow(_shadows[k], dt);
            StepRubble(dt);
        }

        // ─────────────────────────── what it costs (the play bot reports it) ───────────────────────────
        /// <summary>CPU time of one kind of work: calls, total and worst milliseconds.</summary>
        public struct Cost
        {
            public int n; public double sumMs; public float maxMs;
            public float AvgMs => n > 0 ? (float)(sumMs / n) : 0f;
            public static void Add(ref Cost c, long t0)
            {
                float ms = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                c.n++; c.sumMs += ms; if (ms > c.maxMs) c.maxMs = ms;
            }
        }
        /// <summary>The impact layer's step per frame (rubble, stars, shadows, and from pass 101 the scorch marks and the
        /// pebbles' and shells' trails), and one tool hit's effects (HitFx.Play).</summary>
        public static Cost StepCost, HitCost;
    }
}

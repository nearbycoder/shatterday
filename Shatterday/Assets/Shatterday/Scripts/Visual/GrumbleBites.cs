using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Progress you can see on the Big Grumble itself.
    /// <list type="bullet">
    /// <item>Every crack takes a bite out of its outline as the hub's dome sees it, and the chunk that came out pops
    /// out of the notch and hangs beside it: a lump of the same rock with its broken face glowing, turned to the notch
    /// and to the hub. The cracks alone were lines on an unchanged rock, and "d5_hub looks the same as d1_hub apart from
    /// crack decals" (eval15, again in eval18). The rock a bite removes doesn't count as dug: the asteroid's starting
    /// volume shrinks with it, so the crack ladder and the win line stay where the dig put them.</item>
    /// <item>Where the digging went, kept as a short list of spots, shows from the hub and on the title as exaggerated
    /// craters: "show your real dug-out craters on the hub view of the Grumble, exaggerated" (eval18).</item>
    /// <item>The outline maths the shift report draws its before/after picture from (<see cref="View"/>).</item>
    /// </list>
    /// </summary>
    public class GrumbleBites : MonoBehaviour
    {
        VoxelWorld _world;
        GameSession _session;
        Material _mat;
        readonly List<Transform> _boulders = new List<Transform>();
        readonly List<(Transform t, Vector3 from, Vector3 to, Quaternion r0, float start)> _flying = new List<(Transform, Vector3, Vector3, Quaternion, float)>();
        readonly List<Vector3> _spinAxis = new List<Vector3>();
        readonly List<float> _spinRate = new List<float>();
        bool _carving;

        public static GrumbleBites Create(Transform parent, VoxelWorld world)
        {
            var go = new GameObject("GrumbleBites");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<GrumbleBites>();
            b._world = world;
            VoxelWorld.DigTap += b.OnDig;
            return b;
        }

        void OnDestroy() { VoxelWorld.DigTap -= OnDig; }

        Material Mat
        {
            get
            {
                if (_mat) return _mat;
                // vertex colours: the crust in the rock's own colour, the broken face (alpha) glowing like the core
                _mat = Mats.VertexToon();
                _mat.name = "Bite Chunk";
                _mat.SetFloat("_OutlineWidth", 0f);
                _mat.SetFloat("_NearFade", 3f);
                _mat.SetFloat("_NearShrink", 2f);
                GrumbleFace.Fogged(_mat);
                return _mat;
            }
        }

        /// <summary>How big bite <paramref name="i"/> is: the first few biggest, so the first week shows (pass 85;
        /// 10-13 m bites were still "the same rock except for crack lines" by day 5).</summary>
        public static float BiteRadius(int i) => i < 5 ? Mathf.Lerp(15.5f, 13.5f, i / 4f) : i < 14 ? Mathf.Lerp(12f, 13f, (i - 5) / 8f)
            // (pass 96 doubled the crack ladder: the later chunks are a little smaller, still over 10 m so they show
            // from the dome, so the free rock the bites take stays near what fourteen took)
            : 10.5f;

        /// <summary>Vertex colour for loose lumps that renders as the crust does from the hub and the title (the terrain
        /// shader settles the rock's cool material colours toward peach tops and rose flanks from orbit). Matched in
        /// the hub frame: (0.86, 0.74, 0.7) came out a saturated orange beside the tan rock. (Lumps in the material's
        /// own mauve, with gold broken faces, read as "purple and gold asteroids".)</summary>
        public static readonly Color CrustTone = new Color(0.76f, 0.74f, 0.7f);

        /// <summary>A loose lump of the Grumble (a bite's chunk, a crack's shed bits): crust in <see cref="CrustTone"/>,
        /// the broken face a dull ember rather than a bright gold.</summary>
        public static Mesh ChunkMesh(int seed, bool broken, Vector3? cut = null)
        {
            var mesh = Finale.RockMesh(new System.Random(seed), CrustTone, broken, cut);
            var cols = new List<Color>();
            mesh.GetColors(cols);
            for (int i = 0; i < cols.Count; i++)
                if (cols[i].a > 0.01f)
                {
                    float t = Mathf.InverseLerp(0.5f, 0.84f, cols[i].g);
                    var k = Color.Lerp(new Color(0.93f, 0.55f, 0.4f), new Color(0.98f, 0.7f, 0.5f), t);
                    k.a = 0.14f;
                    cols[i] = k;
                }
            mesh.SetColors(cols);
            mesh.name = "GrumbleChunk";
            return mesh;
        }

        /// <summary>Where bite <paramref name="i"/> lands: on the Grumble's outline as the hub's dome sees it every
        /// morning, never within 35° of a landing site.</summary>
        static void Spot(VoxelWorld w, GameSession s, int i, out Vector3 surf, out Vector3 n, out Vector3 t, out float r)
        {
            // (row, angle round the hub's line of sight: 0° is the picture's left, 90° up, 180° its right). Row 0
            // notches the outline, row 1 scoops just inside it. Since pass 96 the dome shows the whole Grumble down to
            // a little under its middle (the room wall hides the rest), so the chunks walk round the upper outline,
            // high shoulders first, side to side, then down the flanks; the crown gems fill the top. (Pass 85 had only
            // two clear stretches, 35-45° and 120-145°, between the dome's frame and the wall. Two earlier tries aimed
            // from the wrong place and carved hundreds of m³ behind the horizon without changing a pixel.)
            (int row, float phi)[] plan =
            {
                (0, 135f), (0, 42f), (0, 158f), (0, 20f), (0, 118f), (0, 60f), (0, 178f), (0, 2f), (0, 194f),
                (0, -12f), (1, 140f), (1, 38f), (1, 165f), (1, 14f), (1, 120f), (1, 62f), (1, 186f), (1, -4f),
                (0, 147f), (0, 31f), (0, 168f), (0, 10f), (1, 152f), (1, 26f), (1, 176f), (1, 6f), (0, 128f),
            };
            var (row, phi) = plan[i % plan.Length];
            phi += (i / plan.Length) * 5f;
            var eye = HubDiorama.OverviewEye(w.Center);
            var axis = (eye - w.Center).normalized;
            var basis = Quaternion.LookRotation(axis, Vector3.up);
            Vector3 right = basis * Vector3.right, up = basis * Vector3.up;
            Vector3 Dir(float th, float ph)
            {
                float a = ph * Mathf.Deg2Rad, b = th * Mathf.Deg2Rad;
                return (Mathf.Cos(b) * axis + Mathf.Sin(b) * (Mathf.Cos(a) * right + Mathf.Sin(a) * up)).normalized;
            }
            r = BiteRadius(i);
            float rr = r;
            // the bite and its side lobes reach about 1.5 r from the spot: never into the brows or the eyes. (Once
            // the shoulders were gone the outline walked in, and bites 6-8 ate the forehead, brows and all.)
            bool FaceClear(Vector3 d)
            {
                float rock = Mathf.Max(20f, (w.SurfacePoint(d) - w.Center).magnitude);
                foreach (var f in FaceKeep)
                    if (Vector3.Angle(d, GrumbleSculpt.Dir(f.x, f.y)) * Mathf.Deg2Rad * rock < rr * 1.5f + f.z) return false;
                return true;
            }
            for (int tries = 0; tries < 8; tries++)
            {
                // step out either side of the planned spot: 0, +5°, -5°, +10°, ...
                float off = (tries % 2 == 1 ? 1f : -1f) * ((tries + 1) / 2) * 5f;
                var d = Dir(62f, phi + off);
                bool clear = true;
                if (s?.Data?.sites != null) foreach (var site in s.Data.sites) if (Vector3.Angle(d, site.Dir) < 35f) { clear = false; break; }
                if (clear) { phi += off; break; }
            }
            // The rock is lumpy, so walk out from the face and keep the point that stands furthest from the
            // middle as the hub's camera sees it: that is where the outline really is along this angle. Spots too
            // near the face's features are skipped; if every one is, the bite goes out on the far edge.
            float best = -1f, bestTh = 78f;
            for (float th = 48f; th <= 78f; th += 2f)
            {
                var dth = Dir(th, phi);
                var p = w.SurfacePoint(dth);
                if ((p - w.Center).sqrMagnitude < 400f) continue;
                if (!FaceClear(Dir(th - (row == 1 ? 9f : 1f), phi))) continue;
                float ang = Vector3.Angle(p - eye, w.Center - eye);
                if (ang > best) { best = ang; bestTh = th; }
            }
            n = Dir(bestTh - (row == 1 ? 9f : 1f), phi);
            // along the outline (round the hub's axis), so the side lobes widen the notch where it shows
            t = Vector3.Cross(axis, n).normalized;
            surf = w.SurfacePoint(n);
        }

        /// <summary>Face features the bites keep clear of: (across, up, extra metres). The brows end to end, and the
        /// eyes with their sockets.</summary>
        static readonly Vector3[] FaceKeep =
        {
            new Vector3(5f, 23.5f, 3f), new Vector3(15f, 27f, 3f), new Vector3(26f, 29.5f, 3f),
            new Vector3(-5f, 23.5f, 3f), new Vector3(-15f, 27f, 3f), new Vector3(-26f, 29.5f, 3f),
            new Vector3(GrumbleSculpt.EyeX, GrumbleSculpt.EyeY, GrumbleSculpt.SocketR),
            new Vector3(-GrumbleSculpt.EyeX, GrumbleSculpt.EyeY, GrumbleSculpt.SocketR),
        };

        /// <summary>The three spheres a bite carves (centre, radius), the same in <see cref="Carve"/> and the report.</summary>
        static void Spheres(VoxelWorld w, GameSession s, int i, Vector4[] into)
        {
            Spot(w, s, i, out var p, out var nrm, out var tan, out float r);
            var bi = Vector3.Cross(nrm, tan);
            var rng = new System.Random(733 + i * 97);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var c0 = p + nrm * (0.2f * r);
            var c1 = p + tan * (0.75f * r) + nrm * (0.4f * r) + bi * R(-0.2f, 0.2f) * r;
            var c2 = p - tan * (0.65f * r) + nrm * (0.5f * r) + bi * R(-0.3f, 0.3f) * r;
            into[0] = new Vector4(c0.x, c0.y, c0.z, r);
            into[1] = new Vector4(c1.x, c1.y, c1.z, 0.72f * r);
            into[2] = new Vector4(c2.x, c2.y, c2.z, 0.55f * r);
        }

        static readonly Vector4[] _sph = new Vector4[3];

        /// <summary>Carves every bite earned and not yet taken (the morning a crack shows), with dust and the chunk
        /// popping out of the notch. Returns how many were carved.</summary>
        public int Carve(GameSession s, int upTo)
        {
            if (_world == null || !_world.IsReady || s?.S == null) { Debug.Log($"[SHATTERDAY] bites: world not ready ({_world != null})"); return 0; }
            _session = s;
            int from = s.S.bites, n = 0;
            if (upTo <= from) return 0;
            var res = new DigResult();
            double before = _world.RemainingVolume;
            _carving = true;
            for (int i = from; i < upTo; i++)
            {
                Spot(_world, s, i, out var p, out var nrm, out var tan, out float r);
                // (a ray that found no rock returns the centre: late in a run the rim there may be gone already)
                // (the boulder list stays one per bite, so Sync lines up on load)
                if ((p - _world.Center).magnitude < 20f) { Boulder(i, p, p, nrm, tan, r, false); continue; }
                Spheres(_world, s, i, _sph);
                foreach (var sp in _sph)
                {
                    res.Clear();
                    _world.DigSphere(new Vector3(sp.x, sp.y, sp.z), sp.w, 9999f, 99, res, false);
                }
                var col = VoxelMaterials.Get(VoxelMaterials.Grumblestone).color;
                FX.Puff(p, new Color(0.92f, 0.84f, 0.8f, 0.75f), 10, r * 0.8f, r * 0.9f, r * 0.7f, 2.4f);
                FX.Flash(p + nrm * r * 0.5f, new Color(1f, 0.6f, 0.3f, 0.9f), r * 2.6f, 0.35f);
                FX.Debris(p + nrm * r * 0.3f, nrm, col, 18, 10f, 1.4f);
                // the chunk pops out of the notch whole, then drifts off to its spot, measured from the notch's floor
                // as Sync does on load
                Boulder(i, p + nrm * (r * 0.15f), _world.SurfacePoint(nrm), nrm, tan, r, true);
                n++;
            }
            _carving = false;
            double removed = before - _world.RemainingVolume;
            // the bites aren't the player's dig: take them off the starting volume too, so Destroyed01 and the
            // crack ladder (initial - remaining) don't jump
            s.S.initialVolume = System.Math.Max(1.0, s.S.initialVolume - removed);
            _world.SetInitialVolume(s.S.initialVolume);
            s.S.remainingVolume = _world.RemainingVolume;
            s.S.bites = upTo;
            Debug.Log($"[SHATTERDAY] bites: carved {n} ({from}→{upTo}), {removed:0} m³ off the rim");
            return n;
        }

        /// <summary>Boulders for the bites already taken (load, new game, New Game+), the dig craters, and the day-1
        /// outline the report compares against.</summary>
        public void Sync(GameSession s)
        {
            if (_world == null || !_world.IsReady || s?.S == null) return;
            _session = s;
            int want = Mathf.Max(0, s.S.bites);
            while (_boulders.Count > want)
            {
                var b = _boulders[_boulders.Count - 1];
                if (b)
                {
                    var mf = b.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh) Destroy(mf.sharedMesh);
                    Destroy(b.gameObject);
                }
                _boulders.RemoveAt(_boulders.Count - 1);
                _spinAxis.RemoveAt(_spinAxis.Count - 1);
                _spinRate.RemoveAt(_spinRate.Count - 1);
            }
            for (int i = _boulders.Count; i < want; i++)
            {
                Spot(_world, s, i, out var p, out var nrm, out var tan, out float r);
                // (the notch is carved, so SurfacePoint finds its floor: the same base Carve used)
                Boulder(i, p, p, nrm, tan, r, false);
            }
            // the day-1 outline: a new game (or an older save) measures it now, before any bite
            if (s.S.outline0 == null || s.S.outline0.Length != OutlineN)
            {
                s.S.outline0 = new float[OutlineN];
                Outline(_world, s.S.outline0);
            }
            // (pass 96: the dig craters are no longer drawn. From the dome they "read as smudges", and the report
            // had to own up that they were "drawn big", eval19. The chunks knocked off the rim carry the progress now.
            // The spots are still kept, for anything that wants to show where the digging went.)
            if (DrawScars) SyncScars(s);
        }

        /// <summary>Draw the dig craters on the hub's Grumble and in the report (off since pass 96).</summary>
        public static bool DrawScars = false;

        void Boulder(int i, Vector3 from, Vector3 floor, Vector3 nrm, Vector3 tan, float r, bool fly)
        {
            var rng = new System.Random(911 + i * 53);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var go = new GameObject("BiteChunk_" + i);
            go.transform.SetParent(transform, false);
            // a lump of the Grumble, sheared flat where it broke (local +Z). Smaller than the hole it left and well
            // clear of it, so the notch in the outline stays the thing you see: 20-24 m lumps parked against the rim
            // hid their own notches in the first try
            var mesh = ChunkMesh(5501 + i * 31, true, Vector3.forward);
            mesh.name = "BiteChunk";
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            float scale = r * R(0.7f, 0.85f);
            var to = floor + nrm * (r * 1.6f + R(3f, 6f)) + tan * (r * R(0.2f, 0.5f) * (i % 2 == 0 ? 1f : -1f));
            // the broken face looks back at the notch and a little toward the hub, where the dome can see it glow
            var eye = HubDiorama.OverviewEye(_world.Center);
            var face = (-nrm + (eye - to).normalized * 0.9f).normalized;
            var rot = Quaternion.LookRotation(face, Vector3.Cross(face, tan).sqrMagnitude > 1e-4f ? Vector3.Cross(face, tan) : Vector3.up);
            go.transform.rotation = rot;
            go.transform.position = fly ? from : to;
            go.transform.localScale = Vector3.one * scale;
            _boulders.Add(go.transform);
            // a slow roll about the broken face's own axis, so the glow stays turned to the notch
            _spinAxis.Add(Vector3.forward);
            _spinRate.Add(R(-5f, 5f));
            if (fly) _flying.Add((go.transform, from, to, rot, Time.unscaledTime));
        }

        void Update()
        {
            for (int i = 0; i < _boulders.Count; i++)
                if (_boulders[i]) _boulders[i].Rotate(_spinAxis[i], _spinRate[i] * Time.deltaTime, Space.Self);
            for (int i = _flying.Count - 1; i >= 0; i--)
            {
                var f = _flying[i];
                if (!f.t) { _flying.RemoveAt(i); continue; }
                // out of the hole whole: a jolt, then a slow drift as it comes free
                float k = Mathf.Clamp01((Time.unscaledTime - f.start) / 2.6f);
                float e = 1f - (1f - k) * (1f - k) * (1f - k);
                f.t.position = Vector3.Lerp(f.from, f.to, e);
                if (k >= 1f) _flying.RemoveAt(i);
            }
            bool showScars = _scarMr && GameModeShowsScars();
            if (_scarMr && _scarMr.enabled != showScars) _scarMr.enabled = showScars;
        }

        // ───────────────────── where the digging went ─────────────────────
        const int MaxSpots = 40;
        static readonly float SpotCos = Mathf.Cos(7f * Mathf.Deg2Rad);

        static bool GameModeShowsScars()
        {
            var g = Shatterday.Game.GameRoot.I;
            return g != null && g.Current != Shatterday.Game.GameRoot.Mode.Shift && g.Current != Shatterday.Game.GameRoot.Mode.Ending;
        }

        /// <summary>Every dig in a shift adds to the nearest spot (within 7°) or starts a new one.</summary>
        void OnDig(Vector3 at, float vol)
        {
            if (_carving || vol <= 0f || _world == null || _session?.S == null) return;
            var g = Shatterday.Game.GameRoot.I;
            if (g == null || g.Current != Shatterday.Game.GameRoot.Mode.Shift) return;
            var spots = _session.S.digSpots;
            if (spots == null) return;
            var d = at - _world.Center;
            if (d.sqrMagnitude < 1f) return;
            d.Normalize();
            int best = -1; float bc = -2f;
            for (int i = 0; i < spots.Count; i++)
            {
                var s = spots[i];
                float c = s.x * d.x + s.y * d.y + s.z * d.z;
                if (c > bc) { bc = c; best = i; }
            }
            if (best >= 0 && (bc > SpotCos || spots.Count >= MaxSpots))
            {
                var s = spots[best];
                float wv = s.w + vol;
                var nd = (new Vector3(s.x, s.y, s.z) * s.w + d * vol) / wv;
                nd.Normalize();
                spots[best] = new Vector4(nd.x, nd.y, nd.z, wv);
            }
            else spots.Add(new Vector4(d.x, d.y, d.z, vol));
        }

        MeshRenderer _scarMr;
        Mesh _scarMesh;
        string _scarKey = "";
        readonly List<Vector3> _sv = new List<Vector3>();
        readonly List<int> _sFloor = new List<int>(), _sRim = new List<int>();

        /// <summary>How wide the crater drawn for <paramref name="vol"/> m³ of digging is: about twice the bowl that much
        /// rock would make, so a day's dig shows from 140 m.</summary>
        public static float ScarRadius(float vol) => Mathf.Clamp(1.6f * Mathf.Pow(Mathf.Max(0f, vol), 1f / 3f), 4f, 11f);
        public const float ScarMinVolume = 12f;

        void SyncScars(GameSession s)
        {
            var spots = s.S.digSpots;
            int shown = 0; float total = 0f;
            if (spots != null) foreach (var sp in spots) if (sp.w >= ScarMinVolume) { shown++; total += sp.w; }
            string key = shown + ":" + total.ToString("0") + ":" + s.S.bites;
            if (key == _scarKey) return;
            _scarKey = key;
            if (_scarMesh == null)
            {
                var go = new GameObject("DigScars");
                go.transform.SetParent(transform, false);
                _scarMesh = new Mesh { name = "DigScars" };
                go.AddComponent<MeshFilter>().sharedMesh = _scarMesh;
                _scarMr = go.AddComponent<MeshRenderer>();
                _scarMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // (muted: a cream rim round a violet floor in the middle of the face read as a gaping snout, tour 11)
                var floor = new Material(Mats.Toon(new Color(0.56f, 0.45f, 0.56f))) { name = "Scar Floor" };
                floor.SetFloat("_OutlineWidth", 0f);
                floor.SetFloat("_Bands", 2f);
                floor.SetFloat("_ViewBias", 1.0f);
                var rim = new Material(Mats.Toon(new Color(0.9f, 0.76f, 0.69f))) { name = "Scar Rim" };
                rim.SetFloat("_OutlineWidth", 0f);
                rim.SetFloat("_Bands", 2f);
                rim.SetFloat("_ViewBias", 1.1f);
                _scarMr.sharedMaterials = new[] { floor, rim };
            }
            _sv.Clear(); _sFloor.Clear(); _sRim.Clear();
            if (spots != null)
                for (int i = 0; i < spots.Count; i++)
                    if (spots[i].w >= ScarMinVolume) Scar(new Vector3(spots[i].x, spots[i].y, spots[i].z), ScarRadius(spots[i].w), i);
            _scarMesh.Clear();
            _scarMesh.SetVertices(_sv);
            _scarMesh.subMeshCount = 2;
            _scarMesh.SetTriangles(_sFloor, 0);
            _scarMesh.SetTriangles(_sRim, 1);
            _scarMesh.RecalculateNormals();
            _scarMesh.RecalculateBounds();
            Debug.Log($"[SHATTERDAY] dig scars: {shown} craters for {total:0} m³");
        }

        /// <summary>One crater laid on the rock: a dark jagged bowl inside a pale rim of thrown-up rock. Draped over
        /// the surface ring by ring, each triangle wound to face out of the rock, and any triangle standing up off it
        /// (a ring that found a brow or a pad edge) left out. The first try laid a fan of three rings wound both ways
        /// on shared corners: the normals cancelled into a black polygon, and its long triangles stood up as cream
        /// facets between the eyes.</summary>
        void Scar(Vector3 dir, float radius, int seed)
        {
            const int Seg = 22;
            float R = Mathf.Max(20f, (_world.SurfacePoint(dir) - _world.Center).magnitude);
            radius = ScarFit(_world, dir, radius);
            if (radius < 3f) return;
            var rng = new System.Random(3307 + seed * 41);
            var tA = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var tB = Vector3.Cross(dir, tA);
            var origin = transform.position;
            Vector3 At(float ang, float rad, float lift)
            {
                float a = rad / R;
                var d = (dir * Mathf.Cos(a) + (tA * Mathf.Cos(ang) + tB * Mathf.Sin(ang)) * Mathf.Sin(a)).normalized;
                return _world.SurfacePoint(d) + d * lift - origin;
            }
            float[] jag = new float[Seg], jagO = new float[Seg];
            for (int k = 0; k < Seg; k++) { jag[k] = 0.85f + 0.2f * (float)rng.NextDouble(); jagO[k] = 0.98f + 0.1f * (float)rng.NextDouble(); }
            // rings: the floor at four radii, the rim's inner edge on the floor's edge, its outer edge
            float[] fr = { 0.3f, 0.55f, 0.8f, 1f };
            int c = _sv.Count;
            _sv.Add(At(0f, 0f, 0.3f));
            for (int ring = 0; ring < fr.Length; ring++)
                for (int k = 0; k < Seg; k++)
                    _sv.Add(At(k * Mathf.PI * 2f / Seg, radius * 0.72f * jag[k] * fr[ring], 0.3f));
            int rimIn = _sv.Count;
            for (int k = 0; k < Seg; k++) _sv.Add(At(k * Mathf.PI * 2f / Seg, radius * 0.72f * jag[k], 0.34f));
            int rimOut = _sv.Count;
            for (int k = 0; k < Seg; k++) _sv.Add(At(k * Mathf.PI * 2f / Seg, radius * jagO[k], 0.34f));
            int V(int ring, int k) => c + 1 + ring * Seg + (k % Seg);
            for (int k = 0; k < Seg; k++)
            {
                ScarTri(c, V(0, k), V(0, k + 1), _sFloor, origin);
                for (int ring = 1; ring < fr.Length; ring++)
                {
                    ScarTri(V(ring - 1, k), V(ring, k), V(ring, k + 1), _sFloor, origin);
                    ScarTri(V(ring - 1, k), V(ring, k + 1), V(ring - 1, k + 1), _sFloor, origin);
                }
                int i0 = rimIn + k, i1 = rimIn + (k + 1) % Seg, o0 = rimOut + k, o1 = rimOut + (k + 1) % Seg;
                ScarTri(i0, o0, o1, _sRim, origin);
                ScarTri(i0, o1, i1, _sRim, origin);
            }
        }

        /// <summary>A crater's radius, shrunk to keep clear of the eyes and the mouth: over a socket it read as a
        /// bruise, and over the scowl (tour 11) its rim smudged the mouth away. Under 3 m it isn't drawn.</summary>
        public static float ScarFit(VoxelWorld w, Vector3 dir, float radius)
        {
            float R = Mathf.Max(20f, (w.SurfacePoint(dir) - w.Center).magnitude);
            float Room(float ax, float ay, float keep) => Vector3.Angle(dir, GrumbleSculpt.Dir(ax, ay)) * Mathf.Deg2Rad * R - keep;
            for (int e = -1; e <= 1; e += 2) radius = Mathf.Min(radius, Room(e * GrumbleSculpt.EyeX, GrumbleSculpt.EyeY, GrumbleSculpt.SocketR + 1f) / 1.1f);
            for (int k = 0; k <= 8; k++)
            {
                float x = -1f + k / 4f;
                radius = Mathf.Min(radius, Room(x * GrumbleSculpt.MouthHalf, GrumbleSculpt.MouthLine(x), 4f) / 1.1f);
            }
            return radius;
        }

        /// <summary>One crater triangle, facing out of the rock, or nothing if it stands more than 60° off the
        /// ground under it.</summary>
        void ScarTri(int a, int b, int c, List<int> into, Vector3 origin)
        {
            Vector3 A = _sv[a], B = _sv[b], C = _sv[c];
            var n = Vector3.Cross(B - A, C - A);
            float len = n.magnitude;
            if (len < 1e-5f) return;
            var radial = ((A + B + C) / 3f + origin - _world.Center).normalized;
            float cos = Vector3.Dot(n / len, radial);
            if (Mathf.Abs(cos) < 0.5f) return;
            if (cos > 0f) { into.Add(a); into.Add(b); into.Add(c); }
            else { into.Add(a); into.Add(c); into.Add(b); }
        }

        // ───────────────────── the report's picture ─────────────────────
        public const int OutlineN = 72;

        /// <summary>The hub's view of the Grumble as a pinhole picture: forward from the dome's eye to the rock's middle.</summary>
        public static void ViewFrame(VoxelWorld w, out Vector3 eye, out Vector3 f, out Vector3 r, out Vector3 u)
        {
            eye = HubDiorama.OverviewEye(w.Center);
            f = (w.Center - eye).normalized;
            r = Vector3.Cross(Vector3.up, f).normalized;
            u = Vector3.Cross(f, r);
        }

        /// <summary>A world point in that picture (tan units: 1 = 45° off the middle), +x right, +y up.</summary>
        public static Vector2 Project(Vector3 p, Vector3 eye, Vector3 f, Vector3 r, Vector3 u)
        {
            var v = p - eye;
            float z = Mathf.Max(1f, Vector3.Dot(v, f));
            return new Vector2(Vector3.Dot(v, r) / z, Vector3.Dot(v, u) / z);
        }

        /// <summary>
        /// The Grumble's outline from the hub's eye, as the distance from the middle of the picture at each of
        /// <see cref="OutlineN"/> angles (k·5°, counter-clockwise from the right). Every surface point straight out from
        /// the centre in the plane through the line of sight at that angle projects onto that ray, so the outline there
        /// is the furthest of them. About 2,000 short ray casts.
        /// </summary>
        public static void Outline(VoxelWorld w, float[] into)
        {
            ViewFrame(w, out var eye, out var f, out var r, out var u);
            float dist = (w.Center - eye).magnitude;
            for (int k = 0; k < into.Length; k++)
            {
                float a = k * Mathf.PI * 2f / into.Length;
                var side = r * Mathf.Cos(a) + u * Mathf.Sin(a);
                float best = 0f;
                for (float th = 30f; th <= 104f; th += 2.5f)
                {
                    float b = th * Mathf.Deg2Rad;
                    var d = (-f * Mathf.Cos(b) + side * Mathf.Sin(b)).normalized;
                    var p = w.SurfacePoint(d);
                    if ((p - w.Center).sqrMagnitude < 9f) continue;
                    var q = Project(p, eye, f, r, u);
                    float rho = Vector2.Dot(q, new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
                    if (rho > best) best = rho;
                }
                into[k] = best > 0f ? best : 56f / dist;
            }
        }

        /// <summary>Everything the shift report's Grumble picture needs, measured now.</summary>
        public sealed class ViewData
        {
            public float[] day1, now;
            /// <summary>Bites earned and not yet carved (they break off tomorrow morning): centre and radius in the picture.</summary>
            public readonly List<Vector3> pending = new List<Vector3>();
            /// <summary>The next bite after those, still to be earned.</summary>
            public readonly List<Vector3> next = new List<Vector3>();
            public readonly List<Vector2> eyes = new List<Vector2>();
            /// <summary>Dig craters on the side the hub sees: centre and drawn radius in the picture.</summary>
            public readonly List<Vector3> scars = new List<Vector3>();
            public int bitesTaken, bitesPending;
            public float nextProgress;
        }

        public static ViewData View(VoxelWorld w, GameSession s)
        {
            if (w == null || !w.IsReady || s?.S == null) return null;
            var vd = new ViewData { now = new float[OutlineN] };
            Outline(w, vd.now);
            vd.day1 = s.S.outline0 != null && s.S.outline0.Length == OutlineN ? s.S.outline0 : vd.now;
            ViewFrame(w, out var eye, out var f, out var r, out var u);
            int earned = GrumbleCracks.StageFor(s.Destroyed01);
            vd.bitesTaken = Mathf.Min(s.S.bites, earned);
            vd.bitesPending = Mathf.Max(0, earned - s.S.bites);
            void Add(int i, List<Vector3> into)
            {
                Spheres(w, s, i, _sph);
                foreach (var sp in _sph)
                {
                    var c = new Vector3(sp.x, sp.y, sp.z);
                    var q = Project(c, eye, f, r, u);
                    float d = Mathf.Max(1f, Vector3.Dot(c - eye, f));
                    into.Add(new Vector3(q.x, q.y, sp.w / d));
                }
            }
            for (int i = s.S.bites; i < earned && i < s.S.bites + 3; i++) Add(i, vd.pending);
            if (earned < GrumbleCracks.Thresholds.Length)
            {
                Add(earned, vd.next);
                var th = GrumbleCracks.Thresholds;
                float lo = earned > 0 ? th[earned - 1] : 0f;
                vd.nextProgress = Mathf.Clamp01(Mathf.InverseLerp(lo, th[earned], s.Destroyed01));
            }
            for (int e = -1; e <= 1; e += 2)
            {
                var d = GrumbleSculpt.Dir(e * GrumbleSculpt.EyeX, GrumbleSculpt.EyeY);
                vd.eyes.Add(Project(w.SurfacePoint(d) + d * 2f, eye, f, r, u));
            }
            if (DrawScars && s.S.digSpots != null)
                foreach (var sp in s.S.digSpots)
                {
                    if (sp.w < ScarMinVolume) continue;
                    var d = new Vector3(sp.x, sp.y, sp.z);
                    // only the side the hub faces, and not past the rim
                    if (Vector3.Dot(d, -f) < 0.25f) continue;
                    float rad = ScarFit(w, d, ScarRadius(sp.w));
                    if (rad < 3f) continue;
                    var p = w.SurfacePoint(d);
                    float z = Mathf.Max(1f, Vector3.Dot(p - eye, f));
                    var q = Project(p, eye, f, r, u);
                    vd.scars.Add(new Vector3(q.x, q.y, rad / z));
                }
            return vd;
        }
    }
}

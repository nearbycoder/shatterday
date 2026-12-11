using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// Progress you can see from the hub: glowing fissures spread across the Big Grumble's face as the dig
    /// goes on. Each threshold of rock dug away opens one more crack, and every crack knocks a chunk off the rim the
    /// next morning (<see cref="GrumbleBites"/>), so the morning view through the Turnip's dome changes long before
    /// the percentage looks big.
    /// </summary>
    public class GrumbleCracks : MonoBehaviour
    {
        /// <summary>
        /// Fraction of the Grumble dug away at which each crack opens. Pass 96 took the ladder from 14 to 27 cracks so
        /// the chunk beat keeps coming. Pass 102 front-loads it: "front-load the crack thresholds so the first 10 days show
        /// obvious damage" (eval20). The first twelve rise by about half each time (0.004% to 1.05%), so on eval20's sim
        /// curves a chunk breaks off nearly every morning of the first week: 7-11 cracks by day 10 (was 4-7) and 13-15 by
        /// day 20 (was 9-11). The rest spread over the slow middle and end of the dig, at most 4-6 days apart.
        /// </summary>
        public static readonly float[] Thresholds =
        {
            0.00004f, 0.00015f, 0.0003f, 0.0005f, 0.0008f, 0.0012f, 0.0018f, 0.0026f, 0.0037f, 0.0052f, 0.0075f, 0.0105f,
            0.015f, 0.022f, 0.032f, 0.047f, 0.07f, 0.1f, 0.15f, 0.22f, 0.3f, 0.4f, 0.5f, 0.62f, 0.75f, 0.87f, 0.965f,
        };

        public static int StageFor(float destroyed01)
        {
            int n = 0;
            while (n < Thresholds.Length && destroyed01 >= Thresholds[n]) n++;
            return n;
        }

        VoxelWorld _world;
        MeshFilter _mf;
        Mesh _mesh;
        int _built = -1;

        public static GrumbleCracks Create(Transform parent, VoxelWorld world)
        {
            var go = new GameObject("GrumbleCracks");
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<GrumbleCracks>();
            c._world = world;
            c._mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            // the dark lip has no ink outline: outlined segments read as black stripes ("hazard tape"), not a crack
            var lip = new Material(Mats.Toon(new Color(0.24f, 0.12f, 0.16f))) { name = "Crack Lip" };
            lip.SetFloat("_OutlineWidth", 0f);
            lip.SetFloat("_Bands", 1f);
            lip.SetFloat("_ViewBias", 2.2f);
            // the molten line inside: thin, amber, no ink outline (a wide lemon band beside a dark one read as tape)
            var glow = new Material(Mats.Toon(new Color(1f, 0.46f, 0.18f), new Color(1f, 0.34f, 0.08f) * 2.2f)) { name = "Crack Glow" };
            glow.SetFloat("_OutlineWidth", 0f);
            glow.SetFloat("_ViewBias", 2.2f);
            mr.sharedMaterials = new[] { lip, glow };
            mr.shadowCastingMode = ShadowCastingMode.Off;
            c._glowMat = glow;
            GrumbleFace.Fogged(lip); GrumbleFace.Fogged(glow);
            c._glowEm = glow.GetColor(EmissionId);
            c._mesh = new Mesh { name = "Cracks" };
            c._mf.sharedMesh = c._mesh;
            return c;
        }

        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        Material _glowMat;
        Color _glowEm;

        /// <summary>The ending: every crack still to come tears open at once and the fissures flare white-hot, so the
        /// light inside pours out of them just before the Grumble breaks (<paramref name="heat"/> 0 = normal, 1 = full).</summary>
        public void Flare(float heat)
        {
            if (!_glowMat) return;
            var hot = Color.Lerp(_glowEm, new Color(1f, 0.82f, 0.55f) * 6f, Mathf.Clamp01(heat));
            _glowMat.SetColor(EmissionId, hot);
        }

        /// <summary>Opens every crack left on the ladder over <see cref="RevealSeconds"/> (the ending).</summary>
        public void TearAll()
        {
            int from = _built;
            // (at most eight more: each new fissure is a few hundred surface rays, and this runs in one frame)
            int to = Mathf.Min(Thresholds.Length, from + 8);
            if (to <= from) return;
            _built = to;
            Build(to);
            Reveal(from);
        }

        /// <summary>Show as many cracks as the dig has earned (cheap; only rebuilds when the count changes).</summary>
        public void Sync(float destroyed01, bool force = false)
        {
            int n = StageFor(destroyed01);
            if (n == _built && !force) return;
            if (force || n < _built) { _paths.Clear(); _edges.Clear(); _gone.Clear(); }     // a new asteroid (new game, New Game+): walk fresh fissures
            _built = n;
            Build(n);
        }

        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<int> _dark = new List<int>(), _glow = new List<int>();

        // each crack's fissure lines (trunk + branches), walked once and kept: the reveal re-ribbons them every frame
        readonly Dictionary<int, List<(List<Vector3> pts, float width)>> _paths = new Dictionary<int, List<(List<Vector3>, float)>>();
        int _revealFrom = int.MaxValue;
        float _revealStart, _revealT = 1f;
        public const float RevealSeconds = 1.8f;

        /// <summary>Cracks from index <paramref name="from"/> on tear open along their length over a couple of seconds,
        /// knocking their chunks loose (the morning a new crack shows).</summary>
        public void Reveal(int from)
        {
            if (from >= _built) return;
            _revealFrom = from; _revealStart = Time.unscaledTime; _revealT = 0f;
            Build(_built);
            for (int i = Mathf.Min(from * 3, _chunks.Count); i < _chunks.Count; i++) _chunks[i].localScale = Vector3.one * 0.01f;
        }

        public bool Revealing => _revealT < 1f;

        List<(List<Vector3> pts, float width)> PathsFor(int i)
        {
            if (_paths.TryGetValue(i, out var list)) return list;
            list = new List<(List<Vector3>, float)>();
            var rng = new System.Random(1009 + i * 7919);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // first cracks start right on the face (forehead, cheeks); later ones wander wider
            float spread = Mathf.Lerp(1f, 2.2f, i / 12f);
            float ax = R(-30f, 30f) * spread, ay = R(-18f, 32f) * Mathf.Min(spread, 1.6f);
            float heading = R(0f, 360f);
            int steps = 10 + (int)R(0f, 7f) + i;
            // wide enough to read from the hub (2-3 m fissures were a hairline on a 70 m face)
            float width = Mathf.Lerp(4.2f, 5.6f, i / 12f);
            Walk(ax, ay, heading, steps, width, rng, list);
            _paths[i] = list;
            return list;
        }

        void Build(int count)
        {
            _v.Clear(); _dark.Clear(); _glow.Clear();
            if (_world && _world.IsReady)
                for (int i = 0; i < count; i++)
                {
                    float grow = i >= _revealFrom ? Mathf.SmoothStep(0f, 1f, _revealT) : 1f;
                    foreach (var (pts, width) in PathsFor(i))
                    {
                        int n = grow >= 1f ? pts.Count : Mathf.Max(0, Mathf.RoundToInt(pts.Count * grow));
                        if (n < 2) continue;
                        var e = EdgesFor(pts, width);
                        // (pass 102) a stretch whose rock a bite has since carried off goes with it: the ribbons were
                        // left hanging in the air over the notch
                        var gone = GoneFor(pts);
                        for (int a = 0; a < n;)
                        {
                            while (a < n && gone[a]) a++;
                            int b = a;
                            while (b < n && !gone[b]) b++;
                            if (b - a >= 2) { Strip(e.dark, 3, a, b, _dark); Strip(e.glow, 2, a, b, _glow); }
                            a = b;
                        }
                    }
                }
            _mesh.Clear();
            _mesh.SetVertices(_v);
            _mesh.subMeshCount = 2;
            _mesh.SetTriangles(_dark, 0);
            _mesh.SetTriangles(_glow, 1);
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            Shed(count);
        }

        // ── the Grumble sheds: every crack knocks a few chunks loose that drift beside it ──
        readonly List<Transform> _chunks = new List<Transform>();
        Material _chunkMat;
        readonly Mesh[] _chunkMeshes = new Mesh[8];

        void Shed(int count)
        {
            if (!_world || !_world.IsReady) return;
            int want = Mathf.Min(count * 3, 42);
            if (_chunkMat == null)
            {
                // lumps of the Grumble in its crust colours with a glowing broken face (pass 85: the flat purple chips
                // read as gems or litter, not as rock knocked off the face), dissolving at the lens like the other loose
                // rocks: in a shift these hang in the sky and the camera can reach them
                _chunkMat = Mats.VertexToon();
                _chunkMat.name = "Shed Chunks";
                _chunkMat.SetFloat("_OutlineWidth", 0f);
                _chunkMat.SetFloat("_NearFade", 3f);
                _chunkMat.SetFloat("_NearShrink", 2f);
                GrumbleFace.Fogged(_chunkMat);
                for (int k = 0; k < _chunkMeshes.Length; k++) _chunkMeshes[k] = GrumbleBites.ChunkMesh(4243 + k * 17, k % 4 != 3);
            }
            var radius = _world.Size * _world.voxelSize * 0.5f;
            while (_chunks.Count < want)
            {
                int i = _chunks.Count;
                var rng = new System.Random(4241 + i * 131);
                float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
                // the first ones drift off the cheeks and brow, where the hub's view of the face can see them
                // (they used to hang round the back, so five days of digging changed nothing you could see);
                // later ones go round the rim
                float side = (i & 1) == 0 ? 1f : -1f;
                // (above the brow, round the crown: the hub's room wall hides everything lower, and at ±40-60° they
                // fell outside its view entirely; eval9's day-5 hub showed none)
                var dir = i < 18
                    ? Quaternion.Euler(R(-42f, -16f), side * R(10f, 38f), 0f) * GrumbleFace.FaceDir
                    : Quaternion.Euler(R(-55f, 55f), R(70f, 290f), 0f) * GrumbleFace.FaceDir;
                var surf = _world.SurfacePoint(dir.normalized);
                var go = new GameObject("ShedChunk");
                go.transform.SetParent(transform, false);
                go.transform.position = surf + dir.normalized * (i < 18 ? R(3f, 10f) : R(6f, radius * 0.35f));
                go.transform.rotation = Quaternion.Euler(R(0f, 360f), R(0f, 360f), R(0f, 360f));
                go.transform.localScale = Vector3.one * R(2.5f, 7f);
                _chunkHome.Add(go.transform.position); _chunkSurf.Add(surf); _chunkScale.Add(go.transform.localScale.x);
                go.AddComponent<MeshFilter>().sharedMesh = _chunkMeshes[i % _chunkMeshes.Length];
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = _chunkMat;
                _chunks.Add(go.transform);
                _spin.Add(new Vector3(R(-6f, 6f), R(-6f, 6f), R(-6f, 6f)));
            }
            for (int i = 0; i < _chunks.Count; i++) _chunks[i].gameObject.SetActive(i < want);
        }

        readonly List<Vector3> _spin = new List<Vector3>();

        void Update()
        {
            for (int i = 0; i < _chunks.Count; i++)
                if (_chunks[i].gameObject.activeSelf) _chunks[i].Rotate(_spin[i] * Time.deltaTime, Space.Self);
            if (_revealT < 1f)
            {
                _revealT = Mathf.Clamp01((Time.unscaledTime - _revealStart) / RevealSeconds);
                Build(_built);
                // the new crack's chunks burst off the surface as it reaches them, then drift to their spots
                for (int i = Mathf.Min(_revealFrom * 3, _chunks.Count); i < _chunks.Count && i < _chunkHome.Count; i++)
                {
                    if (!_chunks[i].gameObject.activeSelf) continue;
                    float k = Mathf.Clamp01((_revealT - 0.35f) / 0.65f);
                    float e = 1f - (1f - k) * (1f - k);
                    _chunks[i].position = Vector3.Lerp(_chunkSurf[i], _chunkHome[i], e);
                    _chunks[i].localScale = k > 0f ? Vector3.one * _chunkScale[i] * Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(k * 2f)) : Vector3.one * 0.01f;
                    if (k > 0f && !_chunkPopped.Contains(i))
                    {
                        _chunkPopped.Add(i);
                        FX.Puff(_chunkSurf[i], new Color(0.92f, 0.84f, 0.8f, 0.7f), 4, 4f, 5f, 3f, 1.6f);
                        FX.Flash(_chunkSurf[i], new Color(1f, 0.6f, 0.3f, 0.9f), 9f, 0.25f);
                    }
                }
                if (_revealT >= 1f) { _revealFrom = int.MaxValue; _chunkPopped.Clear(); }
            }
        }

        readonly List<Vector3> _chunkHome = new List<Vector3>(), _chunkSurf = new List<Vector3>();
        readonly List<float> _chunkScale = new List<float>();
        readonly HashSet<int> _chunkPopped = new HashSet<int>();

        const int Sub = 4;   // surface samples per step: a straight ribbon between sparse points dipped in and out of
                             // the faceted rock, so the lip and the glow showed in turns ("hazard tape", eval10)

        void Walk(float ax, float ay, float heading, int steps, float width, System.Random rng, List<(List<Vector3>, float)> into)
        {
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var pts = new List<Vector3>();
            var basis = Quaternion.LookRotation(GrumbleFace.FaceDir, Vector3.up);
            Vector3 prev = Vector3.zero;
            for (int s = 0; s <= steps; s++)
            {
                // jagged, like a real fissure: each point kinks a little to one side of the heading
                float kink = R(-0.7f, 0.7f);
                float kx = -Mathf.Sin(heading * Mathf.Deg2Rad) * kink, ky = Mathf.Cos(heading * Mathf.Deg2Rad) * kink;
                var dir = basis * Quaternion.Euler(-(ay + ky), ax + kx, 0f) * Vector3.forward;
                if (s == 0) pts.Add(_world.SurfacePoint(dir));
                else for (int k = 1; k <= Sub; k++) pts.Add(_world.SurfacePoint(Vector3.Slerp(prev, dir, k / (float)Sub)));
                prev = dir;
                heading += R(-28f, 28f);
                ax += Mathf.Cos(heading * Mathf.Deg2Rad) * 2.1f;
                ay += Mathf.Sin(heading * Mathf.Deg2Rad) * 2.1f;
                // a side branch now and then
                if (s > 2 && s < steps - 3 && rng.NextDouble() < 0.12)
                    Walk(ax, ay, heading + (rng.NextDouble() < 0.5 ? 60f : -60f), steps / 3, width * 0.55f, rng, into);
            }
            into.Add((pts, width));
        }

        // each path's ribbon edges, laid onto the rock and kept. A flat ribbon 4-7 m wide lifted off its centre line
        // was cut by every bump it crossed, so the dark lip and the glow showed in diagonal turns: "hazard tape"
        // (eval10, still on the title in eval11). Every edge vertex now sits on the surface under it.
        readonly Dictionary<List<Vector3>, (Vector3[] dark, Vector3[] glow)> _edges = new Dictionary<List<Vector3>, (Vector3[], Vector3[])>();

        (Vector3[] dark, Vector3[] glow) EdgesFor(List<Vector3> pts, float width)
        {
            if (_edges.TryGetValue(pts, out var e)) return e;
            int c = pts.Count;
            var dark = new Vector3[c * 3];
            var glow = new Vector3[c * 2];
            for (int i = 0; i < c; i++)
            {
                var p = pts[i];
                var n = (p - _world.Center).normalized;
                var t = pts[Mathf.Min(i + 1, c - 1)] - pts[Mathf.Max(i - 1, 0)];
                var side = Vector3.Cross(n, t).normalized;
                // tapers to a point at both ends, widest a third of the way along
                float k = c > 1 ? (float)i / (c - 1) : 0f;
                float taper = Mathf.Sin(Mathf.Clamp01(k * 1.25f) * Mathf.PI) * Mathf.Lerp(1f, 0.55f, k);
                float wd = width * 0.625f * taper, wg = width * 0.13f * taper;
                dark[i * 3] = OnSurface(p - side * wd, 0.2f);
                dark[i * 3 + 1] = OnSurface(p, 0.2f);
                dark[i * 3 + 2] = OnSurface(p + side * wd, 0.2f);
                glow[i * 2] = OnSurface(p - side * wg, 0.45f);
                glow[i * 2 + 1] = OnSurface(p + side * wg, 0.45f);
            }
            e = (dark, glow);
            _edges[pts] = e;
            return e;
        }

        Vector3 OnSurface(Vector3 q, float lift)
        {
            var d = (q - _world.Center).normalized;
            return _world.SurfacePoint(d) + d * lift;
        }

        readonly Dictionary<List<Vector3>, bool[]> _gone = new Dictionary<List<Vector3>, bool[]>();

        /// <summary>Which points of a fissure no longer lie on the rock (a bite carved it away): measured once a morning.</summary>
        bool[] GoneFor(List<Vector3> pts)
        {
            if (_gone.TryGetValue(pts, out var g)) return g;
            g = new bool[pts.Count];
            var C = _world.Center;
            for (int i = 0; i < pts.Count; i++)
            {
                var d = pts[i] - C;
                float m = d.magnitude;
                if (m < 1f) continue;
                g[i] = m - (_world.SurfacePoint(d / m) - C).magnitude > 2.5f;
            }
            _gone[pts] = g;
            return g;
        }

        /// <summary>The rock under the cracks has changed (a bite): find again which stretches still lie on it.</summary>
        public void Resurface()
        {
            _gone.Clear();
            if (_built > 0) Build(_built);
        }

        /// <summary>A strip <paramref name="across"/> vertices wide along rows <paramref name="from"/> to <paramref name="to"/>
        /// (exclusive) of <paramref name="rows"/>.</summary>
        void Strip(Vector3[] rows, int across, int from, int to, List<int> tris)
        {
            int start = _v.Count;
            int n = to - from;
            for (int i = from * across; i < to * across; i++) _v.Add(rows[i]);
            for (int i = 0; i < n - 1; i++)
                for (int a = 0; a < across - 1; a++)
                {
                    int v00 = start + i * across + a, v01 = v00 + 1, v10 = v00 + across, v11 = v10 + 1;
                    tris.Add(v00); tris.Add(v10); tris.Add(v01);
                    tris.Add(v01); tris.Add(v10); tris.Add(v11);
                }
        }
    }
}

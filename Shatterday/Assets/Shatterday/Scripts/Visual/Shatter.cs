using System.Collections.Generic;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The real thing: on a win the asteroid's own chunks (with their crystals and rocks) break apart along a
    /// wave that starts at the Grumble's face, drift outward tumbling, and crumble to dust. The face rides the
    /// big boulder it sits on. Everything is put back exactly where it was by <see cref="Restore"/>.
    /// </summary>
    public class Shatter : MonoBehaviour
    {
        class Piece
        {
            public Transform t;
            public Vector3 p0, c0, s0, v, axis;
            public Quaternion r0;
            public float delay, spin, puff, crumble;
            /// <summary>A crystal, stone or face piece riding a shard: the shard puffs the dust, riders don't.</summary>
            public bool rider;
        }

        readonly List<Piece> _pieces = new List<Piece>();
        readonly List<Collider> _colliders = new List<Collider>();
        float _t0;
        Vector3 _centre;
        GrumbleFace _face;
        ShardCore _core;

        /// <summary>The middle of the Grumble's features: a little above <see cref="GrumbleFace.FaceDir"/>, toward the crown.</summary>
        public static Vector3 FaceMid(Vector3 faceDir) =>
            Quaternion.LookRotation(faceDir, Vector3.up) * (Quaternion.Euler(-10f, 0f, 0f) * Vector3.forward);

        /// <summary>
        /// A dozen fracture centres spread through the rock (the same every time). Seed 0 sits under the Grumble's
        /// face and no other seed lands within 100° of it, so the eyes, brows, mouth and crown (all within about 40°
        /// of the face's middle) fall in one big boulder and leave together.
        /// </summary>
        public static Vector3[] Seeds(Vector3 centre, float reach, Vector3 faceDir, int count = 13)
        {
            var rng = new System.Random(4242);
            float R() => (float)rng.NextDouble();
            var seeds = new Vector3[count];
            var mid = FaceMid(faceDir);
            seeds[0] = centre + mid * reach * 0.72f;
            for (int k = 1; k < count; k++)
            {
                Vector3 d = Vector3.up;
                for (int tries = 0; tries < 400; tries++)
                {
                    d = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1);
                    if (d.sqrMagnitude > 1e-3f && Vector3.Angle(d, mid) >= 100f) break;
                }
                seeds[k] = centre + d.normalized * reach * Mathf.Lerp(0.35f, 0.8f, R());
            }
            return seeds;
        }

        /// <summary>
        /// Fly the shards apart (<paramref name="shards"/>[k] is the solid piece round <paramref name="seeds"/>[k],
        /// built by VoxelWorld.BuildShards), with every crystal, stone and piece of the face riding the shard it sits on.
        /// </summary>
        public static Shatter Begin(MeshRenderer[] shards, Vector3[] seeds, VoxelWorld world, GrumbleFace face, Vector3 centre, Vector3 faceDir)
        {
            var go = new GameObject("Shatter");
            var s = go.AddComponent<Shatter>();
            s._t0 = Time.unscaledTime;
            s._centre = centre;
            var worldRoot = world.transform;
            var rng = new System.Random(4243);
            float R() => (float)rng.NextDouble();
            // moving static mesh colliders every frame is expensive and pointless here
            foreach (var c in worldRoot.GetComponentsInChildren<Collider>()) if (c.enabled) { c.enabled = false; s._colliders.Add(c); }
            float reach = 1f;
            var motion = new Piece[shards.Length];
            for (int k = 0; k < shards.Length; k++)
            {
                if (!shards[k]) continue;
                var b = shards[k].bounds;
                reach = Mathf.Max(reach, Vector3.Distance(b.center, centre) + b.extents.magnitude * 0.5f);
                motion[k] = s.Motion(b.center, faceDir, R, 1f);
                if (k == 0)
                {
                    // the face's boulder: first to go, rising up out of the middle (so the light behind it shows) and
                    // only rolling about the face direction, so the Grumble keeps looking at you, grinning, as it leaves.
                    // Up, not out at the lens: the camera drifts in to 62 m for the pebble, and a boulder thrown at it
                    // filled the frame with rock (pass 96's first build)
                    var m = motion[0];
                    m.delay = 0.02f;
                    m.v = (FaceMid(faceDir) * 0.25f + Vector3.up).normalized * 10f;
                    m.axis = (FaceMid(faceDir) + Random.insideUnitSphere * 0.25f).normalized;
                    m.spin = 7f * (R() < 0.5f ? -1f : 1f);
                    m.crumble = 3.4f;
                }
                s.Add(shards[k].transform, motion[k]);
            }
            // crystals and loose stones (children of the hidden chunks) go with the shard they sit on
            for (int i = 0; i < worldRoot.childCount; i++)
            {
                var ch = worldRoot.GetChild(i);
                if (ch.GetComponent<VoxelChunk>() == null) continue;
                for (int j = 0; j < ch.childCount; j++)
                {
                    var t = ch.GetChild(j);
                    var r = t.GetComponent<Renderer>();
                    if (!r || !r.enabled || !t.gameObject.activeInHierarchy) continue;
                    int best = -1; float bd = float.MaxValue;
                    for (int k = 0; k < seeds.Length; k++)
                    {
                        if (motion[k] == null) continue;
                        float d = (r.bounds.center - seeds[k]).sqrMagnitude;
                        if (d < bd) { bd = d; best = k; }
                    }
                    if (best >= 0) s.Add(t, motion[best], true);
                }
            }
            // the face: each eye, brow, the mouth and every crown gem rides the shard under it (it used to fly off as one
            // loose group ahead of the rock, and from the side an eyeball hung alone in space, eval16/17 20b)
            // the broken faces: smoothed, and painted from a dark lip to a glowing heart
            s._core = ShardCore.Begin(shards);
            if (face)
            {
                s._face = face;
                face.Shattering = true;
                int riding = 0;
                foreach (Transform holder in face.transform)
                {
                    if (!holder.gameObject.activeInHierarchy) continue;
                    // sample the rock a little under the piece: brows sit proud of the surface, eyes sink into it
                    var inward = (centre - holder.position).normalized;
                    int k = world.ShardOf(holder.position + inward * 2.5f, seeds);
                    if (k < 0 || k >= motion.Length || motion[k] == null)
                    {
                        k = -1; float bd = float.MaxValue;
                        for (int q = 0; q < shards.Length; q++)
                        {
                            if (motion[q] == null) continue;
                            float d = (shards[q].bounds.ClosestPoint(holder.position) - holder.position).sqrMagnitude;
                            if (d < bd) { bd = d; k = q; }
                        }
                    }
                    if (k < 0) continue;
                    // the face's skin (pass 102) rides the boulder under its nose: what lay on the other shards goes
                    if (holder.TryGetComponent<GrumbleMask>(out _))
                    {
                        int own = k;
                        face.TrimMask(p => world.ShardOf(p, seeds) == own);
                    }
                    s.Add(holder, motion[k], true);
                    if (k == 0) riding++;
                }
                Debug.Log($"[SHATTERDAY] shatter: {riding} face pieces ride the face boulder");
            }
            // the break itself: a flash where the face was
            FX.Flash(centre + faceDir * reach, new Color(1f, 0.75f, 0.45f, 1f), reach * 0.8f, 0.35f);
            return s;
        }

        /// <summary>How one boulder moves: away from the centre, starting with the face and running round the back.</summary>
        Piece Motion(Vector3 c, Vector3 faceDir, System.Func<float> R, float speedMul)
        {
            var dir = (c - _centre).normalized;
            if (dir.sqrMagnitude < 0.5f) dir = Random.onUnitSphere;
            var axis = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1);
            return new Piece
            {
                c0 = c,
                // the break runs as a wave from the face round to the back of the Grumble
                delay = (1f - Vector3.Dot(dir, faceDir)) * 0.22f + R() * 0.08f,
                // (fast: at 6-13 m/s the shards had barely parted 2 s in, and the ending read as "bulging orange lumps",
                // eval19 20a/20b; now the gaps open metres wide in the first second and let the core's light out)
                v = (dir * Mathf.Lerp(16f, 27f, R()) + Random.insideUnitSphere * 3f) * speedMul,
                axis = axis.sqrMagnitude < 1e-3f ? Vector3.up : axis.normalized,
                spin = Mathf.Lerp(6f, 22f, R()),
                puff = R() * 0.4f,
                crumble = 3.0f,
            };
        }

        void Add(Transform t, Piece m, bool rider = false)
        {
            _pieces.Add(new Piece
            {
                t = t, p0 = t.position, r0 = t.rotation, s0 = t.localScale,
                c0 = m.c0, delay = m.delay, v = m.v, axis = m.axis, spin = m.spin, puff = m.puff, crumble = m.crumble, rider = rider,
            });
        }

        void Update()
        {
            if (_core != null && !_core.Step()) _core = null;
            float t = Time.unscaledTime - _t0;
            float dt = Time.unscaledDeltaTime;
            foreach (var p in _pieces)
            {
                if (!p.t) continue;
                float tt = t - p.delay;
                if (tt <= 0f) continue;
                // a sharp kick that eases into a slow drift
                var c = p.c0 + p.v * ((1f - Mathf.Exp(-tt * 0.55f)) / 0.55f);
                var q = Quaternion.AngleAxis(p.spin * tt, p.axis);
                // then each piece crumbles to dust, shrinking round its own centre (a shard's pivot is the
                // asteroid's origin, so scaling the transform alone slid it across the sky as it shrank)
                float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.crumble, p.crumble + 2.0f, tt));
                float ks = Mathf.Max(0.001f, k);
                p.t.SetPositionAndRotation(c + q * ((p.p0 - p.c0) * ks), q * p.r0);
                p.t.localScale = p.s0 * ks;
                // (every rider used to puff at its shard's centre too: the face boulder's dozen riders piled a lilac
                // haze over the pebble on the ending card)
                if (!p.rider && k < 0.98f && k > 0.05f)
                {
                    p.puff -= dt;
                    if (p.puff <= 0f) { p.puff = 0.35f; FX.Puff(c, new Color(0.86f, 0.8f, 0.86f, 0.5f), 1, 2f, 1.5f, 5f, 1.4f); }
                }
                if (k <= 0.002f && p.t.gameObject.activeSelf) p.t.gameObject.SetActive(false);
            }
        }

        /// <summary>Put every piece back as it was (leaving the ending, New Game+, back to title).</summary>
        public void Restore()
        {
            foreach (var p in _pieces)
            {
                if (!p.t) continue;
                p.t.gameObject.SetActive(true);
                p.t.SetPositionAndRotation(p.p0, p.r0);
                p.t.localScale = p.s0;
            }
            foreach (var c in _colliders) if (c) c.enabled = true;
            if (_face) _face.Shattering = false;
            _pieces.Clear(); _colliders.Clear();
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// The shards' broken faces made clean (pass 102): "the shatter ending shows stepped, noisy orange interiors rather
    /// than a clean glowing core" (eval20 20a-20c). Each shard's broken faces (material
    /// <see cref="SurfaceNetsJob.CoreMat"/>) move to their own submesh:
    /// <list type="bullet">
    /// <item>smoothed: the fracture planes came out in 1 m stair-steps (the shard split is voxel by voxel), so the
    /// inside of each face is relaxed flat (Taubin, which doesn't shrink it) and the edge where it meets the crust is
    /// eased into a clean line, the crust's corners moving with it;</item>
    /// <item>painted, not noised: a thin dark lip along the fracture edge (so the break reads crisp against the crust),
    /// then deep ember red, orange and, deepest in, a glowing gold, by the distance in from the edge.</item>
    /// </list>
    /// The work runs off the main thread, a shard read per frame and a shard finished per frame, the face's boulder
    /// first: done in one go it took 200-230 ms on the frame the rock broke (builds/gs_t2, smoke_t2).
    /// </summary>
    sealed class ShardCore
    {
        static Material _mat;

        sealed class Work
        {
            public MeshRenderer mr;
            public Mesh mesh;
            public Vector3[] V, N; public Vector2[] U, U1; public Vector4[] U2, U3; public Color32[] C; public int[] T;
            // results
            public Vector3[] oV, oN; public Vector2[] oU, oU1; public Vector4[] oU2, oU3; public Color32[] oC;
            public int[] crust, core;
            public System.Threading.Tasks.Task task;
        }

        readonly Queue<MeshRenderer> _todo = new Queue<MeshRenderer>();
        readonly List<Work> _busy = new List<Work>();
        int _faces;
        float _t0;

        public static ShardCore Begin(MeshRenderer[] shards)
        {
            if (_mat == null)
            {
                _mat = Mats.VertexToon();
                _mat.name = "Shard Core";
                _mat.SetFloat("_OutlineWidth", 0f);
                _mat.SetFloat("_RimStrength", 0f);
            }
            var r = new ShardCore { _t0 = Time.realtimeSinceStartup };
            // (shard 0 is the face's boulder, first away)
            foreach (var mr in shards) if (mr) r._todo.Enqueue(mr);
            return r;
        }

        /// <summary>One frame's share: start one shard, put one finished shard on its mesh. False once all are done.</summary>
        public bool Step()
        {
            if (_todo.Count > 0)
            {
                var mr = _todo.Dequeue();
                if (mr && mr.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh)
                {
                    var m = mf.sharedMesh;
                    var w = new Work { mr = mr, mesh = m, V = m.vertices, N = m.normals, C = m.colors32, T = m.GetTriangles(0) };
                    var u = new List<Vector2>(); m.GetUVs(0, u); w.U = u.ToArray();
                    u.Clear(); m.GetUVs(1, u); w.U1 = u.ToArray();
                    var u4 = new List<Vector4>(); m.GetUVs(2, u4); w.U2 = u4.ToArray();
                    u4.Clear(); m.GetUVs(3, u4); w.U3 = u4.ToArray();
                    w.task = System.Threading.Tasks.Task.Run(() => Compute(w));
                    _busy.Add(w);
                }
            }
            for (int i = 0; i < _busy.Count; i++)
            {
                var w = _busy[i];
                if (!w.task.IsCompleted) continue;
                _busy.RemoveAt(i);
                if (w.task.IsFaulted) Debug.LogWarning($"[SHATTERDAY] shard cores: {w.task.Exception?.GetBaseException().Message}");
                else if (w.core != null && w.mesh && w.mr) Apply(w);
                break;
            }
            if (_todo.Count > 0 || _busy.Count > 0) return true;
            Debug.Log($"[SHATTERDAY] shard cores: {_faces} broken-face triangles smoothed and painted, {(Time.realtimeSinceStartup - _t0) * 1000f:0} ms after the break");
            return false;
        }

        void Apply(Work w)
        {
            var m = w.mesh;
            if (w.oV.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.subMeshCount = 1;
            m.SetTriangles(System.Array.Empty<int>(), 0, false);
            m.vertices = w.oV; m.normals = w.oN; m.colors32 = w.oC; m.SetUVs(0, w.oU);
            if (w.oU1 != null) m.SetUVs(1, w.oU1);
            if (w.oU2 != null) m.SetUVs(2, w.oU2);
            if (w.oU3 != null) m.SetUVs(3, w.oU3);
            m.subMeshCount = 2;
            m.SetTriangles(w.crust, 0, false);
            m.SetTriangles(w.core, 1, false);
            m.RecalculateBounds();
            w.mr.sharedMaterials = new[] { w.mr.sharedMaterial, _mat };
            _faces += w.core.Length / 3;
        }

        static long Key(Vector3 p)
        {
            long x = (long)System.Math.Round(p.x * 64f) + (1 << 20), y = (long)System.Math.Round(p.y * 64f) + (1 << 20), z = (long)System.Math.Round(p.z * 64f) + (1 << 20);
            return (x << 42) | (y << 21) | z;
        }

        /// <summary>The smoothing and the paint, on a worker thread (plain arrays and maths only).</summary>
        static void Compute(Work w)
        {
            var V = w.V; var U = w.U; var T = w.T;
            int nv = V.Length;
            if (nv == 0 || U.Length != nv) return;
            var core = new List<int>(T.Length / 4); var crust = new List<int>(T.Length);
            float cm = SurfaceNetsJob.CoreMat - 0.5f;
            for (int i = 0; i < T.Length; i += 3)
            {
                int a = T[i], b = T[i + 1], c = T[i + 2];
                var dst = U[a].y >= cm && U[b].y >= cm && U[c].y >= cm ? core : crust;
                dst.Add(a); dst.Add(b); dst.Add(c);
            }
            if (core.Count == 0) return;

            // weld the broken faces' corners (the chunk pieces repeat theirs along their seams)
            var ids = new Dictionary<long, int>(core.Count / 2);
            var P = new List<Vector3>(core.Count / 2);
            var rep = new List<int>(core.Count / 2);
            var wv = new int[nv];
            for (int i = 0; i < nv; i++) wv[i] = -1;
            var tri = new int[core.Count];
            for (int i = 0; i < core.Count; i++)
            {
                int v = core[i];
                if (wv[v] < 0)
                {
                    long key = Key(V[v]);
                    if (!ids.TryGetValue(key, out int id)) { id = P.Count; ids[key] = id; P.Add(V[v]); rep.Add(v); }
                    wv[v] = id;
                }
                tri[i] = wv[v];
            }
            int n = P.Count;
            // the edge: a corner the crust shares
            var edge = new bool[n];
            for (int i = 0; i < crust.Count; i++)
            {
                int v = crust[i];
                if (wv[v] < 0 && ids.TryGetValue(Key(V[v]), out int id)) wv[v] = id;
                if (wv[v] >= 0) edge[wv[v]] = true;
            }
            // neighbours (each triangle edge both ways; an inner edge twice, which only weights it)
            var start = new int[n + 1];
            for (int i = 0; i < tri.Length; i++) start[tri[i] + 1] += 2;
            for (int i = 0; i < n; i++) start[i + 1] += start[i];
            var nb = new int[start[n]];
            var fill = new int[n];
            for (int i = 0; i < tri.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = tri[i + e], b = tri[i + (e + 1) % 3], c = tri[i + (e + 2) % 3];
                    nb[start[a] + fill[a]++] = b;
                    nb[start[a] + fill[a]++] = c;
                }

            // relax: the inside of each face flat (Taubin λ|μ), the edge along itself only (to the edge corners next to it)
            var pos = P.ToArray();
            var Q = new Vector3[n];
            void Pass(float f, bool edges)
            {
                for (int i = 0; i < n; i++)
                {
                    Q[i] = pos[i];
                    if (edge[i] != edges) continue;
                    float sx = 0f, sy = 0f, sz = 0f; int cnt = 0;
                    for (int j = start[i]; j < start[i + 1]; j++)
                    {
                        int o = nb[j];
                        if (edges && !edge[o]) continue;
                        var q = pos[o]; sx += q.x; sy += q.y; sz += q.z; cnt++;
                    }
                    if (cnt < 2) continue;
                    var p = pos[i];
                    Q[i] = new Vector3(p.x + (sx / cnt - p.x) * f, p.y + (sy / cnt - p.y) * f, p.z + (sz / cnt - p.z) * f);
                }
                var t = pos; pos = Q; Q = t;
            }
            for (int it = 0; it < 3; it++) { Pass(0.5f, true); Pass(-0.52f, true); }
            for (int it = 0; it < 8; it++) { Pass(0.6f, false); Pass(-0.63f, false); }

            // depth in from the edge, in steps (about 0.8 m), eased so the bands don't come out diamond-shaped
            var depth = new float[n];
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++) { depth[i] = edge[i] ? 0f : -1f; if (edge[i]) queue.Enqueue(i); }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                for (int j = start[i]; j < start[i + 1]; j++)
                {
                    int o = nb[j];
                    if (depth[o] >= 0f) continue;
                    depth[o] = depth[i] + 1f;
                    queue.Enqueue(o);
                }
            }
            for (int i = 0; i < n; i++) if (depth[i] < 0f) depth[i] = 30f;
            var d2 = new float[n];
            for (int it = 0; it < 3; it++)
            {
                for (int i = 0; i < n; i++)
                {
                    if (edge[i]) { d2[i] = 0f; continue; }
                    float s = 0f; int cnt = 0;
                    for (int j = start[i]; j < start[i + 1]; j++) { s += depth[nb[j]]; cnt++; }
                    d2[i] = cnt > 0 ? depth[i] + (s / cnt - depth[i]) * 0.6f : depth[i];
                }
                System.Array.Copy(d2, depth, n);
            }

            // smooth normals from the relaxed faces, turned the way the mesh's own were
            var nn = new Vector3[n];
            float agree = 0f;
            bool hasN = w.N != null && w.N.Length == nv;
            for (int i = 0; i < tri.Length; i += 3)
            {
                var fn = Vector3.Cross(pos[tri[i + 1]] - pos[tri[i]], pos[tri[i + 2]] - pos[tri[i]]);
                nn[tri[i]] += fn; nn[tri[i + 1]] += fn; nn[tri[i + 2]] += fn;
                if (hasN) agree += Vector3.Dot(fn, w.N[core[i]]);
            }
            float sign = agree < 0f ? -1f : 1f;

            int total = nv + n;
            w.oV = new Vector3[total]; w.oN = new Vector3[total]; w.oC = new Color32[total]; w.oU = new Vector2[total];
            System.Array.Copy(V, w.oV, nv);
            // the crust's corners on the edge move with it
            for (int i = 0; i < crust.Count; i++) { int v = crust[i]; if (wv[v] >= 0) w.oV[v] = pos[wv[v]]; }
            if (hasN) System.Array.Copy(w.N, w.oN, nv); else for (int i = 0; i < nv; i++) w.oN[i] = Vector3.up;
            if (w.C != null && w.C.Length == nv) System.Array.Copy(w.C, w.oC, nv); else for (int i = 0; i < nv; i++) w.oC[i] = new Color32(255, 255, 255, 0);
            System.Array.Copy(U, w.oU, nv);
            bool u1 = w.U1 != null && w.U1.Length == nv, u2 = w.U2 != null && w.U2.Length == nv, u3 = w.U3 != null && w.U3.Length == nv;
            if (u1) { w.oU1 = new Vector2[total]; System.Array.Copy(w.U1, w.oU1, nv); }
            if (u2) { w.oU2 = new Vector4[total]; System.Array.Copy(w.U2, w.oU2, nv); }
            if (u3) { w.oU3 = new Vector4[total]; System.Array.Copy(w.U3, w.oU3, nv); }
            for (int i = 0; i < n; i++)
            {
                int r = rep[i], k = nv + i;
                w.oV[k] = pos[i];
                var q = nn[i] * sign; float l = q.magnitude;
                w.oN[k] = l > 1e-8f ? q / l : Vector3.up;
                w.oC[k] = Paint(depth[i] * 0.8f);
                w.oU[k] = U[r];
                if (u1) w.oU1[k] = w.U1[r];
                if (u2) w.oU2[k] = w.U2[r];
                if (u3) w.oU3[k] = w.U3[r];
            }
            for (int i = 0; i < tri.Length; i++) tri[i] += nv;
            w.crust = crust.ToArray();
            w.core = tri;
        }

        /// <summary>The broken face's colour <paramref name="d"/> metres in from the fracture edge (alpha: glow).</summary>
        static Color32 Paint(float d)
        {
            Color c; float g;
            if (d < 0.9f) { c = new Color(0.30f, 0.08f, 0.07f); g = 0f; }
            else if (d < 3f) { float q = Smooth(Mathf.InverseLerp(0.9f, 3f, d)); c = Color.Lerp(new Color(0.62f, 0.12f, 0.06f), new Color(0.96f, 0.36f, 0.08f), q); g = Mathf.Lerp(0.15f, 0.5f, q); }
            else if (d < 8f) { float q = Smooth(Mathf.InverseLerp(3f, 8f, d)); c = Color.Lerp(new Color(0.96f, 0.36f, 0.08f), new Color(1f, 0.6f, 0.16f), q); g = Mathf.Lerp(0.5f, 0.68f, q); }
            // (deepest in, gold rather than white: at full glow the hearts of the big faces burned out to flat white
            // blots, builds/smoke_t2/20b)
            else { float q = Smooth(Mathf.InverseLerp(8f, 18f, d)); c = Color.Lerp(new Color(1f, 0.6f, 0.16f), new Color(1f, 0.82f, 0.45f), q); g = Mathf.Lerp(0.68f, 0.8f, q); }
            c.a = g;
            return c;
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}

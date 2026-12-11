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
}

using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The real thing: on a win the asteroid's own chunks (with their crystals and rocks) break apart along a
    /// wave that starts at the Grumble's face, drift outward tumbling, and crumble to dust. The face flies off
    /// in one piece. Everything is put back exactly where it was by <see cref="Restore"/>.
    /// </summary>
    public class Shatter : MonoBehaviour
    {
        class Piece
        {
            public Transform t;
            public Vector3 p0, c0, s0, v, axis;
            public Quaternion r0;
            public float delay, spin, puff;
        }

        readonly List<Piece> _pieces = new List<Piece>();
        readonly List<Collider> _colliders = new List<Collider>();
        float _t0;
        Vector3 _centre;

        /// <summary>A dozen fracture centres spread through the rock (the same every time).</summary>
        public static Vector3[] Seeds(Vector3 centre, float reach, int count = 13)
        {
            var rng = new System.Random(4242);
            float R() => (float)rng.NextDouble();
            var seeds = new Vector3[count];
            for (int k = 0; k < count; k++)
            {
                var d = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1);
                if (d.sqrMagnitude < 1e-3f) d = Vector3.up;
                seeds[k] = centre + d.normalized * reach * Mathf.Lerp(0.35f, 0.8f, R());
            }
            return seeds;
        }

        /// <summary>
        /// Fly the shards apart (<paramref name="shards"/>[k] is the solid piece round <paramref name="seeds"/>[k],
        /// built by VoxelWorld.BuildShards), with every crystal and stone riding the shard it grew on.
        /// </summary>
        public static Shatter Begin(MeshRenderer[] shards, Vector3[] seeds, Transform worldRoot, Transform face, Vector3 centre, Vector3 faceDir)
        {
            var go = new GameObject("Shatter");
            var s = go.AddComponent<Shatter>();
            s._t0 = Time.unscaledTime;
            s._centre = centre;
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
                s.Add(shards[k].transform, motion[k]);
            }
            // crystals and loose stones (children of the hidden chunks) go with the shard they sit on
            for (int i = 0; i < worldRoot.childCount; i++)
            {
                var ch = worldRoot.GetChild(i);
                if (ch.GetComponent<Shatterday.Voxel.VoxelChunk>() == null) continue;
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
                    if (best >= 0) s.Add(t, motion[best]);
                }
            }
            if (face)
            {
                var b = new Bounds(face.position, Vector3.zero);
                foreach (var r in face.GetComponentsInChildren<Renderer>()) if (r.enabled) b.Encapsulate(r.bounds);
                s.Add(face, s.Motion(b.center, faceDir, R, 1.25f));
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
                v = (dir * Mathf.Lerp(6f, 13f, R()) + Random.insideUnitSphere * 2f) * speedMul,
                axis = axis.sqrMagnitude < 1e-3f ? Vector3.up : axis.normalized,
                spin = Mathf.Lerp(6f, 22f, R()),
                puff = R() * 0.4f,
            };
        }

        void Add(Transform t, Piece m)
        {
            _pieces.Add(new Piece
            {
                t = t, p0 = t.position, r0 = t.rotation, s0 = t.localScale,
                c0 = m.c0, delay = m.delay, v = m.v, axis = m.axis, spin = m.spin, puff = m.puff,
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
                var c = p.c0 + p.v * ((1f - Mathf.Exp(-tt * 0.7f)) / 0.7f);
                var q = Quaternion.AngleAxis(p.spin * tt, p.axis);
                // then each piece crumbles to dust, shrinking round its own centre (a shard's pivot is the
                // asteroid's origin, so scaling the transform alone slid it across the sky as it shrank)
                float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.0f, 5.0f, tt));
                float ks = Mathf.Max(0.001f, k);
                p.t.SetPositionAndRotation(c + q * ((p.p0 - p.c0) * ks), q * p.r0);
                p.t.localScale = p.s0 * ks;
                if (k < 0.98f && k > 0.05f)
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
            _pieces.Clear(); _colliders.Clear();
            Destroy(gameObject);
        }
    }
}

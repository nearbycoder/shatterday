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

        public static Shatter Begin(Transform worldRoot, Transform face, Vector3 centre, Vector3 faceDir)
        {
            var go = new GameObject("Shatter");
            var s = go.AddComponent<Shatter>();
            s._t0 = Time.unscaledTime;
            s._centre = centre;
            var rng = new System.Random(4242);
            float R() => (float)rng.NextDouble();
            // moving static mesh colliders every frame is expensive and pointless here
            foreach (var c in worldRoot.GetComponentsInChildren<Collider>()) if (c.enabled) { c.enabled = false; s._colliders.Add(c); }
            // The chunks are axis-aligned cubes: flown apart one by one they read as a Rubik's cube. Instead the
            // asteroid breaks into a dozen irregular boulders (each chunk joins the nearest of a few random seeds,
            // a coarse Voronoi split), and each boulder tumbles away as one piece.
            var parts = new List<(Transform t, Vector3 c)>();
            float reach = 1f;
            for (int i = 0; i < worldRoot.childCount; i++)
            {
                var ch = worldRoot.GetChild(i);
                var mr = ch.GetComponent<MeshRenderer>();
                if (!mr || !mr.enabled || mr.bounds.size.sqrMagnitude < 0.01f) continue;
                parts.Add((ch, mr.bounds.center));
                reach = Mathf.Max(reach, Vector3.Distance(mr.bounds.center, centre));
            }
            const int Seeds = 13;
            var seeds = new Vector3[Seeds];
            for (int k = 0; k < Seeds; k++)
            {
                var d = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1);
                if (d.sqrMagnitude < 1e-3f) d = Vector3.up;
                seeds[k] = centre + d.normalized * reach * Mathf.Lerp(0.35f, 0.8f, R());
            }
            var groupOf = new int[parts.Count];
            var sum = new Vector3[Seeds]; var count = new int[Seeds];
            for (int i = 0; i < parts.Count; i++)
            {
                int best = 0; float bd = float.MaxValue;
                for (int k = 0; k < Seeds; k++) { float d = (parts[i].c - seeds[k]).sqrMagnitude; if (d < bd) { bd = d; best = k; } }
                groupOf[i] = best; sum[best] += parts[i].c; count[best]++;
            }
            var motion = new Piece[Seeds];
            for (int k = 0; k < Seeds; k++)
                if (count[k] > 0) motion[k] = s.Motion(sum[k] / count[k], faceDir, R, 1f);
            for (int i = 0; i < parts.Count; i++) s.Add(parts[i].t, motion[groupOf[i]]);
            if (face)
            {
                var b = new Bounds(face.position, Vector3.zero);
                foreach (var r in face.GetComponentsInChildren<Renderer>()) if (r.enabled) b.Encapsulate(r.bounds);
                s.Add(face, s.Motion(b.center, faceDir, R, 1.25f));
            }
            // the break itself: a flash and a burst of boulders where the face was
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
                p.t.SetPositionAndRotation(c + q * (p.p0 - p.c0), q * p.r0);
                // then each piece crumbles to dust
                float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.0f, 5.0f, tt));
                p.t.localScale = p.s0 * Mathf.Max(0.001f, k);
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

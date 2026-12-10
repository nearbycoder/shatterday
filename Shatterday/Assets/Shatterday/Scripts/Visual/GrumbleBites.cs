using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Every crack takes a bite out of the Big Grumble's outline: a jagged notch in the rim, seen from the Turnip,
    /// and the boulder that came out of it left hanging beside the hole. The cracks alone were lines on an
    /// unchanged rock, and after five days "d5_hub looks the same as d1_hub apart from crack decals" (eval15).
    /// The rock a bite removes doesn't count as dug: the asteroid's starting volume shrinks with it, so the crack
    /// ladder and the win line stay where the dig put them.
    /// </summary>
    public class GrumbleBites : MonoBehaviour
    {
        VoxelWorld _world;
        Material _mat;
        readonly List<Transform> _boulders = new List<Transform>();
        readonly List<(Transform t, Vector3 from, Vector3 to, float scale, float start)> _flying = new List<(Transform, Vector3, Vector3, float, float)>();
        readonly List<Vector3> _spin = new List<Vector3>();

        public static GrumbleBites Create(Transform parent, VoxelWorld world)
        {
            var go = new GameObject("GrumbleBites");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<GrumbleBites>();
            b._world = world;
            return b;
        }

        Material Mat
        {
            get
            {
                if (_mat) return _mat;
                var c = VoxelMaterials.Get(VoxelMaterials.Grumblestone).color;
                _mat = new Material(Mats.Toon(new Color(c.r / 255f * 0.9f, c.g / 255f * 0.85f, c.b / 255f * 0.9f))) { name = "Bite Boulder" };
                _mat.SetFloat("_NearFade", 3f);
                _mat.SetFloat("_NearShrink", 2f);
                return _mat;
            }
        }

        /// <summary>Where bite <paramref name="i"/> lands: on the Grumble's outline as the hub's dome sees it every
        /// morning, never within 35° of a landing site.</summary>
        static void Spot(VoxelWorld w, GameSession s, int i, out Vector3 surf, out Vector3 n, out Vector3 t, out float r)
        {
            // (row, angle round the hub's line of sight). Row 0 notches the outline, row 1 scoops just inside it.
            // The dome only shows the top of the rock (the room hides the rest), and the crown gems, brows and eyes
            // fill its middle, so there are two clear stretches of outline: upper right (120-145°) and upper left
            // (35-45°). Two earlier tries aimed from the wrong place (78-90° off the face axis, then 62° off the
            // Turnip's). Both carved hundreds of m³ behind the horizon, and the frames didn't change by a pixel.
            (int row, float phi)[] plan =
            {
                (0, 130f), (0, 40f), (0, 140f), (0, 122f), (0, 35f), (0, 135f), (0, 45f),
                (0, 126f), (0, 145f), (1, 132f), (1, 40f), (1, 140f), (1, 124f), (1, 36f),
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
            // middle as the hub's camera sees it: that is where the outline really is along this angle.
            float best = -1f, bestTh = 62f;
            for (float th = 48f; th <= 78f; th += 2f)
            {
                var p = w.SurfacePoint(Dir(th, phi));
                if ((p - w.Center).sqrMagnitude < 400f) continue;
                float ang = Vector3.Angle(p - eye, w.Center - eye);
                if (ang > best) { best = ang; bestTh = th; }
            }
            n = Dir(bestTh - (row == 1 ? 9f : 1f), phi);
            // along the outline (round the hub's axis), so the side lobes widen the notch where it shows
            t = Vector3.Cross(axis, n).normalized;
            surf = w.SurfacePoint(n);
            // 10 m and up: a 6 m bite on a 112 m rock was a dent you had to diff the frames to find
            r = Mathf.Lerp(10f, 13f, i / 13f);
        }

        /// <summary>Carves every bite earned and not yet taken (the morning a crack shows), with dust and a boulder
        /// knocked loose. Returns how many were carved.</summary>
        public int Carve(GameSession s, int upTo)
        {
            if (_world == null || !_world.IsReady || s?.S == null) { Debug.Log($"[SHATTERDAY] bites: world not ready ({_world != null})"); return 0; }
            int from = s.S.bites, n = 0;
            if (upTo <= from) return 0;
            var res = new DigResult();
            double before = _world.RemainingVolume;
            for (int i = from; i < upTo; i++)
            {
                Spot(_world, s, i, out var p, out var nrm, out var tan, out float r);
                // (a ray that found no rock returns the centre: late in a run the rim there may be gone already)
                // (the boulder list stays one per bite, so Sync lines up on load)
                if ((p - _world.Center).magnitude < 20f) { Boulder(i, p, p, nrm, tan, r, false); continue; }
                var bi = Vector3.Cross(nrm, tan);
                var rng = new System.Random(733 + i * 97);
                float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
                res.Clear();
                _world.DigSphere(p + nrm * (0.2f * r), r, 9999f, 99, res, false);
                res.Clear();
                _world.DigSphere(p + tan * (0.75f * r) + nrm * (0.4f * r) + bi * R(-0.2f, 0.2f) * r, 0.72f * r, 9999f, 99, res, false);
                res.Clear();
                _world.DigSphere(p - tan * (0.65f * r) + nrm * (0.5f * r) + bi * R(-0.3f, 0.3f) * r, 0.55f * r, 9999f, 99, res, false);
                var col = VoxelMaterials.Get(VoxelMaterials.Grumblestone).color;
                FX.Puff(p, new Color(0.92f, 0.84f, 0.8f, 0.75f), 8, r * 0.8f, r * 0.9f, r * 0.7f, 2.2f);
                FX.Flash(p, new Color(1f, 0.6f, 0.3f, 0.9f), r * 2.4f, 0.3f);
                FX.Debris(p + nrm * r * 0.3f, nrm, col, 14, 9f, 1.2f);
                // the boulder flies from the old rim to a spot measured from the notch's floor, as Sync does on load
                Boulder(i, p, _world.SurfacePoint(nrm), nrm, tan, r, true);
                n++;
            }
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

        /// <summary>Boulders for the bites already taken (load, new game, New Game+).</summary>
        public void Sync(GameSession s)
        {
            if (_world == null || !_world.IsReady || s?.S == null) return;
            int want = Mathf.Max(0, s.S.bites);
            while (_boulders.Count > want)
            {
                var b = _boulders[_boulders.Count - 1];
                if (b) Destroy(b.gameObject);
                _boulders.RemoveAt(_boulders.Count - 1);
                _spin.RemoveAt(_spin.Count - 1);
            }
            for (int i = _boulders.Count; i < want; i++)
            {
                Spot(_world, s, i, out var p, out var nrm, out var tan, out float r);
                // (the notch is carved, so SurfacePoint finds its floor: the same base Carve used)
                Boulder(i, p, p, nrm, tan, r, false);
            }
        }

        void Boulder(int i, Vector3 from, Vector3 floor, Vector3 nrm, Vector3 tan, float r, bool fly)
        {
            var rng = new System.Random(911 + i * 53);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var go = new GameObject("BiteBoulder_" + i);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = FX.SharedRock(i + 5);
            go.AddComponent<MeshRenderer>().sharedMaterial = Mat;
            float scale = r * R(0.75f, 0.95f);
            var to = floor + nrm * (r * 1.7f + R(3f, 7f)) + tan * (r * R(0.3f, 0.8f) * (i % 2 == 0 ? 1f : -1f));
            go.transform.rotation = Quaternion.Euler(R(0f, 360f), R(0f, 360f), R(0f, 360f));
            go.transform.position = fly ? from : to;
            go.transform.localScale = Vector3.one * (fly ? scale * 0.3f : scale);
            _boulders.Add(go.transform);
            _spin.Add(new Vector3(R(-4f, 4f), R(-4f, 4f), R(-4f, 4f)));
            if (fly) _flying.Add((go.transform, from, to, scale, Time.unscaledTime));
        }

        void Update()
        {
            for (int i = 0; i < _boulders.Count; i++)
                if (_boulders[i]) _boulders[i].Rotate(_spin[i] * Time.deltaTime, Space.Self);
            for (int i = _flying.Count - 1; i >= 0; i--)
            {
                var f = _flying[i];
                if (!f.t) { _flying.RemoveAt(i); continue; }
                float k = Mathf.Clamp01((Time.unscaledTime - f.start) / 1.6f);
                float e = 1f - (1f - k) * (1f - k) * (1f - k);
                f.t.position = Vector3.Lerp(f.from, f.to, e);
                f.t.localScale = Vector3.one * f.scale * Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(k * 2.5f));
                if (k >= 1f) _flying.RemoveAt(i);
            }
        }
    }
}

using System.Collections.Generic;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Game
{
    /// <summary>
    /// The falling satellite's wreck (pass 95): a big crashed probe in Sprout-1's own toy style (a faceted cream ball hull
    /// with an orange belt, whisker antennae with glowing cyan tips, a sprout on top, a blue solar wing), not a model
    /// of any real satellite. It comes in as a burning tumbling shape, lands in a shallow crater cracked open with hot
    /// glowing seams, flings its torn wing, hull plates and a rod across the ground round it, and then smokes, sparks
    /// and burns for the rest of the shift.
    /// Eval19: "the satellite crash has no payoff beyond a thin streak" (15c_satellite_warning), "a smoke wisp with no
    /// wreck in sight" (16_satellite_landed). Built once per satellite shift from primitives, no colliders.
    /// </summary>
    public class SatelliteWreck : MonoBehaviour
    {
        class Part { public Transform t; public Vector3 from, to, up; public Quaternion rot0, rot1; public float delay, dur, arc, at; public bool flying, landed; }

        readonly List<Part> _parts = new List<Part>();
        readonly List<Transform> _sparkAt = new List<Transform>();
        Transform _body, _smokeAt, _fireAt;
        VoxelWorld _world;
        Vector3 _up, _spin;
        float _landedAt = -1f, _sparkT, _smokeT, _fireT;

        public bool Landed => _landedAt >= 0f;
        /// <summary>The wreck on the ground is a little bigger than the toy it was (a 2.3 m hull read small at 15 m).</summary>
        public const float GroundScale = 1.25f;
        /// <summary>The hull's centre (for the camera and the bot): where the wreck reads from.</summary>
        public Vector3 Center => _body ? _body.position : transform.position;

        static readonly Color Cream = new Color(0.98f, 0.93f, 0.8f), Belt = new Color(1f, 0.5f, 0.13f), Rod = new Color(0.74f, 0.7f, 0.8f);
        static readonly Color Cyan = new Color(0.35f, 0.95f, 1f), Leaf = new Color(0.32f, 0.8f, 0.42f), Panel = new Color(0.2f, 0.32f, 0.78f);
        static readonly Color Scorch = new Color(0.3f, 0.24f, 0.28f), Hot = new Color(1f, 0.55f, 0.2f);

        public static SatelliteWreck Build(Transform parent)
        {
            var go = new GameObject("SatelliteWreck");
            go.transform.SetParent(parent, false);
            var w = go.AddComponent<SatelliteWreck>();
            w.Make();
            go.SetActive(false);
            return w;
        }

        void Make()
        {
            var cream = Mats.Toon(Cream);
            var belt = Mats.Toon(Belt);
            var rod = Mats.Toon(Rod);
            var tip = Mats.Toon(Cyan, Cyan * 1.3f);
            var leaf = Mats.Toon(Leaf);
            var panel = Mats.Toon(Panel);
            var white = Mats.Toon(new Color(0.92f, 0.94f, 1f));
            var scorch = Mats.Toon(Scorch);
            var hot = Mats.Toon(Hot, Hot * 2.2f);
            var ball = FacetBall();

            _body = new GameObject("Hull").transform;
            _body.SetParent(transform, false);
            _body.localPosition = new Vector3(0f, 1.05f, 0f);
            // the hull: a 2.3 m faceted ball, scorched underneath, its belt half torn off
            Piece(_body, ball, cream, Vector3.zero, Quaternion.identity, Vector3.one * 2.3f);
            Piece(_body, ball, scorch, new Vector3(0f, -0.32f, 0.12f), Quaternion.identity, new Vector3(2.2f, 1.6f, 2.2f));
            Prim(_body, PrimitiveType.Cylinder, belt, Vector3.zero, Quaternion.Euler(4f, 0f, 9f), new Vector3(2.42f, 0.14f, 2.42f));
            // two dark porthole "eyes", like Sprout-1's
            foreach (float yaw in new[] { -28f, 28f })
            {
                var d = Quaternion.Euler(-12f, yaw, 0f) * Vector3.forward;
                Prim(_body, PrimitiveType.Cylinder, scorch, d * 1.12f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.5f, 0.03f, 0.5f));
            }
            // glowing cracks where it split open on the way down
            foreach (var (dir, roll) in new[] { (new Vector3(0.5f, 0.6f, 0.62f), 20f), (new Vector3(-0.7f, 0.35f, 0.6f), -50f), (new Vector3(0.1f, 0.95f, -0.3f), 70f) })
            {
                var d = dir.normalized;
                var tangent = Vector3.Cross(d, Vector3.right).normalized;
                var rot = Quaternion.LookRotation(Quaternion.AngleAxis(roll, d) * tangent, d);
                Prim(_body, PrimitiveType.Cube, hot, d * 1.1f, rot, new Vector3(0.1f, 0.06f, 1.3f));
            }
            _fireAt = new GameObject("Fire").transform; _fireAt.SetParent(_body, false); _fireAt.localPosition = new Vector3(0.45f, 0.75f, 0.6f);
            _smokeAt = new GameObject("Smoke").transform; _smokeAt.SetParent(_body, false); _smokeAt.localPosition = new Vector3(0.1f, 1.05f, -0.1f);

            // whisker antennae sweeping back: one whole, one bent, one snapped off short (sparking)
            Antenna(_body, rod, tip, new Vector3(-0.55f, 0.55f, -0.62f), new Vector3(-0.6f, 0.45f, -1f), 2.6f, 0f, true);
            Antenna(_body, rod, tip, new Vector3(0.6f, 0.5f, -0.6f), new Vector3(0.7f, 0.2f, -1f), 1.5f, 55f, true);
            var stub = Antenna(_body, rod, tip, new Vector3(0.5f, -0.2f, -0.98f), new Vector3(0.4f, -0.1f, -1f), 0.55f, 0f, false);
            _sparkAt.Add(stub);
            // the sprout on top, one leaf left (the other is out on the ground)
            var top = new Vector3(0f, 1.12f, 0f);
            Prim(_body, PrimitiveType.Cylinder, leaf, top + new Vector3(0f, 0.3f, 0f), Quaternion.Euler(0f, 0f, 12f), new Vector3(0.12f, 0.32f, 0.12f));
            Piece(_body, ball, leaf, top + new Vector3(0.38f, 0.62f, 0f), Quaternion.Euler(0f, 0f, -28f), new Vector3(0.85f, 0.12f, 0.4f));
            // the solar wing still on, bent up on its strut
            var strutDir = new Vector3(1f, 0.15f, 0.2f).normalized;
            var root = strutDir * 1.12f;
            Prim(_body, PrimitiveType.Cylinder, rod, root + strutDir * 0.35f, Quaternion.FromToRotation(Vector3.up, strutDir), new Vector3(0.1f, 0.35f, 0.1f));
            var wing = new GameObject("Wing").transform;
            wing.SetParent(_body, false);
            wing.localPosition = root + strutDir * 1.9f;
            wing.localRotation = Quaternion.Euler(0f, -10f, 34f);
            SolarPanel(wing, panel, white, new Vector3(2.5f, 0.06f, 1.15f));
            var wingRoot = new GameObject("WingRoot").transform; wingRoot.SetParent(_body, false); wingRoot.localPosition = root + strutDir * 0.7f;
            _sparkAt.Add(wingRoot);

            // ── pieces flung out on impact ──
            var torn = new GameObject("TornWing").transform; torn.SetParent(transform, false);
            SolarPanel(torn, panel, white, new Vector3(2.1f, 0.06f, 1.05f));
            AddPart(torn);
            for (int k = 0; k < 2; k++)
            {
                var plate = new GameObject("HullPlate").transform; plate.SetParent(transform, false);
                Piece(plate, ball, cream, Vector3.zero, Quaternion.identity, new Vector3(1.0f, 0.32f, 0.8f) * (k == 0 ? 1f : 0.8f));
                Prim(plate, PrimitiveType.Cube, hot, new Vector3(0f, 0.13f, 0f), Quaternion.Euler(0f, 30f, 0f), new Vector3(0.08f, 0.05f, 0.6f));
                AddPart(plate);
            }
            var lost = new GameObject("LostRod").transform; lost.SetParent(transform, false);
            Prim(lost, PrimitiveType.Cylinder, rod, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(0.09f, 0.9f, 0.09f));
            Piece(lost, ball, tip, new Vector3(0.95f, 0f, 0f), Quaternion.identity, Vector3.one * 0.32f);
            AddPart(lost);
            var lostLeaf = new GameObject("LostLeaf").transform; lostLeaf.SetParent(transform, false);
            Piece(lostLeaf, ball, leaf, Vector3.zero, Quaternion.identity, new Vector3(0.85f, 0.12f, 0.42f));
            AddPart(lostLeaf);
            var beltBit = new GameObject("BeltBit").transform; beltBit.SetParent(transform, false);
            Prim(beltBit, PrimitiveType.Cube, belt, Vector3.zero, Quaternion.identity, new Vector3(0.95f, 0.26f, 0.3f));
            AddPart(beltBit);
        }

        void AddPart(Transform t)
        {
            t.gameObject.SetActive(false);
            _parts.Add(new Part { t = t });
        }

        Transform Antenna(Transform parent, Material rod, Material tip, Vector3 at, Vector3 dir, float len, float bend, bool withTip)
        {
            dir.Normalize();
            var a = new GameObject("Antenna").transform;
            a.SetParent(parent, false);
            a.localPosition = at;
            a.localRotation = Quaternion.FromToRotation(Vector3.up, dir);
            float l1 = bend > 0f ? len * 0.5f : len;
            Prim(a, PrimitiveType.Cylinder, rod, new Vector3(0f, l1 * 0.5f, 0f), Quaternion.identity, new Vector3(0.09f, l1 * 0.5f, 0.09f));
            var end = new Vector3(0f, l1, 0f);
            if (bend > 0f)
            {
                var b = new GameObject("Bend").transform;
                b.SetParent(a, false);
                b.localPosition = end;
                b.localRotation = Quaternion.Euler(bend, 0f, 0f);
                float l2 = len - l1;
                Prim(b, PrimitiveType.Cylinder, rod, new Vector3(0f, l2 * 0.5f, 0f), Quaternion.identity, new Vector3(0.09f, l2 * 0.5f, 0.09f));
                if (withTip) Piece(b, FacetBall(), tip, new Vector3(0f, l2, 0f), Quaternion.identity, Vector3.one * 0.32f);
                var e = new GameObject("End").transform; e.SetParent(b, false); e.localPosition = new Vector3(0f, l2, 0f);
                return e;
            }
            if (withTip) Piece(a, FacetBall(), tip, end, Quaternion.identity, Vector3.one * 0.32f);
            var tEnd = new GameObject("End").transform; tEnd.SetParent(a, false); tEnd.localPosition = end;
            return tEnd;
        }

        static void SolarPanel(Transform parent, Material panel, Material frame, Vector3 size)
        {
            Prim(parent, PrimitiveType.Cube, panel, Vector3.zero, Quaternion.identity, size);
            // a white frame and cell lines, so it reads as a solar panel and not a blue plank
            for (int k = -1; k <= 1; k++)
                Prim(parent, PrimitiveType.Cube, frame, new Vector3(k * size.x * 0.33f, size.y * 0.55f, 0f), Quaternion.identity, new Vector3(0.05f, 0.02f, size.z * 0.98f));
            Prim(parent, PrimitiveType.Cube, frame, new Vector3(0f, size.y * 0.55f, 0f), Quaternion.identity, new Vector3(size.x * 0.98f, 0.02f, 0.05f));
        }

        static void Prim(Transform parent, PrimitiveType type, Material m, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.On;
        }

        static void Piece(Transform parent, Mesh mesh, Material m, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject("Piece");
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.On;
        }

        static Mesh _ball;
        /// <summary>A faceted ball (once-subdivided icosahedron, flat faces), unit diameter: Sprout-1's hull.</summary>
        static Mesh FacetBall()
        {
            if (_ball) return _ball;
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var b = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int k = 0; k < b.Count; k++) b[k] = b[k].normalized;
            int[] f =
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var verts = new List<Vector3>();
            void Tri(Vector3 p0, Vector3 p1, Vector3 p2) { verts.Add(p0 * 0.5f); verts.Add(p1 * 0.5f); verts.Add(p2 * 0.5f); }
            for (int k = 0; k < f.Length; k += 3)
            {
                Vector3 a = b[f[k]], c = b[f[k + 1]], d = b[f[k + 2]];
                Vector3 ab = ((a + c) * 0.5f).normalized, bc = ((c + d) * 0.5f).normalized, ca = ((d + a) * 0.5f).normalized;
                Tri(a, ab, ca); Tri(c, bc, ab); Tri(d, ca, bc); Tri(ab, bc, ca);
            }
            var tris = new int[verts.Count];
            for (int k = 0; k < tris.Length; k++) tris[k] = k;
            _ball = new Mesh { name = "FacetBall" };
            _ball.SetVertices(verts);
            _ball.SetTriangles(tris, 0);
            _ball.RecalculateNormals();
            _ball.RecalculateBounds();
            return _ball;
        }

        // ─────────────────────────── flight and crash ───────────────────────────
        /// <summary>Coming in: the whole wreck tumbling along its fall, burning, trailing smoke billows.</summary>
        public void Fly(Vector3 pos, Vector3 travel, float scale)
        {
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
                _landedAt = -1f;
                foreach (var p in _parts) { p.t.gameObject.SetActive(false); p.flying = p.landed = false; }
                _spin = Random.onUnitSphere * 160f;
                transform.rotation = Random.rotationUniform;
            }
            transform.position = pos;
            transform.localScale = Vector3.one * scale;
            transform.rotation = Quaternion.Euler(_spin * Time.deltaTime) * transform.rotation;
            _smokeT -= Time.deltaTime;
            if (_smokeT <= 0f)
            {
                _smokeT = 0.06f;
                var back = travel.sqrMagnitude > 0.01f ? -travel.normalized : Vector3.up;
                FX.PuffBalls(pos + back * 1.6f * scale, back, new Color(0.62f, 0.58f, 0.6f), 1, 2.2f * scale, 0.6f, 1.4f, 0.3f);
                // it burns as it comes in: drawn flame licking off its back, burning down into the smoke trail (pass 101)
                FX.ToonFire(pos + back * 0.9f * scale, back, 1.7f * scale, 1, 1.2f * scale, 0.55f, new Color(0.5f, 0.46f, 0.5f));
                FX.Flash(pos - back * 0.4f, new Color(1f, 0.92f, 0.7f, 0.8f), 1.8f * scale, 0.1f);
            }
        }

        /// <summary>
        /// Down: the hull settles tilted in its crater, its good side toward <paramref name="toView"/>, and the loose
        /// pieces fly out to land round it on the rock.
        /// </summary>
        public void Land(VoxelWorld world, Vector3 floor, Vector3 up, Vector3 toView)
        {
            _world = world; _up = up;
            gameObject.SetActive(true);
            transform.localScale = Vector3.one * GroundScale;
            var fwd = Vector3.ProjectOnPlane(toView, up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(Vector3.forward, up);
            fwd.Normalize();
            var side = Vector3.Cross(up, fwd);
            // tipped over on one side, nose dug in: a crash, not a parked probe
            var tilt = Quaternion.AngleAxis(24f, side) * Quaternion.AngleAxis(-14f, fwd);
            // (sat on the floor of its bowl, not sunk into it: pass 95's third tour lost the hull behind a hill's crest)
            transform.SetPositionAndRotation(floor, tilt * Quaternion.LookRotation(fwd, up));
            _landedAt = Time.time;
            _sparkT = 0.2f; _smokeT = 0f; _fireT = 0f;
            var c = world.Center;
            float rad = Mathf.Max(10f, (floor - c).magnitude);
            var hull = Center;
            for (int k = 0; k < _parts.Count; k++)
            {
                var p = _parts[k];
                // strewn round the crater, mostly to the sides and toward the view, where they're seen
                float yaw = (k - (_parts.Count - 1) * 0.5f) * 52f + Random.Range(-14f, 14f);
                var t = Quaternion.AngleAxis(yaw, up) * fwd;
                float dist = Random.Range(3.4f, 7.5f);
                var dir = Quaternion.AngleAxis(dist / rad * Mathf.Rad2Deg, Vector3.Cross(up, t)) * (floor - c).normalized;
                var land = world.SurfacePoint(dir);
                var lup = (land - c).normalized;
                p.from = hull; p.to = land + lup * 0.12f; p.up = lup;
                p.rot0 = Random.rotationUniform;
                p.rot1 = Quaternion.AngleAxis(Random.Range(0f, 360f), lup) * Quaternion.FromToRotation(Vector3.up, lup) * Quaternion.Euler(Random.Range(-14f, 14f), 0f, Random.Range(-14f, 14f));
                p.delay = k * 0.05f; p.dur = Random.Range(0.55f, 0.9f); p.arc = Random.Range(2.2f, 3.6f);
                p.at = Time.time; p.flying = true; p.landed = false;
                p.t.SetPositionAndRotation(hull, p.rot0);
                p.t.gameObject.SetActive(false);
            }
        }

        public void Hide()
        {
            _landedAt = -1f;
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        void Update()
        {
            if (_landedAt < 0f) return;
            float since = Time.time - _landedAt;
            // the pieces flung out of the crash: an arc each, a thump of dust where they land
            for (int k = 0; k < _parts.Count; k++)
            {
                var p = _parts[k];
                if (!p.flying) continue;
                float u = (Time.time - p.at - p.delay) / p.dur;
                if (u < 0f) continue;
                if (!p.t.gameObject.activeSelf) p.t.gameObject.SetActive(true);
                if (u >= 1f)
                {
                    p.flying = false; p.landed = true;
                    p.t.SetPositionAndRotation(p.to, p.rot1);
                    FX.PuffBalls(p.to + p.up * 0.3f, p.up, new Color(0.86f, 0.8f, 0.76f), 3, 0.7f, 1.8f, 0.8f, 0.7f);
                    FX.Rubble(p.to + p.up * 0.2f, p.up, p.up, new Color32(190, 160, 170, 0), 2, 0.22f, 2.6f, 2.4f);
                    continue;
                }
                var pos = Vector3.Lerp(p.from, p.to, u) + p.up * (4f * u * (1f - u) * p.arc);
                p.t.SetPositionAndRotation(pos, Quaternion.Slerp(p.rot0, p.rot1, u * u) * Quaternion.Euler(0f, u * 540f, u * 300f));
            }
            float calm = Mathf.Clamp01(since / 40f);
            // shorting wires: blue-white sparks and a crackle of light at the snapped rod and the wing root
            _sparkT -= Time.deltaTime;
            if (_sparkT <= 0f && _sparkAt.Count > 0)
            {
                _sparkT = Random.Range(0.16f, 0.4f) + calm * 0.5f;
                var at = _sparkAt[Random.Range(0, _sparkAt.Count)];
                var outward = (at.position - Center).normalized;
                FX.Sparks(at.position, (outward + _up * 0.5f).normalized, 7, 6.5f, 0.06f, new Color(0.75f, 0.9f, 1f, 1f));
                FX.Star(at.position + outward * 0.15f, new Color(0.7f, 0.88f, 1f, 0.9f), 0.65f, 0.07f);
                if (Random.value < 0.35f) FX.Sparks(at.position, _up, 4, 4f, 0.07f, new Color(1f, 0.78f, 0.45f, 1f));
            }
            // a dark column of smoke billows up out of the split hull: drawn puffs born at the crack rise, swell and break
            // up, so a still shows young round puffs low down and ragged old ones high up (pass 101: puffs dropped at
            // random heights in the column read as "stacked grey balls", eval20 d3_s058-060)
            _smokeT -= Time.deltaTime;
            if (_smokeT <= 0f)
            {
                _smokeT = 0.16f + calm * 0.22f;
                var sp = _smokeAt.position + _up * 0.3f + Random.insideUnitSphere * 0.3f;
                float g = Random.Range(0.3f, 0.38f);
                var drift = Vector3.ProjectOnPlane(Random.insideUnitSphere, _up) * 0.25f;
                FX.ToonPuffs(sp, (_up + drift).normalized, new Color(g, g * 0.94f, g * 1.04f), 1, Random.Range(1.3f, 1.7f), Random.Range(2.8f, 3.4f),
                    Random.Range(2.4f, 3.0f), 0.12f, false, true, true);
            }
            // fire licking out of the crack for the first seconds
            if (since < 16f)
            {
                _fireT -= Time.deltaTime;
                if (_fireT <= 0f)
                {
                    _fireT = 0.1f;
                    float k = 1f - since / 16f;
                    // drawn flame licking out of the crack, burning down into the smoke (pass 101)
                    if (Random.value < 0.35f + 0.65f * k)
                        FX.ToonFire(_fireAt.position + Random.insideUnitSphere * 0.25f, _up, Random.Range(0.8f, 1.2f) * (0.6f + 0.4f * k), 1, 1.3f, 0.6f,
                            new Color(0.36f, 0.33f, 0.36f));
                }
            }
        }
    }
}

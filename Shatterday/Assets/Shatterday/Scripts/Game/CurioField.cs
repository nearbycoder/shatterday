using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Gameplay;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// Places the Curio Cabinet's world finds around the current landing site:
    /// "surface" curios lie on the rock 14–30 m from the pad, "buried" ones sit at their hinted depth and
    /// appear once you dig them open, "floating" ones drift high above (jetpack!), and the Grumble's tooth
    /// waits at the very centre. Walk into one to pick it up. The scanner pings unfound curios in range.
    /// Placement is stable per save (seeded by curio id + save seed), so the cabinet hints stay true.
    /// </summary>
    public class CurioField : MonoBehaviour
    {
        public GameSession session;
        public VoxelWorld world;
        public ShiftController shift;

        public class Pickup
        {
            public CurioDef def;
            public Vector3 anchor, up;
            public bool buried, floating, revealed;
            public Transform t;
            public LineRenderer beam;
            public float phase, sparkle;
            /// <summary>An event pickup's own payout (the satellite's hot-salvage bounty), run on the grab.</summary>
            public System.Action<Pickup> onCollect;
            /// <summary>False for event scrap that isn't a Curio Cabinet find (later satellites' salvage).</summary>
            public bool cabinet = true;
        }

        readonly List<Pickup> _items = new List<Pickup>();
        public IReadOnlyList<Pickup> Items => _items;

        /// <summary>Scanner pings for unfound curios (world positions), refreshed by Ping().</summary>
        public readonly List<Vector3> Pings = new List<Vector3>();
        public float PingAge { get; private set; } = 99f;

        const float VisualSize = 1.3f;     // longest side, metres (chunky enough to spot from the camera)
        const float PickupRadius = 2.1f;
        float _revealTimer;

        public static string ModelName(string id)
        {
            var parts = id.Split('_');
            var sb = new System.Text.StringBuilder();
            foreach (var p in parts) if (p.Length > 0) sb.Append(char.ToUpperInvariant(p[0])).Append(p.Substring(1));
            return sb.ToString();
        }

        static int StableHash(string s)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char c in s) h = (h ^ c) * 16777619;
                return h;
            }
        }

        public void Begin(int site, Vector3 padUp, float padRadius)
        {
            Clear();
            foreach (var c in Curios.All())
            {
                if (session.S.finds.Contains(c.id)) continue;
                if (c.source == "core") { Add(c, world.Center, padUp, buried: true, floating: false); continue; }
                if (c.site != site) continue;
                var rnd = new System.Random(StableHash(c.id) ^ session.S.seed);
                float R() => (float)rnd.NextDouble();
                // tangent direction around the pad's up axis
                var t0 = Vector3.Cross(padUp, Mathf.Abs(padUp.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var tangent = Quaternion.AngleAxis(R() * 360f, padUp) * t0;
                switch (c.source)
                {
                    case "surface":
                    {
                        var dir = Arc(padUp, tangent, Mathf.Lerp(14f, 30f, R()), padRadius);
                        Add(c, world.SurfacePoint(dir) + dir * 0.35f, dir, buried: false, floating: false);
                        break;
                    }
                    case "buried":
                    {
                        var dir = Arc(padUp, tangent, Mathf.Lerp(3f, 10f, R()), padRadius);
                        float depth = Mathf.Max(2.5f, c.depth01 * padRadius);
                        Add(c, world.Center + dir * (padRadius - depth), dir, buried: true, floating: false);
                        break;
                    }
                    case "floating":
                    {
                        var dir = Arc(padUp, tangent, Mathf.Lerp(8f, 22f, R()), padRadius);
                        Add(c, world.SurfacePoint(dir) + dir * Mathf.Lerp(13f, 22f, R()), dir, buried: false, floating: true);
                        break;
                    }
                }
            }
            Debug.Log($"[SHATTERDAY] curios: {_items.Count} placed around site {site} ({string.Join(", ", _items.ConvertAll(p => p.def.id + (p.buried ? "@buried" : p.floating ? "@floating" : "@surface")))})");
        }

        static Vector3 Arc(Vector3 up, Vector3 tangent, float arcMetres, float radius)
            => Quaternion.AngleAxis(arcMetres / Mathf.Max(1f, radius) * Mathf.Rad2Deg, Vector3.Cross(up, tangent)) * up;

        /// <summary>Drops a pickup at an arbitrary spot (event curios such as the falling satellite). A def that isn't in
        /// the cabinet (satellite salvage) pays only through <paramref name="onCollect"/>, and can drop again.</summary>
        public Pickup Drop(CurioDef c, Vector3 pos, Vector3 up, float size = VisualSize, string model = null, System.Action<Pickup> onCollect = null)
        {
            bool cabinet = Curios.Find(c.id) != null;
            if (cabinet && session.S.finds.Contains(c.id)) return null;
            var p = Add(c, pos, up, buried: false, floating: false, size, model);
            p.onCollect = onCollect; p.cabinet = cabinet;
            return p;
        }

        Pickup Add(CurioDef c, Vector3 pos, Vector3 up, bool buried, bool floating, float size = VisualSize, string model = null)
        {
            var p = new Pickup { def = c, anchor = pos, up = up.normalized, buried = buried, floating = floating, phase = Random.value * 6f };
            var root = new GameObject("Curio_" + c.id).transform;
            root.SetParent(transform, false);
            root.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized, up));
            var mesh = Mats.Spawn(model ?? ModelName(c.id), root);
            if (mesh == null) mesh = Placeholders.Prim(PrimitiveType.Cube, root, Vector3.zero, Vector3.one * 0.6f, Mats.Toon(new Color(1f, 0.6f, 0.25f)));
            foreach (var col in mesh.GetComponentsInChildren<Collider>(true)) Destroy(col);
            PipVisual.FitLongest(mesh.transform, size);
            // centre the model on the anchor so it spins in place
            var rends = mesh.GetComponentsInChildren<Renderer>();
            if (rends.Length > 0)
            {
                var b = rends[0].bounds;
                foreach (var r in rends) b.Encapsulate(r.bounds);
                mesh.transform.position += root.position - b.center;
            }
            p.t = root;
            if (!buried) p.beam = MakeBeam(root);
            p.revealed = !buried;
            root.gameObject.SetActive(p.revealed);
            _items.Add(p);
            return p;
        }

        LineRenderer MakeBeam(Transform parent)
        {
            var go = new GameObject("Beam");
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.sharedMaterial = Mats.FxLine;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.startWidth = 0.35f; lr.endWidth = 0.05f;
            lr.startColor = new Color(1f, 0.85f, 0.4f, 0.55f);
            lr.endColor = new Color(1f, 0.85f, 0.4f, 0f);
            return lr;
        }

        public void Clear()
        {
            foreach (var p in _items) if (p.t) Destroy(p.t.gameObject);
            _items.Clear();
            Pings.Clear();
            PingAge = 99f;
        }

        /// <summary>Scanner sweep: ping every unfound curio within range (buried ones included).</summary>
        public int Ping(Vector3 from, float range)
        {
            Pings.Clear();
            foreach (var p in _items)
                if ((p.anchor - from).sqrMagnitude < range * range) Pings.Add(p.anchor);
            PingAge = 0f;
            return Pings.Count;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("CurioField.Update");
            PingAge += Time.deltaTime;
            if (shift == null || shift.State != ShiftController.Phase.Playing || !shift.Pip) return;
            float dt = Time.deltaTime;
            var pip = shift.Pip;
            var pipCenter = pip.transform.position + pip.Up * 0.6f;

            _revealTimer -= dt;
            bool checkReveal = _revealTimer <= 0f;
            if (checkReveal) _revealTimer = 0.25f;

            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var p = _items[i];
                if (!p.t) { _items.RemoveAt(i); continue; }
                if (!p.revealed)
                {
                    if (!checkReveal || !Exposed(p.anchor)) continue;
                    p.revealed = true;
                    p.t.gameObject.SetActive(true);
                    FX.Flash(p.anchor, new Color(1f, 0.85f, 0.4f, 1f), 2.2f, 0.4f);
                    Sfx.Play("find_curio", 0.6f, 1.15f);
                    shift.RaiseCallout("Something's buried here! Grab it", new Color(1f, 0.85f, 0.4f));
                }

                // idle motion: spin + bob (floating ones also drift in a slow circle)
                p.phase += dt;
                var pos = p.anchor + p.up * (Mathf.Sin(p.phase * 2.1f) * 0.15f);
                if (p.floating)
                {
                    var side = Vector3.Cross(p.up, Vector3.ProjectOnPlane(Vector3.forward, p.up).normalized + Vector3.right * 0.01f).normalized;
                    var fwd = Vector3.Cross(side, p.up);
                    pos += (side * Mathf.Cos(p.phase * 0.25f) + fwd * Mathf.Sin(p.phase * 0.25f)) * 3f + p.up * Mathf.Sin(p.phase * 0.7f) * 0.8f;
                }
                p.t.position = pos;
                p.t.rotation = Quaternion.AngleAxis(55f * dt, p.up) * p.t.rotation;
                if (p.beam)
                {
                    p.beam.SetPosition(0, pos);
                    p.beam.SetPosition(1, pos + p.up * 9f);
                }
                p.sparkle -= dt;
                if (p.sparkle <= 0f)
                {
                    p.sparkle = 0.7f;
                    FX.Flash(pos + Random.insideUnitSphere * 0.3f, new Color(1f, 0.9f, 0.55f, 0.9f), 0.7f, 0.3f);
                }

                if ((pos - pipCenter).sqrMagnitude < PickupRadius * PickupRadius) Collect(p, i);
            }
        }

        bool Exposed(Vector3 at)
        {
            if (!world.IsSolidAt(at)) return true;
            const float k = 0.9f;
            return !world.IsSolidAt(at + Vector3.up * k) || !world.IsSolidAt(at - Vector3.up * k)
                || !world.IsSolidAt(at + Vector3.right * k) || !world.IsSolidAt(at - Vector3.right * k)
                || !world.IsSolidAt(at + Vector3.forward * k) || !world.IsSolidAt(at - Vector3.forward * k);
        }

        void Collect(Pickup p, int index)
        {
            var pos = p.t.position;
            FX.OreSparks(pos, shift.Pip.transform.position + shift.Pip.Up * 0.8f, new Color32(255, 214, 110, 255), 14);
            FX.Flash(pos, new Color(1f, 0.85f, 0.4f, 1f), 3f, 0.35f);
            Sfx.Play("find_curio");
            shift.Visual?.Celebrate();
            if (p.cabinet)
            {
                shift.RaisePopup(pos + p.up * 1.2f, $"{p.def.name}!  +${p.def.cash:N0}", new Color(1f, 0.85f, 0.4f));
                CurioDrops.Collect(session, p.def);
            }
            p.onCollect?.Invoke(p);
            // a curio Clover asked for completes her request on the spot, not at the next swing
            session.UpdateRequestProgress();
            Pings.Remove(p.anchor);   // its "CURIO 3m" tag and radar ping go with it (they lingered after pickup, eval16)
            Debug.Log($"[SHATTERDAY] curio collected: {p.def.id}");
            Destroy(p.t.gameObject);
            _items.RemoveAt(index);
        }
    }
}

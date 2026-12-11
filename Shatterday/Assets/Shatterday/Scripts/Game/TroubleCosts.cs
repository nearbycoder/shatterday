using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// What trouble costs, where you can see it (pass 104). Eval20's fun critic: "bonks are 0 and sunAir is 0 on every
    /// shift ... have bonks and sun exposure cost something the player feels (dropped ore you can see, a cracked visor)".
    ///  • A bonk knocks a share of the pouch out (GameSession.BonkSpillUnits). The ore lands round Pip as glowing gem
    ///    clumps in its own colour: walk over them to scoop them back up before they fade (GameSession.SpillSeconds).
    ///    Running back out under a pebble shower for them is the gamble.
    ///  • In the sun sneeze's open sun the suit burns air five times as fast (GameSession.SunBurnDrain), and you see it
    ///    go: the seconds lift off Pip's helmet in orange ("−4 s air") with a wisp of steam.
    /// </summary>
    public class TroubleCosts : MonoBehaviour
    {
        public GameSession session;
        public VoxelWorld world;
        public ShiftController shift;

        class Piece
        {
            public Transform t;
            public int ore;
            public float units;
            public Vector3 from, to, up;
            public float born, spin;
            public Color color;
        }

        readonly List<Piece> _pieces = new List<Piece>();
        float _burnShown, _burnNext, _steamNext; bool _burnSaid;
        static Mesh _gem;

        const float Flight = 0.5f, Reach = 1.9f;

        /// <summary>Knocks <paramref name="units"/> of an ore out of Pip onto the ground round them (the caller has
        /// already taken it out of the pouch). <paramref name="away"/> is the side it flies to.</summary>
        public void Drop(Vector3 pipPos, Vector3 up, Vector3 away, int ore, float units)
        {
            if (units < 0.5f || !world) return;
            var mat = session.MaterialOfOre(ore);
            Color c = VoxelMaterials.DisplayColor(mat);
            var side = Vector3.ProjectOnPlane(away, up);
            if (side.sqrMagnitude < 0.01f) side = Vector3.ProjectOnPlane(Random.onUnitSphere, up);
            side.Normalize();
            int n = Mathf.Clamp(Mathf.CeilToInt(units / 3f), 3, 5);
            for (int k = 0; k < n; k++)
            {
                float ang = (k - (n - 1) * 0.5f) * 38f + Random.Range(-10f, 10f);
                var dir = Quaternion.AngleAxis(ang, up) * side;
                var land = Ground(pipPos + dir * Random.Range(1.8f, 3.2f), up);
                var go = new GameObject("Spill " + session.Data.ores[ore].name);
                go.transform.SetParent(transform, false);
                Clump(go.transform, c);
                go.transform.position = pipPos + up * 1.0f;
                _pieces.Add(new Piece { t = go.transform, ore = ore, units = units / n, from = pipPos + up * 1.0f, to = land, up = up, born = Time.time, spin = Random.Range(-90f, 90f), color = c });
            }
            Telemetry.Count("spillDrop", n);
        }

        /// <summary>The ground under a point (the terrain's collider), or the point itself.</summary>
        static Vector3 Ground(Vector3 p, Vector3 up)
        {
            if (Physics.Raycast(p + up * 3f, -up, out var hit, 7f, ~(1 << Layers.Player), QueryTriggerInteraction.Ignore)) return hit.point + up * 0.12f;
            return p;
        }

        /// <summary>Three glowing gems leaning together: one clump of spilled ore.</summary>
        static void Clump(Transform root, Color c)
        {
            if (_gem == null) _gem = GemMesh();
            var m = Mats.Toon(c, c * 0.55f);
            for (int g = 0; g < 3; g++)
            {
                var go = new GameObject("gem");
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3((g - 1) * 0.16f, 0.12f + (g == 1 ? 0.06f : 0f), (g == 1 ? 0.1f : -0.05f));
                go.transform.localRotation = Quaternion.Euler((g - 1) * 24f, g * 70f, (1 - g) * 18f);
                go.transform.localScale = Vector3.one * (g == 1 ? 0.5f : 0.38f);
                go.AddComponent<MeshFilter>().sharedMesh = _gem;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = m;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        /// <summary>A hexagonal bipyramid, about one unit tall (the FX gem's shape).</summary>
        static Mesh GemMesh()
        {
            var verts = new List<Vector3>(); var tris = new List<int>();
            const int n = 6;
            var top = new Vector3(0, 0.5f, 0); var bot = new Vector3(0, -0.5f, 0);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                var r0 = new Vector3(Mathf.Cos(a0) * 0.32f, 0.08f, Mathf.Sin(a0) * 0.32f);
                var r1 = new Vector3(Mathf.Cos(a1) * 0.32f, 0.08f, Mathf.Sin(a1) * 0.32f);
                int v = verts.Count;
                verts.Add(top); verts.Add(r1); verts.Add(r0);
                verts.Add(bot); verts.Add(r0); verts.Add(r1);
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                tris.Add(v + 3); tris.Add(v + 4); tris.Add(v + 5);
            }
            var m = new Mesh { name = "SpillGem" };
            m.SetVertices(verts); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        void Update()
        {
            if (session?.Shift == null || shift == null || !shift.Pip) return;
            var pip = shift.Pip;
            var pc = pip.transform.position;
            float now = Time.time;
            for (int i = _pieces.Count - 1; i >= 0; i--)
            {
                var p = _pieces[i];
                if (!p.t) { _pieces.RemoveAt(i); continue; }
                float age = now - p.born;
                if (age < Flight)
                {
                    // a toss: out of the pouch, up and over, down onto the ground
                    float k = age / Flight;
                    p.t.position = Vector3.Lerp(p.from, p.to, k) + p.up * (Mathf.Sin(k * Mathf.PI) * 1.4f);
                    p.t.rotation = Quaternion.AngleAxis(k * 540f, Vector3.Cross(p.up, p.to - p.from).normalized + p.up * 0.01f) * Quaternion.FromToRotation(Vector3.up, p.up);
                    continue;
                }
                float left = GameSession.SpillSeconds - age;
                if (left <= 0f)
                {
                    // gone into the dust
                    FX.Debris(p.t.position, p.up, (Color32)p.color, 5, 1.6f, 0.1f);
                    Destroy(p.t.gameObject); _pieces.RemoveAt(i);
                    Telemetry.Count("spillLost");
                    continue;
                }
                // settled: a slow turn and a bob, and a blink in the last three seconds
                float bob = Mathf.Sin(now * 3.1f + i) * 0.05f;
                p.t.position = p.to + p.up * bob;
                p.t.rotation = Quaternion.AngleAxis(now * p.spin, p.up) * Quaternion.FromToRotation(Vector3.up, p.up);
                float blink = left < 3f ? (Mathf.Repeat(now * (3f + (3f - left) * 2f), 1f) < 0.5f ? 0.55f : 1f) : 1f;
                float s = Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(left / 1.2f)) * blink;
                p.t.localScale = Vector3.one * s;
                if (Vector3.Distance(pc, p.to) < Reach)
                {
                    float got = session.RecoverSpill(p.ore, p.units);
                    if (got > 0.05f)
                    {
                        FX.Gems(p.t.position + p.up * 0.2f, pc + pip.Up * 0.8f, pip.Up, (Color32)p.color, 4);
                        shift.RaisePopup(p.t.position + p.up * 0.8f, $"+{Mathf.Max(1, Mathf.RoundToInt(got))} {session.Data.ores[p.ore].name} back", p.color);
                        Sfx.Play("ore_pickup", 0.6f, 1.15f, 0.05f);
                        Telemetry.Count("spillBack");
                    }
                    Destroy(p.t.gameObject); _pieces.RemoveAt(i);
                }
            }

            // the sneeze's sun: the air lifting off Pip's helmet, a few seconds' worth at a time
            var ev = shift.Events;
            if (ev != null && ev.AirDrain > 0.01f)
            {
                _burnShown += ev.AirDrain * Time.deltaTime;
                var head = pc + pip.Up * 1.7f;
                if (now >= _steamNext)
                {
                    // pale puffs: an orange wisp vanished into the sneeze's orange flood (smoke_t1, 14_sneeze_active)
                    _steamNext = now + 0.25f;
                    for (int k = 0; k < 2; k++) FX.Smoke(head, pip.Up, new Color(1f, 0.95f, 0.85f, 0.75f), 0.7f, 1.0f, 1.6f);
                }
                // the first word says the rate at once; then the seconds as they go, about 4 at a time
                // (a first "−1 s air" read as nothing in smoke_t1)
                if (!_burnSaid && _burnShown >= 0.3f)
                {
                    _burnSaid = true; _burnNext = now + 1.1f;
                    shift.RaisePopup(head + pip.Up * 0.3f, $"SUNBURN! Air going {1f + ev.AirDrain:0}× as fast", new Color(1f, 0.5f, 0.25f));
                    _burnShown = 0f;
                    Telemetry.Count("sunBurnFx");
                }
                else if (_burnSaid && now >= _burnNext && _burnShown >= 1f)
                {
                    _burnNext = now + 1.1f;
                    shift.RaisePopup(head + pip.Up * 0.3f, $"−{Mathf.RoundToInt(_burnShown)} s air · SUNBURN", new Color(1f, 0.5f, 0.25f));
                    _burnShown = 0f;
                    Telemetry.Count("sunBurnFx");
                }
            }
            else { _burnShown = 0f; _burnSaid = false; }
        }

        /// <summary>Spilled ore still lying about (the bot heads for it).</summary>
        public bool Nearest(Vector3 from, float range, out Vector3 at)
        {
            at = default; float bd = range * range; bool any = false;
            foreach (var p in _pieces)
            {
                if (!p.t || Time.time - p.born < Flight) continue;
                float d = (p.to - from).sqrMagnitude;
                if (d < bd) { bd = d; at = p.to; any = true; }
            }
            return any;
        }

        public int Count => _pieces.Count;
    }
}

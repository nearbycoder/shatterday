using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Installed Garden Deck cannons, mounted on the Turnip's DeckMount_* locators and scaled up so
    /// they read from the asteroid. Automation asks for a muzzle when a slot fires: the gun swings
    /// onto the target, kicks back and flashes.
    /// </summary>
    public class TurnipDeck : MonoBehaviour
    {
        const float GunSize = 7f;   // longest side in metres (the real models are ~2 m)

        class Gun
        {
            public string id;
            public Transform root, turret, barrel, muzzle;
            public Vector3 barrelRest;
            public float kick;
            public Vector3 aim;
            public float aimHold;
            public float phase;
        }

        public GameSession session;
        public Vector3 asteroidCenter;
        readonly List<Transform> _mounts = new List<Transform>();
        readonly List<Gun> _guns = new List<Gun>();

        public static TurnipDeck Create(Transform turnip, GameSession session, Vector3 asteroidCenter)
        {
            var d = turnip.gameObject.AddComponent<TurnipDeck>();
            d.session = session;
            d.asteroidCenter = asteroidCenter;
            d.FindMounts();
            d.Dress();
            return d;
        }

        void FindMounts()
        {
            for (int i = 0; i < 4; i++)
            {
                var m = PipVisual.FindDeep(transform, "DeckMount_" + i);
                if (m) _mounts.Add(m);
            }
            if (_mounts.Count == 0)
            {
                // placeholder station: ring of mounts around the equator
                for (int i = 0; i < 4; i++)
                {
                    var t = new GameObject("DeckMount_" + i).transform;
                    t.SetParent(transform, false);
                    float a = i * 90f + 45f;
                    t.localPosition = Quaternion.Euler(0, a, 0) * new Vector3(0, 2f, 11f);
                    t.localRotation = Quaternion.identity;
                    _mounts.Add(t);
                }
            }
            // slots 5 and 6 sit between the authored mounts
            int authored = _mounts.Count;
            for (int i = 0; i < 2 && authored > 1; i++)
            {
                var a = _mounts[i * 2 % authored];
                var b = _mounts[(i * 2 + 1) % authored];
                var t = new GameObject("DeckMount_extra" + i).transform;
                t.SetParent(transform, false);
                var mid = (a.position + b.position) * 0.5f;
                var outward = Vector3.ProjectOnPlane(mid - transform.position, transform.up);
                t.position = transform.position + Vector3.Project(mid - transform.position, transform.up) + outward.normalized * Mathf.Max(outward.magnitude, (a.position - transform.position).magnitude * 0.9f);
                t.rotation = Quaternion.Slerp(a.rotation, b.rotation, 0.5f);
                _mounts.Add(t);
            }
        }

        /// <summary>Spawn/remove gun models to match the installed slots.</summary>
        public void Sync()
        {
            if (session?.S == null) return;
            var slots = session.S.slots;
            for (int i = 0; i < Mathf.Max(slots.Count, _guns.Count); i++)
            {
                string id = i < slots.Count ? slots[i] : "";
                while (_guns.Count <= i) _guns.Add(null);
                var g = _guns[i];
                if (g != null && g.id == id) continue;
                if (g != null && g.root) Destroy(g.root.gameObject);
                _guns[i] = null;
                if (string.IsNullOrEmpty(id) || i >= _mounts.Count) continue;
                _guns[i] = SpawnGun(id, _mounts[i]);
            }
        }

        static string ModelName(string id)
        {
            var parts = id.Split('_');
            for (int i = 0; i < parts.Length; i++) if (parts[i].Length > 0) parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            return string.Concat(parts);
        }

        Gun SpawnGun(string id, Transform mount)
        {
            var go = Mats.Spawn(ModelName(id), mount);
            if (go == null) return null;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            PipVisual.FitLongest(go.transform, GunSize / Mathf.Max(0.001f, mount.lossyScale.x));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            var anim = go.GetComponentInChildren<Animation>();
            if (anim) anim.Stop();
            var g = new Gun
            {
                id = id,
                root = go.transform,
                turret = PipVisual.FindDeep(go.transform, "Turret"),
                barrel = PipVisual.FindDeep(go.transform, "Barrel"),
                muzzle = PipVisual.FindDeep(go.transform, "Muzzle"),
            };
            if (g.barrel) g.barrelRest = g.barrel.localPosition;
            var b = PipVisual.LocalBounds(go.transform);
            Debug.Log($"[SHATTERDAY] deck: {id} on {mount.name} at {mount.position} (station {transform.position}), size {b.size * go.transform.lossyScale.x}");
            g.aim = (asteroidCenter - go.transform.position).normalized;
            g.phase = Random.Range(0f, 10f);
            return g;
        }

        /// <summary>Swing slot's gun to the target, kick it, and return where the shot leaves from.</summary>
        public Vector3 FireFrom(int slot, Vector3 target, Color flash)
        {
            var g = slot < _guns.Count ? _guns[slot] : null;
            if (g == null || !g.root) return transform.position + Random.insideUnitSphere * 4f;
            g.aim = (target - g.root.position).normalized;
            g.aimHold = 1.2f;
            Aim(g, 1f);
            g.kick = 1f;
            var from = g.muzzle ? g.muzzle.position : g.root.position;
            FX.Flash(from, flash, 2.6f, 0.18f);
            return from;
        }

        void Aim(Gun g, float t)
        {
            var up = g.root.parent ? g.root.parent.up : Vector3.up;
            var flat = Vector3.ProjectOnPlane(g.aim, up);
            if (flat.sqrMagnitude < 1e-4f) flat = g.root.forward;
            if (g.turret) g.turret.rotation = Quaternion.Slerp(g.turret.rotation, Quaternion.LookRotation(flat.normalized, up), t);
            if (g.barrel)
            {
                var bu = g.turret ? g.turret.up : up;
                g.barrel.rotation = Quaternion.Slerp(g.barrel.rotation, Quaternion.LookRotation(g.aim, bu), t);
            }
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("TurnipDeck.LateUpdate");
            float dt = Time.deltaTime;
            if (_beacon) { bool on = Mathf.Repeat(Time.time, 1.8f) < 0.5f; if (_beacon.enabled != on) _beacon.enabled = on; }
            foreach (var g in _guns)
            {
                if (g == null || !g.root) continue;
                if (g.aimHold > 0) g.aimHold -= dt;
                else
                {
                    // idle: lazily scan across the Grumble
                    var c = asteroidCenter + new Vector3(Mathf.Sin(Time.time * 0.31f + g.phase), Mathf.Sin(Time.time * 0.23f), Mathf.Cos(Time.time * 0.27f)) * 30f;
                    g.aim = Vector3.Slerp(g.aim, (c - g.root.position).normalized, dt * 0.5f);
                }
                Aim(g, 1f - Mathf.Exp(-10f * dt));
                if (g.barrel)
                {
                    g.kick = Mathf.MoveTowards(g.kick, 0f, dt * 4f);
                    g.barrel.localPosition = g.barrelRest - Vector3.forward * (g.kick * g.kick * 0.35f);
                }
            }
        }

        // ───────────────────────── the hull (pass 102) ─────────────────────────
        // "The Turnip exterior is a flat purple dome on a plain ring" (eval20 12_turnip_deck). The glb's 14-sided bulb and
        // root are swapped for smooth turned ones, painted like the vegetable: deep plum at the crown, violet, a pink
        // blush at the waist; under the ring the root pales from lilac to cream and tan, with faint growth rings. Shallow
        // ribs run down both. A row of lit windows goes round the bulb, running lights round the dock ring, and a mast
        // with a blinking beacon stands by the leaves.

        // the glb's own profiles (radius, height), which the collar, the ring and the stems were built round
        static readonly Vector2[] BulbProfile = { new Vector2(10f, 0f), new Vector2(9.6f, 2.5f), new Vector2(8.4f, 5f), new Vector2(6.2f, 7.3f), new Vector2(3.4f, 8.9f), new Vector2(0f, 9.4f) };
        static readonly Vector2[] RootProfile = { new Vector2(0f, -14f), new Vector2(0.5f, -13.8f), new Vector2(1.8f, -12f), new Vector2(4.2f, -9.4f), new Vector2(7f, -6.5f), new Vector2(9.2f, -3f), new Vector2(10f, 0.2f) };
        const int HullSeg = 120, Ribs = 12;
        Renderer _beacon;

        void Dress()
        {
            var bulb = PipVisual.FindDeep(transform, "Bulb");
            var root = PipVisual.FindDeep(transform, "Root");
            if (!bulb || !root || !bulb.TryGetComponent<MeshFilter>(out var bmf) || !root.TryGetComponent<MeshFilter>(out var rmf)) return;
            var skin = Mats.VertexToon();
            skin.name = "Turnip Skin";
            skin.SetFloat("_OutlineWidth", Mats.OutlinePx);
            skin.SetFloat("_RimStrength", 0.3f);
            var lights = Mats.VertexToon();
            lights.name = "Turnip Lights";
            lights.SetFloat("_OutlineWidth", 0f);
            var bulbRows = Turned(BulbProfile, 9);
            bmf.sharedMesh = Hull("TurnipBulb", bulbRows, true);
            bulb.GetComponent<MeshRenderer>().sharedMaterial = skin;
            rmf.sharedMesh = Hull("TurnipRoot", Turned(RootProfile, 7), false);
            root.GetComponent<MeshRenderer>().sharedMaterial = skin;

            // the windows: a row round the bulb's waist, clear of the view dome and the dish
            var avoid = new List<float>();
            foreach (var n in new[] { "ViewDome", "Dish" })
            {
                var t = PipVisual.FindDeep(transform, n);
                if (t && t.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh) { var c = mf.sharedMesh.bounds.center; avoid.Add(Mathf.Atan2(c.z, c.x) * Mathf.Rad2Deg); }
            }
            var wins = new List<CombineInstance>();
            var win = WindowMesh();
            const float WinY = 3.5f;
            Vector2 at = Along(bulbRows, WinY, out var slope);
            for (int i = 0; i < 12; i++)
            {
                float deg = i * 30f + 15f;
                bool clear = true;
                foreach (var a in avoid) if (Mathf.Abs(Mathf.DeltaAngle(a, deg)) < 24f) clear = false;
                if (!clear) continue;
                float th = deg * Mathf.Deg2Rad;
                var radial = new Vector3(Mathf.Cos(th), 0f, Mathf.Sin(th));
                var n = (radial * slope.y - Vector3.up * slope.x).normalized;
                if (Vector3.Dot(n, radial) < 0f) n = -n;
                var p = radial * at.x + Vector3.up * at.y + n * 0.04f;
                wins.Add(new CombineInstance { mesh = win, transform = Matrix4x4.TRS(p, Quaternion.LookRotation(n, Vector3.up), Vector3.one) });
            }
            // running lights round the dock ring's top, warm and teal by turns
            var bead = Bead();
            for (int i = 0; i < 32; i++)
            {
                float th = (i + 0.5f) * Mathf.PI * 2f / 32f;
                var p = new Vector3(Mathf.Cos(th) * 11.6f, 1.48f, Mathf.Sin(th) * 11.6f);
                wins.Add(new CombineInstance { mesh = i % 2 == 0 ? bead.warm : bead.teal, transform = Matrix4x4.TRS(p, Quaternion.identity, Vector3.one) });
            }
            var deco = new Mesh { name = "TurnipLights" };
            deco.CombineMeshes(wins.ToArray(), true, true);
            Part(bulb.parent, "Lights", deco, lights, false);

            // the mast: half-way round from the dish, by the leaves, a red light on top that blinks
            float mastDeg = (avoid.Count > 1 ? avoid[1] : 0f) + 150f;
            float mt = mastDeg * Mathf.Deg2Rad;
            var mr = new Vector3(Mathf.Cos(mt), 0f, Mathf.Sin(mt));
            var mAt = Along(bulbRows, 7.6f, out _);
            var foot = mr * (mAt.x - 0.3f) + Vector3.up * mAt.y;
            var steel = Mats.Toon(new Color(0.42f, 0.42f, 0.52f));
            var pole = Placeholders.Prim(PrimitiveType.Cylinder, bulb.parent, foot + Vector3.up * 1.7f, new Vector3(0.24f, 1.7f, 0.24f), steel);
            Placeholders.Prim(PrimitiveType.Cylinder, bulb.parent, foot + Vector3.up * 2.6f, new Vector3(0.14f, 0.7f, 0.14f), steel, new Vector3(0f, 0f, 90f));
            var bulbTop = Placeholders.Prim(PrimitiveType.Sphere, bulb.parent, foot + Vector3.up * 3.55f, Vector3.one * 0.7f, Mats.Toon(new Color(1f, 0.3f, 0.25f), new Color(1f, 0.2f, 0.12f) * 3f));
            _beacon = bulbTop ? bulbTop.GetComponent<Renderer>() : null;
            foreach (var c in bulb.parent.GetComponentsInChildren<Collider>(true)) Destroy(c);
            if (pole) pole.name = "Mast";
        }

        static void Part(Transform parent, string name, Mesh mesh, Material mat, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>A smooth profile (Catmull-Rom) through the glb's rings, <paramref name="steps"/> rows a span.</summary>
        static List<Vector2> Turned(Vector2[] k, int steps)
        {
            var rows = new List<Vector2>();
            for (int i = 0; i < k.Length - 1; i++)
            {
                var p0 = k[Mathf.Max(0, i - 1)]; var p1 = k[i]; var p2 = k[i + 1]; var p3 = k[Mathf.Min(k.Length - 1, i + 2)];
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps, t2 = t * t, t3 = t2 * t;
                    var p = 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
                    p.x = Mathf.Max(0f, p.x);
                    rows.Add(p);
                }
            }
            rows.Add(k[k.Length - 1]);
            return rows;
        }

        /// <summary>The profile at height <paramref name="y"/> and its direction there (d radius, d height).</summary>
        static Vector2 Along(List<Vector2> rows, float y, out Vector2 slope)
        {
            slope = Vector2.up;
            for (int i = 0; i < rows.Count - 1; i++)
            {
                var a = rows[i]; var b = rows[i + 1];
                if ((y - a.y) * (y - b.y) > 0f) continue;
                slope = (b - a).normalized;
                return Vector2.Lerp(a, b, Mathf.Abs(b.y - a.y) > 1e-4f ? (y - a.y) / (b.y - a.y) : 0f);
            }
            return rows[rows.Count - 1];
        }

        static Mesh Hull(string name, List<Vector2> rows, bool bulb)
        {
            int R = rows.Count, S = HullSeg;
            var v = new Vector3[(S + 1) * R];
            var col = new Color[(S + 1) * R];
            float y0 = rows[0].y, y1 = rows[R - 1].y;
            for (int s = 0; s <= S; s++)
            {
                float th = s * Mathf.PI * 2f / S;
                // a narrow groove every 30°
                float ph = Mathf.Repeat(th * Ribs / (Mathf.PI * 2f), 1f) - 0.5f;
                float groove = Mathf.Exp(-ph * ph / (2f * 0.05f * 0.05f));
                for (int k = 0; k < R; k++)
                {
                    var p = rows[k];
                    float u = Mathf.InverseLerp(y0, y1, p.y);
                    // (the grooves fade out at the crown and the tip, where they'd pinch)
                    float fade = Mathf.Clamp01(p.x / 3f);
                    float r = p.x * (1f - groove * 0.016f * fade);
                    Color c;
                    if (bulb)
                    {
                        // a pink blush at the waist, violet, deep plum at the crown
                        var blush = new Color(0.93f, 0.6f, 0.8f); var violet = new Color(0.66f, 0.38f, 0.8f); var plum = new Color(0.38f, 0.19f, 0.54f);
                        c = u < 0.4f ? Color.Lerp(blush, violet, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.4f, u)))
                                     : Color.Lerp(violet, plum, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 0.95f, u)));
                    }
                    else
                    {
                        // u runs tip (0) to the ring (1): tan at the tip, cream, a lilac blush under the ring
                        var tan = new Color(0.82f, 0.68f, 0.52f); var cream = new Color(0.97f, 0.93f, 0.84f); var lilac = new Color(0.86f, 0.7f, 0.92f);
                        c = u < 0.5f ? Color.Lerp(tan, cream, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.5f, u)))
                                     : Color.Lerp(cream, lilac, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 0.97f, u)));
                        // faint growth rings
                        float ring = 0f;
                        foreach (var gy in new[] { 0.3f, 0.48f, 0.66f }) ring = Mathf.Max(ring, Mathf.Exp(-(u - gy) * (u - gy) / (2f * 0.012f * 0.012f)));
                        r -= ring * 0.12f;
                        c = Color.Lerp(c, c * 0.82f, ring);
                    }
                    c = Color.Lerp(c, c * 0.8f, groove * fade);
                    c.a = 0f;
                    v[s * R + k] = new Vector3(Mathf.Cos(th) * r, p.y, Mathf.Sin(th) * r);
                    col[s * R + k] = c;
                }
            }
            var n = new Vector3[v.Length];
            for (int s = 0; s <= S; s++)
                for (int k = 0; k < R; k++)
                {
                    int sp = (s == 0 ? S - 1 : s - 1), sn = (s == S ? 1 : s + 1);
                    var along = v[s * R + Mathf.Min(R - 1, k + 1)] - v[s * R + Mathf.Max(0, k - 1)];
                    var round = v[sn * R + k] - v[sp * R + k];
                    var nn = Vector3.Cross(along, round);
                    var radial = new Vector3(v[s * R + k].x, 0f, v[s * R + k].z);
                    if (nn.sqrMagnitude < 1e-8f) nn = bulb ? Vector3.up : Vector3.down;
                    else if (Vector3.Dot(nn, radial) < 0f || (radial.sqrMagnitude < 1e-6f && Vector3.Dot(nn, bulb ? Vector3.up : Vector3.down) < 0f)) nn = -nn;
                    n[s * R + k] = nn.normalized;
                }
            var tris = new List<int>(S * R * 6);
            for (int s = 0; s < S; s++)
                for (int k = 0; k < R - 1; k++)
                {
                    int a = s * R + k, b = a + 1, c = a + R, d = c + 1;
                    // (by the diagonals: at the pole two corners meet)
                    var fn = Vector3.Cross(v[d] - v[a], v[c] - v[b]);
                    if (Vector3.Dot(fn, n[a] + n[b] + n[c] + n[d]) >= 0f) { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(b); tris.Add(d); tris.Add(c); }
                    else { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
                }
            var m = new Mesh { name = name };
            m.vertices = v; m.normals = n; m.colors = col; m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A round window, 1.5 m across: a glowing warm pane, paler in the middle, in a tangerine rim (faces +Z).</summary>
        static Mesh WindowMesh()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            const int S = 20;
            var pane = new Color(1f, 0.78f, 0.42f, 0.9f); var mid = new Color(1f, 0.93f, 0.7f, 1f);
            var rim = new Color(1f, 0.38f, 0.1f, 0f); var rimDark = new Color(0.62f, 0.2f, 0.08f, 0f);
            v.Add(new Vector3(0f, 0f, 0.06f)); n.Add(Vector3.forward); c.Add(mid);
            for (int s = 0; s < S; s++)
            {
                float a = s * Mathf.PI * 2f / S;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v.Add(d * 0.62f + Vector3.forward * 0.06f); n.Add(Vector3.forward); c.Add(pane);
            }
            for (int s = 0; s < S; s++) { t.Add(0); t.Add(1 + (s + 1) % S); t.Add(1 + s); }
            // the rim: a rounded ring standing out of the hull
            int b0 = v.Count;
            const int L = 5;
            for (int s = 0; s < S; s++)
            {
                float a = s * Mathf.PI * 2f / S;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                for (int l = 0; l < L; l++)
                {
                    float q = l / (float)(L - 1) * Mathf.PI;
                    var o = d * -Mathf.Cos(q) + Vector3.forward * Mathf.Sin(q);
                    v.Add(d * 0.75f + o * 0.14f + Vector3.forward * 0.02f); n.Add(o);
                    c.Add(Color.Lerp(rimDark, rim, Mathf.Sin(q)));
                }
            }
            for (int s = 0; s < S; s++)
                for (int l = 0; l < L - 1; l++)
                {
                    int a = b0 + s * L + l, b = a + 1, cc = b0 + (s + 1) % S * L + l, d = cc + 1;
                    t.Add(a); t.Add(cc); t.Add(b); t.Add(b); t.Add(cc); t.Add(d);
                }
            var m = new Mesh { name = "TurnipWindow" };
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            FaceOut(m);
            return m;
        }

        /// <summary>Two small glowing beads (warm, teal) for the ring's running lights.</summary>
        static (Mesh warm, Mesh teal) Bead()
        {
            Mesh One(Color col)
            {
                var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
                const int S = 10, R = 6;
                for (int r = 0; r <= R; r++)
                    for (int s = 0; s <= S; s++)
                    {
                        float ph = r * Mathf.PI / R, th = s * Mathf.PI * 2f / S;
                        var d = new Vector3(Mathf.Sin(ph) * Mathf.Cos(th), Mathf.Cos(ph), Mathf.Sin(ph) * Mathf.Sin(th));
                        v.Add(d * 0.26f); n.Add(d); c.Add(col);
                    }
                for (int r = 0; r < R; r++)
                    for (int s = 0; s < S; s++)
                    {
                        int a = r * (S + 1) + s, b = a + 1, cc = a + S + 1, d = cc + 1;
                        t.Add(a); t.Add(b); t.Add(cc); t.Add(b); t.Add(d); t.Add(cc);
                    }
                var m = new Mesh { name = "TurnipBead" };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
                FaceOut(m);
                return m;
            }
            return (One(new Color(1f, 0.86f, 0.55f, 1f)), One(new Color(0.35f, 1f, 0.9f, 1f)));
        }

        /// <summary>Wind every triangle so it faces along its corners' normals (Unity draws clockwise faces).</summary>
        static void FaceOut(Mesh m)
        {
            var v = new List<Vector3>(); m.GetVertices(v);
            var n = new List<Vector3>(); m.GetNormals(n);
            var t = new List<int>(); m.GetTriangles(t, 0);
            for (int i = 0; i < t.Count; i += 3)
            {
                var fn = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                if (Vector3.Dot(fn, n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) < 0f) { int s = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = s; }
            }
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
        }
    }
}

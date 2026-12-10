using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Turnip's round living room, built as a ceiling-less diorama in space so the
    /// hub UI floats over it and the Big Grumble glowers in through the big window.
    /// Station props stand on the room's Spot_* locators; Mossby minds the counter and
    /// Pip trots over to whichever station is open.
    /// </summary>
    public class HubDiorama : MonoBehaviour
    {
        /// <summary>Where the room hangs: framed so the Grumble's eyes peer over the far wall and its mouth fills the window.</summary>
        public const float Distance = 142.4f, Lift = 13.5f;
        static readonly Vector3 OverviewCam = new Vector3(0f, 3.9f, -3.0f);
        // (tilted up a touch: the top bar was cropping the brow and crystals off the Grumble peering in)
        static readonly Vector3 OverviewLook = new Vector3(0f, 2.85f, 6.5f);
        static readonly Vector3 PipHome = new Vector3(1.0f, 0f, 3.6f);

        static readonly (string station, string spot, string model)[] Props =
        {
            ("trade", "Spot_TradeCounter", "TradeCounter"),
            ("workbench", "Spot_Workbench", "Workbench"),
            ("suit", "Spot_SuitCloset", "SuitCloset"),
            ("teacup", "Spot_TeacupPad", "TeacupPad"),
            ("garden", "Spot_GardenConsole", "GardenConsole"),
            ("buddies", "Spot_LeafPot", "LeafPot"),
            ("curios", "Spot_CurioCabinet", "CurioCabinet"),
            ("log", "Spot_Telescope", "Telescope"),
            ("kettle", "Spot_TeaKettle", "TeaKettle"),
            ("bunk", "Spot_Bunk", "Bunk"),
        };

        static readonly string[] HiddenParts = { "CeilingRibs", "PendantBulbs", "PendantCords", "PendantShades", "WindowGlass" };
        static readonly string[] ShadowOnlyParts = { "Ceiling" };   // invisible lid that still shades the room

        public GameSession session;
        Transform _room;
        Transform _spawn;
        readonly Dictionary<string, Transform> _props = new Dictionary<string, Transform>();
        Animation _mossbyAnim;
        GameObject _heldGem;
        float _mossbyNext;

        Transform _pip;
        Animation _pipAnim;
        Vector3 _pipGoal;
        Quaternion _pipFace;
        bool _pipWalking;

        Transform _toolDisplay;
        GameObject _toolGo;
        string _toolId;
        Transform _buddyRoot;
        readonly List<Vector3> _buddyBase = new List<Vector3>();
        string _buddyKey = "";

        public bool Built => _room != null;

        // props that wander into a station close-up dissolve instead of walling off the shot
        readonly OccluderFade _fader = new OccluderFade();
        Transform _focusProp;
        Vector3 _focusLook;
        bool _focusOn;
        public bool Focused => _focusOn;

        /// <summary>Where the overview camera sits for a Grumble centred at <paramref name="asteroidCenter"/>.</summary>
        public static Vector3 OverviewEye(Vector3 asteroidCenter)
        {
            var faceFlat = Vector3.ProjectOnPlane(GrumbleFace.FaceDir, Vector3.up).normalized;
            var rot = Quaternion.LookRotation(-faceFlat, Vector3.up);
            // (Create shifts the room by -OverviewCam.x so the camera sits square in front: x cancels)
            return asteroidCenter + faceFlat * Distance + Vector3.up * Lift + rot * new Vector3(0f, OverviewCam.y, OverviewCam.z);
        }

        public static HubDiorama Create(Transform parent, Vector3 asteroidCenter, GameSession session)
        {
            var go = new GameObject("HubDiorama");
            go.transform.SetParent(parent, false);
            var d = go.AddComponent<HubDiorama>();
            d.session = session;
            var faceFlat = Vector3.ProjectOnPlane(GrumbleFace.FaceDir, Vector3.up).normalized;
            // window (+Z) looks back at the Grumble's face; the overview camera sits square in front of it
            go.transform.rotation = Quaternion.LookRotation(-faceFlat, Vector3.up);
            go.transform.position = asteroidCenter + faceFlat * Distance + Vector3.up * Lift - go.transform.rotation * new Vector3(OverviewCam.x, 0, 0);
            d.Build();
            return d;
        }

        void Build()
        {
            var room = Mats.Spawn("TurnipRoom", transform);
            if (room == null) return;
            _room = room.transform;
            _room.localPosition = Vector3.zero;
            _room.localRotation = Quaternion.identity;
            foreach (var n in HiddenParts) { var t = PipVisual.FindDeep(_room, n); if (t) t.gameObject.SetActive(false); }
            foreach (var n in ShadowOnlyParts)
            {
                var t = PipVisual.FindDeep(_room, n);
                if (t) foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            _spawn = PipVisual.FindDeep(_room, "PlayerSpawn");

            foreach (var (station, spotName, model) in Props)
            {
                var spot = PipVisual.FindDeep(_room, spotName);
                if (!spot) continue;
                var p = Mats.Spawn(model, spot);
                if (p == null) continue;
                p.transform.localPosition = Vector3.zero;
                p.transform.localRotation = Quaternion.identity;
                _props[station] = p.transform;
            }

            if (_props.TryGetValue("kettle", out var kettle))
            {
                var tinSpot = PipVisual.FindDeep(kettle, "CookieTinSpot");
                var tin = Mats.Spawn("CookieTin", tinSpot ? tinSpot : kettle);
                if (tin) { tin.transform.localPosition = Vector3.zero; tin.transform.localRotation = Quaternion.identity; }
            }
            if (_props.TryGetValue("teacup", out var pad))
            {
                var dock = PipVisual.FindDeep(pad, "TeacupDock");
                var cup = Mats.Spawn("Teacup", dock ? dock : pad);
                if (cup)
                {
                    cup.transform.localPosition = Vector3.zero; cup.transform.localRotation = Quaternion.identity;
                    var a = cup.GetComponentInChildren<Animation>(); if (a) a.Stop();
                }
            }
            if (_props.TryGetValue("trade", out var counter))
            {
                var spot = PipVisual.FindDeep(counter, "MossbySpot");
                var m = Mats.Spawn("Mossby", spot ? spot : counter);
                if (m)
                {
                    // Mossby is a 1 m mole behind a 1.1 m counter: he stands on a crate
                    m.transform.localPosition = new Vector3(0, 0.55f, 0); m.transform.localRotation = Quaternion.identity;
                    Placeholders.Prim(PrimitiveType.Cube, spot ? spot : counter, new Vector3(0, 0.27f, 0), new Vector3(0.8f, 0.55f, 0.6f), Mats.Toon(new Color(0.62f, 0.42f, 0.26f)));
                    KeepTopLod(m.transform);
                    _heldGem = PipVisual.FindDeep(m.transform, "Mossby_HeldGem")?.gameObject;
                    _mossbyAnim = m.GetComponentInChildren<Animation>();
                    if (_mossbyAnim)
                    {
                        foreach (AnimationState st in _mossbyAnim) st.wrapMode = WrapMode.Loop;
                        SetWrap(_mossbyAnim, "Wave", WrapMode.Once);
                        SetWrap(_mossbyAnim, "Cheer", WrapMode.Once);
                        _mossbyAnim.Play("Idle");
                    }
                    _mossbyNext = Time.time + 4f;
                }
            }

            var pip = Mats.Spawn("Pip", transform);
            if (pip)
            {
                _pip = new GameObject("HubPip").transform;
                _pip.SetParent(transform, false);
                pip.transform.SetParent(_pip, false);
                PipVisual.FitHeight(pip.transform, PipVisual.Height);
                KeepTopLod(pip.transform);
                _pipAnim = pip.GetComponentInChildren<Animation>();
                if (_pipAnim)
                {
                    foreach (AnimationState st in _pipAnim) st.wrapMode = WrapMode.Loop;
                    SetWrap(_pipAnim, "Wave", WrapMode.Once);
                    SetWrap(_pipAnim, "Celebrate", WrapMode.Once);
                }
            }

            _buddyRoot = new GameObject("Buddies").transform;
            _buddyRoot.SetParent(transform, false);

            if (_props.TryGetValue("workbench", out var bench))
                _toolDisplay = PipVisual.FindDeep(bench, "ToolDisplay");

            // the lid shades the room, so warm lamps (where the pendants hang) light it
            AddLamp(new Vector3(-2.8f, 3.9f, -1.6f), 9f, 3.0f);
            AddLamp(new Vector3(2.8f, 3.9f, -1.6f), 9f, 3.0f);
            AddLamp(new Vector3(0f, 3.9f, 2.8f), 10f, 2.8f);
            // a low hearth glow by the kettle and bunk so the floor isn't one flat purple
            AddLamp(new Vector3(-3.2f, 0.9f, 1.4f), 5.5f, 1.6f, new Color(1f, 0.62f, 0.32f));
            AddLamp(new Vector3(3.4f, 0.9f, 1.0f), 5.5f, 1.4f, new Color(1f, 0.66f, 0.38f));
            Dress();

            foreach (var c in GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var kv in _props) _fader.Register(kv.Value);
            _fader.Register(_buddyRoot);
            ResetDay();
        }

        // ─────────────────────────── cosy clutter ───────────────────────────
        // The room model is a clean shell; this dresses it like somewhere a grandma and a tiny miner live:
        // string lights round the wall top, warm sconces, shelves of glowing ore jars, potted plants, crates and
        // framed doodles. All cheap primitives in the toon material, placed by angle around the round wall
        // (0° = the window, +90° = the trade-counter side), in the gaps between the stations.
        const float WallR = 6.95f;

        static Vector3 OnWall(float deg, float y, float inset = 0f)
        {
            float a = deg * Mathf.Deg2Rad;
            float r = WallR - inset;
            return new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
        }

        static Quaternion FacingIn(float deg) => Quaternion.LookRotation(-new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0f, Mathf.Cos(deg * Mathf.Deg2Rad)), Vector3.up);

        Transform Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        {
            var t = Placeholders.Prim(type, parent, pos, scale, m).transform;
            if (rot.HasValue) t.localRotation = rot.Value;
            return t;
        }

        /// <summary>
        /// Wood wainscot round the lower wall (planks in three tones over a dark backing, with a rail on top), so the
        /// shell reads as a lived-in cabin instead of a flat painted drum. One vertex-coloured mesh, one draw.
        /// </summary>
        void Wainscot(Transform root)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var uv = new List<Vector2>(); var t = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector3 nrm, Color32 col)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
                for (int k = 0; k < 4; k++) { n.Add(nrm); c.Add(col); uv.Add(new Vector2(1f, 0f)); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            Vector3 P(float deg, float y, float inset) => OnWall(deg, y, inset);
            Vector3 In(float deg) => -new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0f, Mathf.Cos(deg * Mathf.Deg2Rad));
            Color32[] tones = { new Color32(150, 98, 64, 0), new Color32(138, 88, 58, 0), new Color32(160, 108, 70, 0) };
            var backing = new Color32(74, 46, 36, 0);
            var rail = new Color32(96, 60, 42, 0);
            const float a0 = 31f, a1 = 329f, top = 1.12f;
            float plankDeg = 0.4f / WallR * Mathf.Rad2Deg, gapDeg = 0.03f / WallR * Mathf.Rad2Deg;
            int idx = 0;
            for (float d = a0; d < a1 - 0.01f; d += plankDeg)
            {
                float e = Mathf.Min(a1, d + plankDeg);
                float m = (d + e) * 0.5f;
                // backing strip (shows in the gaps)
                Quad(P(d, 0f, 0.02f), P(d, top + 0.14f, 0.02f), P(e, top + 0.14f, 0.02f), P(e, 0f, 0.02f), In(m), backing);
                // the plank, a hair proud of the backing
                Quad(P(d + gapDeg, 0.03f, 0.05f), P(d + gapDeg, top, 0.05f), P(e - gapDeg, top, 0.05f), P(e - gapDeg, 0.03f, 0.05f), In(m), tones[(idx * 7 + idx / 3) % 3]);
                // rail: a front face and a top face
                Quad(P(d, top, 0.11f), P(d, top + 0.14f, 0.11f), P(e, top + 0.14f, 0.11f), P(e, top, 0.11f), In(m), rail);
                Quad(P(d, top + 0.14f, 0.11f), P(d, top + 0.14f, 0.02f), P(e, top + 0.14f, 0.02f), P(e, top + 0.14f, 0.11f), Vector3.up, new Color32(118, 76, 52, 0));
                idx++;
            }
            var mesh = new Mesh { name = "Wainscot" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            var go = new GameObject("Wainscot");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mat = new Material(Mats.Terrain) { name = "Wainscot" };
            foreach (var k in new[] { "_OreFlecks", "_Cutaway", "_RockDetail", "_BakedAO" }) mat.SetFloat(k, 0f);
            mat.SetFloat("_RimStrength", 0.12f);
            mat.SetFloat("_Cull", 0f);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>
        /// An observation dome over the room: brass ribs arching from the wall top to a crown ring, with the
        /// faintest glass between them, so the open top reads as a window on the sky (and on the Grumble).
        /// </summary>
        void Dome(Transform root)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            const float baseY = 4.55f, rise = 3.3f, crown = 0.85f;
            void Tube(List<Vector3> path, float r)
            {
                const int sides = 6;
                int start = v.Count;
                for (int i = 0; i < path.Count; i++)
                {
                    var fwd = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                    var a = Vector3.Cross(fwd, Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    var b = Vector3.Cross(fwd, a);
                    for (int k = 0; k < sides; k++)
                    {
                        float ang = k * Mathf.PI * 2f / sides;
                        v.Add(path[i] + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * r);
                    }
                }
                for (int i = 0; i < path.Count - 1; i++)
                    for (int k = 0; k < sides; k++)
                    {
                        int a0 = start + i * sides + k, a1 = start + i * sides + (k + 1) % sides;
                        int b0 = a0 + sides, b1 = a1 + sides;
                        t.Add(a0); t.Add(b0); t.Add(a1); t.Add(a1); t.Add(b0); t.Add(b1);
                    }
            }
            Vector3 Arc(float deg, float k)
            {
                // from the wall top (k=0) up to the crown ring (k=1)
                float r = Mathf.Lerp(WallR - 0.05f, crown, Mathf.Sin(k * Mathf.PI * 0.5f));
                float y = baseY + rise * Mathf.Sin(Mathf.Pow(k, 0.85f) * Mathf.PI * 0.5f);
                float a = deg * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
            }
            var path = new List<Vector3>();
            for (int rib = 0; rib < 10; rib++)
            {
                path.Clear();
                float deg = rib * 36f + 18f;
                for (int i = 0; i <= 16; i++) path.Add(Arc(deg, i / 16f));
                Tube(path, 0.075f);
            }
            foreach (var (k, r) in new[] { (0f, 0.11f), (0.55f, 0.06f), (1f, 0.1f) })
            {
                path.Clear();
                for (int i = 0; i <= 60; i++) path.Add(Arc(i * 6f, k));
                Tube(path, r);
            }
            var mesh = new Mesh { name = "DomeRibs" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject("DomeRibs");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var brass = new Material(Mats.Toon(new Color(0.78f, 0.6f, 0.36f))) { name = "DomeBrass" };
            brass.SetFloat("_Cull", 0f);
            mr.sharedMaterial = brass;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            // the glass: a faint, cool skin on the same curve
            var gv = new List<Vector3>(); var gt = new List<int>();
            const int seg = 48, rings = 10;
            for (int j = 0; j <= rings; j++)
                for (int i = 0; i <= seg; i++) gv.Add(Arc(i * 360f / seg, j / (float)rings));
            for (int j = 0; j < rings; j++)
                for (int i = 0; i < seg; i++)
                {
                    int a = j * (seg + 1) + i, b = a + seg + 1;
                    gt.Add(a); gt.Add(a + 1); gt.Add(b); gt.Add(a + 1); gt.Add(b + 1); gt.Add(b);
                }
            var gm = new Mesh { name = "DomeGlass" };
            gm.SetVertices(gv); gm.SetTriangles(gt, 0);
            gm.RecalculateNormals(); gm.RecalculateBounds();
            var gg = new GameObject("DomeGlass");
            gg.transform.SetParent(root, false);
            gg.AddComponent<MeshFilter>().sharedMesh = gm;
            var gr = gg.AddComponent<MeshRenderer>();
            var glassMat = new Material(Mats.Toon(new Color(0.7f, 0.85f, 1f), null, 0.07f)) { name = "DomeGlass" };
            glassMat.SetFloat("_Cull", 0f);
            gr.sharedMaterial = glassMat;
            gr.shadowCastingMode = ShadowCastingMode.Off;
        }

        void Dress()
        {
            var root = new GameObject("Clutter").transform;
            root.SetParent(transform, false);
            Wainscot(root);
            Dome(root);
            var wood = Mats.Toon(new Color(0.58f, 0.38f, 0.24f));
            var woodDark = Mats.Toon(new Color(0.36f, 0.22f, 0.15f));
            var cream = Mats.Toon(new Color(0.95f, 0.89f, 0.76f));
            var terracotta = Mats.Toon(new Color(0.8f, 0.45f, 0.3f));
            var leaf = Mats.Toon(new Color(0.42f, 0.7f, 0.38f));
            var leafDark = Mats.Toon(new Color(0.28f, 0.55f, 0.32f));
            var glass = Mats.Toon(new Color(0.78f, 0.92f, 1f), null, 0.35f);

            // string lights: a sagging garland of bulbs round the wall top, skipping the window
            Color[] bulbs = { new Color(1f, 0.8f, 0.45f), new Color(1f, 0.55f, 0.7f), new Color(0.45f, 0.95f, 0.85f), new Color(1f, 0.9f, 0.55f) };
            var bulbMats = new Material[bulbs.Length];
            for (int i = 0; i < bulbs.Length; i++) bulbMats[i] = Mats.Toon(bulbs[i], bulbs[i] * 1.6f);
            var cord = Mats.Toon(new Color(0.12f, 0.1f, 0.14f));
            int bi = 0;
            for (float deg = 28f; deg <= 332f; deg += 7.5f)
            {
                float seg = (deg - 28f) % 37.5f / 37.5f;                    // a swag every five bulbs
                float y = 4.25f - Mathf.Sin(seg * Mathf.PI) * 0.38f;
                Prim(PrimitiveType.Sphere, root, OnWall(deg, y, 0.12f), Vector3.one * 0.11f, bulbMats[bi++ % bulbMats.Length]);
                Prim(PrimitiveType.Cylinder, root, OnWall(deg, y + 0.08f, 0.12f), new Vector3(0.02f, 0.05f, 0.02f), cord);
            }

            // wall sconces between the stations, each with a warm cup of light
            var sconceGlow = Mats.Toon(new Color(1f, 0.82f, 0.5f), new Color(1f, 0.7f, 0.35f) * 1.4f);
            foreach (float deg in new[] { 45f, -55f, 88f, -93f, 128f, -128f })
            {
                var p = OnWall(deg, 2.75f, 0.1f);
                Prim(PrimitiveType.Cube, root, OnWall(deg, 2.6f, 0.04f), new Vector3(0.26f, 0.08f, 0.14f), woodDark, FacingIn(deg));
                Prim(PrimitiveType.Sphere, root, p, new Vector3(0.24f, 0.2f, 0.24f), sconceGlow);
            }

            // shelves of ore jars (each jar a glass cylinder with a glowing gem inside)
            byte[] jarOres = { VoxelMaterials.Frostcandy, VoxelMaterials.Rustroot, VoxelMaterials.Starjam, VoxelMaterials.Sugarglass, VoxelMaterials.Glowmoss, VoxelMaterials.Voidberry, VoxelMaterials.Pebblite };
            int jo = 0;
            foreach (float deg in new[] { 92f, -92f, 162f, -162f })
            {
                for (int level = 0; level < 2; level++)
                {
                    float y = 1.75f + level * 0.62f;
                    Prim(PrimitiveType.Cube, root, OnWall(deg, y, 0.2f), new Vector3(1.3f, 0.06f, 0.34f), wood, FacingIn(deg));
                    var right = Quaternion.Euler(0f, deg + 90f, 0f) * Vector3.forward;
                    for (int k = -1; k <= 1; k++)
                    {
                        if ((level + k + (int)deg) % 4 == 0) continue;   // a gap here and there
                        var basePos = OnWall(deg, y + 0.03f, 0.22f) + right * (k * 0.4f);
                        Color oc = VoxelMaterials.Get(jarOres[jo++ % jarOres.Length]).color; oc.a = 1f;
                        float h = 0.26f + ((jo * 37) % 5) * 0.02f;
                        Prim(PrimitiveType.Sphere, root, basePos + Vector3.up * h * 0.38f, Vector3.one * 0.13f, Mats.Toon(oc, oc * 0.9f));
                        Prim(PrimitiveType.Cylinder, root, basePos + Vector3.up * h * 0.5f, new Vector3(0.2f, h * 0.5f, 0.2f), glass);
                        Prim(PrimitiveType.Cylinder, root, basePos + Vector3.up * (h + 0.02f), new Vector3(0.21f, 0.025f, 0.21f), woodDark);
                    }
                }
            }

            // potted plants: a terracotta pot and a few round leafy clumps
            foreach (var (deg, s) in new[] { (-50f, 1f), (52f, 0.8f), (-100f, 0.9f), (100f, 1.1f), (170f, 0.75f) })
            {
                var p = OnWall(deg, 0f, 0.55f);
                Prim(PrimitiveType.Cylinder, root, p + Vector3.up * 0.22f * s, new Vector3(0.44f, 0.22f, 0.44f) * s, terracotta);
                Prim(PrimitiveType.Sphere, root, p + Vector3.up * 0.62f * s, new Vector3(0.62f, 0.5f, 0.62f) * s, leaf);
                Prim(PrimitiveType.Sphere, root, p + new Vector3(0.16f, 0.88f, 0.05f) * s, new Vector3(0.42f, 0.4f, 0.42f) * s, leafDark);
                Prim(PrimitiveType.Sphere, root, p + new Vector3(-0.14f, 0.82f, -0.08f) * s, new Vector3(0.36f, 0.34f, 0.36f) * s, leaf);
            }

            // crates by the trade counter and the teacup pad
            foreach (var (deg, inset, size, yaw, stack) in new[] { (75f, 1.0f, 0.62f, 12f, true), (-170f, 1.2f, 0.55f, -20f, false), (195f, 1.6f, 0.5f, 35f, false) })
            {
                var p = OnWall(deg, 0f, inset);
                Prim(PrimitiveType.Cube, root, p + Vector3.up * size * 0.5f, Vector3.one * size, wood, Quaternion.Euler(0f, yaw, 0f));
                Prim(PrimitiveType.Cube, root, p + Vector3.up * size * 0.5f, new Vector3(size * 1.02f, size * 0.12f, size * 1.02f), woodDark, Quaternion.Euler(0f, yaw, 0f));
                if (stack) Prim(PrimitiveType.Cube, root, p + Vector3.up * size * 1.35f, Vector3.one * size * 0.72f, wood, Quaternion.Euler(0f, yaw + 25f, 0f));
            }

            // framed doodles on the upper wall (Pip's drawings of the Grumble, a turnip, a star)
            Color[] art = { new Color(0.75f, 0.6f, 0.8f), new Color(0.98f, 0.78f, 0.4f), new Color(0.5f, 0.82f, 0.86f) };
            float[] frames = { 38f, -40f, 66f };
            for (int i = 0; i < frames.Length; i++)
            {
                float deg = frames[i];
                Prim(PrimitiveType.Cube, root, OnWall(deg, 3.15f, 0.03f), new Vector3(0.78f, 0.62f, 0.05f), woodDark, FacingIn(deg));
                Prim(PrimitiveType.Cube, root, OnWall(deg, 3.15f, 0.06f), new Vector3(0.62f, 0.46f, 0.03f), cream, FacingIn(deg));
                Prim(PrimitiveType.Sphere, root, OnWall(deg, 3.12f, 0.08f), new Vector3(0.3f, 0.26f, 0.04f), Mats.Toon(art[i]), FacingIn(deg));
            }

            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
        }

        void AddLamp(Vector3 local, float range, float intensity, Color? color = null)
        {
            var go = new GameObject("RoomLamp");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color ?? new Color(1f, 0.78f, 0.52f);
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
        }

        // ─────────────────────────── room mood ───────────────────────────
        // Outside, the trilight ambient is a cool lavender (space). Indoors it reads as a cold purple
        // box, so while the room is showing we swap in a warm cocoa ambient and put space back after.
        Color _sky, _equator, _ground; bool _swapped;
        UnityEngine.Rendering.SphericalHarmonicsL2 _probe;
        float _sunIntensity; Color _sunColor; Light _sun;

        void OnEnable()
        {
            if (_swapped) return;
            _sky = RenderSettings.ambientSkyColor; _equator = RenderSettings.ambientEquatorColor; _ground = RenderSettings.ambientGroundColor;
            _probe = RenderSettings.ambientProbe;
            RenderSettings.ambientSkyColor = new Color(0.6f, 0.5f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.46f, 0.35f, 0.34f);
            RenderSettings.ambientGroundColor = new Color(0.28f, 0.19f, 0.17f);
            var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(0.4f, 0.31f, 0.3f));
            sh.AddDirectionalLight(Vector3.up, new Color(0.34f, 0.26f, 0.22f), 0.6f);
            RenderSettings.ambientProbe = sh;
            // the open lid lets the sun flood the walls and drown the lamps; soften it to late-afternoon gold
            _sun = RenderSettings.sun;
            if (_sun)
            {
                _sunIntensity = _sun.intensity; _sunColor = _sun.color;
                _sun.intensity = _sunIntensity * 0.55f;
                _sun.color = new Color(1f, 0.8f, 0.62f);
            }
            _swapped = true;
        }

        void OnDisable()
        {
            if (!_swapped) return;
            RenderSettings.ambientSkyColor = _sky; RenderSettings.ambientEquatorColor = _equator; RenderSettings.ambientGroundColor = _ground;
            RenderSettings.ambientProbe = _probe;
            if (_sun) { _sun.intensity = _sunIntensity; _sun.color = _sunColor; }
            _swapped = false;
        }

        static void SetWrap(Animation a, string clip, WrapMode m) { var st = a[clip]; if (st != null) st.wrapMode = m; }

        /// <summary>Pip/Mossby ship two skinned LOD meshes; the room camera is always close, so keep LOD0.</summary>
        public static void KeepTopLod(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.EndsWith("_LOD1") || t.name.EndsWith("_LOD2")) t.gameObject.SetActive(false);
        }

        // ─────────────────────────── day / station hooks ───────────────────────────
        /// <summary>Morning: Pip back at the door, waving; buddies refreshed.</summary>
        public void ResetDay()
        {
            if (_pip)
            {
                _pip.position = transform.TransformPoint(PipHome);
                var toCam = transform.TransformPoint(OverviewCam) - _pip.position;
                _pip.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(toCam, transform.up).normalized, transform.up);
                _pipGoal = _pip.position; _pipFace = _pip.rotation; _pipWalking = false;
                PlayPip("Wave", "Idle");
            }
            RefreshBuddies();
            RefreshTool();
            RefreshCurios();
        }

        // ─────────────────────────── curio cabinet ───────────────────────────
        readonly Dictionary<string, GameObject> _shelfItems = new Dictionary<string, GameObject>();
        readonly Dictionary<string, GameObject> _shelfGhosts = new Dictionary<string, GameObject>();
        static Material _silhouette;
        static Material Silhouette
        {
            get
            {
                if (_silhouette) return _silhouette;
                _silhouette = Mats.Toon(new Color(0.2f, 0.16f, 0.3f), new Color(0.06f, 0.05f, 0.1f));
                _silhouette.SetFloat("_OutlineWidth", 0f);
                _silhouette.name = "Curio Silhouette";
                return _silhouette;
            }
        }

        static Material _plinth;
        static Material Plinth
        {
            get
            {
                if (_plinth) return _plinth;
                _plinth = Mats.Toon(new Color(1f, 0.79f, 0.42f), new Color(1f, 0.62f, 0.25f) * 1.6f);
                _plinth.SetFloat("_OutlineWidth", 0f);
                _plinth.name = "Curio Plinth";
                return _plinth;
            }
        }

        /// <summary>Every curio you've found stands on its set's shelf (Shelf_0..6); the Grumble's tooth crowns the cabinet.</summary>
        public void RefreshCurios()
        {
            if (session?.S == null || !_props.TryGetValue("curios", out var cab)) return;
            for (int si = 0; si < Curios.Sets.Length; si++)
            {
                var set = Curios.Sets[si];
                var shelf = PipVisual.FindDeep(cab, "Shelf_" + si);
                if (!shelf) continue;
                int n = set.items.Length;
                float span = 1.24f, step = span / Mathf.Max(4, n);
                for (int k = 0; k < n; k++)
                {
                    var c = set.items[k];
                    bool have = session.S.finds.Contains(c.id);
                    _shelfItems.TryGetValue(c.id, out var go);
                    _shelfGhosts.TryGetValue(c.id, out var ghost);
                    float sz = Mathf.Min(0.34f, step * (n > 4 ? 1.35f : 1.05f));
                    var lp = new Vector3((k - (n - 1) * 0.5f) * step, 0f, n > 4 ? (k % 2 == 0 ? 0.06f : -0.06f) : 0f);
                    var lr = Quaternion.Euler(0f, 180f + (k * 37 % 50 - 25), 0f);
                    if (!have)
                    {
                        if (go) go.SetActive(false);
                        // the ones still out there stand as dusky silhouettes: a collection you can see filling up
                        if (!ghost)
                        {
                            ghost = SpawnCurio(c.id, shelf, sz);
                            if (!ghost) continue;
                            foreach (var r in ghost.GetComponentsInChildren<Renderer>(true))
                            {
                                var mats = r.sharedMaterials;
                                for (int q = 0; q < mats.Length; q++) mats[q] = Silhouette;
                                r.sharedMaterials = mats;
                                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            }
                            ghost.transform.localPosition = lp; ghost.transform.localRotation = lr;
                            _shelfGhosts[c.id] = ghost;
                        }
                        ghost.SetActive(true);
                        continue;
                    }
                    if (ghost) ghost.SetActive(false);
                    if (!go)
                    {
                        // a found curio stands a size up on a warm glowing plinth, so it reads as a prize among
                        // the silhouettes rather than one more shape on the shelf
                        go = SpawnCurio(c.id, shelf, sz * 1.2f);
                        if (!go) continue;
                        go.transform.localPosition = lp;
                        go.transform.localRotation = lr;
                        var plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        Object.Destroy(plinth.GetComponent<Collider>());
                        plinth.name = "Plinth";
                        plinth.transform.SetParent(go.transform, false);
                        plinth.transform.localScale = new Vector3(sz * 0.95f, 0.006f, sz * 0.95f);
                        plinth.transform.localPosition = new Vector3(0f, 0.004f, 0f);
                        plinth.GetComponent<Renderer>().sharedMaterial = Plinth;
                        _shelfItems[c.id] = go;
                    }
                    go.SetActive(true);
                }
            }
            var tooth = Curios.GrumbleTooth;
            if (session.S.finds.Contains(tooth.id) && !_shelfItems.ContainsKey(tooth.id))
            {
                var top = PipVisual.FindDeep(cab, "Crown") ?? cab;
                var go = SpawnCurio(tooth.id, cab, 0.4f);
                if (go)
                {
                    var b = Bounds(top.gameObject);
                    go.transform.position = new Vector3(b.center.x, b.max.y + 0.02f, b.center.z);
                    _shelfItems[tooth.id] = go;
                }
            }
        }

        static GameObject SpawnCurio(string id, Transform parent, float size)
        {
            var parts = id.Split('_');
            var sb = new System.Text.StringBuilder();
            foreach (var p in parts) if (p.Length > 0) sb.Append(char.ToUpperInvariant(p[0])).Append(p.Substring(1));
            var holder = new GameObject("Curio_" + id).transform;
            holder.SetParent(parent, false);
            var model = Mats.Spawn(sb.ToString(), holder);
            if (model == null) { Object.Destroy(holder.gameObject); return null; }
            foreach (var col in model.GetComponentsInChildren<Collider>(true)) Object.Destroy(col);
            PipVisual.FitLongest(model.transform, size);
            // stand it on the shelf: bottom of its bounds at the holder origin
            var b = Bounds(model);
            model.transform.position += holder.position - new Vector3(b.center.x, b.min.y, b.center.z);
            return holder.gameObject;
        }

        static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        public void Focus(string station)
        {
            if (station == "trade") { MossbyDo("Wave"); }
            RefreshBuddies();
            RefreshTool();
            RefreshCurios();
            // the cabinet door swings out of the way while you browse: through its tinted glass every curio, found
            // or not, read as the same dusky shape (eval15 18_curio_cabinet)
            if (_props.TryGetValue("curios", out var cabinet))
            {
                var door = PipVisual.FindDeep(cabinet, "GlassDoor");
                if (door) foreach (var r in door.GetComponentsInChildren<Renderer>(true)) r.enabled = station != "curios";
            }
            _focusOn = station != null && _props.TryGetValue(station, out _focusProp);
            if (!_focusOn) _focusProp = null;
            _fader.Rescan();
            if (station == null || !_props.TryGetValue(station, out var prop) || !_pip) return;
            Vector3 goal; Vector3 face;
            var cust = PipVisual.FindDeep(prop, "CustomerSpot") ?? PipVisual.FindDeep(prop, "UserSpot") ?? PipVisual.FindDeep(prop, "ViewerSpot");
            if (cust) { goal = cust.position; face = -prop.forward; }
            else
            {
                goal = prop.position + prop.forward * 1.35f;
                face = -prop.forward;
            }
            goal = transform.InverseTransformPoint(goal); goal.y = 0; goal = transform.TransformPoint(goal);
            _pipGoal = goal;
            _pipFace = Quaternion.LookRotation(Vector3.ProjectOnPlane(face, transform.up).normalized, transform.up);
            _pipWalking = (goal - _pip.position).sqrMagnitude > 0.04f;
            if (_pipWalking) PlayPip("Run", null);
        }

        public void Celebrate() { MossbyDo("Cheer"); PlayPip("Celebrate", "Idle"); }

        /// <summary>Camera pose (world) for the room overview or a station close-up. Offset is in camera space.</summary>
        public void View(string station, out Vector3 pos, out Vector3 look, out Vector3 offset)
        {
            if (station != null && _props.TryGetValue(station, out var prop))
            {
                var up = transform.up;
                // shoot from the room's middle (the telescope faces out of the window, so its own forward would
                // put the camera outside the wall); lean toward the prop's front when it faces the room anyway
                var toCenter = Vector3.ProjectOnPlane(transform.position - prop.position, up).normalized;
                var front = Vector3.ProjectOnPlane(prop.forward, up).normalized;
                var fwd = Vector3.Dot(front, toCenter) > 0.2f ? Vector3.Slerp(toCenter, front, 0.4f).normalized : toCenter;
                bool cabinet = station == "curios";   // shelves are full of tiny things: come closer
                bool cup = station == "teacup";       // the lander is the biggest thing in the room: stand well back
                look = prop.position + up * (cabinet ? 1.3f : cup ? 1.5f : 1.15f);
                pos = look + fwd * (cabinet ? 2.4f : cup ? 6.4f : 3.9f) + up * (cabinet ? 0.35f : cup ? 2.2f : 1.45f);
                offset = new Vector3(cabinet ? 1.5f : cup ? 3.4f : 2.6f, -0.1f, 0);   // prop sits left of the side-docked station panel
                _focusLook = look;
                return;
            }
            pos = transform.TransformPoint(OverviewCam);
            look = transform.TransformPoint(OverviewLook);
            offset = Vector3.zero;
        }

        /// <summary>The equipped tool sits on the workbench's display spot, slowly turning.</summary>
        void RefreshTool()
        {
            if (!_toolDisplay || session?.S == null) return;
            string id = session.S.currentTool;
            if (id == _toolId && _toolGo) return;
            _toolId = id;
            if (_toolGo) Destroy(_toolGo);
            var model = PipVisual.ToolModelName(id);
            _toolGo = model != null ? Mats.Spawn(model, _toolDisplay) : null;
            if (!_toolGo) return;
            PipVisual.FitLongest(_toolGo.transform, 0.75f);
            _toolGo.transform.localPosition = new Vector3(0, 0.22f, 0);
            foreach (var c in _toolGo.GetComponentsInChildren<Collider>(true)) Destroy(c);
        }

        void PlayPip(string clip, string then)
        {
            if (!_pipAnim || _pipAnim[clip] == null) return;
            _pipAnim.CrossFade(clip, 0.2f);
            if (then != null && _pipAnim[then] != null) _pipAnim.CrossFadeQueued(then, 0.2f);
        }

        void MossbyDo(string clip)
        {
            if (!_mossbyAnim || _mossbyAnim[clip] == null) return;
            _mossbyAnim.CrossFade(clip, 0.15f);
            _mossbyAnim.CrossFadeQueued("Idle", 0.25f);
            _mossbyNext = Time.time + 6f;
        }

        void RefreshBuddies()
        {
            if (session?.S == null || !_buddyRoot) return;
            string key = $"{session.Lv("digger_buddy")}{session.Lv("prospector_buddy")}{session.Lv("puff_buddy")}{session.Lv("boomer_buddy")}";
            if (key == _buddyKey) return;
            _buddyKey = key;
            foreach (Transform c in _buddyRoot) Destroy(c.gameObject);
            _buddyRoot.DetachChildren();
            _buddyBase.Clear();
            if (!_props.TryGetValue("buddies", out var pot)) return;
            var models = new List<string>();
            if (session.Lv("digger_buddy") > 0) models.Add("DiggerBuddy");
            if (session.Lv("prospector_buddy") > 0) models.Add("ProspectorBuddy");
            if (session.Lv("puff_buddy") > 0) models.Add("PuffBuddy");
            if (session.Lv("boomer_buddy") > 0) models.Add("BoomerBuddy");
            for (int i = 0; i < models.Count; i++)
            {
                var b = Mats.Spawn(models[i], _buddyRoot);
                if (!b) continue;
                PipVisual.FitLongest(b.transform, 0.7f);
                float a = (i - (models.Count - 1) * 0.5f) * 38f;
                var dir = Quaternion.AngleAxis(a, transform.up) * pot.forward;
                b.transform.position = pot.position + dir * 1.25f + transform.up * (0.9f + 0.15f * i);
                b.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(dir, transform.up), transform.up);
                _buddyBase.Add(b.transform.position);
                foreach (var c in b.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var anim = b.GetComponentInChildren<Animation>();
                if (anim) { foreach (AnimationState st in anim) st.wrapMode = WrapMode.Loop; anim.Play(); }
            }
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("HubDiorama.LateUpdate");
            if (!_room) return;
            var cam = Camera.main;
            if (_focusOn && cam) _fader.Tick(cam.transform.position, _focusLook, 0.3f, Time.unscaledDeltaTime, _focusProp);
            else _fader.Tick(Vector3.zero, Vector3.zero, 0f, Time.unscaledDeltaTime, null);
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("HubDiorama.Update");
            if (!_room) return;
            float t = Time.time;
            // buddies bob around the leaf pot
            for (int k = 0; k < _buddyRoot.childCount && k < _buddyBase.Count; k++)
                _buddyRoot.GetChild(k).position = _buddyBase[k] + transform.up * Mathf.Sin(t * 2.1f + k * 1.7f) * 0.08f;

            if (_mossbyAnim && t > _mossbyNext && !_mossbyAnim.IsPlaying("Wave") && !_mossbyAnim.IsPlaying("Cheer"))
            {
                bool polishing = _mossbyAnim.IsPlaying("Polish");
                _mossbyAnim.CrossFade(polishing ? "Idle" : "Polish", 0.3f);
                _mossbyNext = t + (polishing ? Random.Range(5f, 9f) : Random.Range(2.5f, 4f));
            }
            if (_heldGem && _mossbyAnim) _heldGem.SetActive(_mossbyAnim.IsPlaying("Polish"));
            if (_toolGo) _toolGo.transform.localRotation = Quaternion.Euler(0, t * 40f, 0);

            if (_pip && _pipWalking)
            {
                var to = _pipGoal - _pip.position;
                float step = 2.8f * Time.deltaTime;
                if (to.magnitude <= step)
                {
                    _pip.position = _pipGoal;
                    _pipWalking = false;
                    PlayPip("Idle", null);
                }
                else
                {
                    _pip.position += to.normalized * step;
                    var want = Quaternion.LookRotation(Vector3.ProjectOnPlane(to, transform.up).normalized, transform.up);
                    _pip.rotation = Quaternion.Slerp(_pip.rotation, want, 1f - Mathf.Exp(-12f * Time.deltaTime));
                }
            }
            else if (_pip) _pip.rotation = Quaternion.Slerp(_pip.rotation, _pipFace, 1f - Mathf.Exp(-8f * Time.deltaTime));
        }
    }
}

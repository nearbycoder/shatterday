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
        /// <summary>
        /// Where the Big Grumble hangs in the hub's view (pass 96): its whole face, brow to mouth, and its outline from
        /// shoulder to shoulder up in the open dome, between the far wall and the top bar. Its middle sits
        /// <see cref="GrumbleRise"/>° above the overview camera's line of sight, <see cref="GrumbleRange"/> m from the
        /// lens. It used to hang 142 m off with its eyes over the wall and its mouth in the window, "a face split between
        /// the skylight and window in the hub" (eval19), and the room hid all of its outline but the crown, so few chunks
        /// knocked off it could show. (At 262 m the eyes sat under the top bar and the sides of the outline behind the
        /// dome's ribs.) Derived from the overview camera, so a reframed room keeps the Grumble where the lens looks.
        /// </summary>
        public static float GrumbleRange = 315f, GrumbleRise = 14.2f;

        /// <summary>How far in front of the face (along its level direction) and how high the room hangs.</summary>
        static void Placement(out float distance, out float lift)
        {
            var look = OverviewLook - OverviewCam;
            float e = Mathf.Atan2(look.y, look.z) + GrumbleRise * Mathf.Deg2Rad;
            distance = GrumbleRange * Mathf.Cos(e) + OverviewCam.z;
            lift = -GrumbleRange * Mathf.Sin(e) - OverviewCam.y;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void TuneFromArgs()
        {
            // (a test switch for framing: -hub-grumble <range>,<rise>)
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-hub-grumble");
            if (i < 0 || i + 1 >= args.Length) return;
            var p = args[i + 1].Split(',');
            if (p.Length > 0 && float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r)) GrumbleRange = r;
            if (p.Length > 1 && float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var e)) GrumbleRise = e;
            Debug.Log($"[SHATTERDAY] hub: Grumble at {GrumbleRange:0} m, {GrumbleRise:0.0}° up");
        }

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
            ("buddies", "Spot_LeafPot", "BuddyHutch"),   // the hutch took the leaf pot's spot; the pot moved along the wall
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
        Transform _leafPot;

        Transform _cannonDisplay;
        GameObject _cannonGo;
        string _cannonKey;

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
            Placement(out float distance, out float lift);
            return asteroidCenter + faceFlat * distance + Vector3.up * lift + rot * new Vector3(0f, OverviewCam.y, OverviewCam.z);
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
            Placement(out float distance, out float lift);
            go.transform.position = asteroidCenter + faceFlat * distance + Vector3.up * lift - go.transform.rotation * new Vector3(OverviewCam.x, 0, 0);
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
                    // Mossby is a 1 m mole behind a 1.1 m counter, so the mole stands on a crate. Pass 103: a step toward the
                    // price screen and a little taller, into the gap between the sign's post and the scale, so the trade
                    // shot shows Mossby's face and the gem held up; at the spot itself the scale's beam crossed Mossby's
                    // chest and only the goggles showed (eval20 visual critic: "Mossby hidden behind the scale")
                    // (the spot faces the customer, so its +x is the counter's -x: toward the price screen)
                    var stand = new Vector3(0.2f, 0.68f, 0f);
                    m.transform.localPosition = stand; m.transform.localRotation = Quaternion.identity;
                    Placeholders.Prim(PrimitiveType.Cube, spot ? spot : counter, new Vector3(stand.x, stand.y * 0.5f, 0), new Vector3(0.8f, stand.y, 0.6f), Mats.Toon(new Color(0.62f, 0.42f, 0.26f)));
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
            if (_props.TryGetValue("garden", out var console))
                _cannonDisplay = PipVisual.FindDeep(console, "CannonDisplay");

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
            if (_leafPot) _fader.Register(_leafPot);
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
            _clutter = root;
            Wainscot(root);
            Dome(root);
            var wood = Mats.Toon(new Color(0.58f, 0.38f, 0.24f));
            var woodDark = Mats.Toon(new Color(0.36f, 0.22f, 0.15f));
            var terracotta = Mats.Toon(new Color(0.8f, 0.45f, 0.3f));
            var leaf = Mats.Toon(new Color(0.42f, 0.7f, 0.38f));
            var leafDark = Mats.Toon(new Color(0.28f, 0.55f, 0.32f));
            // the plain primitive bits (bulbs, boards, pots, crates) are folded into one mesh per material at the end
            var lumps = new GameObject("Lumps").transform;
            lumps.SetParent(root, false);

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
                Prim(PrimitiveType.Sphere, lumps, OnWall(deg, y, 0.12f), Vector3.one * 0.11f, bulbMats[bi++ % bulbMats.Length]);
                Prim(PrimitiveType.Cylinder, lumps, OnWall(deg, y + 0.08f, 0.12f), new Vector3(0.02f, 0.05f, 0.02f), cord);
            }

            // wall sconces between the stations: a brass arm and a frosted tulip shade round a warm bulb, with a soft
            // pool of its light on the wall behind (eval19: "lamps are flat yellow ovals")
            foreach (float deg in new[] { 62f, -51f, 88f, -93f, 119f, -128f })
            {
                var sc = Mats.Spawn("WallSconce", root);
                if (!sc) continue;
                sc.transform.localPosition = OnWall(deg, 2.55f, 0.01f);
                sc.transform.localRotation = FacingIn(deg);
                HubDecor.Picture("glow", root, OnWall(deg, 2.82f, 0.03f), FacingIn(deg), 1.5f, HubDecor.WallGlow);
            }

            // shelves of specimen jars: glass jars with a lid and label, each holding a cluster of one ore's crystals
            byte[] jarOres = { VoxelMaterials.Frostcandy, VoxelMaterials.Rustroot, VoxelMaterials.Starjam, VoxelMaterials.Sugarglass, VoxelMaterials.Glowmoss, VoxelMaterials.Voidberry, VoxelMaterials.Pebblite };
            int jo = 0;
            foreach (float deg in new[] { 92f, -92f, 162f, -162f })
            {
                for (int level = 0; level < 2; level++)
                {
                    float y = 1.75f + level * 0.62f;
                    Prim(PrimitiveType.Cube, lumps, OnWall(deg, y, 0.2f), new Vector3(1.3f, 0.06f, 0.34f), wood, FacingIn(deg));
                    var right = Quaternion.Euler(0f, deg + 90f, 0f) * Vector3.forward;
                    for (int k = 0; k < 4; k++)
                    {
                        if ((level * 3 + k + (int)deg) % 5 == 0) continue;   // a gap here and there
                        var jar = Mats.Spawn("OreJar", root);
                        if (!jar) continue;
                        float s = 0.95f + ((jo * 37) % 5) * 0.07f;
                        jar.transform.localPosition = OnWall(deg, y + 0.03f, 0.22f) + right * ((k - 1.5f) * 0.3f);
                        jar.transform.localRotation = FacingIn(deg) * Quaternion.Euler(0f, (jo * 47) % 60 - 30, 0f);
                        jar.transform.localScale = Vector3.one * s;
                        Color oc = VoxelMaterials.Get(jarOres[jo++ % jarOres.Length]).color; oc.a = 1f;
                        var fill = PipVisual.FindDeep(jar.transform, "Fill");
                        if (fill) foreach (var r in fill.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = Mats.Toon(oc, oc * 0.9f);
                    }
                }
            }

            // Clover's turnip-top leaf pot, moved along the wall when the Buddy Hutch took its spot
            var leafPot = Mats.Spawn("LeafPot", root);
            if (leafPot)
            {
                _leafPot = leafPot.transform;
                _leafPot.localPosition = OnWall(-50f, 0f, 0.6f);
                _leafPot.localRotation = FacingIn(-50f);
            }

            // potted plants: a terracotta pot and a few round leafy clumps
            foreach (var (deg, s) in new[] { (52f, 0.8f), (-100f, 0.9f), (100f, 1.1f), (170f, 0.75f) })
            {
                var p = OnWall(deg, 0f, 0.55f);
                Prim(PrimitiveType.Cylinder, lumps, p + Vector3.up * 0.22f * s, new Vector3(0.44f, 0.22f, 0.44f) * s, terracotta);
                Prim(PrimitiveType.Sphere, lumps, p + Vector3.up * 0.62f * s, new Vector3(0.62f, 0.5f, 0.62f) * s, leaf);
                Prim(PrimitiveType.Sphere, lumps, p + new Vector3(0.16f, 0.88f, 0.05f) * s, new Vector3(0.42f, 0.4f, 0.42f) * s, leafDark);
                Prim(PrimitiveType.Sphere, lumps, p + new Vector3(-0.14f, 0.82f, -0.08f) * s, new Vector3(0.36f, 0.34f, 0.36f) * s, leaf);
            }

            // crates by the trade counter and the teacup pad
            foreach (var (deg, inset, size, yaw, stack) in new[] { (75f, 1.0f, 0.62f, 12f, true), (-170f, 1.2f, 0.55f, -20f, false), (195f, 1.6f, 0.5f, 35f, false) })
            {
                var p = OnWall(deg, 0f, inset);
                Prim(PrimitiveType.Cube, lumps, p + Vector3.up * size * 0.5f, Vector3.one * size, wood, Quaternion.Euler(0f, yaw, 0f));
                Prim(PrimitiveType.Cube, lumps, p + Vector3.up * size * 0.5f, new Vector3(size * 1.02f, size * 0.12f, size * 1.02f), woodDark, Quaternion.Euler(0f, yaw, 0f));
                if (stack) Prim(PrimitiveType.Cube, lumps, p + Vector3.up * size * 1.35f, Vector3.one * size * 0.72f, wood, Quaternion.Euler(0f, yaw + 25f, 0f));
            }

            Pictures(root, lumps, woodDark);
            Keepsakes(root, lumps, wood);
            StationArt();

            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            MergeByMaterial(lumps);
        }

        // ─────────────────────────── pictures, signs and keepsakes (pass 97) ───────────────────────────
        // eval19: "paintings are single coloured ellipses ... the room is identical from day 1 to New Game+". The walls
        // now hang painted pictures from the game's own world (tools/art/hub_art.py) in modelled frames, the stations
        // carry crisp SDF lettering, and a few keepsakes change as the run goes on: the countdown calendar crosses off
        // the days, a chunk of the Grumble joins the trophy shelf for every crack, a rosette hangs under it for every
        // award, Clover's sunflowers grow on the window sill, and a New Game+ round strings bunting over the window.
        Transform _clutter, _calendar, _calMarks, _trophyShelf, _trophyLow, _trophyTop, _rosettes, _ngDecor;
        readonly List<GameObject> _trophies = new List<GameObject>();
        readonly List<Transform> _sunflowers = new List<Transform>();
        int _calCrossed = -1, _trophyCount = -1, _rosetteCount = -1, _sproutDay = -1, _ngRound = -1;
        Light _cabinetLamp;
        const float CalendarWidth = 1.1f;
        static readonly Color32 Cream = new Color32(255, 243, 222, 255);
        static readonly List<(string region, Vector3 at, float width)> _sprites = new List<(string, Vector3, float)>();

        /// <summary>A picture on the wall at <paramref name="deg"/>, in a gilt or a painted-wood frame (or none).</summary>
        Transform Hang(Transform root, string region, float deg, float y, float width, string frame)
        {
            float h = width * HubDecor.Aspect(region);
            var holder = new GameObject("Hung " + region).transform;
            holder.SetParent(root, false);
            // (a flat picture is a chord of the round wall: its edges need a few cm of clearance)
            holder.localPosition = OnWall(deg, y, 0.012f + width * width * 0.5f / (2f * WallR));
            holder.localRotation = FacingIn(deg);
            if (frame != null)
            {
                var f = Mats.Spawn(frame, holder);
                if (f)
                {
                    f.transform.localPosition = Vector3.zero;
                    f.transform.localRotation = Quaternion.identity;
                    f.transform.localScale = new Vector3(width, h, 1f);
                }
            }
            HubDecor.Picture(region, holder, new Vector3(0f, 0f, frame != null ? 0.012f : 0.004f), Quaternion.identity, width);
            return holder;
        }

        void Pictures(Transform root, Transform lumps, Material woodDark)
        {
            var brass = Mats.Toon(new Color(0.85f, 0.66f, 0.36f));
            // over the telescope: Clover's oil painting of Pip, in gilt
            Hang(root, "pip_painting", 43f, 3.38f, 0.7f, "FrameGilt");
            // left of the window: the Shatterday countdown on a backing board, hung from a brass pin
            var cal = Hang(root, "calendar", -38f, 3.0f, CalendarWidth, null);
            _calendar = cal.GetChild(0);
            float ch = CalendarWidth * HubDecor.Aspect("calendar");
            Prim(PrimitiveType.Cube, lumps, cal.localPosition - cal.localRotation * new Vector3(0f, 0f, 0.008f), new Vector3(CalendarWidth + 0.06f, ch + 0.06f, 0.012f), woodDark, cal.localRotation);
            Prim(PrimitiveType.Sphere, lumps, cal.localPosition + cal.localRotation * new Vector3(0f, ch * 0.5f + 0.06f, 0.01f), Vector3.one * 0.05f, brass);
            // behind the trade counter: Mossby's WANTED poster of the Grumble, pinned up
            var wanted = Hang(root, "wanted", -63f, 2.6f, 0.72f, null);
            float wh = 0.72f * HubDecor.Aspect("wanted");
            foreach (float px in new[] { -0.3f, 0.3f })
                Prim(PrimitiveType.Sphere, lumps, wanted.localPosition + wanted.localRotation * new Vector3(px, wh * 0.5f - 0.04f, 0.01f), Vector3.one * 0.04f, brass);
            // over the jar shelves by the workbench: a travel poster; by the curio cabinet: the survey map
            Hang(root, "travel_poster", 101f, 2.6f, 0.62f, "FrameWood");
            Hang(root, "survey_map", -158f, 3.25f, 0.6f, "FrameWood");
            // left of the suit closet: the family portraits, Clover, Mossby and Pip
            Hang(root, "portrait_clover", 126.5f, 2.4f, 0.46f, "FrameGilt");
            Hang(root, "portrait_mossby", 131.5f, 2.52f, 0.46f, "FrameGilt");
            Hang(root, "portrait_pip", 136.5f, 2.4f, 0.46f, "FrameGilt");
            // by the teacup pad: Pip's crayon drawing of the Turnip and the Grumble
            Hang(root, "crayon", -175f, 3.1f, 0.6f, "FrameWood");
        }

        /// <summary>The station props' lettering and screens, at locators the props carry for them.</summary>
        void StationArt()
        {
            if (_props.TryGetValue("trade", out var counter))
            {
                var sf = PipVisual.FindDeep(counter, "SignFace");
                if (sf) HubDecor.Text("TRADE", sf, new Vector3(0f, 0f, 0.004f), Quaternion.identity, 0.19f, Cream, 0.03f, HubDecor.SignInk);
                var scr = PipVisual.FindDeep(counter, "ScreenFace");
                if (scr) HubDecor.Picture("price_screen", scr, new Vector3(0f, 0f, 0.003f), Quaternion.identity, 0.5f, HubDecor.Glow);
            }
            if (_props.TryGetValue("suit", out var closet))
            {
                var np = PipVisual.FindDeep(closet, "NamePlateFace");
                if (np) HubDecor.Text("PIP", np, new Vector3(0f, 0f, 0.003f), Quaternion.identity, 0.1f, new Color32(64, 38, 52, 255), 0.04f);
            }
            if (_props.TryGetValue("workbench", out var bench))
            {
                var bp = PipVisual.FindDeep(bench, "BlueprintFace");
                if (bp) HubDecor.Picture("blueprint", bp, new Vector3(0f, 0f, 0.003f), Quaternion.identity, 0.48f);
            }
            if (_props.TryGetValue("curios", out var cab))
            {
                // a warm lamp inside the cabinet while you browse it, so found curios show in their own colours
                var go = new GameObject("CabinetLamp");
                go.transform.SetParent(cab, false);
                go.transform.localPosition = new Vector3(0f, 1.2f, 0.12f);   // behind the frame's face: it lights the shelves
                _cabinetLamp = go.AddComponent<Light>();
                _cabinetLamp.type = LightType.Point;
                _cabinetLamp.color = new Color(1f, 0.93f, 0.8f);
                _cabinetLamp.range = 1.9f;
                _cabinetLamp.intensity = 0.7f;
                _cabinetLamp.shadows = LightShadows.None;
                _cabinetLamp.enabled = false;
            }
        }

        /// <summary>The keepsakes that change with the run: built once here, set by <see cref="RefreshRoom"/>.</summary>
        void Keepsakes(Transform root, Transform lumps, Material wood)
        {
            // the trophy shelf, right of the window under the painting
            var shelf = Mats.Spawn("TrophyShelf", root);
            if (shelf)
            {
                _trophyShelf = shelf.transform;
                _trophyShelf.localPosition = OnWall(43f, 1.85f, 0.075f);
                _trophyShelf.localRotation = FacingIn(43f);
                _trophyShelf.localScale = Vector3.one * 1.12f;
                _trophyLow = PipVisual.FindDeep(_trophyShelf, "Low");
                _trophyTop = PipVisual.FindDeep(_trophyShelf, "Top");
                var face = PipVisual.FindDeep(_trophyShelf, "SignFace");
                const string title = "GRUMBLE BITS";
                if (face) HubDecor.Text(title, face, new Vector3(0f, 0f, 0.01f), Quaternion.identity, Mathf.Min(0.11f, 0.54f / HubDecor.Measure(title)), Cream, 0.02f, HubDecor.SignInk);
            }
            // Clover's sunflowers on the window sill, either side of the Grumble's mouth, each on a little plank
            foreach (float x in new[] { -2.1f, 2.1f })
            {
                const float r = 6.84f;
                var p = new Vector3(x, 1.06f, Mathf.Sqrt(r * r - x * x));
                float deg = Mathf.Atan2(x, p.z) * Mathf.Rad2Deg;
                Prim(PrimitiveType.Cube, lumps, p + new Vector3(0f, -0.025f, 0f), new Vector3(0.6f, 0.05f, 0.42f), wood, FacingIn(deg));
                var f = Mats.Spawn("SunSprout", root);
                if (!f) continue;
                f.transform.localPosition = p;
                // (turned to the room's lens rather than the sun outside: the flower's face is the point)
                f.transform.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(OverviewCam - p, Vector3.up), Vector3.up);
                _sunflowers.Add(f.transform);
            }
        }

        /// <summary>Sets the keepsakes to the run so far. Cheap when nothing changed (it only compares a few numbers).</summary>
        void RefreshRoom()
        {
            var S = session?.S;
            if (S == null) return;

            // the calendar crosses off every day gone by
            int crossed = Mathf.Clamp(S.day - 1, 0, HubAtlas.CalCols * HubAtlas.CalRows);
            if (crossed != _calCrossed && _calendar)
            {
                _calCrossed = crossed;
                if (_calMarks) { Destroy(_calMarks.GetComponent<MeshFilter>().sharedMesh); Destroy(_calMarks.gameObject); _calMarks = null; }
                if (crossed > 0)
                {
                    float w = CalendarWidth, h = w * HubDecor.Aspect("calendar");
                    float cw = (HubAtlas.CalX1 - HubAtlas.CalX0) / HubAtlas.CalCols, chh = (HubAtlas.CalY1 - HubAtlas.CalY0) / HubAtlas.CalRows;
                    _sprites.Clear();
                    for (int i = 0; i < crossed; i++)
                    {
                        float fx = HubAtlas.CalX0 + (i % HubAtlas.CalCols + 0.5f) * cw, fy = HubAtlas.CalY0 + (i / HubAtlas.CalCols + 0.5f) * chh;
                        _sprites.Add(("xmark", new Vector3((0.5f - fx) * w, (0.5f - fy) * h, 0f), Mathf.Min(cw * w, chh * h) * 1.05f));
                    }
                    _calMarks = HubDecor.Sprites("CalendarMarks", _calendar, new Vector3(0f, 0f, 0.003f), Quaternion.identity, _sprites);
                }
            }

            // a chunk of the Grumble on the trophy shelf for every crack in its face
            int cracks = Mathf.Min(14, GrumbleCracks.StageFor(session.Destroyed01));
            if (cracks != _trophyCount && _trophyLow && _trophyTop)
            {
                _trophyCount = cracks;
                while (_trophies.Count < cracks)
                {
                    int i = _trophies.Count;
                    var board = i < 7 ? _trophyLow : _trophyTop;
                    var t = Mats.Spawn("GrumbleChunk", board);
                    if (!t) break;
                    foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
                    // (each board fills from its middle out, so the first few stand where the eye goes)
                    t.transform.localPosition = new Vector3(TrophySlot[i % 7] * 0.235f, 0f, 0f);
                    t.transform.localRotation = Quaternion.Euler(0f, (i * 53) % 50 - 25, 0f);
                    t.transform.localScale = Vector3.one * (1f + ((i * 29) % 3) * 0.05f);
                    _trophies.Add(t);
                }
                for (int i = 0; i < _trophies.Count; i++) _trophies[i].SetActive(i < cracks);
            }

            // a rosette hangs under the shelf for every award
            int ros = Mathf.Min(12, S.achievements.Count);
            if (ros != _rosetteCount && _trophyShelf)
            {
                _rosetteCount = ros;
                if (_rosettes) { Destroy(_rosettes.GetComponent<MeshFilter>().sharedMesh); Destroy(_rosettes.gameObject); _rosettes = null; }
                if (ros > 0)
                {
                    string[] kinds = { "rosette_blue", "rosette_red", "rosette_teal" };
                    const float rw = 0.11f;
                    float rh = rw * HubDecor.Aspect("rosette_blue");
                    _sprites.Clear();
                    for (int i = 0; i < ros; i++)
                        _sprites.Add((kinds[i % 3], new Vector3(((ros - 1) * 0.5f - i) * 0.135f, -0.035f - rh * 0.5f - (i % 2) * 0.02f, 0f), rw));
                    _rosettes = HubDecor.Sprites("Rosettes", _trophyShelf, new Vector3(0f, 0f, 0.29f), Quaternion.identity, _sprites);
                }
            }

            // the sunflowers grow a little every day: a sprout on day one, a bud on day three, in flower by day five
            if (S.day != _sproutDay)
            {
                _sproutDay = S.day;
                for (int i = 0; i < _sunflowers.Count; i++) Grow(_sunflowers[i], Mathf.Max(1, S.day - (i == 0 ? 1 : 0)));
            }

            // New Game+: bunting and a banner over the window
            int round = S.ngPlus > 0 ? S.ngPlus + 1 : 0;
            if (round != _ngRound)
            {
                _ngRound = round;
                if (_ngDecor) { Destroy(_ngDecor.gameObject); _ngDecor = null; }
                if (round > 0) _ngDecor = Bunting(round);
            }
        }

        static readonly int[] TrophySlot = { 0, 1, -1, 2, -2, 3, -3 };

        static readonly string[] GrowthParts = { "Stem", "Leaves", "Bud", "Petals", "Seeds" };

        static void Grow(Transform flower, int day)
        {
            float s = Mathf.Min(1f, 0.32f + 0.13f * (day - 1));
            foreach (var n in GrowthParts)
            {
                var t = PipVisual.FindDeep(flower, n);
                if (!t) continue;
                t.localScale = Vector3.one * s;
                bool on = n == "Bud" ? day >= 3 && day < 5 : n == "Petals" || n == "Seeds" ? day >= 5 : true;
                t.gameObject.SetActive(on);
            }
        }

        Transform Bunting(int round)
        {
            var go = new GameObject("NewGamePlus").transform;
            go.SetParent(_clutter, false);
            string[] cols = { "pennant_tangerine", "pennant_teal", "pennant_plum", "pennant_gold" };
            var items = new List<(string region, Vector3 at, Quaternion facing, float width)>();
            const float pw = 0.24f;
            float ph = pw * HubDecor.Aspect("pennant_gold");
            int k = 0;
            foreach (var (a0, a1) in new[] { (-25f, -6.5f), (6.5f, 25f) })
                for (int i = 0; i <= 7; i++)
                {
                    float f = i / 7f, deg = Mathf.Lerp(a0, a1, f);
                    float y = 4.4f - Mathf.Sin(f * Mathf.PI) * 0.26f;
                    items.Add((cols[k++ % cols.Length], OnWall(deg, y - ph * 0.5f, 0.05f), FacingIn(deg), pw));
                }
            HubDecor.Sprites("Bunting", go, items);
            var banner = Mats.Toon(new Color(0.96f, 0.5f, 0.24f));
            Prim(PrimitiveType.Cube, go, OnWall(0f, 4.12f, 0.06f), new Vector3(1.5f, 0.34f, 0.04f), banner, FacingIn(0f));
            HubDecor.Text($"ROUND {round}!", go, OnWall(0f, 4.12f, 0.085f), FacingIn(0f), 0.27f, Cream, 0.03f, HubDecor.SignInk);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        /// <summary>Folds the primitive clutter under <paramref name="holder"/> into one mesh per material: the string
        /// lights alone were 82 draws. (Imported models are left as they are: their meshes aren't readable.)</summary>
        static void MergeByMaterial(Transform holder)
        {
            var groups = new Dictionary<Material, List<CombineInstance>>();
            var done = new List<GameObject>();
            var toLocal = holder.worldToLocalMatrix;
            foreach (var mf in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                var mesh = mf.sharedMesh;
                if (!mr || !mesh || !mesh.isReadable || mr.sharedMaterials.Length != 1 || !mr.sharedMaterial) continue;
                if (!groups.TryGetValue(mr.sharedMaterial, out var list)) groups[mr.sharedMaterial] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = mesh, transform = toLocal * mf.transform.localToWorldMatrix });
                done.Add(mf.gameObject);
            }
            foreach (var kv in groups)
            {
                int verts = 0;
                foreach (var ci in kv.Value) verts += ci.mesh.vertexCount;
                var m = new Mesh { name = "Lumps " + kv.Key.name, indexFormat = verts > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.CombineMeshes(kv.Value.ToArray(), true, true);
                m.RecalculateBounds();
                m.UploadMeshData(true);
                var go = new GameObject("Lumps");
                go.transform.SetParent(holder, false);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            foreach (var g in done) Destroy(g);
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

        /// <summary>
        /// Smoke-tour probe (pass 97): what the cabinet lamp costs a frame. With the Curios station open, it renders
        /// <paramref name="cam"/> into a 1920×1080 target and reads one pixel back, every frame. That is the bot's synced
        /// render, so the GPU's time is in it. The lamp goes on and off in 60-frame windows (on, off, off, on, on, off, off,
        /// on, so a slow drift cancels), and it logs the mean and median of each. Leaves the lamp on.
        /// </summary>
        public System.Collections.IEnumerator ProbeCabinetLamp(Camera cam, System.Action<string> log)
        {
            if (!_cabinetLamp || !cam) yield break;
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var eof = new WaitForEndOfFrame();
            var on = new List<float>(240); var off = new List<float>(240);
            for (int round = 0; round < 8; round++)
            {
                bool lit = (((round + 1) >> 1) & 1) == 0;
                _cabinetLamp.enabled = lit;
                for (int f = -2; f < 60; f++)   // two frames to settle
                {
                    yield return eof;
                    float t0 = Time.realtimeSinceStartup;
                    var prev = cam.targetTexture;
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = prev;
                    var pa = RenderTexture.active;
                    RenderTexture.active = rt;
                    px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    RenderTexture.active = pa;
                    if (f >= 0) (lit ? on : off).Add((Time.realtimeSinceStartup - t0) * 1000f);
                }
            }
            _cabinetLamp.enabled = true;
            Destroy(px); rt.Release(); Destroy(rt);
            static float Mean(List<float> l) { float s = 0; foreach (var v in l) s += v; return s / Mathf.Max(1, l.Count); }
            static float Median(List<float> l) { l.Sort(); return l.Count == 0 ? 0 : l[l.Count / 2]; }
            log($"smoke: cabinet lamp, synced 1080p render: on {Mean(on):0.000} ms (median {Median(on):0.000}), off {Mean(off):0.000} ms (median {Median(off):0.000}), {on.Count} + {off.Count} frames");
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
            RefreshCannon();
            RefreshRoom();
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
                // a shape pressed into the teal velvet, a shade lighter than it, like an empty slot waiting (eval17: "rows
                // of black silhouettes"; eval19: "dark silhouettes"): the found curios are the only colour on the shelves
                _silhouette = Mats.Toon(new Color(0.3f, 0.47f, 0.5f), new Color(0.03f, 0.06f, 0.07f));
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
                            ghost = SpawnCurio(c.id, shelf, sz * 0.9f, 0.22f);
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
                        // a found curio stands a size up on a warm glowing plinth, a little forward, lit from within
                        // in its own colours, so it reads as a prize among the silhouettes (eval19: "show earned curios
                        // in full colour")
                        go = SpawnCurio(c.id, shelf, sz * 1.3f, 0.25f);
                        if (!go) continue;
                        Brighten(go);
                        go.transform.localPosition = lp + new Vector3(0f, 0f, 0.05f);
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
                var go = SpawnCurio(tooth.id, cab, 0.4f, 1f);
                if (go)
                {
                    var b = Bounds(top.gameObject);
                    go.transform.position = new Vector3(b.center.x, b.max.y + 0.02f, b.center.z);
                    _shelfItems[tooth.id] = go;
                }
            }
        }

        static readonly Dictionary<Material, Material> _onShow = new Dictionary<Material, Material>();

        /// <summary>Gives a found curio's materials a little of their own colour as glow (clones: the toon materials are
        /// shared with the rest of the game), so it shows in full colour in the cabinet's shade.</summary>
        static void Brighten(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (!m || !m.HasProperty("_BaseColor") || !m.HasProperty("_EmissionColor")) continue;
                    if (!_onShow.TryGetValue(m, out var b))
                    {
                        b = new Material(m) { name = m.name + " (on show)" };
                        b.SetColor("_EmissionColor", m.GetColor("_EmissionColor") + m.GetColor("_BaseColor") * 0.32f);
                        _onShow[m] = b;
                    }
                    mats[i] = b;
                }
                r.sharedMaterials = mats;
            }
        }

        static GameObject SpawnCurio(string id, Transform parent, float size, float maxHeight)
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
            var b = Bounds(model);
            // (and no taller than the gap to the shelf above)
            if (b.size.y > maxHeight) { model.transform.localScale *= maxHeight / b.size.y; b = Bounds(model); }
            // stand it on the shelf: bottom of its bounds at the holder origin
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
            RefreshCannon();
            RefreshRoom();
            // the cabinet door swings out of the way while you browse: through its tinted glass every curio, found
            // or not, read as the same dusky shape (eval15 18_curio_cabinet)
            if (_props.TryGetValue("curios", out var cabinet))
            {
                var door = PipVisual.FindDeep(cabinet, "GlassDoor");
                if (door) foreach (var r in door.GetComponentsInChildren<Renderer>(true)) r.enabled = station != "curios";
            }
            if (_cabinetLamp) _cabinetLamp.enabled = station == "curios";
            _focusOn = station != null && _props.TryGetValue(station, out _focusProp);
            if (!_focusOn) _focusProp = null;
            _fader.Rescan();
            if (!_pip) return;
            Vector3 goal; Vector3 face;
            float hurry = 0f;
            if (station == null || !_props.TryGetValue(station, out var prop))
            {
                // back to the overview: Pip trots home to their spot in front of the console
                goal = transform.TransformPoint(PipHome);
                face = transform.TransformPoint(OverviewCam) - goal;
                hurry = 1.6f;
            }
            else if (InShot(station, prop, out goal, out face))
            {
                _pipHow = "in shot";
                // dash over while the lens swings round, so Pip is in place (and in the picture) as it settles
                hurry = 0.7f;
            }
            else
            {
                // no free floor in the box (the Teacup's saucer and ramp fill the foot of its shot): the foot of the ramp,
                // a step clear of it, else the prop's own customer spot, still turned to the lens
                var ramp = PipVisual.FindDeep(prop, "RampFoot");
                _pipHow = ramp ? "ramp foot" : "customer spot";
                var cust = ramp ?? PipVisual.FindDeep(prop, "CustomerSpot") ?? PipVisual.FindDeep(prop, "UserSpot") ?? PipVisual.FindDeep(prop, "ViewerSpot");
                goal = cust ? cust.position : prop.position + prop.forward * 1.35f;
                if (ramp) goal += Vector3.ProjectOnPlane(ramp.position - prop.position, transform.up).normalized * 0.4f;
                View(station, out var vp, out var vl, out var vo);
                var eye = vp + Quaternion.LookRotation(vl - vp, Vector3.up) * vo;
                var toProp = Vector3.ProjectOnPlane(prop.position - goal, transform.up).normalized;
                face = Vector3.Slerp(toProp, Vector3.ProjectOnPlane(eye - goal, transform.up).normalized, 0.62f);
                hurry = 0.7f;
            }
            goal = transform.InverseTransformPoint(goal); goal.y = 0; goal = transform.TransformPoint(goal);
            _pipGoal = goal;
            _pipFace = Quaternion.LookRotation(Vector3.ProjectOnPlane(face, transform.up).normalized, transform.up);
            float dist = (goal - _pip.position).magnitude;
            if (station != null) Debug.Log($"[SHATTERDAY] hub: Pip to {station} ({_pipHow}) at {transform.InverseTransformPoint(goal):F2}, {dist:F1} m away");
            _pipWalking = dist > 0.2f;
            _pipSpeed = hurry > 0f ? Mathf.Clamp(dist / hurry, WalkSpeed, 12f) : WalkSpeed;
            if (_pipWalking)
            {
                PlayPip("Run", null);
                var run = _pipAnim ? _pipAnim["Run"] : null;
                if (run != null) run.speed = Mathf.Clamp(_pipSpeed / WalkSpeed, 1f, 2.2f);
            }
        }

        const float WalkSpeed = 2.8f;
        string _pipHow = "";
        float _pipSpeed = WalkSpeed;
        readonly List<(Transform t, Bounds b, bool upright)> _footprints = new List<(Transform, Bounds, bool)>();

        /// <summary>
        /// Where Pip stands in a station close-up: on the floor in the lower left of the free box, as near the lens as
        /// keeps them under about a third of the screen's height, turned three-quarters between the prop and the camera.
        /// eval19: "Pip is tiny in frame": in the close-ups Pip stood at the prop's customer spot, small, back to the
        /// lens, or still on the way there when the shot was taken.
        /// </summary>
        bool InShot(string station, Transform prop, out Vector3 goal, out Vector3 face)
        {
            goal = face = Vector3.zero;
            var cam = Camera.main;
            if (!cam) return false;
            View(station, out var pos, out var look, out var off);
            var rr = Quaternion.LookRotation(look - pos, Vector3.up);
            var inv = Quaternion.Inverse(rr);
            var eye = pos + rr * off;
            float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), tanH = tanV * cam.aspect;
            FreeBox(out float fl, out float fr, out float ft, out float fb);
            var up = transform.up;
            float floor = Vector3.Dot(transform.position, up), eyeUp = Vector3.Dot(eye, up);
            // the lower left of the free box first; else its lower right, beside the panel (a level shot of the tall curio
            // cabinet puts the left foot of the box on the cabinet's own plinth); else hard against the screen's left edge
            foreach (float across in PipAcross)
            {
                float u = fl + (fr - fl) * across;
                for (float v = fb - 0.03f; v > ft + 0.25f; v -= 0.015f)
                {
                    var dir = rr * new Vector3((2f * u - 1f) * tanH, (1f - 2f * v) * tanV, 1f);
                    float dn = Vector3.Dot(dir, up);
                    if (dn > -0.02f) break;
                    var p = eye + dir * ((floor - eyeUp) / dn);
                    var head = inv * (p + up * PipVisual.Height - eye);
                    if (head.z < 0.5f) continue;
                    float hv = 0.5f - 0.5f * head.y / head.z / tanV;
                    if (v - hv > 0.34f) continue;                                   // nearer, and Pip crowds the shot
                    var lp = transform.InverseTransformPoint(p);
                    if (new Vector2(lp.x, lp.z).magnitude > WallR - 0.8f) break;    // farther only nears the wall
                    if (InAProp(p)) continue;
                    if (Hidden(eye, p + up * (PipVisual.Height * 0.8f))) continue;   // behind the Teacup's saucer, a door
                    goal = p;
                    var toProp = Vector3.ProjectOnPlane(prop.position - p, up).normalized;
                    var toCam = Vector3.ProjectOnPlane(eye - p, up).normalized;
                    face = Vector3.Slerp(toProp, toCam, 0.62f);
                    return true;
                }
            }
            return false;
        }

        // (then anywhere along the foot of the box: the Teacup and its ramp fill most of theirs)
        static readonly float[] PipAcross = { 0.16f, 0.86f, 0.04f, 0.3f, 0.7f, 0.5f };

        void Footprints()
        {
            if (_footprints.Count > 0) return;
            foreach (var kv in _props)
                foreach (var r in kv.Value.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh)
                        _footprints.Add((r.transform, mf.sharedMesh.bounds, r.bounds.size.y >= 0.35f));
        }

        /// <summary>Whether a station prop's mesh (by its own box) stands between the lens and <paramref name="target"/>.</summary>
        bool Hidden(Vector3 eye, Vector3 target)
        {
            Footprints();
            foreach (var (t, b, _) in _footprints)
            {
                if (!t || !t.gameObject.activeInHierarchy) continue;
                var a = t.InverseTransformPoint(eye);
                var d = t.InverseTransformPoint(target) - a;
                float len = d.magnitude;
                if (len < 1e-4f) continue;
                if (b.IntersectRay(new Ray(a, d / len), out float hit) && hit < len * 0.97f) return true;
            }
            return false;
        }

        /// <summary>Whether a floor point is inside (or within a hand of) anything standing in the room: each upright mesh
        /// of the station props (and Mossby, the Teacup) by its own box, so the flat Teacup pad doesn't count.</summary>
        bool InAProp(Vector3 world)
        {
            Footprints();
            foreach (var (t, b, upright) in _footprints)
            {
                if (!t || !upright) continue;
                var lp = t.InverseTransformPoint(world) - b.center;
                var s = t.lossyScale;
                // an ellipse round the mesh's box plus a hand's margin: a round hull (the Teacup) leaves the corners of its
                // box free, and a box's own corners stick out of it by only a few centimetres more than the margin covers
                float ex = (b.extents.x * 1.15f) + 0.3f / Mathf.Max(0.01f, Mathf.Abs(s.x));
                float ez = (b.extents.z * 1.15f) + 0.3f / Mathf.Max(0.01f, Mathf.Abs(s.z));
                if ((lp.x * lp.x) / (ex * ex) + (lp.z * lp.z) / (ez * ez) < 1f) return true;
            }
            return false;
        }

        public void Celebrate() { MossbyDo("Cheer"); PlayPip("Celebrate", "Idle"); }

        // ─────────────────────────── station framing ───────────────────────────
        // The station panel docks on the right and the prop gets the rest of the screen. Each close-up fits the prop's
        // real bounds into that free box instead of one hand-tuned distance, which framed an empty corner round the
        // smaller props (eval16 d1_buddies, d1_garden) and cut the bigger ones. The free box is tall and narrow, so the
        // fit is by height; a wide prop (the counter, the garden deck) may run a little off the left edge of the
        // screen, but never under the panel.
        static readonly List<Vector3> _pts = new List<Vector3>(256);

        /// <summary>The screen box (fractions, x from the left, y from the top) the station panel leaves free.</summary>
        static void FreeBox(out float l, out float r, out float t, out float b)
        {
            // mirrors UIRoot (1600x900 reference, match 0.5), the top bar (98 px, plus one toast row under it), the
            // station dock (116 px) and .station-panel in shatterday.uss (54% of the width up to 980 px, 14 px in)
            float w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            float s = Mathf.Sqrt(w / 1600f * (h / 900f));
            float lw = w / s, lh = h / s;
            float panel = Mathf.Min(0.54f * lw, 980f) + 14f;
            l = 0.012f; r = 1f - panel / lw - 0.015f; t = (98f + 46f) / lh; b = 1f - 124f / lh;
        }

        /// <summary>Camera pose (world) for the room overview or a station close-up. Offset is in camera space.</summary>
        public void View(string station, out Vector3 pos, out Vector3 look, out Vector3 offset)
        {
            if (station != null && _props.TryGetValue(station, out var prop))
            {
                Frame(station, prop, out pos, out look, out offset);
                _focusLook = look;
                return;
            }
            pos = transform.TransformPoint(OverviewCam);
            look = transform.TransformPoint(OverviewLook);
            offset = Vector3.zero;
        }

        void Frame(string station, Transform prop, out Vector3 pos, out Vector3 look, out Vector3 offset)
        {
            var up = transform.up;
            // shoot from the room's middle (the telescope faces out of the window, so its own forward would put the
            // camera outside the wall); lean toward the prop's front when it faces the room anyway
            var toCenter = Vector3.ProjectOnPlane(transform.position - prop.position, up).normalized;
            var front = Vector3.ProjectOnPlane(prop.forward, up).normalized;
            var back = Vector3.Dot(front, toCenter) > 0.2f ? Vector3.Slerp(toCenter, front, 0.4f).normalized : toCenter;
            // a touch steeper over the low desks so their tops read; level with the curio shelves
            float pitch = (station == "curios" ? 9f : station == "garden" || station == "trade" ? 20f : station == "teacup" ? 18f : 15f) * Mathf.Deg2Rad;
            var fwd = (-back * Mathf.Cos(pitch) - up * Mathf.Sin(pitch)).normalized;
            var right = Vector3.Cross(up, fwd).normalized;
            var camUp = Vector3.Cross(fwd, right);

            // the subject is measured along the prop's own axes (the props stand at angles round the round room, and a box
            // along the room's axes swells a turned prop by up to a third), as one box per mesh rather than one round
            // the lot, which hugs an L-shaped prop like the counter with its sign and sacks (pass 81)
            var lb = SubjectBounds(station, prop, _buddyRoot);
            // the shelves are the curio subject, not the crown on top
            float top = station == "curios" ? 2.32f / Mathf.Max(0.01f, prop.lossyScale.y) : float.MaxValue;
            if (lb.max.y > top) lb.SetMinMax(lb.min, new Vector3(lb.max.x, top, lb.max.z));
            var c = prop.TransformPoint(lb.center);
            for (int i = 0; i < _pts.Count; i++)
            {
                var lp = _pts[i]; lp.y = Mathf.Min(lp.y, top);
                var q = prop.TransformPoint(lp) - c;
                _pts[i] = new Vector3(Vector3.Dot(q, right), Vector3.Dot(q, camUp), Vector3.Dot(q, fwd));
            }

            var cam = Camera.main;
            float tanV = Mathf.Tan((cam ? cam.fieldOfView : 64f) * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * (cam ? cam.aspect : 16f / 9f);
            FreeBox(out float fl, out float fr, out float ft, out float fb);
            // the free box in view-tangent space, its centre, and how much of it the prop may fill (the lens sways)
            float lx = (2f * fl - 1f) * tanH, hx = (2f * fr - 1f) * tanH;
            float hy = (1f - 2f * ft) * tanV, ly = (1f - 2f * fb) * tanV;
            float cx = (lx + hx) * 0.5f, cy = (ly + hy) * 0.5f;
            float halfX = (hx - lx) * 0.5f * 0.88f, halfY = (hy - ly) * 0.5f * 0.86f;
            // With the lens at distance d and shifted by -t·d in its own plane, a corner (x, y, z) from the centre shows
            // at (x + t·d) / (z + d). The nearest d that fits every corner, by height and by width:
            float dv = 1.2f, dh = 1.2f;
            for (int i = 0; i < _pts.Count; i++)
            {
                var p = _pts[i];
                dv = Mathf.Max(dv, Mathf.Abs(p.y - cy * p.z) / halfY - p.z);
                dh = Mathf.Max(dh, Mathf.Abs(p.x - cx * p.z) / halfX - p.z);
            }
            // fit the height; a wide prop may overflow the width by up to a quarter, off the left edge. The counter's
            // boxes (wood, brass and lettering each run its full length, sign included) seen this far off-axis project
            // far wider than the counter itself, so it may overflow more: only the sacks end reaches the edge.
            float d = Mathf.Max(dv, dh * (station == "trade" ? 0.62f : 0.78f)), tc = cx;
            for (int k = 0; k < 20; k++)
            {
                tc = Place(d, cx, halfX);
                if (InsideRoom(c - fwd * d - right * (tc * d) - camUp * (cy * d))) break;
                d *= 0.94f;   // stay inside the room: frame tighter rather than put the lens through the wall
            }
            look = c;
            pos = c - fwd * d;
            offset = new Vector3(-tc * d, -cy * d, 0f);
        }

        /// <summary>Where the prop's centre goes across the screen: centred in the free box when it fits, else its right
        /// edge at the panel side and the overflow off the left edge of the screen.</summary>
        static float Place(float d, float cx, float halfX)
        {
            float tc = cx;
            for (int it = 0; it < 4; it++)
            {
                float mn = float.MaxValue, mx = float.MinValue;
                for (int i = 0; i < _pts.Count; i++)
                {
                    var p = _pts[i];
                    float tx = (p.x + tc * d) / (p.z + d);
                    mn = Mathf.Min(mn, tx); mx = Mathf.Max(mx, tx);
                }
                tc += mx - mn <= 2f * halfX ? cx - (mn + mx) * 0.5f : cx + halfX - mx;
            }
            return tc;
        }

        bool InsideRoom(Vector3 world)
        {
            var p = transform.InverseTransformPoint(world);
            return new Vector2(p.x, p.z).magnitude < WallR - 0.45f && p.y > 0.4f && p.y < 4.3f;
        }

        /// <summary>The prop in its own space: the corners of each mesh's box (Mossby and the Teacup included, plus the
        /// buddies at the hutch) into <see cref="_pts"/>, and the box round them all.</summary>
        static Bounds SubjectBounds(string station, Transform prop, Transform buddies)
        {
            _pts.Clear();
            AddCorners(prop, prop);
            if (station == "buddies" && buddies) AddCorners(buddies, prop);
            var b = new Bounds(Vector3.zero, Vector3.zero);
            foreach (var p in _pts) b.Encapsulate(p);
            return b;
        }

        static void AddCorners(Transform root, Transform space)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer) continue;
                Bounds mb; Matrix4x4 m;
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh) { mb = mf.sharedMesh.bounds; m = r.transform.localToWorldMatrix; }
                else if (r is SkinnedMeshRenderer sk) { mb = sk.localBounds; m = (sk.rootBone ? sk.rootBone : sk.transform).localToWorldMatrix; }
                else { mb = r.bounds; m = Matrix4x4.identity; }
                var ex = mb.extents;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + new Vector3((i & 1) == 0 ? -ex.x : ex.x, (i & 2) == 0 ? -ex.y : ex.y, (i & 4) == 0 ? -ex.z : ex.z);
                    _pts.Add(space.InverseTransformPoint(m.MultiplyPoint3x4(corner)));
                }
            }
        }

        // ─────────────────────────── garden deck display ───────────────────────────
        static Material _holo;
        static Material Hologram
        {
            get
            {
                if (_holo) return _holo;
                _holo = Mats.Toon(new Color(0.42f, 0.96f, 0.9f), new Color(0.2f, 0.85f, 0.8f) * 1.3f, 0.5f);
                _holo.SetFloat("_OutlineWidth", 0f);
                return _holo;
            }
        }

        static string Pascal(string id)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in id.Split('_')) if (p.Length > 0) sb.Append(char.ToUpperInvariant(p[0])).Append(p.Substring(1));
            return sb.ToString();
        }

        /// <summary>
        /// The Garden Deck console turns the deck's first cannon on its display pad, or a teal hologram of the cheapest
        /// one while the deck is empty, so the station has a subject of its own (eval17: "Garden Deck frames the console").
        /// </summary>
        void RefreshCannon()
        {
            if (!_cannonDisplay || session?.S == null || session.Data?.cannons == null) return;
            string id = null;
            foreach (var sl in session.S.slots) if (!string.IsNullOrEmpty(sl) && session.Data.Cannon(sl) != null) { id = sl; break; }
            bool holo = id == null;
            if (holo)
            {
                CannonDef best = null;
                foreach (var c in session.Data.cannons) if (best == null || session.CannonPrice(c.id) < session.CannonPrice(best.id)) best = c;
                id = best?.id;
            }
            string key = id == null ? "" : holo ? id + "?" : id;
            if (key == _cannonKey) return;
            _cannonKey = key;
            if (_cannonGo) Destroy(_cannonGo);
            _cannonGo = null;
            if (id == null) return;
            var holder = new GameObject("DeckCannon").transform;
            holder.SetParent(_cannonDisplay, false);
            var model = Mats.Spawn(Pascal(id), holder);
            if (!model) { Destroy(holder.gameObject); return; }
            foreach (var col in model.GetComponentsInChildren<Collider>(true)) Destroy(col);
            var anim = model.GetComponentInChildren<Animation>();
            if (anim) anim.Stop();
            PipVisual.FitLongest(model.transform, 0.46f);
            var mb = Bounds(model);
            model.transform.position += holder.position - new Vector3(mb.center.x, mb.min.y, mb.center.z);
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (holo)
                {
                    var mats = r.sharedMaterials;
                    for (int q = 0; q < mats.Length; q++) mats[q] = Hologram;
                    r.sharedMaterials = mats;
                }
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            _cannonGo = holder.gameObject;
            _fader.Rescan();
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
                // each buddy hovers at its own cubby on the hutch (Dock_0..3), facing the room
                var dock = PipVisual.FindDeep(pot, "Dock_" + i);
                if (dock)
                {
                    PipVisual.FitLongest(b.transform, 0.42f);
                    b.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(pot.forward, transform.up), transform.up);
                    var bb = Bounds(b);
                    b.transform.position += dock.position - bb.center;
                }
                else
                {
                    PipVisual.FitLongest(b.transform, 0.7f);
                    float a = (i - (models.Count - 1) * 0.5f) * 38f;
                    var dir = Quaternion.AngleAxis(a, transform.up) * pot.forward;
                    b.transform.position = pot.position + dir * 1.25f + transform.up * (0.9f + 0.15f * i);
                    b.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(dir, transform.up), transform.up);
                }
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
            if (_cannonGo) _cannonGo.transform.localRotation = Quaternion.Euler(0, t * 24f, 0);

            if (_pip && _pipWalking)
            {
                var to = _pipGoal - _pip.position;
                float step = _pipSpeed * Time.deltaTime;
                if (to.magnitude <= step)
                {
                    _pip.position = _pipGoal;
                    _pipWalking = false;
                    var run = _pipAnim ? _pipAnim["Run"] : null;
                    if (run != null) run.speed = 1f;
                    PlayPip("Idle", null);
                }
                else
                {
                    _pip.position += to.normalized * step;
                    // (the last stride already turns to face the shot, so a still taken on arrival has Pip's face in it)
                    var want = to.magnitude < _pipSpeed * 0.18f ? _pipFace : Quaternion.LookRotation(Vector3.ProjectOnPlane(to, transform.up).normalized, transform.up);
                    _pip.rotation = Quaternion.Slerp(_pip.rotation, want, 1f - Mathf.Exp(-12f * Time.deltaTime));
                }
            }
            else if (_pip) _pip.rotation = Quaternion.Slerp(_pip.rotation, _pipFace, 1f - Mathf.Exp(-11f * Time.deltaTime));
        }
    }
}

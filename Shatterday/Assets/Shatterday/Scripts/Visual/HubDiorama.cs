using System.Collections.Generic;
using Shatterday.Core;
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
        static readonly Vector3 OverviewLook = new Vector3(0f, 2.4f, 6.5f);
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

            foreach (var c in GetComponentsInChildren<Collider>(true)) Destroy(c);
            ResetDay();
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
                    if (!have) { if (go) go.SetActive(false); continue; }
                    if (!go)
                    {
                        // as big as the shelf gap allows; long sets stand in two staggered rows so they can overlap sideways
                        go = SpawnCurio(c.id, shelf, Mathf.Min(0.24f, step * (n > 4 ? 1.2f : 0.92f)));
                        if (!go) continue;
                        float row = n > 4 ? (k % 2 == 0 ? 0.05f : -0.05f) : 0f;
                        go.transform.localPosition = new Vector3((k - (n - 1) * 0.5f) * step, 0f, row);
                        go.transform.localRotation = Quaternion.Euler(0f, 180f + Random.Range(-25f, 25f), 0f);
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
                var fwd = Vector3.ProjectOnPlane(prop.forward, up).normalized;
                bool cabinet = station == "curios";   // shelves are full of tiny things: come closer
                look = prop.position + up * (cabinet ? 1.3f : 1.15f);
                pos = look + fwd * (cabinet ? 2.4f : 4.2f) + up * (cabinet ? 0.35f : 1.6f);
                offset = new Vector3(cabinet ? 1.5f : 2.9f, -0.1f, 0);   // prop sits left of the side-docked station panel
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

        void Update()
        {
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

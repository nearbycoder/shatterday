using Shatterday.Player;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Pip's look: the rigged BoneDry model when it is imported (legacy Animation clips
    /// Idle/Run/Jump/Fall/Hover/Mine/Celebrate/Wave/Sleep + ToolSocket), else the primitive
    /// placeholder with procedural bob. Also holds the current tool model.
    /// </summary>
    public class PipVisual : MonoBehaviour
    {
        public PipController pip;
        public MiningTool tool;
        public Transform Model { get; private set; }
        public Transform ToolSocket { get; private set; }
        public Transform Muzzle { get; private set; }
        public string ToolId { get; private set; }

        Animation _anim;
        string _current;
        GameObject _toolGo;
        float _bob;
        Transform _placeholderBody;
        Renderer[] _renderers;
        bool _hidden;
        float _celebrateUntil;
        // the look-back: Pip glances round at the camera when standing still, so the face behind the visor shows
        Transform _head, _chest;
        float _idleFor, _lookK, _lookSide = 1f;
        // the greeting: on a wave or a celebration (standing still) the whole model turns round to the camera
        float _waveUntil, _bodyYaw, _bodyYawVel, _bodySide = 1f;
        Quaternion _modelRot0 = Quaternion.identity;

        public const float Height = 1.15f;

        public void Build()
        {
            var go = Mats.Spawn("Pip", transform);
            if (go != null)
            {
                Model = go.transform;
                FitHeight(Model, Height);
                // keep only the highest LOD
                foreach (Transform t in Model.GetComponentsInChildren<Transform>(true))
                    if (t.name.EndsWith("_LOD1") || t.name.EndsWith("_LOD2")) t.gameObject.SetActive(false);
                _anim = go.GetComponentInChildren<Animation>();
                ToolSocket = FindDeep(Model, "ToolSocket") ?? FindDeep(Model, "Hand_R");
                _modelRot0 = Model.localRotation;
                _head = FindDeep(Model, "Head");
                _chest = FindDeep(Model, "Chest");
                HeroMaterials(Model);
                AddVisorGlint();
                if (_anim != null)
                {
                    foreach (AnimationState st in _anim) { st.wrapMode = WrapMode.Loop; }
                    SetWrap("Jump", WrapMode.ClampForever);
                    SetWrap("Celebrate", WrapMode.Once);
                    SetWrap("Wave", WrapMode.Once);
                    SetWrap("Mine", WrapMode.Loop);
                    Play("Idle", 0f);
                }
            }
            else
            {
                go = Placeholders.Pip(transform);
                Model = go.transform;
                _placeholderBody = Model;
                var sock = new GameObject("ToolSocket").transform;
                sock.SetParent(Model, false);
                sock.localPosition = new Vector3(0.48f, 0.42f, 0.2f);
                ToolSocket = sock;
            }
            foreach (var c in Model.GetComponentsInChildren<Collider>(true)) Destroy(c);
            SetLayerRecursive(gameObject, Game.Layers.Player);
            _renderers = GetComponentsInChildren<Renderer>(true);
        }

        /// <summary>
        /// Toon glass: two bright crescent glints (front-left and front-right) and a dot on the visor, riding the Head
        /// bone, so the visor reads as glass from the front and the side. The back of the helmet is a hard shell now
        /// (pass 79), so the old back-right glint went. The visor is found by its glass material: Mats.Spawn renames
        /// every imported material, so the old search for "Visor" in the name never found it.
        /// </summary>
        void AddVisorGlint()
        {
            var head = FindDeep(Model, "Head");
            if (!head) return;
            foreach (var smr in Model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (!mesh || !smr.gameObject.activeInHierarchy) continue;
                var mats = smr.sharedMaterials;
                for (int i = 0; i < mats.Length && i < mesh.subMeshCount; i++)
                {
                    if (!mats[i] || !mats[i].HasProperty("_Alpha") || mats[i].GetFloat("_Alpha") > 0.5f) continue;
                    var b = mesh.GetSubMesh(i).bounds;
                    var cW = smr.transform.TransformPoint(b.center);
                    var ls = smr.transform.lossyScale;
                    float rW = Mathf.Max(b.extents.x * ls.x, Mathf.Max(b.extents.y * ls.y, b.extents.z * ls.z));
                    var go = new GameObject("VisorGlint");
                    go.transform.SetParent(head, false);
                    go.transform.position = cW;
                    go.transform.rotation = Model.rotation;
                    float r = rW / Mathf.Max(1e-4f, head.lossyScale.x) * 1.02f;
                    go.AddComponent<MeshFilter>().sharedMesh = GlintMesh(r);
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = Mats.Toon(new Color(1f, 1f, 1f), new Color(0.85f, 0.92f, 1f));
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    return;
                }
            }
        }

        static Mesh GlintMesh(float r)
        {
            var v = new System.Collections.Generic.List<Vector3>();
            var n = new System.Collections.Generic.List<Vector3>();
            var t = new System.Collections.Generic.List<int>();
            Vector3 Dir(float az, float el) { az *= Mathf.Deg2Rad; el *= Mathf.Deg2Rad; return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)); }
            void Strip(float az0, float az1, float el, float halfW, int segs)
            {
                for (int k = 0; k <= segs; k++)
                {
                    float u = k / (float)segs;
                    float az = Mathf.Lerp(az0, az1, u);
                    float w = halfW * Mathf.Sin(u * Mathf.PI);   // crescent: thin at the tips, fat in the middle
                    var a = Dir(az, el - w); var c = Dir(az, el + w);
                    v.Add(a * r); n.Add(a); v.Add(c * r); n.Add(c);
                    if (k > 0)
                    {
                        int i = v.Count - 4;
                        t.Add(i); t.Add(i + 1); t.Add(i + 3); t.Add(i); t.Add(i + 3); t.Add(i + 2);
                    }
                }
            }
            Strip(-64f, -18f, 40f, 5.5f, 8);     // front-left sweep
            Strip(-8f, 2f, 47f, 3.2f, 3);         // little dot ahead of it
            Strip(38f, 78f, 22f, 4f, 8);          // front-right sweep, catches the eye from the side
            var m = new Mesh { name = "VisorGlint" };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            // both sides: the winding above is front-facing from outside only one way round
            var tris = m.triangles; var both = new int[tris.Length * 2];
            for (int i = 0; i < tris.Length; i += 3) { both[i] = tris[i]; both[i + 1] = tris[i + 1]; both[i + 2] = tris[i + 2]; both[tris.Length + i] = tris[i]; both[tris.Length + i + 1] = tris[i + 2]; both[tris.Length + i + 2] = tris[i + 1]; }
            m.triangles = both;
            m.RecalculateBounds();
            return m;
        }

        void SetWrap(string clip, WrapMode m)
        {
            if (_anim == null) return;
            var st = _anim[clip];
            if (st != null) st.wrapMode = m;
        }

        public void SetTool(string toolId)
        {
            if (ToolId == toolId && _toolGo) return;
            ToolId = toolId;
            if (_toolGo) Destroy(_toolGo);
            string model = ToolModelName(toolId);
            var parent = ToolSocket ? ToolSocket : transform;
            _toolGo = model != null ? Mats.Spawn(model, parent) : null;
            Transform muzzle = null;
            if (_toolGo != null)
            {
                FitLongest(_toolGo.transform, toolId == "bumblebee_swarm" ? 0.55f : toolId.Contains("laser") || toolId.Contains("whisk") ? 0.7f : 0.6f);
                _toolGo.transform.localPosition = Vector3.zero;
                _toolGo.transform.localRotation = Quaternion.identity;
                muzzle = FindDeep(_toolGo.transform, "Muzzle") ?? FindDeep(_toolGo.transform, "Tip");
                if (muzzle == null)
                {
                    muzzle = new GameObject("Muzzle").transform;
                    muzzle.SetParent(_toolGo.transform, false);
                    var b = LocalBounds(_toolGo.transform);
                    muzzle.localPosition = new Vector3(0, 0, b.max.z);
                }
            }
            else _toolGo = Placeholders.Tool(toolId, parent, out muzzle);
            foreach (var c in _toolGo.GetComponentsInChildren<Collider>(true)) Destroy(c);
            SetLayerRecursive(_toolGo, Game.Layers.Player);
            Muzzle = muzzle;
            if (tool) tool.muzzle = muzzle;
            _renderers = GetComponentsInChildren<Renderer>(true);
        }

        public static string ToolModelName(string toolId)
        {
            switch (toolId)
            {
                case "pebble_pick": return "PebblePick";
                case "thumper_hammer": return "ThumperHammer";
                case "twirly_drill": return "TwirlyDrill";
                case "buzzy_saw": return "BuzzySaw";
                case "sunbeam_laser": return "SunbeamLaser";
                case "plasma_whisk": return "PlasmaWhisk";
                case "bumblebee_swarm": return "BumblebeeSwarm";
            }
            return null;
        }

        public void Celebrate() { _celebrateUntil = Time.time + 1.6f; Play("Celebrate", 0.1f); }

        /// <summary>
        /// Stepping out of the Teacup: Pip turns to the camera and waves hello, already while dropping onto the pad
        /// (low gravity makes that hop last most of a second). Walking, digging or the jetpack cut it short.
        /// </summary>
        public void Greet() { _waveUntil = Time.time + 2.4f; _idleFor = 0f; }

        bool Greeting(float planar, bool mining) =>
            Time.time < _waveUntil && planar < 0.6f && !mining && !pip.Jetting && !pip.Bungeeing;

        /// <summary>
        /// Pip's own copies of the toon materials (shared ones are keyed by colour, so props would change too): a
        /// strong cool rim so the silhouette lifts off the rock, and a lighter shadow side so Pip doesn't sink into
        /// the purple shade the rock takes.
        /// </summary>
        internal static void HeroMaterials(Transform model)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !m.HasProperty("_RimStrength")) continue;
                    if (m.GetFloat("_Alpha") < 0.99f)
                    {
                        // the helmet bubble: clear in the middle so Pip's face shows, a bright fresnel edge so it
                        // still reads as glass (it was a flat 25% milky-white shell that hid the face)
                        var g = new Material(m) { name = m.name + " (Pip glass)" };
                        // a light blue tint (pass 79): glossy glass in front of the face, still see-through
                        g.SetColor("_BaseColor", new Color(0.6f, 0.86f, 1f, 1f));
                        g.SetFloat("_Alpha", 0.1f);
                        g.SetFloat("_FresnelAlpha", 0.72f);
                        g.SetFloat("_RimStrength", 0.9f);
                        g.SetFloat("_RimPower", 2.2f);
                        g.SetColor("_RimColor", new Color(0.85f, 0.96f, 1f));
                        g.SetFloat("_FogStrength", 0.35f);
                        g.SetFloat("_OutlineWidth", 0f);
                        mats[i] = g;
                        continue;
                    }
                    var h = new Material(m) { name = m.name + " (Pip)" };
                    h.SetFloat("_RimStrength", 0.62f);
                    h.SetFloat("_RimPower", 2.4f);
                    h.SetColor("_RimColor", new Color(0.82f, 0.94f, 1f));
                    h.SetColor("_ShadowTint", new Color(0.66f, 0.62f, 0.76f));
                    h.SetFloat("_FogStrength", 0.35f);
                    // in shade and underground the rim keeps full strength and turns cyan against the warm lantern
                    // (pass 90; Toon.shader, DeepLight.hlsl)
                    h.SetFloat("_HeroRim", 1f);
                    mats[i] = h;
                }
                r.sharedMaterials = mats;
            }
        }

        public void SetHidden(bool hidden)
        {
            if (_hidden == hidden || _renderers == null) return;
            _hidden = hidden;
            foreach (var r in _renderers) if (r) r.enabled = !hidden;
        }

        void Play(string clip, float fade)
        {
            if (_anim == null || _current == clip) return;
            if (_anim[clip] == null) return;
            _current = clip;
            if (fade <= 0) _anim.Play(clip); else _anim.CrossFade(clip, fade);
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("PipVisual.LateUpdate");
            if (pip == null) return;
            var v = pip.Velocity;
            var up = pip.Up;
            float planar = Vector3.ProjectOnPlane(v, up).magnitude;
            bool mining = tool != null && tool.Firing;

            if (_anim != null)
            {
                string want;
                if (Time.time < _celebrateUntil) want = "Celebrate";
                else if (Greeting(planar, mining)) want = "Wave";
                else if (pip.Bungeeing) want = "Hover";
                else if (pip.Jetting) want = "Hover";
                else if (!pip.Grounded && pip.AirborneTime > 0.08f) want = Vector3.Dot(v, up) > 0.5f ? "Jump" : "Fall";
                else if (mining) want = "Mine";
                else if (planar > 0.6f) want = "Run";
                else want = "Idle";
                Play(want, 0.12f);
                var run = _anim["Run"];
                if (run != null) run.speed = Mathf.Clamp(planar / 4.2f, 0.6f, 1.8f);
                var mine = _anim["Mine"];
                if (mine != null && tool != null && tool.session != null) mine.speed = Mathf.Clamp(tool.session.ToolRate / 2f, 0.8f, 2.5f);
            }
            else if (_placeholderBody != null)
            {
                _bob += Time.deltaTime * (planar > 0.5f ? 12f : 3f);
                float amp = planar > 0.5f ? 0.06f : 0.015f;
                _placeholderBody.localPosition = new Vector3(0, Mathf.Abs(Mathf.Sin(_bob)) * amp, 0);
                float swing = mining ? Mathf.Sin(Time.time * 18f) * 25f : 0f;
                if (ToolSocket) ToolSocket.localEulerAngles = new Vector3(swing, 0, 0);
            }

            TurnToCamera(planar, mining);
            LookBack(planar, mining);

            // keep the tool pointed where Pip is aiming when firing (beams look wrong otherwise)
            if (_toolGo != null && mining && tool.HasTarget && tool.session.CurrentTool.kind != "melee")
            {
                var dir = (tool.TargetPoint - _toolGo.transform.position);
                if (dir.sqrMagnitude > 0.01f) _toolGo.transform.rotation = Quaternion.Slerp(_toolGo.transform.rotation, Quaternion.LookRotation(dir, up), 0.5f);
            }
            else if (_toolGo != null) _toolGo.transform.localRotation = Quaternion.Slerp(_toolGo.transform.localRotation, Quaternion.identity, 0.3f);
        }

        /// <summary>
        /// While Pip waves or celebrates standing still, the model (only the visual, not the controller) spins round to
        /// face the camera, so these moments show the face; it turns back the moment Pip moves, digs or leaves the ground.
        /// </summary>
        void TurnToCamera(float planar, bool mining)
        {
            if (Model == null || _anim == null) return;
            float target = 0f;
            var cam = Camera.main;
            bool show = !_hidden && planar < 0.6f && !mining &&
                        ((_current == "Wave" && Greeting(planar, mining)) || (_current == "Celebrate" && pip.Grounded));
            if (show && cam)
            {
                var up = transform.up;
                var flat = Vector3.ProjectOnPlane(cam.transform.position - transform.position, up);
                if (flat.sqrMagnitude > 0.01f)
                {
                    target = Vector3.SignedAngle(transform.forward, flat, up);
                    // dead behind, pick a way round and keep it
                    if (Mathf.Abs(target) < 165f) _bodySide = Mathf.Sign(target);
                    else target = 165f * _bodySide;
                }
            }
            _bodyYaw = Mathf.SmoothDampAngle(_bodyYaw, target, ref _bodyYawVel, show ? 0.14f : 0.1f, 1400f, Time.deltaTime);
            if (Mathf.Abs(_bodyYaw) < 0.05f && !show) _bodyYaw = 0f;
            Model.localRotation = Quaternion.AngleAxis(_bodyYaw, Vector3.up) * _modelRot0;
        }

        /// <summary>
        /// A reaction on top of the clip: after a second of standing still (and while celebrating) Pip turns chest and
        /// head round toward the camera, up to 80° each way, so the face behind the visor shows in three-quarter instead
        /// of the back of the helmet. The follow camera sits behind Pip, so this is how the face gets seen (eval16/17).
        /// </summary>
        void LookBack(float planar, bool mining)
        {
            if (_anim == null || _head == null || Model == null) return;
            float dt = Time.deltaTime;
            bool still = _current == "Idle" && planar < 0.3f && !mining;
            _idleFor = still ? _idleFor + dt : 0f;
            bool want = _idleFor > 1.0f || _current == "Celebrate" || _current == "Wave";
            _lookK = Mathf.MoveTowards(_lookK, want ? 1f : 0f, dt * (want ? 1.4f : 3.5f));
            if (_lookK < 0.001f) return;
            var cam = Camera.main;
            if (!cam || _hidden) return;
            var up = Model.up;
            var flat = Vector3.ProjectOnPlane(cam.transform.position - _head.position, up);
            if (flat.sqrMagnitude < 0.01f) return;
            float yaw = Vector3.SignedAngle(Model.forward, flat, up);
            // straight behind, the shorter way round flips from frame to frame: keep turning the way we started
            if (Mathf.Abs(yaw) < 150f) _lookSide = Mathf.Sign(yaw);
            float turn = Mathf.Abs(yaw) > 80f ? 80f * _lookSide : yaw;
            float k = Mathf.SmoothStep(0f, 1f, _lookK);
            if (_chest) _chest.rotation = Quaternion.AngleAxis(turn * 0.3f * k, up) * _chest.rotation;
            // the head does the rest, and tips its face up a little toward the lens above
            var right = Vector3.Cross(up, Quaternion.AngleAxis(turn, up) * Model.forward);
            _head.rotation = Quaternion.AngleAxis(-10f * k, right) * Quaternion.AngleAxis(turn * 0.7f * k, up) * _head.rotation;
        }

        // ── helpers ──
        public static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var r = FindDeep(c, name);
                if (r) return r;
            }
            return null;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        public static Bounds LocalBounds(Transform root)
        {
            var b = new Bounds();
            bool any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var wb = r.bounds;
                var c = root.InverseTransformPoint(wb.center);
                var e = root.InverseTransformVector(wb.extents);
                var lb = new Bounds(c, new Vector3(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z)) * 2f);
                if (!any) { b = lb; any = true; } else b.Encapsulate(lb);
            }
            return b;
        }

        /// <summary>Uniformly scales a model so its height (local Y) matches h, feet at y=0.</summary>
        public static void FitHeight(Transform model, float h)
        {
            model.localScale = Vector3.one;
            var b = LocalBounds(model);
            if (b.size.y < 0.001f) return;
            float s = h / b.size.y;
            model.localScale = Vector3.one * s;
            model.localPosition = new Vector3(-b.center.x * s, -b.min.y * s, -b.center.z * s);
        }

        public static void FitLongest(Transform model, float len)
        {
            model.localScale = Vector3.one;
            var b = LocalBounds(model);
            float m = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (m < 0.001f) return;
            model.localScale = Vector3.one * (len / m);
        }
    }
}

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
                case "sunbeam_laser": return "SunbeamLaser";
                case "plasma_whisk": return "PlasmaWhisk";
                case "bumblebee_swarm": return "BumblebeeSwarm";
            }
            return null;
        }

        public void Celebrate() { _celebrateUntil = Time.time + 1.6f; Play("Celebrate", 0.1f); }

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
            if (pip == null) return;
            var v = pip.Velocity;
            var up = pip.Up;
            float planar = Vector3.ProjectOnPlane(v, up).magnitude;
            bool mining = tool != null && tool.Firing;

            if (_anim != null)
            {
                string want;
                if (Time.time < _celebrateUntil) want = "Celebrate";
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

            // keep the tool pointed where Pip is aiming when firing (beams look wrong otherwise)
            if (_toolGo != null && mining && tool.HasTarget && tool.session.CurrentTool.kind != "melee")
            {
                var dir = (tool.TargetPoint - _toolGo.transform.position);
                if (dir.sqrMagnitude > 0.01f) _toolGo.transform.rotation = Quaternion.Slerp(_toolGo.transform.rotation, Quaternion.LookRotation(dir, up), 0.5f);
            }
            else if (_toolGo != null) _toolGo.transform.localRotation = Quaternion.Slerp(_toolGo.transform.localRotation, Quaternion.identity, 0.3f);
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

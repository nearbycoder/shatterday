using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Ghosts registered props (alpha-blended clone of their toon material, <c>_Fade</c>) while they sit between the camera and
    /// what it is looking at, instead of letting them block the shot or shove the camera into the subject.
    /// Call <see cref="Tick"/> once per frame after the camera has moved.
    /// </summary>
    public class OccluderFade
    {
        class Item
        {
            public Transform root;
            public Renderer[] rs;
            public Material[][] shared;      // original materials while swapped for faded clones
            public float fade = 1f;
            public float applied = 1f;
        }

        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static readonly Dictionary<Material, Material> _ghost = new Dictionary<Material, Material>();

        /// <summary>Transparent twin of a toon material (cached); depth-writing so the prop's own faces don't show through.</summary>
        static Material Ghost(Material m)
        {
            if (!m) return m;
            if (_ghost.TryGetValue(m, out var g) && g) return g;
            if (!m.HasProperty(FadeId)) { _ghost[m] = m; return m; }
            g = new Material(m) { name = m.name + " (ghost)" };
            g.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            g.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            g.SetFloat("_ZWrite", 1);
            g.SetFloat("_OutlineWidth", 0f);
            g.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 10;
            g.SetOverrideTag("RenderType", "Transparent");
            _ghost[m] = g;
            return g;
        }
        readonly List<Item> _items = new List<Item>();
        readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();

        public float minFade = 0.22f;
        /// <summary>Anything upright within this many metres of the lens and ahead of it goes too, on the line to the
        /// subject or not (0 = off). The beacon pole and the lander's hull sat in the frame's edge as big blurred slabs
        /// (eval18 12b_pebble_shower, 13_sneeze_warning, 14_sneeze_active). Flat things (the pad ring) stay.</summary>
        public float nearLens;
        /// <summary>How far short of the subject a line must enter a thin thing (under a metre across) for it to count as
        /// in the way; wide things keep 1.2 m. 1.2 everywhere (the hub) unless set.</summary>
        public float thinGraze = 1.2f;
        /// <summary>While set (edgeDist &gt; 0, the follow camera's event beats), anything upright within edgeDist of the
        /// lens whose middle sits in the outer bands of the frame, beyond edgeX of the half-width, goes too: a wide beat
        /// lens stretched the landing beacon at the frame's edge into a giant pole (pass 82's integration tour 13, 14).
        /// edgeFwd/edgeRight are the lens's axes, edgeTanH tan of half the horizontal field of view.</summary>
        public float edgeDist, edgeX = 0.62f, edgeTanH = 1f;
        public Vector3 edgeFwd, edgeRight;

        public void Register(Transform root)
        {
            if (!root) return;
            foreach (var it in _items) if (it.root == root) return;
            _items.Add(new Item { root = root, rs = root.GetComponentsInChildren<Renderer>(true) });
        }

        /// <summary>Re-collect renderers (after spawning things under a registered root).</summary>
        public void Rescan()
        {
            foreach (var it in _items)
            {
                if (!it.root) continue;
                Apply(it, 1f);
                it.rs = it.root.GetComponentsInChildren<Renderer>(true);
                it.fade = 1f;
            }
        }

        public void Unregister(Transform root)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
                if (_items[i].root == root) { Apply(_items[i], 1f); _items.RemoveAt(i); }
        }

        public void Clear()
        {
            foreach (var it in _items) Apply(it, 1f);
            _items.Clear();
        }

        /// <summary>Fade whatever crosses the camera→focus segment (fattened by <paramref name="radius"/>); restore the rest.</summary>
        public void Tick(Vector3 cam, Vector3 focus, float radius, float dt, Transform keep = null)
        {
            var seg = focus - cam;
            float len = seg.magnitude;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var it = _items[i];
                if (!it.root) { _items.RemoveAt(i); continue; }
                bool block = false, near = false;
                if (it.root != keep && it.root.gameObject.activeInHierarchy)
                {
                    foreach (var r in it.rs)
                    {
                        if (!r || !r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                        // tested in the mesh's own frame: the world box of a lander tilted on a round asteroid is far
                        // bigger than the lander, so it ghosted while standing beside the shot, not in it, and a
                        // half-transparent yellow hull with the sun behind it read as glass rock (eval12 d2_s032)
                        var t = r.transform;
                        var lb = r.localBounds;
                        float sc = Mathf.Max(1e-4f, Mathf.Min(Mathf.Abs(t.lossyScale.x), Mathf.Min(Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z))));
                        var lo = t.InverseTransformPoint(cam);
                        // sizes in metres, smallest to largest: a disc (the pad ring) is thin one way and wide two ways
                        var ext = lb.size * sc;
                        float e0 = Mathf.Min(ext.x, Mathf.Min(ext.y, ext.z)), e2 = Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z));
                        float e1 = ext.x + ext.y + ext.z - e0 - e2;
                        bool disc = e0 < 0.3f && e1 > 2f;
                        if (nearLens > 0f && !disc && e2 > 0.6f && lb.SqrDistance(lo) * sc * sc < nearLens * nearLens
                            && Vector3.Dot(t.TransformPoint(lb.center) - cam, seg) > 0f)
                        { block = true; near = true; break; }
                        if (edgeDist > 0f && !disc && e2 > 0.6f && lb.SqrDistance(lo) * sc * sc < edgeDist * edgeDist)
                        {
                            var dc = t.TransformPoint(lb.center) - cam;
                            float z = Vector3.Dot(dc, edgeFwd);
                            if (z > 0.1f && Mathf.Abs(Vector3.Dot(dc, edgeRight)) > edgeX * edgeTanH * z) { block = true; near = true; break; }
                        }
                        // grazing allowance: a body as wide as the Teacup only blocks if the line enters it 1.2 m short
                        // of the subject; a thin pole right beside Pip still cuts across Pip (eval18 bot d2_s037: the
                        // beacon and its pennant over Pip at the foot of the pad)
                        float graze = e0 < 1f ? thinGraze : 1.2f;
                        lb.Expand(radius * 2f / sc);
                        var lseg = t.InverseTransformPoint(focus) - lo;
                        float llen = lseg.magnitude;
                        bool inside = lb.Contains(lo);
                        float d = 0f;
                        // (entering the box in the last 1.2 m before the focus is grazing a corner, not hiding it:
                        // Pip at the foot of the Teacup's ramp ghosted the whole lander beside it, eval17 04_on_pad)
                        if (inside || (llen > 1e-4f && lb.IntersectRay(new Ray(lo, lseg / llen), out d) && (d *= len / llen) < len - graze))
                        {
                            block = true;
                            // right in front of the lens, even a faint ghost washes the whole frame out: all but vanish
                            if (inside || d < 6f) { near = true; break; }
                        }
                    }
                }
                // (near: gone outright, and quickly: a 3% ghost of the Teacup mid-fade still read as a giant
                // translucent wall across the frame in eval10's day-5 strip)
                it.fade = Mathf.MoveTowards(it.fade, block ? (near ? 0f : minFade) : 1f, dt * (block ? (near ? 9f : 5f) : 2.5f));
                if (Mathf.Abs(it.fade - it.applied) > 0.01f || (it.fade >= 1f && it.applied < 1f)) Apply(it, it.fade);
            }
        }

        void Apply(Item it, float f)
        {
            it.applied = f;
            bool on = f < 0.999f;
            if (on && it.shared == null)
            {
                it.shared = new Material[it.rs.Length][];
                for (int i = 0; i < it.rs.Length; i++)
                {
                    var r = it.rs[i];
                    if (!r || r is ParticleSystemRenderer) continue;
                    var src = r.sharedMaterials;
                    it.shared[i] = src;
                    var g = new Material[src.Length];
                    for (int k = 0; k < src.Length; k++) g[k] = Ghost(src[k]);
                    r.sharedMaterials = g;
                }
            }
            for (int i = 0; i < it.rs.Length; i++)
            {
                var r = it.rs[i];
                if (!r || r is ParticleSystemRenderer) continue;
                if (!on)
                {
                    r.forceRenderingOff = false;
                    r.SetPropertyBlock(null);
                    if (it.shared != null && it.shared[i] != null) r.sharedMaterials = it.shared[i];
                    continue;
                }
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(FadeId, f);
                r.SetPropertyBlock(_mpb);
                // all but gone: switch it off. A lens inside the Teacup still saw its glass dome (no _Fade, so never
                // ghosted) and its shadow, a grey-blue wash over the frame (eval16 d3_s051, d3_s052)
                r.forceRenderingOff = f < 0.03f;
            }
            if (!on) it.shared = null;
        }
    }
}

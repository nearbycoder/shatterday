using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// Pass 97: painted pictures and crisp lettering for the Turnip room. Pictures are quads cut from the painted atlas
    /// (Resources/Hub/hub_art.png, drawn by tools/art/hub_art.py); lettering is Lilita One from a signed distance field
    /// (hub_glyphs.png), cut at its edge by the Shatterday/HubArt shader, so signs stay sharp at any size instead of the
    /// blocky extruded letters of eval19 ("blocky 'TRADE' and 'PIP' sign lettering").
    /// Both face their transform's +Z (the way a prop's front faces), lit like the toon props round them.
    /// </summary>
    public static class HubDecor
    {
        static Material _art, _glow, _alpha, _sign, _ink, _wallGlow;

        static Material Load(string name)
        {
            var m = Resources.Load<Material>("Hub/" + name);
            if (m) return m;
            var sh = Shader.Find("Shatterday/HubArt");
            return sh ? new Material(sh) : Mats.Toon(Color.white);
        }

        /// <summary>Opaque paint: paintings, posters, the blueprint.</summary>
        public static Material Art => _art ? _art : _art = Load("HubArt");

        /// <summary>A lit screen: the picture also glows (the counter's price board).</summary>
        public static Material Glow
        {
            get
            {
                if (_glow) return _glow;
                _glow = new Material(Art) { name = "HubArt Glow" };
                _glow.SetFloat("_Glow", 1.1f);
                return _glow;
            }
        }

        /// <summary>Cut-out sprites with soft edges (crayon crosses, rosettes, bunting).</summary>
        public static Material Alpha
        {
            get
            {
                if (_alpha) return _alpha;
                _alpha = new Material(Art) { name = "HubArt Alpha" };
                _alpha.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                _alpha.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                _alpha.SetFloat("_ZWrite", 0f);
                _alpha.renderQueue = (int)RenderQueue.Transparent;
                _alpha.SetOverrideTag("RenderType", "Transparent");
                return _alpha;
            }
        }

        /// <summary>Signed-distance lettering, coloured by the mesh's vertex colours.</summary>
        public static Material Sign => _sign ? _sign : _sign = Load("HubSign");

        /// <summary>Lettering with a thin plum ink line round it, for pale letters on a bright board.</summary>
        public static Material SignInk
        {
            get
            {
                if (_ink) return _ink;
                _ink = new Material(Sign) { name = "HubSign Ink" };
                _ink.SetFloat("_OutlineWidth", 0.12f);
                return _ink;
            }
        }

        /// <summary>A soft pool of lamplight on the wall behind a sconce: the "glow" sprite, added over the wall.</summary>
        public static Material WallGlow
        {
            get
            {
                if (_wallGlow) return _wallGlow;
                _wallGlow = new Material(Art) { name = "HubArt WallGlow" };
                _wallGlow.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                _wallGlow.SetFloat("_DstBlend", (float)BlendMode.One);
                _wallGlow.SetFloat("_ZWrite", 0f);
                _wallGlow.SetFloat("_Glow", 1f);
                _wallGlow.SetFloat("_RimStrength", 0f);
                _wallGlow.SetColor("_BaseColor", new Color(0.8f, 0.62f, 0.42f, 1f));
                _wallGlow.renderQueue = (int)RenderQueue.Transparent;
                _wallGlow.SetOverrideTag("RenderType", "Transparent");
                return _wallGlow;
            }
        }

        // ─────────────────────────── pictures ───────────────────────────
        /// <summary>The atlas picture <paramref name="region"/> as a quad <paramref name="width"/> m wide (height from its
        /// aspect) at <paramref name="pos"/> in <paramref name="parent"/>, facing <paramref name="rot"/>'s +Z.</summary>
        public static Transform Picture(string region, Transform parent, Vector3 pos, Quaternion rot, float width, Material m = null, Color32? tint = null)
        {
            if (!HubAtlas.Rects.TryGetValue(region, out var r)) return null;
            float h = width * r.height / r.width;
            var mesh = new Mesh { name = "Pic " + region };
            var c = tint ?? new Color32(255, 255, 255, 255);
            AddQuad(_v, _uv, _c, _t, Vector3.zero, width, h, r, c);
            Apply(mesh);
            return Holder("Picture " + region, parent, pos, rot, mesh, m ? m : Art);
        }

        /// <summary>Its height for a given width.</summary>
        public static float Aspect(string region) => HubAtlas.Rects.TryGetValue(region, out var r) ? r.height / r.width : 1f;

        /// <summary>Several atlas sprites in one mesh (one draw): each at its local centre and size, all facing +Z.</summary>
        public static Transform Sprites(string name, Transform parent, Vector3 pos, Quaternion rot, IList<(string region, Vector3 at, float width)> items, Material m = null)
        {
            var mesh = new Mesh { name = name };
            foreach (var it in items)
            {
                if (!HubAtlas.Rects.TryGetValue(it.region, out var r)) continue;
                AddQuad(_v, _uv, _c, _t, it.at, it.width, it.width * r.height / r.width, r, new Color32(255, 255, 255, 255));
            }
            Apply(mesh);
            return Holder(name, parent, pos, rot, mesh, m ? m : Alpha);
        }

        /// <summary>Several atlas sprites in one mesh, each with its own facing (bunting strung along the curved wall).</summary>
        public static Transform Sprites(string name, Transform parent, IList<(string region, Vector3 at, Quaternion facing, float width)> items, Material m = null)
        {
            var mesh = new Mesh { name = name };
            foreach (var it in items)
            {
                if (!HubAtlas.Rects.TryGetValue(it.region, out var r)) continue;
                int first = _v.Count;
                AddQuad(_v, _uv, _c, _t, Vector3.zero, it.width, it.width * r.height / r.width, r, new Color32(255, 255, 255, 255));
                for (int k = first; k < _v.Count; k++) _v[k] = it.at + it.facing * _v[k];
                for (int k = first; k < _v.Count; k++) _n.Add(it.facing * Vector3.forward);
            }
            Apply(mesh, true);
            return Holder(name, parent, Vector3.zero, Quaternion.identity, mesh, m ? m : Alpha);
        }

        // ─────────────────────────── lettering ───────────────────────────
        /// <summary>
        /// <paramref name="text"/> (upper-cased) in Lilita One, <paramref name="em"/> metres to the em, centred on
        /// <paramref name="pos"/> (capitals sit across its height), facing <paramref name="rot"/>'s +Z. One mesh, one draw.
        /// </summary>
        public static Transform Text(string text, Transform parent, Vector3 pos, Quaternion rot, float em, Color32 color, float tracking = 0.02f, Material m = null)
        {
            text = text.ToUpperInvariant();
            float cell = HubAtlas.GlyphCell / HubAtlas.GlyphEm;          // a glyph cell, in em
            float penX = HubAtlas.GlyphPenX / HubAtlas.GlyphEm, baseY = HubAtlas.GlyphBase / HubAtlas.GlyphEm;
            float width = 0f;
            foreach (char ch in text) width += Advance(ch) + tracking;
            width -= tracking;
            // the viewer faces -Z, so their right is -X: the pen walks toward -X
            float pen = width * 0.5f;
            const float capMid = 0.34f;   // Lilita's capitals are ~0.68 em tall: centre them on pos
            var mesh = new Mesh { name = "Text " + text };
            foreach (char ch in text)
            {
                int gi = HubAtlas.GlyphChars.IndexOf(ch);
                if (gi >= 0)
                {
                    var g = HubAtlas.Glyphs[gi];
                    float tx = HubAtlas.GlyphTex;
                    var uvr = new Rect(g.x / tx, 1f - (g.y + HubAtlas.GlyphCell) / tx, HubAtlas.GlyphCell / tx, HubAtlas.GlyphCell / tx);
                    // cell left edge (viewer's left = +X) and top, in em, from the pen and baseline
                    float left = pen + penX, top = baseY - capMid;
                    var centre = new Vector3(left - cell * 0.5f, top - cell * 0.5f, 0f) * em;
                    AddQuad(_v, _uv, _c, _t, centre, cell * em, cell * em, uvr, color);
                }
                pen -= Advance(ch) + tracking;
            }
            Apply(mesh);
            return Holder("Text " + text, parent, pos, rot, mesh, m ? m : Sign);
        }

        /// <summary>How wide <paramref name="text"/> sets, in em.</summary>
        public static float Measure(string text, float tracking = 0.02f)
        {
            float w = 0f;
            foreach (char ch in text.ToUpperInvariant()) w += Advance(ch) + tracking;
            return Mathf.Max(0f, w - tracking);
        }

        static float Advance(char ch)
        {
            int gi = HubAtlas.GlyphChars.IndexOf(ch);
            return gi >= 0 ? HubAtlas.Glyphs[gi].z : 0.26f;
        }

        // ─────────────────────────── mesh bits ───────────────────────────
        static readonly List<Vector3> _v = new List<Vector3>();
        static readonly List<Vector2> _uv = new List<Vector2>();
        static readonly List<Color32> _c = new List<Color32>();
        static readonly List<int> _t = new List<int>();
        static readonly List<Vector3> _n = new List<Vector3>();

        /// <summary>A quad facing +Z centred on <paramref name="at"/>: the viewer (at +Z, looking -Z) sees u run to their right (-X).</summary>
        static void AddQuad(List<Vector3> v, List<Vector2> uv, List<Color32> c, List<int> t, Vector3 at, float w, float h, Rect r, Color32 col)
        {
            int i = v.Count;
            v.Add(at + new Vector3(w * 0.5f, -h * 0.5f, 0)); uv.Add(new Vector2(r.xMin, r.yMin));
            v.Add(at + new Vector3(w * 0.5f, h * 0.5f, 0)); uv.Add(new Vector2(r.xMin, r.yMax));
            v.Add(at + new Vector3(-w * 0.5f, h * 0.5f, 0)); uv.Add(new Vector2(r.xMax, r.yMax));
            v.Add(at + new Vector3(-w * 0.5f, -h * 0.5f, 0)); uv.Add(new Vector2(r.xMax, r.yMin));
            for (int k = 0; k < 4; k++) c.Add(col);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        static void Apply(Mesh mesh, bool ownNormals = false)
        {
            mesh.SetVertices(_v); mesh.SetUVs(0, _uv); mesh.SetColors(_c); mesh.SetTriangles(_t, 0);
            if (!ownNormals) { _n.Clear(); for (int k = 0; k < _v.Count; k++) _n.Add(Vector3.forward); }
            mesh.SetNormals(_n);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            _v.Clear(); _uv.Clear(); _c.Clear(); _t.Clear(); _n.Clear();
        }

        static Transform Holder(string name, Transform parent, Vector3 pos, Quaternion rot, Mesh mesh, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return go.transform;
        }
    }
}

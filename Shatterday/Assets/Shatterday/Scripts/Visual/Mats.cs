using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>Runtime toon material factory + "toonify" for imported glTF models.</summary>
    public static class Mats
    {
        static readonly Dictionary<string, Material> _cache = new Dictionary<string, Material>();
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        static readonly int Alpha = Shader.PropertyToID("_Alpha");
        static readonly int Outline = Shader.PropertyToID("_OutlineWidth");
        /// <summary>Ink outline thickness in pixels at 1080p and up to 16 m (thins further away).</summary>
        public const float OutlinePx = 1.5f;

        static Material Base
        {
            get
            {
                var reg = AssetRegistry.Instance;
                if (reg.toonBase) return reg.toonBase;
                var sh = Shader.Find("Shatterday/Toon");
                return new Material(sh != null ? sh : Shader.Find("Universal Render Pipeline/Lit"));
            }
        }

        public static Material Terrain
        {
            get
            {
                if (_cache.TryGetValue("__terrain", out var m) && m) return m;
                var reg = AssetRegistry.Instance;
                m = reg.toonVertex ? new Material(reg.toonVertex) : new Material(Base);
                m.EnableKeyword("_VERTEX_COLOR");
                m.SetFloat("_UseVertexColor", 1);
                m.SetColor(BaseColor, Color.white);
                m.SetFloat("_Bands", 3);
                m.SetFloat("_RimStrength", 0.22f);
                m.SetFloat("_OreFlecks", 1f);
                m.SetFloat("_Cutaway", 1f);
                m.SetFloat("_RockDetail", 1f);
                m.SetFloat("_BakedAO", 1f);
                // (a shade deeper than 0.45/0.42/0.6: the shadow side sat at half the lit side and slopes read flat)
                m.SetColor("_ShadowTint", new Color(0.4f, 0.37f, 0.58f));
                // The section cap's count (pass 100, Shaders/CutCap.hlsl, CutCap.cs): on the terrain the Outline pass
                // draws, while a cut is open, every surface past the cut's plane with no depth test, no colour and both
                // sides, flipping stencil bit 0; an odd count means the plane lies inside rock there, and the cap quad
                // paints the cut face. (Outside a cut its vertex shader is idle. The gem clusters and stones that copy
                // this material keep the state too, but never draw in it.)
                m.SetFloat("_OutlineCull", (float)CullMode.Off);
                m.SetFloat("_OutlineZWrite", 0f);
                m.SetFloat("_OutlineZTest", (float)CompareFunction.Always);
                m.SetFloat("_OutlineColorMask", 0f);
                m.SetFloat("_CutStencilWrite", 1f);
                m.SetFloat("_CutStencilPass", (float)StencilOp.Invert);
                m.name = "Terrain (Toon)";
                _cache["__terrain"] = m;
                return m;
            }
        }

        /// <summary>A fresh vertex-coloured toon material (RGB = albedo, A = glow), for procedural props like the planet.</summary>
        public static Material VertexToon()
        {
            var reg = AssetRegistry.Instance;
            var m = reg.toonVertex ? new Material(reg.toonVertex) : new Material(Base);
            m.EnableKeyword("_VERTEX_COLOR");
            m.SetFloat("_UseVertexColor", 1);
            m.SetColor(BaseColor, Color.white);
            return m;
        }

        public static Material ParticleVertex
        {
            get
            {
                if (_cache.TryGetValue("__pvert", out var m) && m) return m;
                var reg = AssetRegistry.Instance;
                m = reg.particleVertex ? reg.particleVertex : Terrain;
                _cache["__pvert"] = m;
                return m;
            }
        }

        public static Material ParticleSoft
        {
            get
            {
                if (_cache.TryGetValue("__psoft", out var m) && m) return m;
                var reg = AssetRegistry.Instance;
                if (reg.particleSoft) m = reg.particleSoft;
                else
                {
                    var sh = Shader.Find("Shatterday/FX");
                    m = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
                }
                _cache["__psoft"] = m;
                return m;
            }
        }

        public static Material FxGlow => Cached("__fxglow", AssetRegistry.Instance.fxGlow);
        public static Material FxLine => Cached("__fxline", AssetRegistry.Instance.fxLine);

        static Material Cached(string key, Material m)
        {
            if (_cache.TryGetValue(key, out var c) && c) return c;
            if (m == null) m = ParticleSoft;
            _cache[key] = m;
            return m;
        }

        public static Material Toon(Color c, Color? emission = null, float alpha = 1f)
        {
            string key = $"{ColorUtility.ToHtmlStringRGBA(c)}_{(emission.HasValue ? ColorUtility.ToHtmlStringRGBA(emission.Value) : "-")}_{alpha:0.00}";
            if (_cache.TryGetValue(key, out var m) && m) return m;
            if (alpha < 0.999f && AssetRegistry.Instance.toonTransparent) m = new Material(AssetRegistry.Instance.toonTransparent);
            else m = new Material(Base);
            m.SetColor(BaseColor, c);
            m.SetColor(Emission, emission ?? Color.black);
            if (alpha < 0.999f) MakeTransparent(m, alpha);
            // ink outline for solid, non-glowing props and characters (lamps, gems and glass stay clean)
            else if (!emission.HasValue || emission.Value.maxColorComponent < 0.01f) m.SetFloat(Outline, OutlinePx);
            m.name = "Toon " + key;
            _cache[key] = m;
            return m;
        }

        public static void MakeTransparent(Material m, float alpha)
        {
            m.SetFloat(Alpha, alpha);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0);
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetOverrideTag("RenderType", "Transparent");
        }

        /// <summary>Replaces every material on an imported model with an equivalent toon material.</summary>
        public static void Toonify(GameObject root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = mats[i];
                    if (src == null) continue;
                    if (src.shader != null && src.shader.name == "Shatterday/Toon") continue;
                    Color c = Color.white, e = Color.black;
                    if (src.HasProperty("baseColorFactor")) c = src.GetColor("baseColorFactor");
                    else if (src.HasProperty(BaseColor)) c = src.GetColor(BaseColor);
                    else if (src.HasProperty("_Color")) c = src.GetColor("_Color");
                    if (src.HasProperty("emissiveFactor")) e = src.GetColor("emissiveFactor");
                    else if (src.HasProperty(Emission)) e = src.GetColor(Emission);
                    float a = c.a;
                    bool glassy = a < 0.95f || src.name.ToLower().Contains("visor") || src.name.ToLower().Contains("glass");
                    if (glassy && a > 0.95f) a = 0.3f;
                    c.a = 1;
                    mats[i] = Toon(c, e.maxColorComponent > 0.01f ? e * 1.5f : (Color?)null, glassy ? a : 1f);
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        public static GameObject Spawn(string modelName, Transform parent = null)
        {
            var prefab = AssetRegistry.Instance.Model(modelName);
            if (prefab == null) return null;
            var go = Object.Instantiate(prefab, parent);
            go.name = modelName;
            Toonify(go);
            return go;
        }
    }
}

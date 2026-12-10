using System;
using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Name → asset lookup filled by the editor (AssetRegistryBuilder) so runtime code can
    /// spawn imported .glb models and sprites without hand-wired scene references.
    /// </summary>
    [CreateAssetMenu(menuName = "Shatterday/Asset Registry")]
    public class AssetRegistry : ScriptableObject
    {
        [Serializable] public class Entry { public string name; public GameObject prefab; }
        [Serializable] public class TexEntry { public string name; public Texture2D texture; }

        public List<Entry> models = new List<Entry>();
        public List<TexEntry> textures = new List<TexEntry>();
        public Material toonBase;
        public Material toonVertex;
        public Material toonTransparent;
        public Material particleVertex;   // toon + vertex colour, for mesh particles
        public Material particleSoft;     // soft round dust, alpha blended
        public Material fxGlow;           // soft round glow, additive
        public Material fxLine;           // soft line for beams/streaks, additive
        public Material skybox;
        public Font uiFont;

        static AssetRegistry _instance;
        public static AssetRegistry Instance
        {
            get
            {
                if (_instance == null) _instance = Resources.Load<AssetRegistry>("AssetRegistry");
                if (_instance == null) _instance = CreateInstance<AssetRegistry>();
                return _instance;
            }
        }

        public GameObject Model(string name)
        {
            foreach (var e in models) if (e.name == name && e.prefab) return e.prefab;
            return null;
        }

        public Texture2D Texture(string name)
        {
            foreach (var e in textures) if (e.name == name && e.texture) return e.texture;
            return null;
        }
    }
}

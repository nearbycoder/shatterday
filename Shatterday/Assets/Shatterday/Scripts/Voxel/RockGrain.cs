using UnityEngine;

namespace Shatterday.Voxel
{
    /// <summary>
    /// The rock's grain (pass 98): a painted stone tile, <c>Resources/Rock/rock_grain</c> (made by
    /// <c>tools/art/rock_grain.py</c>), that the Toon shader reads triplanar in world space over the voxel terrain, at
    /// two scales: big angular plates, patches of small chips each tilted its own way, cracks, worn edges and grit.
    /// Bound once as a shader global before the first scene loads. <c>-rockgrain-off</c> draws the rock as it was
    /// before pass 98, for an A/B in one build; <c>-grainlab</c> (or <c>-shotlab</c>) shoots every tour or bot frame
    /// again without the grain and times both with synced renders (Testing/ShotLab).
    /// </summary>
    public static class RockGrain
    {
        /// <summary>Metres of rock one repeat of the tile covers, up close and from further off.</summary>
        public const float FineTile = 3.0f, CoarseTile = 10.7f;

        static readonly int TexId = Shader.PropertyToID("_RockGrainTex");
        static readonly int ParamId = Shader.PropertyToID("_RockGrain");
        static bool _bound, _on;

        /// <summary>True when the grain is drawn (the texture loaded and no <c>-rockgrain-off</c>).</summary>
        public static bool On => _on;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bind()
        {
            if (_bound) return;
            _bound = true;
            var tex = Resources.Load<Texture2D>("Rock/rock_grain");
            if (tex) Shader.SetGlobalTexture(TexId, tex);
            else Debug.LogWarning("[SHATTERDAY] rock grain: Resources/Rock/rock_grain is missing; the rock is drawn without it");
            _on = tex && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-rockgrain-off") < 0;
            Set(_on);
        }

        /// <summary>Draw the grain or not (ShotLab's A/B; the player keeps it on).</summary>
        public static void Set(bool on) => Shader.SetGlobalVector(ParamId, new Vector4(on ? 1f : 0f, FineTile, CoarseTile, 0f));
    }
}

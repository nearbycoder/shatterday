using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shatterday.Core
{
    /// <summary>
    /// Low / Medium / High graphics presets (Settings.quality: -1 = Auto, 0 = Low, 1 = Medium, 2 = High).
    /// Medium and Low run on the "Mobile" quality level (lighter URP asset), High on "PC".
    /// Low also drops render scale and shadow distance, and every tier scales particle counts.
    /// Auto picks Medium on phones and tablets, High everywhere else.
    /// </summary>
    public static class GraphicsTier
    {
        public static readonly string[] Names = { "Auto", "Low", "Medium", "High" };

        public static int Effective
        {
            get
            {
                int q = Settings.Current.quality;
                return q >= 0 ? Mathf.Clamp(q, 0, 2) : (Application.isMobilePlatform ? 1 : 2);
            }
        }

        /// <summary>Multiplier for debris/puff/spark counts.</summary>
        public static float ParticleScale => Effective == 0 ? 0.45f : Effective == 1 ? 0.75f : 1f;

        public static void Apply()
        {
            int t = Effective;
            int level = Array.IndexOf(QualitySettings.names, t == 2 ? "PC" : "Mobile");
            if (level >= 0 && QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
            // never write to the URP assets inside the editor: they are project files there
            if (Application.isEditor) return;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && t < 2)
            {
                urp.renderScale = t == 0 ? 0.65f : 0.8f;
                urp.shadowDistance = t == 0 ? 28f : 50f;
            }
        }
    }
}

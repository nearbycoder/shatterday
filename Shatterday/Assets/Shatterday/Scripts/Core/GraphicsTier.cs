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
    /// Auto picks Medium on phones and tablets, High everywhere else (in a browser, less if that runs slow).
    /// </summary>
    public static class GraphicsTier
    {
        public static readonly string[] Names = { "Auto", "Low", "Medium", "High" };

        public static int Effective
        {
            get
            {
                int q = Settings.Current.quality;
                return q >= 0 ? Mathf.Clamp(q, 0, 2) : Mathf.Min(WebAuto, Device.Mobile ? 1 : 2);
            }
        }

        /// <summary>The best tier Auto may use, lowered in a browser when its frames run slow (Game.WebPace).</summary>
        public static int WebAuto = 2;

        /// <summary>Multiplier for debris/puff/spark counts.</summary>
        public static float ParticleScale => Effective == 0 ? 0.45f : Effective == 1 ? 0.75f : 1f;

        /// <summary>MSAA samples of the tier's URP asset (High: 2x, pass 89). The tour's and the bot's capture
        /// textures take it too, so their frames show the edges a player gets.</summary>
        public static int Msaa => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset u ? Mathf.Max(1, u.msaaSampleCount) : 1;

        /// <summary>The camera's post anti-aliasing: none where the asset multisamples (MSAA keeps Pip's ears and the
        /// ink outline whole; SMAA broke the outline into dashes and FXAA only blurred it, eval19 12b_pebble_shower,
        /// 02b_trade, d1_suit; 4x looked smoother still but cost about twice the frame budget), else FXAA on phones
        /// and SMAA elsewhere.</summary>
        public static AntialiasingMode PostAA => Msaa > 1 ? AntialiasingMode.None
            : Device.Mobile ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.SubpixelMorphologicalAntiAliasing;

        static bool _indoors;

        /// <summary>In the Turnip the lower tiers' one shadow map only has to cover a room. Spread over 50 m it was too
        /// coarse for the wall, and sunlight leaked through in a sawtooth patch.</summary>
        public static void Indoors(bool on) { if (_indoors != on) { _indoors = on; Apply(); } }

        public static void Apply()
        {
            int t = Effective;
            int level = Array.IndexOf(QualitySettings.names, t == 2 ? "PC" : "Mobile");
            if (level >= 0 && QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
            // never write to the URP assets inside the editor: they are project files there
            if (!Application.isEditor && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && t < 2)
            {
                urp.renderScale = t == 0 ? 0.65f : 0.8f;
                urp.shadowDistance = _indoors ? 20f : t == 0 ? 28f : 50f;
            }
            var cam = Camera.main;
            if (cam && cam.TryGetComponent(out UniversalAdditionalCameraData data)) data.antialiasing = PostAA;
        }
    }
}

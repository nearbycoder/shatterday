using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shatterday.Testing
{
    /// <summary>
    /// Image diagnostics (pass 89), off unless the player is started with <c>-shotlab</c>. After a bot or tour shot it
    /// renders the same frame again with one thing changed at a time (no sun shadows, no SSAO, terrain culling flipped,
    /// cascades tinted, the sun's shadows and bands as pass 88 drew them, no bloom, no post, no depth fog, no particles,
    /// no headlamp, no terrain rim, no sky ambient, no fill light), and under each anti-aliasing mode, and times each AA
    /// mode with synced renders, so a fault in a frame can be pinned on the system that makes it.
    /// </summary>
    public static class ShotLab
    {
        static int _on = -1;
        public static bool On
        {
            get
            {
                if (_on < 0) _on = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-shotlab") >= 0 ? 1 : 0;
                return _on == 1;
            }
        }

        static int _grainLab = -1;
        /// <summary><c>-grainlab</c>: only the rock-grain A/B (pass 98), without the rest of the lab.</summary>
        static bool GrainLab
        {
            get
            {
                if (_grainLab < 0) _grainLab = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-grainlab") >= 0 ? 1 : 0;
                return _grainLab == 1;
            }
        }

        static int _timed, _grainTimed;
        static Texture2D _read, _px;
        static RenderTexture _msaa4, _msaa2, _msaa1;
        static bool _lightsLogged;
        static readonly int CullId = Shader.PropertyToID("_Cull");
        static readonly int FogId = Shader.PropertyToID("_SDFog");
        static readonly int DebugId = Shader.PropertyToID("_SDShadowDebug");
        static readonly int LampColId = Shader.PropertyToID("_PipLampCol");
        static readonly int RimId = Shader.PropertyToID("_RimStrength");

        static void Log(string m) => Debug.Log("[SHATTERDAY] shotlab: " + m);

        /// <summary>Render <paramref name="name"/> again in every variant into <paramref name="dir"/>.</summary>
        public static void Run(Camera cam, RenderTexture rt, string dir, string name)
        {
            CutLab.Run(cam, rt, dir, name);   // -cutlab only (pass 100: the section cap's variants)
            if (!(On || GrainLab) || !cam || !rt) return;
            Directory.CreateDirectory(dir);
            var data = cam.GetUniversalAdditionalCameraData();
            if (_read == null || _read.width != rt.width) _read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            // pass 98: the rock without its grain, and what the grain costs
            if (Shatterday.Voxel.RockGrain.On)
            {
                Shatterday.Voxel.RockGrain.Set(false); Save(cam, rt, dir, name + "_nograin", false); Shatterday.Voxel.RockGrain.Set(true);
                Save(cam, rt, dir, name + "_grain", false);
                if (_grainTimed < 24) { _grainTimed++; TimeGrain(cam, rt, name); }
            }
            if (!On) return;

            if (!_lightsLogged)
            {
                _lightsLogged = true;
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    Log($"light {l.name} {l.type} enabled {l.isActiveAndEnabled} i {l.intensity:0.00} range {l.range:0.0} shadows {l.shadows} at {l.transform.position}");
                Log($"msaa {Shatterday.Core.GraphicsTier.Msaa} rt {rt.antiAliasing} post aa {data.antialiasing}");
            }
            Save(cam, rt, dir, name + "_base", true);
            // shadows
            bool sh = data.renderShadows;
            data.renderShadows = false; Save(cam, rt, dir, name + "_noshadow", false); data.renderShadows = sh;
            Shader.SetGlobalFloat(DebugId, 1f); Save(cam, rt, dir, name + "_cascade", false);
            Shader.SetGlobalFloat(DebugId, 2f); Save(cam, rt, dir, name + "_sun88", true); Shader.SetGlobalFloat(DebugId, 0f);
            // terrain culling (the camera turns it off when Pip is covered)
            var terr = Shatterday.Visual.Mats.Terrain;
            float cull = terr ? terr.GetFloat(CullId) : 2f;
            if (terr) { terr.SetFloat(CullId, cull > 1f ? 0f : 2f); Save(cam, rt, dir, name + (cull > 1f ? "_culloff" : "_cullback"), false); terr.SetFloat(CullId, cull); }
            // SSAO
            var ssao = FindFeature("ScreenSpaceAmbientOcclusion");
            if (ssao != null && ssao.isActive) { ssao.SetActive(false); Save(cam, rt, dir, name + "_nossao", false); ssao.SetActive(true); }
            // post: bloom alone, then everything
            Bloom bloom = null;
            foreach (var v in Object.FindObjectsByType<Volume>(FindObjectsSortMode.None))
                if (v.sharedProfile && v.sharedProfile.TryGet(out Bloom b) && b.active && v.weight > 0.5f) { bloom = b; break; }
            if (bloom != null) { bloom.active = false; Save(cam, rt, dir, name + "_nobloom", false); bloom.active = true; }
            bool pp = data.renderPostProcessing;
            data.renderPostProcessing = false; Save(cam, rt, dir, name + "_nopost", false); data.renderPostProcessing = pp;
            // depth fog
            var fog = Shader.GetGlobalVector(FogId);
            Shader.SetGlobalVector(FogId, new Vector4(fog.x, fog.y, 0f, fog.w)); Save(cam, rt, dir, name + "_nofog", false); Shader.SetGlobalVector(FogId, fog);
            // particles
            var parts = Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None);
            var was = new bool[parts.Length];
            for (int i = 0; i < parts.Length; i++) { was[i] = parts[i].enabled; parts[i].enabled = false; }
            Save(cam, rt, dir, name + "_nofx", false);
            for (int i = 0; i < parts.Length; i++) parts[i].enabled = was[i];
            // the near field: Pip's headlamp, the terrain's rim light, the sky's ambient, the fill light
            var lamp = Shader.GetGlobalColor(LampColId);
            Shader.SetGlobalColor(LampColId, Color.clear); Save(cam, rt, dir, name + "_nolamp", false); Shader.SetGlobalColor(LampColId, lamp);
            if (terr) { float rim = terr.GetFloat(RimId); terr.SetFloat(RimId, 0f); Save(cam, rt, dir, name + "_norim", false); terr.SetFloat(RimId, rim); }
            var probe = RenderSettings.ambientProbe;
            RenderSettings.ambientProbe = new SphericalHarmonicsL2(); Save(cam, rt, dir, name + "_noamb", false); RenderSettings.ambientProbe = probe;
            Light fill = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.name == "Fill" && l.enabled) fill = l;
            if (fill) { fill.enabled = false; Save(cam, rt, dir, name + "_nofill", false); fill.enabled = true; }
            // pass 90: the terrain's facets shadowing each other where the sun grazes, as before
            float facet = Shader.GetGlobalFloat(Shatterday.Visual.DeepLight.FacetBiasId);
            Shader.SetGlobalFloat(Shatterday.Visual.DeepLight.FacetBiasId, 0f); Save(cam, rt, dir, name + "_facets", false);
            Shader.SetGlobalFloat(Shatterday.Visual.DeepLight.FacetBiasId, facet);

            // anti-aliasing (lossless, for edges): the base is what the player gets; these are the alternatives
            var aa = data.antialiasing;
            _msaa4 ??= new RenderTexture(rt.width, rt.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            _msaa2 ??= new RenderTexture(rt.width, rt.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 2 };
            _msaa1 ??= new RenderTexture(rt.width, rt.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            data.antialiasing = AntialiasingMode.None; Save(cam, _msaa1, dir, name + "_aa_none", true);
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing; Save(cam, _msaa1, dir, name + "_aa_fxaa", true);
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing; Save(cam, _msaa1, dir, name + "_aa_smaa", true);
            data.antialiasing = AntialiasingMode.None; Save(cam, _msaa2, dir, name + "_aa_msaa2", true);
            data.antialiasing = AntialiasingMode.None; Save(cam, _msaa4, dir, name + "_aa_msaa4", true);
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing; Save(cam, _msaa4, dir, name + "_aa_msaa4smaa", true);
            data.antialiasing = aa;

            if (_timed < 8) { _timed++; Time(cam, rt, data, name); }
        }

        static ScriptableRendererFeature FindFeature(string typeName)
        {
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return null;
            var list = urp.rendererDataList;
            for (int d = 0; d < list.Length; d++)
            {
                if (list[d] == null) continue;
                foreach (var f in list[d].rendererFeatures)
                    if (f != null && f.GetType().Name.Contains(typeName)) return f;
            }
            return null;
        }

        static void Render(Camera cam, RenderTexture target)
        {
            var prev = cam.targetTexture;
            cam.targetTexture = target;
            cam.Render();
            cam.targetTexture = prev;
        }

        static void Save(Camera cam, RenderTexture target, string dir, string name, bool png)
        {
            Render(cam, target);
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            if (_read.width != target.width) _read = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            _read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            _read.Apply(false);
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(dir, name + (png ? ".png" : ".jpg")), png ? _read.EncodeToPNG() : _read.EncodeToJPG(88));
        }

        /// <summary>GPU cost of each AA mode: renders synced by a 1-pixel read, interleaved so machine load drifts out.</summary>
        static void Time(Camera cam, RenderTexture rt, UniversalAdditionalCameraData data, string name)
        {
            _px ??= new Texture2D(1, 1, TextureFormat.RGBA32, false);
            // nc: no opaque-texture copy; nd: no depth texture either (nothing in the game samples them)
            var modes = new (string label, AntialiasingMode m, RenderTexture t, bool nc, bool nd)[]
            {
                ("none", AntialiasingMode.None, _msaa1, false, false), ("fxaa", AntialiasingMode.FastApproximateAntialiasing, _msaa1, false, false),
                ("smaa", AntialiasingMode.SubpixelMorphologicalAntiAliasing, _msaa1, false, false), ("msaa2", AntialiasingMode.None, _msaa2, false, false),
                ("msaa4", AntialiasingMode.None, _msaa4, false, false), ("msaa4smaa", AntialiasingMode.SubpixelMorphologicalAntiAliasing, _msaa4, false, false),
                ("smaa_nc", AntialiasingMode.SubpixelMorphologicalAntiAliasing, _msaa1, true, false), ("msaa2_nc", AntialiasingMode.None, _msaa2, true, false),
                ("msaa4_nc", AntialiasingMode.None, _msaa4, true, false), ("smaa_ncnd", AntialiasingMode.SubpixelMorphologicalAntiAliasing, _msaa1, true, true),
                ("msaa2_ncnd", AntialiasingMode.None, _msaa2, true, true), ("msaa4_ncnd", AntialiasingMode.None, _msaa4, true, true),
            };
            var aa = data.antialiasing;
            var col = data.requiresColorOption; var dep = data.requiresDepthOption;
            var ms = new System.Collections.Generic.List<float>[modes.Length];
            for (int i = 0; i < modes.Length; i++) ms[i] = new System.Collections.Generic.List<float>();
            for (int round = 0; round < 6; round++)
                for (int i = 0; i < modes.Length; i++)
                {
                    data.antialiasing = modes[i].m;
                    data.requiresColorOption = modes[i].nc ? CameraOverrideOption.Off : col;
                    data.requiresDepthOption = modes[i].nd ? CameraOverrideOption.Off : dep;
                    Sync(cam, modes[i].t);                       // warm (and settle the previous mode)
                    for (int k = 0; k < 3; k++)
                    {
                        float t0 = UnityEngine.Time.realtimeSinceStartup;
                        Sync(cam, modes[i].t);
                        ms[i].Add((UnityEngine.Time.realtimeSinceStartup - t0) * 1000f);
                    }
                }
            data.antialiasing = aa; data.requiresColorOption = col; data.requiresDepthOption = dep;
            var sb = new System.Text.StringBuilder("aa " + name);
            for (int i = 0; i < modes.Length; i++)
            {
                ms[i].Sort();
                sb.Append($" {modes[i].label} {ms[i][ms[i].Count / 2]:0.00}");
            }
            Log(sb.ToString());
        }

        /// <summary>The rock grain's GPU cost (pass 98): synced renders of this frame, grain on and off, interleaved.</summary>
        static void TimeGrain(Camera cam, RenderTexture rt, string name)
        {
            _px ??= new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var on = new System.Collections.Generic.List<float>();
            var off = new System.Collections.Generic.List<float>();
            for (int round = 0; round < 8; round++)
                for (int m = 0; m < 2; m++)
                {
                    bool g = ((round + m) & 1) == 0;            // on off off on on off ...
                    Shatterday.Voxel.RockGrain.Set(g);
                    Sync(cam, rt);
                    for (int k = 0; k < 3; k++)
                    {
                        float t0 = UnityEngine.Time.realtimeSinceStartup;
                        Sync(cam, rt);
                        (g ? on : off).Add((UnityEngine.Time.realtimeSinceStartup - t0) * 1000f);
                    }
                }
            Shatterday.Voxel.RockGrain.Set(true);
            on.Sort(); off.Sort();
            float mOn = on[on.Count / 2], mOff = off[off.Count / 2];
            Log($"grain {name} on {mOn:0.00} off {mOff:0.00} delta {mOn - mOff:0.00}");
        }

        static void Sync(Camera cam, RenderTexture t)
        {
            Render(cam, t);
            var prev = RenderTexture.active;
            RenderTexture.active = t;
            _px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = prev;
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shatterday.Visual
{
    /// <summary>
    /// The tunnel cut-away's section cap and the deep's fog (pass 100; the look is in Shaders/CutCap.hlsl).
    /// Eval20: "tunnels are dark grey extruded slabs floating in a purple speckled void, with no sense of being inside a
    /// rock". Where the cut's plane runs through solid rock, the frame now shows a flat cut face of stone lying on the
    /// plane: its depth band, strata, grain, speckle and a few angular stones, outlined in ink where it meets the cave,
    /// fading in from the rock's shade as a cut opens. Past Pip's lantern a tunnel fades into a dark haze, and the lantern
    /// keeps a faint tail on the walls beyond its pool.
    ///  • The terrain's Outline pass counts the terrain surfaces past the plane into stencil bit 0 (Mats.Terrain sets
    ///    its render state); one quad (Resources/Shaders/CutCap.shader) paints the cap where the count is odd.
    ///  • <c>-cutcap-off</c> keeps the cut as it was before pass 100 (an A/B switch, like <c>-deeplight-off</c>).
    /// DeepLight calls <see cref="Tick"/> every playing frame and <see cref="Idle"/> when a shift ends.
    /// </summary>
    public static class CutCap
    {
        public static readonly bool Off = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-cutcap-off") >= 0;

        static readonly int RefId = Shader.PropertyToID("_CutCapRef"), LookId = Shader.PropertyToID("_CutCapLook");
        static readonly int FogId = Shader.PropertyToID("_CaveFog"), FogColId = Shader.PropertyToID("_CaveFogCol");
        static readonly int TailId = Shader.PropertyToID("_LampTail"), CenterId = Shader.PropertyToID("_GrumbleCenter");
        static readonly int CutCamId = Shader.PropertyToID("_CutCam");

        /// <summary>0 the cap, 1 the cut as it was before pass 100, 2 debug tints (the cap magenta, back faces it misses
        /// red), 3 the cap's plain depth band only. CutLab switches it for its variants and timing.</summary>
        public static int Mode;
        /// <summary>The cap's look: brightness, (unused), stones, focus (a shade lighter round Pip).</summary>
        public static Vector4 Look = new Vector4(0.78f, 0f, 1f, 0.3f);
        /// <summary>The cave fog (strength) and the lantern's tail (reach × the lantern's, gain); CutLab turns them off.</summary>
        public static bool DeepOn = true;
        public static float FogStrength = 0.55f, FogPast = 1.5f, FogLength = 10f, TailReach = 2.4f, TailGain = 0.35f;
        /// <summary>A cut opens in a frame or two (the camera starts it half open), and the cap, lighter than the rock in
        /// front of it, popped the frame 15-17 points brighter at once (bot_c4's openings): it comes in from the rock's
        /// shade instead, at <see cref="OpenFrom"/> of its brightness, over <see cref="OpenFade"/> s.</summary>
        public static float OpenFade = 0.3f, OpenFrom = 0.45f;
        // the deep's haze: a dark blue (linear)
        static readonly Color FogColor = new Color(0.012f, 0.018f, 0.036f);

        static float _surfR = -1f, _fogStart, _deep, _openT;
        /// <summary>Seconds the current cut has been open, as the cap's fade counts them (CutLab's opening frames).</summary>
        public static float OpenTime => _openT;
        static bool _live;
        static MeshRenderer _quad;
        static bool _quadFailed;

        /// <summary>Every playing frame. <paramref name="refPos"/> is where Pip's depth under the first surface,
        /// <paramref name="firstDepth"/> (m), was measured; <paramref name="deepAtPip"/> is DeepLight's 0..1.</summary>
        public static void Tick(Vector3 refPos, float firstDepth, float deepAtPip, Camera cam, Vector3 pipChest, float dt)
        {
            EnsureQuad();
            Vector3 c = Shader.GetGlobalVector(CenterId);
            // the first surface over Pip, as a radius from the Grumble's centre: the cap takes its depth from it, so its
            // bands meet the dug walls' bands next to Pip (eased, so the strata on the cap never jump)
            float want = (refPos - c).magnitude + Mathf.Max(firstDepth, 0f);
            _surfR = _surfR < 0f ? want : Mathf.MoveTowards(_surfR, want, dt * 3f);
            // the fog starts a little past Pip, as the lens sees it
            _fogStart = (cam ? Vector3.Distance(cam.transform.position, pipChest) : 3f) + FogPast;
            _deep = deepAtPip;
            _live = !Off;
            // how long the cut has been open (the camera set _CutCam last frame), a frame counted as at most 1/30 s, so a
            // hitch as the cut opens can't skip the fade
            _openT = Shader.GetGlobalVector(CutCamId).w >= 0.01f ? _openT + Mathf.Min(dt, 0.034f) : 0f;
            Apply();
        }

        /// <summary>Out of a shift: the cap, the fog and the tail are off.</summary>
        public static void Idle()
        {
            _live = false; _surfR = -1f; _deep = 0f; _openT = 0f;
            Apply();
        }

        /// <summary>Hands the shader the current settings (Tick does; CutLab calls it after switching a variant).</summary>
        public static void Apply()
        {
            bool on = _live && Mode != 1;
            Shader.SetGlobalVector(RefId, new Vector4(Mathf.Max(_surfR, 0f), _live ? 1f : 0f, EdgeInk() ? 1f : 0f, Mode));
            float fade = Mathf.SmoothStep(0f, 1f, _openT / OpenFade);
            Shader.SetGlobalVector(LookId, new Vector4(Look.x * Mathf.Lerp(OpenFrom, 1f, fade), Look.y, Look.z, Look.w));
            bool deep = on && DeepOn;
            Shader.SetGlobalVector(FogId, new Vector4(_fogStart, FogLength, FogStrength, deep ? _deep : 0f));
            Shader.SetGlobalColor(FogColId, FogColor);
            Shader.SetGlobalVector(TailId, new Vector4(TailReach, deep ? TailGain : 0f, 0f, 0f));
        }

        static int _edgeLevel = -99;
        static bool _edge;
        /// <summary>The cap inks its own edge from the scene's depth, which must be ready before the opaque pass: true where
        /// the renderer runs SSAO (its prepass writes the depth texture first: the High tier). Checked when the quality
        /// level changes.</summary>
        static bool EdgeInk()
        {
            int level = QualitySettings.GetQualityLevel();
            if (level == _edgeLevel) return _edge;
            _edgeLevel = level;
            _edge = false;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                var list = urp.rendererDataList;
                for (int d = 0; d < list.Length; d++)
                {
                    if (list[d] == null) continue;
                    foreach (var f in list[d].rendererFeatures)
                        if (f != null && f.isActive && f.GetType().Name.Contains("ScreenSpaceAmbientOcclusion")) _edge = true;
                }
            }
            Debug.Log($"[SHATTERDAY] cutcap: quality level {level}, cap edge ink {(_edge ? "on (SSAO prepass)" : "off")}");
            return _edge;
        }

        /// <summary>The cap's quad: made once, at boot, so its shader is ready before the first cut (no first-use stall).
        /// It's always drawn and collapses to nothing in its vertex shader outside a cut.</summary>
        public static void EnsureQuad()
        {
            if (_quad || _quadFailed) return;
            var sh = Resources.Load<Shader>("Shaders/CutCap");
            if (sh == null || !sh.isSupported)
            {
                _quadFailed = true;
                Debug.Log("[SHATTERDAY] cutcap: no CutCap shader; a cut shows the rock's back faces as a plain dark band");
                return;
            }
            var mesh = new Mesh { name = "CutCap" };
            mesh.vertices = new Vector3[4];
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            var go = new GameObject("CutCap");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = new Material(sh) { name = "CutCap" };
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            mr.allowOcclusionWhenDynamic = false;
            _quad = mr;
        }
    }
}

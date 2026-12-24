using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shatterday.Visual;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Shatterday.EditorTools
{
    /// <summary>
    /// Headless project setup and builds. Run with
    ///   tools/unity-batch.sh -executeMethod Shatterday.EditorTools.CI.Setup
    ///   tools/unity-batch.sh -executeMethod Shatterday.EditorTools.CI.BuildLinux   (etc.)
    /// </summary>
    public static class CI
    {
        public const string Root = "Assets/Shatterday";
        public const string ScenePath = Root + "/Scenes/Bootstrap.unity";
        public const string MaterialsDir = Root + "/Materials";
        public const string RegistryPath = Root + "/Resources/AssetRegistry.asset";
        public const string Version = "1.0.0";

        public static void Log(string msg) => Debug.Log("[SHATTERDAY] " + msg);

        public static void Ping() => Log("compiled OK; unity " + Application.unityVersion);

        // ─────────────────────────── setup ───────────────────────────
        public static void Setup()
        {
            try
            {
                ConfigureTextures();
                BuildRegistry();
                BuildScene();
                ConfigurePlayer();
                AssetDatabase.SaveAssets();
                Log("setup complete");
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        static void ConfigureTextures()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root + "/Resources/UI", Root + "/Textures" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;
                bool changed = false;
                if (path.Contains("/Resources/UI/"))
                {
                    if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
                    if (ti.textureCompression != TextureImporterCompression.Uncompressed) { ti.textureCompression = TextureImporterCompression.Uncompressed; changed = true; }
                    if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
                    if (ti.maxTextureSize < 2048) { ti.maxTextureSize = 2048; changed = true; }
                }
                if (path.EndsWith("skybox_nebula.png"))
                {
                    if (ti.wrapModeU != TextureWrapMode.Repeat) { ti.wrapModeU = TextureWrapMode.Repeat; changed = true; }
                    if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
                    if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; changed = true; }
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                }
                if (path.EndsWith("soft_circle.png") || path.EndsWith("soft_line.png"))
                {
                    if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
                    ti.wrapMode = TextureWrapMode.Clamp;
                }
                if (changed) ti.SaveAndReimport();
            }
        }

        static Material MakeMat(string name, Shader shader, Action<Material> setup)
        {
            Directory.CreateDirectory(MaterialsDir);
            var path = $"{MaterialsDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            setup(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        public static void BuildRegistry()
        {
            var toon = Shader.Find("Shatterday/Toon");
            if (toon == null) throw new Exception("Shatterday/Toon shader missing or failed to compile");
            var reg = AssetDatabase.LoadAssetAtPath<AssetRegistry>(RegistryPath);
            if (reg == null)
            {
                reg = ScriptableObject.CreateInstance<AssetRegistry>();
                AssetDatabase.CreateAsset(reg, RegistryPath);
            }

            reg.toonBase = MakeMat("ToonBase", toon, m => { m.DisableKeyword("_VERTEX_COLOR"); m.SetFloat("_UseVertexColor", 0); });
            reg.toonVertex = MakeMat("ToonVertex", toon, m => { m.EnableKeyword("_VERTEX_COLOR"); m.SetFloat("_UseVertexColor", 1); m.SetFloat("_RimStrength", 0.22f); });
            reg.toonTransparent = MakeMat("ToonTransparent", toon, m =>
            {
                m.SetFloat("_Alpha", 0.35f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0);
                m.renderQueue = (int)RenderQueue.Transparent;
                m.SetOverrideTag("RenderType", "Transparent");
            });
            reg.particleVertex = MakeMat("ParticleVertex", toon, m => { m.EnableKeyword("_VERTEX_COLOR"); m.SetFloat("_UseVertexColor", 1); m.SetFloat("_VertexEmission", 3f); });
            var soft = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/soft_circle.png");
            var fx = Shader.Find("Shatterday/FX");
            var line = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/soft_line.png");
            reg.particleSoft = MakeMat("ParticleSoft", fx, m =>
            {
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (soft) m.SetTexture("_MainTex", soft);
                m.SetFloat("_Boost", 1f);
                m.renderQueue = (int)RenderQueue.Transparent;
            });
            reg.fxGlow = MakeMat("FxGlow", fx, m =>
            {
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.One);
                if (soft) m.SetTexture("_MainTex", soft);
                m.SetFloat("_Boost", 2.5f);
                m.renderQueue = (int)RenderQueue.Transparent + 10;
            });
            reg.fxLine = MakeMat("FxLine", fx, m =>
            {
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.One);
                if (line) m.SetTexture("_MainTex", line);
                m.SetFloat("_Boost", 3f);
                m.renderQueue = (int)RenderQueue.Transparent + 10;
            });
            var sky = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/skybox_nebula.png");
            var pano = Shader.Find("Skybox/Panoramic");
            if (pano != null)
                reg.skybox = MakeMat("Skybox", pano, m =>
                {
                    if (sky) m.SetTexture("_MainTex", sky);
                    m.SetFloat("_Mapping", 1); // latitude-longitude
                    m.SetFloat("_ImageType", 0);
                    m.SetFloat("_Exposure", 1.0f);
                    m.SetColor("_Tint", new Color(0.5f, 0.5f, 0.5f));
                });

            // models: every .glb under Models, keyed by file name without .unity/.glb
            reg.models.Clear();
            foreach (var path in Directory.GetFiles(Root + "/Models", "*.glb", SearchOption.AllDirectories).OrderBy(p => p))
            {
                var p = path.Replace('\\', '/');
                var name = Path.GetFileName(p);
                name = name.Substring(0, name.Length - 4);
                if (name.EndsWith(".unity")) name = name.Substring(0, name.Length - 6);
                if (name.EndsWith("_Collision")) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) { Debug.LogWarning("[SHATTERDAY] could not load model " + p); continue; }
                reg.models.Add(new AssetRegistry.Entry { name = name, prefab = go });
            }
            reg.textures.Clear();
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root + "/Textures" }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                reg.textures.Add(new AssetRegistry.TexEntry { name = Path.GetFileNameWithoutExtension(p), texture = AssetDatabase.LoadAssetAtPath<Texture2D>(p) });
            }
            EditorUtility.SetDirty(reg);
            AssetDatabase.SaveAssets();
            Log($"registry: {reg.models.Count} models, {reg.textures.Count} textures; " + string.Join(", ", reg.models.Select(m => m.name)));
            foreach (var e in reg.models)
            {
                var anim = e.prefab.GetComponentInChildren<Animation>();
                if (anim != null)
                {
                    var clips = new List<string>();
                    foreach (AnimationState st in anim) clips.Add(st.name);
                    if (clips.Count == 0) foreach (var c in AnimationUtility.GetAnimationClips(e.prefab)) clips.Add(c.name);
                    Log($"  {e.name}: clips [{string.Join(", ", clips)}]");
                }
            }
        }

        public static void BuildScene()
        {
            Directory.CreateDirectory(Root + "/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("GameRoot");
            go.AddComponent<Shatterday.Game.GameRoot>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Log("scene saved: " + ScenePath);
        }

        public static void ConfigurePlayer()
        {
            PlayerSettings.companyName = "Shatterday Team";
            PlayerSettings.productName = "SHATTERDAY";
            PlayerSettings.bundleVersion = Version;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "io.github.shatterday.game");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "io.github.shatterday.game");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "io.github.shatterday.game");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.runInBackground = true;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            try { PlayerSettings.SplashScreen.showUnityLogo = false; PlayerSettings.SplashScreen.show = false; } catch (Exception) { }
            PlayerSettings.SplashScreen.backgroundColor = new Color(0.1f, 0.07f, 0.17f);

            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/app_icon.png");
            if (icon != null)
            {
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            }

            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.bundleVersionCode = 1;
            EditorUserBuildSettings.buildAppBundle = false;
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            Log("player settings configured");
        }

        // ─────────────────────────── builds ───────────────────────────
        static string Out(string sub) => Path.GetFullPath(Path.Combine(Application.dataPath, "../../builds", sub));

        static void Build(BuildTarget target, string path, BuildOptions opts = BuildOptions.None)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PlayerSettings.bundleVersion = Version;
            if (target == BuildTarget.StandaloneOSX) MakeMacUniversal();
            var bpo = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = path,
                target = target,
                options = opts,
            };
            var report = BuildPipeline.BuildPlayer(bpo);
            var s = report.summary;
            Log($"build {target}: {s.result} size={s.totalSize / (1024 * 1024)}MB time={s.totalTime} errors={s.totalErrors} → {path}");
            if (s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        /// <summary>Apple Silicon + Intel in one .app. Set by reflection because the setting lives in the Mac support module's assembly.</summary>
        static void MakeMacUniversal()
        {
            var t = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.OSXStandalone.UserBuildSettings"))
                .FirstOrDefault(x => x != null);
            var prop = t?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (prop == null) { Log("mac: architecture setting not found, building the default"); return; }
            try
            {
                prop.SetValue(null, Enum.Parse(prop.PropertyType, "x64ARM64"));
                Log($"mac: architecture = {prop.GetValue(null)}");
            }
            catch (Exception e) { Log("mac: could not set universal architecture: " + e.Message); }
        }

        // Linux builds natively here, so it gets IL2CPP (no JIT stalls the first time a screen or tool is used,
        // faster code overall); Windows and macOS are cross-built from Linux, which only Mono can do.
        public static void BuildLinux()
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
            Build(BuildTarget.StandaloneLinux64, Out("linux/Shatterday.x86_64"));
        }
        public static void BuildWindows()
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            Build(BuildTarget.StandaloneWindows64, Out("windows/Shatterday.exe"));
        }
        public static void BuildMac()
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            Build(BuildTarget.StandaloneOSX, Out("macos/Shatterday.app"));
        }
        public static void BuildAndroid() => Build(BuildTarget.Android, Out("android/Shatterday.apk"));
        public static void BuildIOS() => Build(BuildTarget.iOS, Out("ios/xcode"));
        public static void SetupAndBuildLinux() { Setup(); BuildLinux(); }

        // ─────────────────────────── web ───────────────────────────
        /// <summary>
        /// The browser build (WebGL 2, one thread). Unity leaves the files uncompressed: tools/build-web.sh gzips them and
        /// the page (WebGLTemplates/Shatterday) unpacks them with the browser's own DecompressionStream, because
        /// GitHub Pages can't send Content-Encoding headers and Unity's own fallback unpacks in slow JavaScript.
        /// </summary>
        public static void BuildWeb() => BuildWebTo("web-raw", BuildOptions.None);
        /// <summary>Named wasm functions and the profiler, for finding what a frame is spent on.</summary>
        public static void BuildWebDev() => BuildWebTo("web-dev", BuildOptions.Development);

        static void BuildWebTo(string folder, BuildOptions opts)
        {
            bool dev = opts != BuildOptions.None;
            var web = NamedBuildTarget.WebGL;
            PlayerSettings.WebGL.template = "PROJECT:Shatterday";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.WebGL.dataCaching = false;      // the page streams the files itself; the HTTP cache keeps them
            PlayerSettings.WebGL.threadsSupport = false;   // needs cross-origin isolation headers, which Pages can't send
            PlayerSettings.WebGL.wasm2023 = true;          // SIMD, native exceptions, bulk memory (Chrome 91, Firefox 89, Safari 16.4)
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.powerPreference = WebGLPowerPreference.HighPerformance;
            PlayerSettings.WebGL.showDiagnostics = false;
            PlayerSettings.WebGL.initialMemorySize = 256;  // about what the hub needs: growing copies the whole heap
            PlayerSettings.SetIl2CppCodeGeneration(web, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
            PlayerSettings.SetManagedStrippingLevel(web, ManagedStrippingLevel.Medium);
            // (not RuntimeSpeedLTO: across files the optimiser sees that the engine declares CreateZStream one way and
            // defines it another, and compiles the call, every save's gzip, as a crash)
            SetWasmOptimization(dev ? "BuildTimes" : "RuntimeSpeed");
            // a development build names every shader variant it compiles, and when (Visual.ShaderWarmth)
            GraphicsSettings.logWhenShaderIsCompiled = dev;
            HoldAudio(false);      // a build that was killed half way
            HoldAudio(true);
            try { Build(BuildTarget.WebGL, Out(folder), opts); }
            finally { HoldAudio(false); GraphicsSettings.logWhenShaderIsCompiled = false; }
        }

        /// <summary>The page streams the music and the voices (27 MB) as they are needed, so they sit out of Resources,
        /// and out of the game's data, while the web build runs.</summary>
        static void HoldAudio(bool held)
        {
            const string In = Root + "/Resources/Audio", Away = Root + "/WebHeldAudio";
            foreach (var folder in new[] { "Music", "VO" })
            {
                string from = (held ? In : Away) + "/" + folder, to = (held ? Away : In) + "/" + folder;
                if (!AssetDatabase.IsValidFolder(from)) continue;
                if (held && !AssetDatabase.IsValidFolder(Away)) AssetDatabase.CreateFolder(Root, "WebHeldAudio");
                var err = AssetDatabase.MoveAsset(from, to);
                if (!string.IsNullOrEmpty(err)) throw new Exception("web: could not move " + from + ": " + err);
            }
            if (!held && AssetDatabase.IsValidFolder(Away)) AssetDatabase.DeleteAsset(Away);
            AssetDatabase.SaveAssets();
        }

        /// <summary>By reflection, like the Mac setting: it lives in the Web module's assembly, which may not be installed.</summary>
        static void SetWasmOptimization(string name)
        {
            var t = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.WebGL.UserBuildSettings"))
                .FirstOrDefault(x => x != null);
            var prop = t?.GetProperty("codeOptimization", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (prop == null) { Log("web: code optimisation setting not found, building the default"); return; }
            prop.SetValue(null, Enum.Parse(prop.PropertyType, name));
            Log($"web: code optimisation = {prop.GetValue(null)}");
        }
        public static void BuildLinuxDev() => Build(BuildTarget.StandaloneLinux64, Out("linux-dev/Shatterday.x86_64"), BuildOptions.Development);
    }
}

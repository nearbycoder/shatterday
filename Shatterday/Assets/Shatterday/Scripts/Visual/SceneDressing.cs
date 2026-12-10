using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shatterday.Visual
{
    /// <summary>Camera, sun, ambient, sky, post-processing, Hollyhock planet and the Turnip in orbit — all built in code.</summary>
    public static class SceneDressing
    {
        public static readonly Vector3 SunDir = new Vector3(-0.45f, -0.55f, -0.7f).normalized; // direction light travels
        public static readonly Vector3 TurnipDir = new Vector3(-0.55f, 0.55f, 0.62f).normalized;
        public const float TurnipDistance = 165f;

        public static Camera MakeCamera(Transform parent)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            go.transform.SetParent(parent, false);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 3000f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.08f, 0.05f, 0.14f);
            go.AddComponent<AudioListener>();
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = Application.isMobilePlatform ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.renderShadows = true;
            return cam;
        }

        public static Light MakeLights(Transform parent)
        {
            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(parent, false);
            sunGo.transform.rotation = Quaternion.LookRotation(SunDir);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.93f, 0.82f);
            sun.intensity = 1.55f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            sun.shadowBias = 0.05f;
            sun.shadowNormalBias = 0.4f;
            RenderSettings.sun = sun;

            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(parent, false);
            fillGo.transform.rotation = Quaternion.LookRotation(-SunDir + Vector3.up * 0.3f);
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.55f, 0.6f, 1f);
            fill.intensity = 0.32f;
            fill.shadows = LightShadows.None;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.46f, 0.42f, 0.66f);
            RenderSettings.ambientEquatorColor = new Color(0.32f, 0.27f, 0.45f);
            RenderSettings.ambientGroundColor = new Color(0.17f, 0.13f, 0.26f);
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(0.3f, 0.27f, 0.44f));
            sh.AddDirectionalLight(Vector3.up, new Color(0.25f, 0.22f, 0.35f), 0.6f);
            sh.AddDirectionalLight(-SunDir, new Color(0.35f, 0.3f, 0.25f), 0.4f);
            RenderSettings.ambientProbe = sh;
            RenderSettings.fog = false;

            var sky = AssetRegistry.Instance.skybox;
            if (sky != null) RenderSettings.skybox = sky;
            return sun;
        }

        public static Volume MakePost(Transform parent)
        {
            var go = new GameObject("PostFX");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 1;
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.9f);
            bloom.scatter.Override(0.65f);
            var tone = p.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            var ca = p.Add<ColorAdjustments>(true);
            ca.saturation.Override(12f);
            ca.contrast.Override(8f);
            ca.postExposure.Override(0.1f);
            var vig = p.Add<Vignette>(true);
            vig.intensity.Override(0.22f);
            vig.smoothness.Override(0.5f);
            v.sharedProfile = p;
            return v;
        }

        /// <summary>Hollyhock, the garden planet the Grumble is falling toward — big and friendly in the sky.</summary>
        public static Transform MakePlanet(Transform parent)
        {
            var root = new GameObject("Hollyhock").transform;
            root.SetParent(parent, false);
            root.position = new Vector3(0.35f, -0.42f, 0.84f).normalized * 1500f;
            var planet = Placeholders.Prim(PrimitiveType.Sphere, root, Vector3.zero, Vector3.one * 760f, Mats.Toon(new Color(0.32f, 0.72f, 0.58f), new Color(0.05f, 0.12f, 0.1f)));
            planet.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            // a few pastel "continents" so it reads as a garden world
            var rng = new System.Random(7);
            for (int i = 0; i < 9; i++)
            {
                var d = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized;
                var c = i % 3 == 0 ? new Color(0.98f, 0.85f, 0.55f) : i % 3 == 1 ? new Color(0.55f, 0.85f, 0.45f) : new Color(0.95f, 0.65f, 0.75f);
                var blob = Placeholders.Prim(PrimitiveType.Sphere, root, d * 340f, new Vector3(260f, 120f, 260f) * (0.6f + (float)rng.NextDouble() * 0.6f), Mats.Toon(c, c * 0.1f));
                blob.transform.rotation = Quaternion.FromToRotation(Vector3.up, d);
                blob.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            var atmo = Placeholders.Prim(PrimitiveType.Sphere, root, Vector3.zero, Vector3.one * 800f, Mats.Toon(new Color(0.6f, 0.85f, 1f), new Color(0.3f, 0.5f, 0.8f), 0.22f));
            atmo.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return root;
        }

        public static Transform MakeTurnip(Transform parent, Vector3 asteroidCenter)
        {
            var root = new GameObject("TurnipStation").transform;
            root.SetParent(parent, false);
            root.position = asteroidCenter + TurnipDir * TurnipDistance;
            root.rotation = Quaternion.LookRotation(-TurnipDir, Vector3.up);
            var model = Mats.Spawn("TurnipExterior", root);
            if (model != null)
            {
                PipVisual.FitHeight(model.transform, 34f);
                model.transform.localPosition -= Vector3.up * 17f;
            }
            else
            {
                Placeholders.Prim(PrimitiveType.Sphere, root, Vector3.zero, new Vector3(22, 20, 22), Mats.Toon(new Color(0.93f, 0.88f, 0.95f)));
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0, 6, 0), new Vector3(20, 10, 20), Mats.Toon(new Color(0.62f, 0.35f, 0.72f)));
                for (int i = 0; i < 4; i++)
                    Placeholders.Prim(PrimitiveType.Capsule, root, new Vector3(Mathf.Cos(i * 1.57f) * 3f, 15f, Mathf.Sin(i * 1.57f) * 3f), new Vector3(3f, 9f, 1.2f), Mats.Toon(Placeholders.Leaf), new Vector3(Mathf.Sin(i * 1.57f) * 25f, 0, Mathf.Cos(i * 1.57f) * -25f));
            }
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            return root;
        }
    }
}

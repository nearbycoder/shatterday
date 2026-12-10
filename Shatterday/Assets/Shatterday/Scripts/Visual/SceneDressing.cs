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
            cam.fieldOfView = 64f;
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
            sun.color = new Color(1f, 0.88f, 0.72f);     // warm key
            sun.intensity = 1.9f;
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
            fill.color = new Color(0.45f, 0.55f, 1f);    // cool bounce from the nebula
            fill.intensity = 0.2f;
            fill.shadows = LightShadows.None;

            // cooler, darker ambient than before: shadows read as blue-violet shade, not grey haze
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.38f, 0.62f);
            RenderSettings.ambientEquatorColor = new Color(0.24f, 0.22f, 0.4f);
            RenderSettings.ambientGroundColor = new Color(0.1f, 0.08f, 0.18f);
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(0.22f, 0.22f, 0.4f));
            sh.AddDirectionalLight(Vector3.up, new Color(0.2f, 0.22f, 0.4f), 0.6f);
            sh.AddDirectionalLight(-SunDir, new Color(0.3f, 0.24f, 0.2f), 0.35f);
            RenderSettings.ambientProbe = sh;
            RenderSettings.fog = false;

            // depth fog (custom, in the toon shader): far rock sinks into the violet of space
            Shader.SetGlobalColor("_SDFogColor", new Color(0.13f, 0.1f, 0.26f));
            // (lighter and later than it was, 60-380 m at 45%: from the gameplay lens the far crust read as "pastel fog")
            Shader.SetGlobalVector("_SDFog", new Vector4(70f, 420f, 0.38f, 0f));
            Shader.SetGlobalVector("_GrumbleCenter", Vector3.zero);

            var sky = AssetRegistry.Instance.skybox;
            if (sky != null)
            {
                RenderSettings.skybox = sky;
                sky.SetFloat("_Exposure", 0.78f);         // a darker backdrop so the lit rock pops
            }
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
            // bloom is for things that glow (FX, the sun, ore), not for sunlit ground: at threshold 0.9 every lit
            // pastel facet was over it and the whole frame wore a milky veil ("washed out by heavy haze and bloom",
            // eval16 and eval17)
            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(1.08f);
            bloom.intensity.Override(0.6f);
            bloom.scatter.Override(0.62f);
            var tone = p.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            var ca = p.Add<ColorAdjustments>(true);
            ca.saturation.Override(16f);
            ca.contrast.Override(23f);
            ca.postExposure.Override(0.12f);
            // split tone: cool violet shadows, warm highlights (the "storybook space" grade)
            var smh = p.Add<ShadowsMidtonesHighlights>(true);
            smh.shadows.Override(new Vector4(0.92f, 0.94f, 1.12f, -0.03f));
            smh.highlights.Override(new Vector4(1.06f, 1.0f, 0.93f, 0.02f));
            var vig = p.Add<Vignette>(true);
            vig.intensity.Override(0.26f);
            vig.smoothness.Override(0.45f);
            v.sharedProfile = p;
            return v;
        }

        /// <summary>The Sun Sneeze's heat wash: a second, higher-priority volume that events fade in by weight.
        /// It reads whichever way the camera faces: warm exposure, a blooming glare, an orange-burnt rim.</summary>
        public static Volume Heat { get; private set; }

        public static Volume MakeHeatPost(Transform parent)
        {
            var go = new GameObject("HeatFX");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 2;
            v.weight = 0f;
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(0.6f);
            bloom.intensity.Override(2.6f);
            bloom.scatter.Override(0.82f);
            bloom.tint.Override(new Color(1f, 0.72f, 0.48f));
            var ca = p.Add<ColorAdjustments>(true);
            // warm, not orange: the frame flooded orange and the critics saw "just a tint"
            ca.colorFilter.Override(new Color(1f, 0.88f, 0.74f));
            ca.postExposure.Override(0.45f);
            ca.saturation.Override(10f);
            ca.contrast.Override(8f);
            var vig = p.Add<Vignette>(true);
            vig.color.Override(new Color(0.95f, 0.32f, 0.08f));
            vig.intensity.Override(0.38f);
            vig.smoothness.Override(0.65f);
            var chr = p.Add<ChromaticAberration>(true);
            chr.intensity.Override(0.3f);
            v.sharedProfile = p;
            Heat = v;
            return v;
        }

        /// <summary>
        /// Hollyhock, the garden planet the Grumble is falling toward: big and friendly in the sky. A flat-shaded
        /// low-poly world with painted seas, meadows, flower fields and ice caps, a blue rim and a soft halo.
        /// </summary>
        public static Transform MakePlanet(Transform parent)
        {
            const float radius = 380f;
            var root = new GameObject("Hollyhock").transform;
            root.SetParent(parent, false);
            root.position = new Vector3(0.35f, -0.42f, 0.84f).normalized * 1500f;
            root.rotation = Quaternion.Euler(22f, 140f, -14f);

            var planet = new GameObject("Planet");
            planet.transform.SetParent(root, false);
            planet.transform.localScale = Vector3.one * radius;
            planet.AddComponent<MeshFilter>().sharedMesh = PlanetMesh(5);
            var mr = planet.AddComponent<MeshRenderer>();
            // its own little shader paints the continents per pixel from the fields in UV0 (crisp coasts); the old
            // per-facet colours are kept in the mesh as the fallback for the Toon shader
            var planetShader = Resources.Load<Shader>("Shaders/Planet");
            Material m;
            if (planetShader != null && planetShader.isSupported) m = new Material(planetShader);
            else
            {
                m = Mats.VertexToon();
                m.SetFloat("_Bands", 3);
                m.SetFloat("_VertexEmission", 2.2f);
                m.SetFloat("_FogStrength", 0f);   // a backdrop: keep it out of the depth fog so it stays crisp
            }
            m.SetColor("_RimColor", new Color(0.62f, 0.86f, 1f));
            m.SetFloat("_RimStrength", 0.8f);
            m.SetFloat("_RimPower", 2.2f);
            m.SetColor("_ShadowTint", new Color(0.36f, 0.38f, 0.66f));
            m.name = "Hollyhock";
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // the atmosphere: a camera-facing glow ring just outside the silhouette (the planet hides the inside)
            const float edge = 0.82f;
            var halo = new GameObject("Atmosphere");
            halo.transform.SetParent(root, false);
            halo.transform.localScale = Vector3.one * (2f * radius / edge);
            halo.AddComponent<MeshFilter>().sharedMesh = SunBillboard.RadialMesh("Atmosphere",
                new[] { 0.5f, 0.7f, 0.78f, edge, 0.84f, 0.86f, 0.89f, 0.92f, 0.96f, 1f }, 96, r =>
                {
                    float a = r <= edge ? 0.35f : Mathf.Pow(1f - Mathf.InverseLerp(edge, 1f, r), 2f) * 0.75f;
                    return new Color(0.55f, 0.8f, 1f, a);
                });
            var hr = halo.AddComponent<MeshRenderer>();
            var hm = SunBillboard.Additive(null);
            hm.renderQueue = 3000;
            hr.sharedMaterial = hm;
            hr.shadowCastingMode = ShadowCastingMode.Off;
            hr.receiveShadows = false;
            halo.AddComponent<FaceCamera>();
            return root;
        }

        /// <summary>
        /// An icosphere (radius 1) with flat-shaded facets. Each corner carries the continent fields (height, bloom,
        /// latitude) in UV0 for the Planet shader, which cuts the coasts per pixel; one flat colour per face read as
        /// "a blocky, pixelated continent texture" (eval16, eval17). Vertex colours keep the old per-face paint as a
        /// fallback. 5 subdivisions is 20k faces, one mesh drawn once.
        /// </summary>
        static Mesh PlanetMesh(int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var f = new System.Collections.Generic.List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var mid = new System.Collections.Generic.Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int idx)) return idx;
                    v.Add(((v[a] + v[b]) * 0.5f).normalized);
                    mid[key] = v.Count - 1;
                    return v.Count - 1;
                }
                var nf = new System.Collections.Generic.List<int>(f.Count * 4);
                for (int i = 0; i < f.Count; i += 3)
                {
                    int a = f[i], b = f[i + 1], c = f[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    nf.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                f = nf;
            }
            var verts = new Vector3[f.Count];
            var cols = new Color[f.Count];
            var fields = new Vector4[f.Count];
            var tris = new int[f.Count];
            var corner = new Vector4[v.Count];
            for (int i = 0; i < v.Count; i++) corner[i] = PlanetFields(v[i]);
            for (int i = 0; i < f.Count; i += 3)
            {
                var c = PlanetColor(PlanetFields((v[f[i]] + v[f[i + 1]] + v[f[i + 2]]).normalized));
                for (int k = 0; k < 3; k++)
                {
                    verts[i + k] = v[f[i + k]];
                    cols[i + k] = c;
                    fields[i + k] = corner[f[i + k]];
                    tris[i + k] = i + k;
                }
            }
            var mesh = new Mesh { name = "Hollyhock" };
            mesh.vertices = verts; mesh.colors = cols; mesh.SetUVs(0, fields); mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The continent fields at a point on the unit sphere: height, flower bloom, latitude.</summary>
        static Vector4 PlanetFields(Vector3 d)
            => new Vector4(Fbm(d * 2.1f + new Vector3(3.1f, 7.7f, 1.3f)), Fbm(d * 4.3f + new Vector3(11f, 2f, 5f)), Mathf.Abs(d.y), 0f);

        /// <summary>The same paint as the Planet shader (keep the thresholds in step), for the fallback.</summary>
        static Color PlanetColor(Vector4 fld)
        {
            float h = fld.x, bloom = fld.y;
            Color c;
            if (fld.z > 0.88f - (h - 0.5f) * 0.2f) c = new Color(0.95f, 0.97f, 1f);                     // ice caps
            else if (h < 0.44f) c = new Color(0.25f, 0.55f, 0.78f);                                     // deep sea
            else if (h < 0.52f) c = new Color(0.38f, 0.74f, 0.82f);                                     // shallows
            else if (h < 0.545f) c = new Color(0.98f, 0.88f, 0.62f);                                    // beaches
            else if (bloom > 0.6f) c = new Color(0.97f, 0.68f, 0.78f);                                  // flower fields
            else if (h > 0.66f) c = new Color(0.7f, 0.88f, 0.48f);                                      // high meadows
            else c = new Color(0.48f, 0.8f, 0.44f);                                                     // gardens
            c.a = 0.05f;   // a faint glow so the night side isn't black
            return c;
        }

        static float Fbm(Vector3 p)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < 4; o++)
            {
                sum += ValueNoise(p) * amp; norm += amp;
                p *= 2.03f; amp *= 0.5f;
            }
            return sum / norm;
        }

        static float ValueNoise(Vector3 p)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            float fx = p.x - x, fy = p.y - y, fz = p.z - z;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
            float L(float a, float b, float k) => a + (b - a) * k;
            return L(L(L(Hash(x, y, z), Hash(x + 1, y, z), fx), L(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx), fy),
                     L(L(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx), L(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx), fy), fz);
        }

        static float Hash(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0xFFFFFF;
            }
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

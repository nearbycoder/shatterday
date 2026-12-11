using System;
using System.Collections;
using System.IO;
using Shatterday.Game;
using Shatterday.Visual;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// Renders the dialogue portraits from the real in-game models, so a portrait can never drift from the character
    /// on screen. Each portrait is supersampled 3× and cut to a soft circle.
    ///   Shatterday.x86_64 -batchmode -shatterday-portraits &lt;outDir&gt;
    /// Writes portrait_grumble.png (the live asteroid face from the title world), portrait_pip.png and
    /// portrait_mossby.png. Copy the ones you want into Resources/UI.
    /// </summary>
    public class PortraitShots : MonoBehaviour
    {
        const int Out = 256, Super = 3;
        string _out;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-portraits");
            if (i < 0) return;
            var go = new GameObject("PortraitShots");
            DontDestroyOnLoad(go);
            go.AddComponent<PortraitShots>()._out = i + 1 < args.Length ? args[i + 1] : "portraits";
        }

        static void Log(string m) => Debug.Log("[SHATTERDAY] portraits: " + m);

        IEnumerator Start()
        {
            Directory.CreateDirectory(_out);
            while (GameRoot.I == null || GameRoot.I.World == null || !GameRoot.I.World.IsReady) yield return null;
            yield return Wait(2f);
            var game = GameRoot.I;
            yield return Grumble(game, Path.Combine(_out, "portrait_grumble.png"));
            yield return Pebble(Path.Combine(_out, "portrait_pebble.png"));

            // ── characters: posed alone far from the asteroid, lit three-quarter by the real sun ──
            yield return Character("Pip", "portrait_pip.png", new Color(0.16f, 0.27f, 0.33f), 0.46f, 0.3f);
            yield return Character("Mossby", "portrait_mossby.png", new Color(0.33f, 0.3f, 0.24f), 0.5f, -0.08f);

            Log("done");
            Application.Quit(0);
        }

        /// <summary>
        /// The Big Grumble's portrait (pass 85): the live carved face, glowering, in a studio shot that sits beside
        /// Clover's painted one. The rock is drawn in one clean toon colour (the terrain's stains, grit and strata read
        /// as "a muddy, noisy render", eval18), lit from the upper left on Clover's teal backdrop, three-quarter on.
        /// Writes <paramref name="path"/>.
        /// </summary>
        public static IEnumerator Grumble(GameRoot game, string path)
        {
            var w = game.World;
            var face = game.Face;
            // settle the expression on the resting glower and re-seat the face on this rock
            if (face) face.Reproject();
            for (int i = 0; i < 3; i++) yield return null;
            // the rock in one clean colour: the warm peach the hub sees, with a soft lilac shade (the first try in the
            // material's own mauve under the game's warm sun came out "dark and brown")
            // Two soft bands close in tone: the voxel facets flicker across three hard bands, and that grain is the
            // "noisy" of eval18. The face's ink, eyes and gems carry the picture.
            var clean = new Material(Mats.Toon(new Color(0.95f, 0.76f, 0.64f))) { name = "Portrait Rock" };
            clean.SetFloat("_OutlineWidth", 0f);
            clean.SetFloat("_Bands", 2f);
            clean.SetFloat("_RimStrength", 0.3f);
            if (clean.HasProperty("_ShadowTint")) clean.SetColor("_ShadowTint", new Color(0.86f, 0.76f, 0.88f));
            var swapped = new System.Collections.Generic.List<(Renderer r, Material m)>();
            foreach (var r in w.GetComponentsInChildren<MeshRenderer>())
                if (r.name.StartsWith("Chunk_")) { swapped.Add((r, r.sharedMaterial)); r.sharedMaterial = clean; }
            // a soft, near-white key light from the upper left of the picture, like Clover's studio light
            var sun = RenderSettings.sun;
            Quaternion sun0 = sun ? sun.transform.rotation : Quaternion.identity;
            Color sunC = sun ? sun.color : Color.white; float sunI = sun ? sun.intensity : 1f;
            if (sun) { sun.color = new Color(1f, 0.94f, 0.86f); sun.intensity = 1.45f; }
            var basis = Quaternion.LookRotation(GrumbleFace.FaceDir, Vector3.up);
            var aim = GrumbleSculpt.Dir(-3f, 6f);
            var surf = w.SurfacePoint(aim);
            var view = basis * Quaternion.Euler(-7f, -13f, 0f) * Vector3.forward;   // three-quarter, a touch from above
            var camPos = surf + view * 134f;   // (a rim of Clover's backdrop round the head, so it reads as a head)
            if (sun) sun.transform.rotation = Quaternion.LookRotation(-(basis * Quaternion.Euler(-38f, 42f, 0f) * Vector3.forward), Vector3.up);
            yield return Render(game.Cam, camPos, surf + Vector3.up * 3f, 36f, new Color(0.22f, 0.33f, 0.37f), path, 300f);
            if (sun) { sun.transform.rotation = sun0; sun.color = sunC; sun.intensity = sunI; }
            foreach (var (r, mm) in swapped) if (r) r.sharedMaterial = mm;
            Destroy(clean);
        }

        /// <summary>
        /// The ending card's portrait (pass 96): the happy pebble the Grumble shrinks to, grinning, on a warm festival
        /// backdrop. The card used to show the Grumble's glowering portrait beside "a tiny, happy one" (eval19).
        /// </summary>
        public static IEnumerator Pebble(string path)
        {
            var sun = RenderSettings.sun ? RenderSettings.sun.transform.forward : new Vector3(-0.4f, -0.6f, 0.7f);
            var lit = Vector3.ProjectOnPlane(-sun, Vector3.up).normalized;
            var pos = -lit * 4200f + Vector3.up * 320f;
            var holder = new GameObject("PebblePortrait").transform;
            var peb = Finale.HappyPebble(holder);
            // its face looks down -Z: turn it a little off the sun line, three-quarter on
            var toCam = (Quaternion.AngleAxis(-24f, Vector3.up) * lit).normalized;
            holder.SetPositionAndRotation(pos, Quaternion.LookRotation(-toCam, Vector3.up) * Quaternion.Euler(4f, 0f, -5f));
            holder.localScale = Vector3.one * 2f;
            yield return null;
            var look = pos + Vector3.up * 0.12f;
            float fov = 30f, dist = 1.45f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            yield return Render(GameRoot.I.Cam, look + toCam * dist + Vector3.up * 0.35f, look, fov, new Color(0.42f, 0.27f, 0.36f), path);
            Destroy(holder.gameObject);
        }

        IEnumerator Character(string model, string file, Color bg, float frame, float raise)
        {
            var sun = RenderSettings.sun ? RenderSettings.sun.transform.forward : new Vector3(-0.4f, -0.6f, 0.7f);
            var lit = Vector3.ProjectOnPlane(-sun, Vector3.up).normalized;
            var d = (Quaternion.AngleAxis(-32f, Vector3.up) * lit).normalized;   // camera a little off the sun line
            var pos = -d * 4000f + Vector3.up * 300f;
            var go = Mats.Spawn(model);
            if (go == null) { Log("missing " + model); yield break; }
            go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(d, Vector3.up));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.Update(0f);
            // Pip in the clear visor glass the game uses (Mats.Spawn alone gives the milky 25% shell that hid the face)
            if (model == "Pip") PipVisual.HeroMaterials(go.transform);
            yield return null;
            var b = new Bounds(pos, Vector3.zero); bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            float h = b.size.y;
            var head = new Vector3(b.center.x, b.max.y - h * (frame * 0.5f + raise), b.center.z);
            float fov = 30f;
            float dist = h * frame * 0.5f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.15f;
            var camPos = head + d * dist + Vector3.up * h * 0.04f;
            yield return Render(GameRoot.I.Cam, camPos, head, fov, bg, Path.Combine(_out, file));
            Destroy(go);
        }

        static IEnumerator Render(Camera cam, Vector3 pos, Vector3 look, float fov, Color? bg, string file, float farClip = 0f)
        {
            yield return new WaitForEndOfFrame();
            int size = Out * Super;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            var p0 = cam.transform.position; var r0 = cam.transform.rotation; float f0 = cam.fieldOfView;
            var cf = cam.clearFlags; var bc = cam.backgroundColor; var tt = cam.targetTexture; float far = cam.farClipPlane;
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            cam.fieldOfView = fov;
            // (a studio shot clips the sky's far props: the planet and the sun's billboard sat behind the crown)
            cam.farClipPlane = farClip > 0f ? farClip : Mathf.Max(far, 6000f);
            if (bg.HasValue) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = bg.Value; }
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = tt;
            cam.transform.SetPositionAndRotation(p0, r0); cam.fieldOfView = f0; cam.clearFlags = cf; cam.backgroundColor = bc; cam.farClipPlane = far;

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var big = new Texture2D(size, size, TextureFormat.RGBA32, false);
            big.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            big.Apply();
            RenderTexture.active = prev;
            rt.Release(); Destroy(rt);

            // box-filter down, darken toward the rim (a soft vignette), cut to a circle with a 1.5 px feather
            var src = big.GetPixels32();
            var dst = new Color32[Out * Out];
            float c = (Out - 1) * 0.5f, rad = Out * 0.5f - 1f;
            for (int y = 0; y < Out; y++)
            for (int x = 0; x < Out; x++)
            {
                int sr = 0, sg = 0, sb = 0;
                for (int j = 0; j < Super; j++)
                for (int i = 0; i < Super; i++)
                {
                    var px = src[(y * Super + j) * size + x * Super + i];
                    sr += px.r; sg += px.g; sb += px.b;
                }
                int n = Super * Super;
                float dx = x - c, dy = y - c, dd = Mathf.Sqrt(dx * dx + dy * dy);
                float vig = Mathf.Lerp(1f, 0.72f, Mathf.SmoothStep(0.55f, 1f, dd / rad));
                float a = Mathf.Clamp01(rad - dd + 0.5f);
                dst[y * Out + x] = new Color32((byte)(sr / n * vig), (byte)(sg / n * vig), (byte)(sb / n * vig), (byte)(a * 255));
            }
            var tex = new Texture2D(Out, Out, TextureFormat.RGBA32, false);
            tex.SetPixels32(dst);
            tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Destroy(tex); Destroy(big);
            Log("wrote " + file);
        }

        static IEnumerator Wait(float s)
        {
            float end = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < end) yield return null;
        }
    }
}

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
            // ── the Big Grumble: the live face (eyes, brows, smug mouth, crystal crown) against the real sky ──
            var w = game.World;
            float R = 56f;
            var up = Vector3.up;
            var aim = Quaternion.AngleAxis(-21f, Vector3.Cross(up, GrumbleFace.FaceDir).normalized) * GrumbleFace.FaceDir; // eyes, brows and crown
            var surf = w.SurfacePoint(aim);
            var camPos = surf + aim * 68f + Vector3.Cross(aim, up).normalized * -8f;
            yield return Render(game.Cam, camPos, surf + up * 2f, 44f, null, "portrait_grumble.png");

            // ── characters: posed alone far from the asteroid, lit three-quarter by the real sun ──
            yield return Character("Pip", "portrait_pip.png", new Color(0.16f, 0.27f, 0.33f), 0.46f, 0.3f);
            yield return Character("Mossby", "portrait_mossby.png", new Color(0.33f, 0.3f, 0.24f), 0.5f, -0.08f);

            Log("done");
            Application.Quit(0);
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
            yield return Render(GameRoot.I.Cam, camPos, head, fov, bg, file);
            Destroy(go);
        }

        IEnumerator Render(Camera cam, Vector3 pos, Vector3 look, float fov, Color? bg, string file)
        {
            yield return new WaitForEndOfFrame();
            int size = Out * Super;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            var p0 = cam.transform.position; var r0 = cam.transform.rotation; float f0 = cam.fieldOfView;
            var cf = cam.clearFlags; var bc = cam.backgroundColor; var tt = cam.targetTexture; float far = cam.farClipPlane;
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            cam.fieldOfView = fov;
            cam.farClipPlane = Mathf.Max(far, 6000f);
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
            File.WriteAllBytes(Path.Combine(_out, file), tex.EncodeToPNG());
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

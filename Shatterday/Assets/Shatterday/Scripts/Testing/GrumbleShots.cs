using System;
using System.Collections;
using System.IO;
using Shatterday.Game;
using Shatterday.UI;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// A quick look at the Big Grumble's progress and face without the whole tour (pass 85). Launch the player with
    ///   -batchmode -shatterday-grumble &lt;outDir&gt; [-grumble-cracks 1,2,3,5,8]
    /// It starts a classic game (seed 4242), shoots the hub, the face close up and from the surface, writes the
    /// Grumble's portrait, then digs each day at the bot's landing site until the next crack count in the list is
    /// earned, and shoots the shift report, the morning's crack beat and the settled hub for each.
    /// </summary>
    public class GrumbleShots : MonoBehaviour
    {
        string _out;
        int[] _cracks = { 1, 2, 3, 5, 8 };
        RenderTexture _camRT, _uiRT;
        const int W = 1600, H = 900;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-grumble");
            if (i < 0) return;
            var go = new GameObject("GrumbleShots");
            DontDestroyOnLoad(go);
            var g = go.AddComponent<GrumbleShots>();
            g._out = i + 1 < args.Length ? args[i + 1] : "grumble";
            int c = Array.IndexOf(args, "-grumble-cracks");
            if (c >= 0 && c + 1 < args.Length) g._cracks = Array.ConvertAll(args[c + 1].Split(','), int.Parse);
        }

        static void Log(string m) => Debug.Log("[SHATTERDAY] grumble: " + m);

        IEnumerator Start()
        {
            Directory.CreateDirectory(_out);
            _camRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            _uiRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            while (GameRoot.I == null || UIRoot.Instance == null || GameRoot.I.Current == GameRoot.Mode.Boot) yield return null;
            var game = GameRoot.I;
            game.Slot = 70 + System.Diagnostics.Process.GetCurrentProcess().Id % 10;
            var ps = UIRoot.Instance.Doc.panelSettings;
            ps.targetTexture = _uiRT;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0, 0, 0, 0);
            float t0 = Time.realtimeSinceStartup;

            yield return Wait(1.5f);
            yield return Shot("g_title");
            game.NewGame("classic", 4242);
            yield return Wait(1.5f);
            Log($"new game: volume {game.Session.S.initialVolume:N0} m³, sculpted {game.Session.S.faceSculpted}");
            yield return Shot("g00_hub");
            yield return Faces(game, "g00");
            yield return PortraitShots.Grumble(game, Path.Combine(_out, "portrait_grumble.png"));

            var S = game.Session;
            var th = GrumbleCracks.Thresholds;
            bool first = true;
            foreach (int target in _cracks)
            {
                if (target < 1 || target > th.Length) continue;
                int site = S.AutoSite();
                game.Launch(site);
                while (game.Shift.State != ShiftController.Phase.Playing) yield return null;
                yield return Wait(0.6f);
                if (first) { yield return LookBack(game, "g00"); first = false; }
                float goal = th[target - 1] + 0.00002f;
                int n = Dig(game, site, goal);
                Log($"day {S.S.day} at site {site}: {n} digs, destroyed {S.Destroyed01 * 100f:0.0000}% (crack {GrumbleCracks.StageFor(S.Destroyed01)})");
                yield return Wait(0.3f);
                game.Shift.ForceBoard();
                float tw = Time.realtimeSinceStartup;
                while (game.Current != GameRoot.Mode.Summary && Time.realtimeSinceStartup - tw < 30f) yield return null;
                yield return Wait(1.3f);
                string tag = $"g{target:00}";
                yield return Shot(tag + "_report");
                game.AfterSummary();
                yield return Wait(1.5f);
                yield return Shot(tag + "_beat");
                yield return Wait(4.5f);
                yield return Shot(tag + "_hub");
                if (target >= 3) yield return Faces(game, tag);
            }
            Log($"done in {Time.realtimeSinceStartup - t0:0.0}s; bites {S.S.bites}, spots {S.S.digSpots.Count}");
            Core.SaveSystem.Delete(game.Slot);
            Application.Quit(0);
        }

        /// <summary>Digs pits and tunnels around the day's pad, the way a shift does, until the Grumble is
        /// <paramref name="goal"/> dug away. Returns how many digs it took.</summary>
        static int Dig(GameRoot game, int site, float goal)
        {
            var w = game.World; var S = game.Session;
            var pad = game.Shift.PadPos; var up = game.Shift.PadUp;
            var rng = new System.Random(77 + S.S.day * 13);
            float Rn(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var res = new DigResult();
            int n = 0;
            var tA = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var tB = Vector3.Cross(up, tA);
            // a few dig spots around the pad, each a pit that turns into a tunnel
            Vector3 at = default; float depth = 0f; Vector3 heading = tA;
            while (S.Destroyed01 < goal && n < 4000)
            {
                if (n % 40 == 0)
                {
                    float a = Rn(0f, Mathf.PI * 2f), d = Rn(7f, 16f);
                    var p = pad + (tA * Mathf.Cos(a) + tB * Mathf.Sin(a)) * d;
                    at = w.SurfacePoint((p - w.Center).normalized);
                    depth = 0f;
                    heading = (tA * Mathf.Cos(a) + tB * Mathf.Sin(a)).normalized;
                }
                float r = goal > 0.01f ? 3.2f : 2.1f;
                var c = at - up * depth;
                res.Clear();
                w.DigSphere(c, r, 255f * 3f, 9, res, false);
                if (depth < 9f) depth += r * 0.55f; else at += heading * r * 0.6f;
                heading = (heading + tA * Rn(-0.3f, 0.3f) + tB * Rn(-0.3f, 0.3f)).normalized;
                S.S.remainingVolume = w.RemainingVolume;
                n++;
            }
            return n;
        }

        /// <summary>The face close up from the tour's angle (11_grumble_face), and straight on.</summary>
        IEnumerator Faces(GameRoot game, string tag)
        {
            game.HubCam.enabled = false;
            bool dio = game.Diorama.gameObject.activeSelf, tur = game.Turnip.gameObject.activeSelf;
            game.Diorama.gameObject.SetActive(false);
            game.Turnip.gameObject.SetActive(true);
            var c = game.World.Center;
            var p = c + GrumbleFace.FaceDir * 125f + Vector3.right * 20f;
            game.Cam.transform.SetPositionAndRotation(p, Quaternion.LookRotation(c + Vector3.up * 8f - p, Vector3.up));
            yield return Wait(0.8f);
            yield return Shot(tag + "_face");
            var flat = Vector3.ProjectOnPlane(GrumbleFace.FaceDir, Vector3.up).normalized;
            p = c + flat * 108f + Vector3.up * 14f;
            game.Cam.transform.SetPositionAndRotation(p, Quaternion.LookRotation(c + Vector3.up * 10f - p, Vector3.up));
            yield return Wait(0.3f);
            yield return Shot(tag + "_front");
            // from the side, low: the brow ridges and the jutting lip in profile
            p = c + Quaternion.AngleAxis(-62f, Vector3.up) * flat * 112f + Vector3.up * 18f;
            game.Cam.transform.SetPositionAndRotation(p, Quaternion.LookRotation(c + GrumbleFace.FaceDir * 40f - p, Vector3.up));
            yield return Wait(0.3f);
            yield return Shot(tag + "_side");
            game.Diorama.gameObject.SetActive(dio);
            game.Turnip.gameObject.SetActive(tur);
            game.HubCam.enabled = true;
        }

        /// <summary>From the surface just below the Nose Ridge pad, looking up the face (the tour's 08_look_back).</summary>
        IEnumerator LookBack(GameRoot game, string tag)
        {
            var rig = game.Shift.CamRig;
            bool was = rig.enabled;
            rig.enabled = false;
            var w = game.World;
            var low = GrumbleSculpt.Dir(4f, -4f);
            var eye = w.SurfacePoint(low) + low * 2.6f;
            var look = w.SurfacePoint(GrumbleSculpt.Dir(0f, 20f));
            game.Cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye, low));
            yield return Wait(1.6f);
            yield return Shot(tag + "_lookback");
            var side = GrumbleSculpt.Dir(30f, 8f);
            eye = w.SurfacePoint(side) + side * 3f;
            look = w.SurfacePoint(GrumbleSculpt.Dir(0f, 14f));
            game.Cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye, side));
            yield return Wait(0.4f);
            yield return Shot(tag + "_surfside");
            rig.enabled = was;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var cam = GameRoot.I.Cam;
            var prev = cam.targetTexture;
            cam.targetTexture = _camRT;
            cam.Render();
            cam.targetTexture = prev;
            var a = Read(_camRT);
            var b = Read(_uiRT);
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            for (int i = 0; i < pa.Length; i++)
            {
                float al = pb[i].a / 255f;
                if (al <= 0) { pa[i].a = 255; continue; }
                pa[i].r = (byte)Mathf.Clamp(pb[i].r + pa[i].r * (1 - al), 0, 255);
                pa[i].g = (byte)Mathf.Clamp(pb[i].g + pa[i].g * (1 - al), 0, 255);
                pa[i].b = (byte)Mathf.Clamp(pb[i].b + pa[i].b * (1 - al), 0, 255);
                pa[i].a = 255;
            }
            a.SetPixels32(pa);
            a.Apply();
            File.WriteAllBytes(Path.Combine(_out, name + ".png"), a.EncodeToPNG());
            Destroy(a); Destroy(b);
            Log("shot " + name);
        }

        static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            return t;
        }
    }
}

using System;
using System.Collections;
using System.IO;
using Shatterday.Game;
using Shatterday.Player;
using Shatterday.UI;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// <c>-shatterday-lightshots &lt;out&gt;</c>: pass 90's A/B shots of the light in the deep. A new game's first shift
    /// digs a shaft 14 m down with side tunnels (ore in one), stands Pip at the crust, 4 m, 8 m and 13 m down and in the
    /// ore tunnel, and shoots each view twice in one build: with the light in the deep (<c>_new</c>) and as it was
    /// (<c>_old</c>, <see cref="DeepLight.Legacy"/>). Then a sun sneeze, with Pip sheltered at 8 m and 13 m.
    /// </summary>
    public class LightShots : MonoBehaviour
    {
        string _out;
        RenderTexture _camRT, _uiRT;
        const int W = 1920, H = 1080;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-lightshots");
            if (i < 0) return;
            var go = new GameObject("LightShots");
            DontDestroyOnLoad(go);
            go.AddComponent<LightShots>()._out = i + 1 < args.Length ? args[i + 1] : "lightshots";
        }

        static void Log(string m) => Debug.Log("[SHATTERDAY] lightshots: " + m);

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
            var ir = InputReader.Instance;
            ir.source = InputSource.Bot;
            var inp = ir.State;
            inp.ClearFrame(); inp.move = Vector2.zero; inp.mine = false;

            yield return Wait(1.5f);
            game.NewGame("classic", 4242);
            yield return Wait(1f);
            // the sun sneezes once the dry views are shot (the event is planned when the shift begins)
            ShiftEvents.Force = ShiftEvents.Kind.SunSneeze; ShiftEvents.ForceStartAfter = 48f; ShiftEvents.WarningScale = 0.2f;
            game.Launch(0);
            while (game.Shift.State != ShiftController.Phase.Playing) yield return null;
            float shiftStart = Time.time;
            yield return Wait(1f);

            var w = game.World; var sc = game.Shift;
            var pu = sc.PadUp;
            var side = Vector3.Cross(pu, Mathf.Abs(pu.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var fwd0 = Vector3.Cross(side, pu).normalized;
            // a site of plain, level rock near the pad, where a shift's digging happens (a shaft through an ore
            // deposit is lit by the ore, and one in a hill breaks out of its side)
            Vector3 u = pu, t = side; int bestOre = int.MaxValue;
            float padR = (sc.PadPos - w.Center).magnitude;
            for (int az = 0; az < 12; az++)
            for (int pol = 0; pol < 3; pol++)
            {
                float th = 0.25f + 0.06f * pol, ph = az * Mathf.PI / 6f;
                var dirSide = side * Mathf.Cos(ph) + fwd0 * Mathf.Sin(ph);
                var uc = (pu * Mathf.Cos(th) + dirSide * Mathf.Sin(th)).normalized;
                var sp = w.SurfacePoint(uc);
                if (Mathf.Abs((sp - w.Center).magnitude - padR) > 2.5f) continue;
                var tc = Vector3.ProjectOnPlane(dirSide, uc).normalized;
                var bc = Vector3.Cross(uc, tc).normalized;
                int ore = 0;
                for (float d = 0; d <= 14f; d += 1f)
                for (float k = -3f; k <= 9f; k += 1.5f)
                for (float j = -3f; j <= 3f; j += 1.5f)
                    if (VoxelMaterials.IsOre(w.MaterialAt(sp - uc * d + tc * k + bc * j))) ore++;
                if (ore < bestOre) { bestOre = ore; u = uc; t = tc; }
            }
            var surf = w.SurfacePoint(u);
            var b = Vector3.Cross(u, t).normalized;
            Log($"site {surf}, {bestOre} ore voxels near it, {Vector3.Angle(u, pu):0}° from the pad");
            var dr = new DigResult();
            // ore in the walls of the 8 m tunnel (painted first, so digging the tunnel lays the veins bare)
            var deep8 = surf - u * 8f;
            w.PaintSphere(deep8 + t * 3.6f + b * 1.5f, 1.0f, VoxelMaterials.Starjam);
            w.PaintSphere(deep8 + t * 6.0f - b * 1.4f, 1.0f, VoxelMaterials.Frostcandy);
            w.PaintSphere(deep8 + t * 4.8f + u * 1.6f, 0.9f, VoxelMaterials.Sugarglass);
            for (float d = 0; d <= 13.5f; d += 0.7f) w.DigSphere(surf - u * d, 1.5f, 255f * 3f, 9, dr, false);
            foreach (float dep in new[] { 4f, 8f, 13f })
            {
                var c = surf - u * dep;
                for (float k = 0; k <= 8f; k += 0.7f) w.DigSphere(c + t * k, 1.3f, 255f * 3f, 9, dr, false);
            }
            Log($"dug {dr.totalRemoved:0} m³ at {surf} (pad {sc.PadPos})");
            yield return Wait(0.5f);

            // Pip stands on tunnel floors (the shaft has none but its foot) and faces into the rock, the camera behind
            yield return Pair(game, "a_crust", surf + u * 0.3f - t * 3.5f, u, t);
            yield return Pair(game, "b_tunnel_4m", surf - u * 4f + t * 2.6f - u * 0.9f, u, t);
            yield return Pair(game, "c_tunnel_ore_8m", deep8 + t * 2.4f - u * 0.9f, u, t);
            yield return Pair(game, "d_shaft_13m", surf - u * 13f - u * 1.0f, u, -t);
            yield return Pair(game, "e_tunnel_13m", surf - u * 13f + t * 4.0f - u * 0.9f, u, t);
            Log($"dry views done at {Time.time - shiftStart:0.0} s into the shift");

            // the sun sneeze, sheltered underground: the way out should flood with light
            sc.Pip.Teleport(surf - u * 13f - u * 1.0f, u);
            sc.Pip.transform.rotation = Quaternion.LookRotation(-t, u);
            float waitS = 0f;
            while (waitS < 40f && !(sc.Events != null && sc.Events.Current == ShiftEvents.Kind.SunSneeze && sc.Events.Phase == ShiftEvents.Stage.Active))
            { waitS += Time.unscaledDeltaTime; Refill(game); yield return null; }
            Log($"sneeze active after {waitS:0.0}s: {sc.Events?.Current} {sc.Events?.Phase}");
            yield return Wait(2.0f);
            sc.CamRig.SnapBehind();
            yield return Wait(0.3f);
            yield return Shot("g_sneeze_shaft_13m_new");
            Log("g_sneeze_shaft_13m: " + DeepLight.Describe() + $" sheltered {sc.Events?.Sheltered}");
            DeepLight.Legacy = true;
            yield return Wait(0.5f);
            yield return Shot("g_sneeze_shaft_13m_old");
            DeepLight.Legacy = false;
            sc.Pip.Teleport(surf - u * 4f + t * 1.8f - u * 0.9f, u);
            sc.Pip.transform.rotation = Quaternion.LookRotation(t, u);
            yield return Wait(0.5f);
            sc.CamRig.SnapBehind();
            yield return Wait(0.5f);
            yield return Shot("h_sneeze_tunnel_4m_new");
            Log("h_sneeze_tunnel_4m: " + DeepLight.Describe() + $" sheltered {sc.Events?.Sheltered}");
            DeepLight.Legacy = true;
            yield return Wait(0.5f);
            yield return Shot("h_sneeze_tunnel_4m_old");
            DeepLight.Legacy = false;
            ShiftEvents.Force = ShiftEvents.Kind.None; ShiftEvents.ForceStartAfter = -1f; ShiftEvents.WarningScale = 1f;

            sc.ForceBoard();
            while (game.Current == GameRoot.Mode.Shift) yield return null;
            yield return Wait(0.5f);
            Log("done");
            ir.source = InputSource.Human;
            Core.SaveSystem.Delete(game.Slot);
            Application.Quit(0);
        }

        static void Refill(GameRoot game)
        {
            var sh = game.Session.Shift;
            if (sh != null) sh.air = sh.airMax;
        }

        IEnumerator Pair(GameRoot game, string name, Vector3 at, Vector3 up, Vector3 face)
        {
            var sc = game.Shift;
            Refill(game);
            sc.Pip.Teleport(at, up);
            sc.Pip.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(face, up).normalized, up);
            yield return Wait(0.5f);
            sc.CamRig.SnapBehind();
            DeepLight.Legacy = false;
            yield return Wait(2.2f);
            Refill(game);
            yield return Shot(name + "_new");
            Log(name + ": " + DeepLight.Describe() + $", depth {sc.Depth:0.0} m, cut {sc.CamRig.CutawayActive}");
            DeepLight.Legacy = true;
            yield return Wait(1.2f);
            yield return Shot(name + "_old");
            DeepLight.Legacy = false;
            yield return TimeAB(name);
        }

        RenderTexture _timeRT;
        Texture2D _px;
        readonly System.Collections.Generic.List<float>[] _ms = { new System.Collections.Generic.List<float>(), new System.Collections.Generic.List<float>() };

        // The cost of the light in the deep at this spot: the same view rendered with the new lighting and the old, in
        // turns, each render synced by a one-pixel read-back (as ShotLab times its AA modes), at the player's MSAA
        IEnumerator TimeAB(string name)
        {
            var cam = GameRoot.I.Cam;
            if (_timeRT == null)
                _timeRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Core.GraphicsTier.Msaa };
            if (_px == null) _px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _ms[0].Clear(); _ms[1].Clear();
            for (int round = 0; round < 10; round++)
            {
                int m = round & 1;
                DeepLight.Legacy = m == 1;
                yield return null; yield return null;            // one Tick sets the globals for the mode
                Sync(cam);                                        // warm
                for (int k = 0; k < 4; k++)
                {
                    float t0 = Time.realtimeSinceStartup;
                    Sync(cam);
                    _ms[m].Add((Time.realtimeSinceStartup - t0) * 1000f);
                }
            }
            DeepLight.Legacy = false;
            _ms[0].Sort(); _ms[1].Sort();
            float a = _ms[0][_ms[0].Count / 2], b = _ms[1][_ms[1].Count / 2];
            Log($"time {name}: new {a:0.00} ms, old {b:0.00} ms, delta {a - b:+0.00;-0.00} ms (median of {_ms[0].Count}, msaa {Core.GraphicsTier.Msaa})");
            yield return null; yield return null;
        }

        void Sync(Camera cam)
        {
            var prev = cam.targetTexture;
            cam.targetTexture = _timeRT;
            cam.Render();
            cam.targetTexture = prev;
            var act = RenderTexture.active;
            RenderTexture.active = _timeRT;
            _px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = act;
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
            var bt = Read(_uiRT);
            var pa = a.GetPixels32();
            var pb = bt.GetPixels32();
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
            Destroy(a); Destroy(bt);
            var sc = GameRoot.I.Shift;
            Log("shot " + name + (sc != null && sc.CamRig ? " " + sc.CamRig.Describe() : ""));
        }

        static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tx = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tx.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tx.Apply();
            RenderTexture.active = prev;
            return tx;
        }
    }
}

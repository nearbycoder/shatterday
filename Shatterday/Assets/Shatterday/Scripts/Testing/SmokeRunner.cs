using System;
using System.Collections;
using System.IO;
using Shatterday.Game;
using Shatterday.Player;
using Shatterday.UI;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// Automated tour for headless verification. Launch the player with
    ///   -batchmode -shatterday-smoke &lt;outDir&gt; [-shatterday-seed N]
    /// It renders camera + UI into textures (works without a window) and writes PNGs + a log.
    /// </summary>
    public class SmokeRunner : MonoBehaviour
    {
        string _out;
        RenderTexture _camRT, _uiRT;
        const int W = 1600, H = 900;
        public static bool Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-smoke");
            if (i < 0) return;
            Active = true;
            var go = new GameObject("SmokeRunner");
            DontDestroyOnLoad(go);
            var r = go.AddComponent<SmokeRunner>();
            r._out = i + 1 < args.Length ? args[i + 1] : "smoke";
        }

        public static void Log(string msg) => Debug.Log("[SHATTERDAY] " + msg);

        /// <summary>Lists every visible renderer whose bounds cross a viewport point: finds stray geometry in a shot.</summary>
        static void ProbeRenderers(Vector2 viewport)
        {
            var cam = Camera.main;
            if (!cam) return;
            var ray = cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
            var hits = new System.Collections.Generic.List<(float d, string what)>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.isVisible || !r.gameObject.activeInHierarchy) continue;
                if (!r.bounds.IntersectRay(ray, out float d)) continue;
                var path = r.name; var t = r.transform.parent;
                for (int i = 0; i < 4 && t != null; i++, t = t.parent) path = t.name + "/" + path;
                var mat = r.sharedMaterial ? r.sharedMaterial.name : "-";
                hits.Add((d, $"{path} d={d:0.0} size={r.bounds.size} mat={mat} type={r.GetType().Name}"));
            }
            hits.Sort((a, b) => a.d.CompareTo(b.d));
            for (int i = 0; i < hits.Count && i < 25; i++) Log("probe: " + hits[i].what);
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_out);
            Log("smoke: output " + Path.GetFullPath(_out));
            _camRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Shatterday.Core.GraphicsTier.Msaa };   // the player's MSAA (pass 89)
            _uiRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            while (GameRoot.I == null || UIRoot.Instance == null) yield return null;
            var game = GameRoot.I;
            // never touch the player's real saves; parallel smoke runs get different slots too
            game.Slot = 90 + System.Diagnostics.Process.GetCurrentProcess().Id % 10;
            var ps = UIRoot.Instance.Doc.panelSettings;
            ps.targetTexture = _uiRT;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0, 0, 0, 0);
            float t0 = Time.realtimeSinceStartup;

            yield return Wait(1.5f);
            yield return Shot("01_title");
            // sky check: the sun billboard straight on, from just off the Grumble's sunny side
            {
                var hc = game.HubCam.enabled; game.HubCam.enabled = false;
                var sunward = -Shatterday.Visual.SceneDressing.SunDir;
                var eye = game.World.Center + sunward * 90f + Vector3.Cross(sunward, Vector3.up).normalized * 30f;
                game.Cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(Quaternion.AngleAxis(14f, Vector3.up) * sunward, Vector3.up));
                // a sky check, not a menu shot: hide the menu so the sun isn't read as sitting on the tagline
                var ui = UIRoot.Instance.Doc.rootVisualElement;
                var vis = ui.style.visibility;
                ui.style.visibility = UnityEngine.UIElements.Visibility.Hidden;
                yield return Wait(0.3f);
                yield return Shot("01b_sun");
                ui.style.visibility = vis;
                game.HubCam.enabled = hc;
            }
            // the difficulty picker behind New Game (critics never saw it and asked for one)
            game.Title.OpenNewGame();
            yield return Wait(0.4f);
            yield return Shot("01c_new_game");
            game.Title.CloseNewGame();

            int seed = 4242;
            var args = Environment.GetCommandLineArgs();
            int si = Array.IndexOf(args, "-shatterday-seed");
            if (si >= 0 && si + 1 < args.Length) int.TryParse(args[si + 1], out seed);
            float g0 = Time.realtimeSinceStartup;
            game.NewGame("classic", seed);
            Log($"smoke: new game generated in {Time.realtimeSinceStartup - g0:0.00}s; volume {game.Session.S.initialVolume:N0} m³");
            yield return Wait(1.0f);
            yield return Shot("02_hub");

            // give Pip a little money and buy a few things to exercise the shops
            game.Session.Earn(5000, false);
            game.Session.BuyTool("thumper_hammer");
            game.Session.Buy("tanks");
            game.Session.BuyPopperPack("popper");
            game.Session.BuyCannon("pea_shooter");
            game.Hub.Refresh();
            yield return Wait(0.3f);
            game.Hub.OpenStation("trade");
            yield return Wait(1.6f);
            yield return Shot("02b_trade");
            game.Hub.OpenStation("workbench");
            yield return Wait(1.6f);
            yield return Shot("02c_workbench");
            game.Hub.CloseModal();
            yield return Wait(0.3f);
            // the plan LAUNCH opens: today's request and morning boost
            game.Hub.OpenPlan();
            yield return Wait(0.8f);
            yield return Shot("02d_plan");
            game.Hub.CloseModal();
            yield return Wait(0.3f);

            // shift 1 is a calm first day, as in real play (events start on day 2)
            ShiftEvents.Force = ShiftEvents.Kind.None; ShiftEvents.ForceStartAfter = -1f; ShiftEvents.WarningScale = 1f;
            game.Launch(0);
            yield return Wait(0.6f);
            yield return Shot("03_landing");
            while (game.Shift.State == ShiftController.Phase.Landing) yield return null;
            yield return Wait(0.5f);
            yield return Shot("04_on_pad");

            // bot: look down a bit (negative look.y = pitch down, like pulling the mouse back), walk, mine
            var ir = InputReader.Instance;
            ir.source = InputSource.Bot;
            var s = ir.State;
            // step off the pad first, like a player would: nobody digs from under the Teacup
            {
                var pip = game.Shift.Pip;
                var up0 = pip.Up;
                var away = Vector3.ProjectOnPlane(pip.transform.position - game.Shift.PadPos, up0);
                if (away.sqrMagnitude < 0.01f) away = Vector3.ProjectOnPlane(pip.transform.forward, up0);
                var stand = game.World.SurfacePoint((pip.transform.position + away.normalized * 9f - game.World.Center).normalized);
                pip.Teleport(stand + up0 * 0.6f, up0);
                pip.transform.rotation = Quaternion.LookRotation(away.normalized, up0);
                game.Shift.CamRig.SnapBehind();
                yield return Wait(0.4f);
            }
            for (int k = 0; k < 20; k++) { s.ClearFrame(); s.look = new Vector2(0, -0.6f); yield return null; }
            float until = Time.time + 9f;
            int frames = 0; float dtSum = 0;
            while (Time.time < until && game.Shift.State == ShiftController.Phase.Playing)
            {
                s.ClearFrame();
                s.mine = true;
                s.move = new Vector2(0, Mathf.Sin(Time.time * 0.7f) > 0.3f ? 0.6f : 0f);
                s.look = new Vector2(Mathf.Sin(Time.time * 0.9f) * 0.8f, 0);
                frames++; dtSum += Time.deltaTime;
                yield return null;
            }
            Log($"smoke: mined 9s, avg frame {dtSum / Mathf.Max(1, frames) * 1000f:0.0} ms; dug {game.Session.Shift?.dugByHand:0.0} m³; cargo {game.Session.CargoUsed():0.0}");
            yield return Shot("05_mining");
            // opt-in (-smoke-tools): a still of each tool's hit, to check every tool looks different (pass 83).
            // The normal tour stays 32 shots.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-smoke-tools") >= 0)
            {
                var st = game.Session.S;
                string keep = st.currentTool;
                foreach (var tid in new[] { "pebble_pick", "thumper_hammer", "twirly_drill", "sunbeam_laser", "plasma_whisk", "bumblebee_swarm" })
                {
                    if (!st.toolsOwned.Contains(tid)) st.toolsOwned.Add(tid);
                    st.currentTool = tid;
                    float tu = Time.time + 2.2f;
                    while (Time.time < tu && game.Shift.State == ShiftController.Phase.Playing)
                    {
                        s.ClearFrame(); s.mine = true; s.look = new Vector2(Mathf.Sin(Time.time * 1.3f) * 0.35f, 0f);
                        yield return null;
                    }
                    yield return Shot("05t_" + tid);
                }
                st.currentTool = keep;
            }
            s.ClearFrame(); s.scanPressed = true; yield return null; s.ClearFrame();
            yield return Wait(0.4f);
            yield return Shot("06_scan");
            bool blasted = false;
            Vector3 blastAt = default; float blastR = 0f;
            System.Action<Vector3, float> onBlast = (p, r) => { blasted = true; blastAt = p; blastR = r; };
            Shatterday.Visual.FX.Blasted += onBlast;
            // aim a little higher so the popper lands out in front of the lens, not at Pip's feet
            s.ClearFrame(); s.look = new Vector2(0f, 10f); yield return null; s.ClearFrame();
            s.popperPressed = true; yield return null; s.ClearFrame();
            float pt = Time.time;
            while (!blasted && Time.time - pt < 4f) yield return null;
            Shatterday.Visual.FX.Blasted -= onBlast;
            if (blasted)
            {
                // the blast from the side, a few crater-widths off: from behind Pip a popper that rolled back
                // downhill went off under the lens, and the shot was one orange blur (eval14 07a_popper_blast)
                var rig = game.Shift.CamRig;
                var bup = (blastAt - game.World.Center).normalized;
                var toPip = Vector3.ProjectOnPlane(game.Shift.Pip.transform.position - blastAt, bup);
                if (toPip.sqrMagnitude < 0.01f) toPip = Vector3.ProjectOnPlane(game.Cam.transform.forward, bup);
                toPip.Normalize();
                var side = Vector3.Cross(bup, toPip);
                float br = Mathf.Max(2f, blastR);
                // try both sides and three heights; take the first spot in open air with a clear line to the crater
                // (one fixed spot looked straight into a hillside: a frame of flat yellow rock) and to Pip: a
                // two-shot of Pip and the blast, side by side (aimed at the crater alone, the fireball or a ridge
                // hid Pip: eval17 07a_popper_blast)
                var pipChest = game.Shift.Pip.transform.position + bup * 0.8f;
                var lookAt = blastAt + bup * br * 0.5f;
                var mid = Vector3.Lerp(lookAt, pipChest, 0.42f);
                float span = Vector3.Distance(pipChest, lookAt);
                var eye = blastAt + bup * br * 6f - toPip * br * 2f;
                bool clear = false;
                foreach (float h in new[] { 1.4f, 2.4f, 3.6f })
                    foreach (float sd in new[] { 1f, -1f })
                    {
                        if (clear) break;
                        var e = mid + side * sd * (span * 0.95f + br * 2.4f) + bup * br * h;
                        if (game.World.SampleDensity(e) > VoxelWorld.Iso - 8) continue;
                        var d = lookAt - e; float dl = d.magnitude;
                        if (game.World.RaycastVoxels(e, d / dl, Mathf.Max(0.5f, dl - br * 0.8f), out _, out _)) continue;
                        var dp = pipChest - e; float dpl = dp.magnitude;
                        if (game.World.RaycastVoxels(e, dp / dpl, Mathf.Max(0.5f, dpl - 0.6f), out _, out _)) continue;
                        eye = e; clear = true;
                    }
                if (clear) lookAt = mid;
                Log($"smoke: blast vantage {(clear ? "clear" : "fallback overhead")}, radius {blastR:0.0}");
                rig.SetCinematic(eye, lookAt, bup);
                yield return Wait(0.12f);
                yield return Shot("07a_popper_blast");
                rig.ReleaseCinematic(0.3f);
            }
            yield return Wait(0.6f);
            yield return Shot("07_popper");
            // turn round once, and a little up, to look back the way Pip came and out over the rim. (The bot's look
            // isn't cleared between frames: held for two frames, (180, -20) turned a full circle and tipped the view
            // 40° down into the pit, so 08 never looked back at all and the lens pressed onto Pip's back, pass 82's
            // integration tour.)
            s.ClearFrame(); s.look = new Vector2(180f, 10f); yield return null; s.ClearFrame();
            yield return Wait(0.5f);
            yield return Shot("08_look_back");

            // bungee home
            float b0 = Time.time;
            while (game.Shift.State == ShiftController.Phase.Playing && Time.time - b0 < 20f)
            {
                s.ClearFrame(); s.bungee = true; yield return null;
            }
            s.ClearFrame();
            while (game.Current == GameRoot.Mode.Shift && Time.time - b0 < 30f) yield return null;
            yield return Wait(0.6f);
            yield return Shot("09_summary");
            game.AfterSummary();
            yield return Wait(0.8f);
            yield return Shot("10_hub_day2");

            // close-ups of the new set dressing: the Grumble's face and the Turnip's deck guns
            game.HubCam.enabled = false;
            var face = game.World.Center + Shatterday.Visual.GrumbleFace.FaceDir * 125f + Vector3.right * 20f;
            game.Cam.transform.SetPositionAndRotation(face, Quaternion.LookRotation(game.World.Center + Vector3.up * 8f - face, Vector3.up));
            game.Diorama.gameObject.SetActive(false);
            game.Turnip.gameObject.SetActive(true);
            yield return Wait(0.8f);
            yield return Shot("11_grumble_face");
            var tp = game.Turnip.position;
            var cp = tp - (tp - game.World.Center).normalized * 34f + Vector3.up * 14f + Vector3.Cross(Vector3.up, tp - game.World.Center).normalized * 16f;
            game.Cam.transform.SetPositionAndRotation(cp, Quaternion.LookRotation(tp - cp, Vector3.up));
            yield return Wait(0.5f);
            yield return Shot("12_turnip_deck");
            game.HubCam.enabled = true;

            // shift 2: the Pebble Shower (day 2, like the real schedule): dig while it builds, shoot the sky as it breaks
            s.ClearFrame(); s.bungee = false; s.mine = false; s.move = Vector2.zero;
            ShiftEvents.Force = ShiftEvents.Kind.PebbleShower; ShiftEvents.ForceStartAfter = 1f; ShiftEvents.WarningScale = 0.5f;
            game.Launch(0);
            while (game.Shift.State != ShiftController.Phase.Playing) yield return null;
            float pebbleUntil = Time.time + 12f;
            while (Time.time < pebbleUntil && game.Shift.State == ShiftController.Phase.Playing
                   && !(game.Shift.Events != null && game.Shift.Events.Phase == ShiftEvents.Stage.Active))
            {
                s.ClearFrame(); s.mine = true; yield return null;
            }
            s.ClearFrame();
            // pass 104: a pebble lands on Pip with ore in the pouch, so the shot shows what a bonk costs: the ore
            // knocked out round Pip as glowing clumps to scoop back up (TroubleCosts), and "BONK! −4 s air · −N Rustroot"
            {
                var ss = game.Session; var sp = game.Shift.Pip;
                if (ss.Shift != null && ss.CargoUsed() < 1f) ss.CollectOre(ss.OreIndexOf(Shatterday.Voxel.VoxelMaterials.Rustroot), 30f, false);
                if (sp && game.Shift.Events != null) game.Shift.Events.Bonk(sp, sp.transform.position + sp.Up * 4f + sp.transform.forward * 1.5f);
            }
            yield return Wait(1.1f);
            yield return Shot("12b_pebble_shower");
            Log($"smoke: pebble shower phase {game.Shift.Events?.Phase}");
            game.Shift.ForceBoard();
            while (game.Current == GameRoot.Mode.Shift) yield return null;
            yield return Wait(0.5f);
            game.AfterSummary();
            yield return Wait(0.5f);

            // shift 3: Sun Sneeze + walk to a surface curio (release every held bot key first!)
            s.ClearFrame(); s.bungee = false; s.mine = false; s.move = Vector2.zero;
            ShiftEvents.Force = ShiftEvents.Kind.SunSneeze; ShiftEvents.ForceStartAfter = 1f; ShiftEvents.WarningScale = 0.25f;
            game.Launch(0);
            while (game.Shift.State != ShiftController.Phase.Playing) yield return null;
            yield return Wait(2.6f);
            yield return Shot("13_sneeze_warning");
            ProbeRenderers(new Vector2(0.69f, 0.67f));
            yield return Wait(3.2f);
            yield return Shot("14_sneeze_active");
            {
                var sv = game.Cam.WorldToViewportPoint(game.Cam.transform.position - Shatterday.Visual.SceneDressing.SunDir * 1000f);
                Log($"smoke: sun in view at ({sv.x:0.00}, {sv.y:0.00}, {(sv.z > 0 ? "front" : "behind")})");
            }
            Log($"smoke: sneeze active, sheltered {game.Shift.Events?.Sheltered}, air {game.Session.Shift?.air:0.0}");
            yield return Wait(5f);
            var finds = game.Shift.Finds;
            CurioField.Pickup target = null;
            if (finds != null) foreach (var it in finds.Items) if (!it.buried && !it.floating) { target = it; break; }
            if (target != null && game.Shift.Pip)
            {
                // stand Pip 4 m short of it, facing it, so the shot shows the find; then step onto it
                var up = target.up;
                var back = Vector3.ProjectOnPlane(game.Shift.PadPos - target.anchor, up).normalized;
                var stand = game.World.SurfacePoint((target.anchor + back * 4f - game.World.Center).normalized);
                game.Shift.Pip.Teleport(stand + up * 0.6f, up);
                game.Shift.Pip.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(target.anchor - stand, up).normalized, up);
                game.Shift.CamRig.SnapBehind();
                yield return Wait(0.8f);
                yield return Shot("15_curio_surface");
                game.Shift.Pip.Teleport(target.anchor - up * 0.2f, up);
                yield return Wait(1.0f);
                Log($"smoke: curio walk-in test, finds now {game.Session.S.finds.Count}");
            }
            else Log($"smoke: no surface curio to walk to (field {(finds != null ? finds.Items.Count.ToString() : "null")}, pip {(game.Shift.Pip != null)}, state {game.Shift.State})");
            game.Shift.ForceBoard();
            while (game.Current == GameRoot.Mode.Shift) yield return null;
            yield return Wait(0.5f);
            game.AfterSummary();
            yield return Wait(0.5f);

            // shift 4: Falling Satellite
            ShiftEvents.Force = ShiftEvents.Kind.Satellite; ShiftEvents.ForceStartAfter = 1f; ShiftEvents.WarningScale = 0.5f;
            game.Launch(0);
            while (game.Shift.State != ShiftController.Phase.Playing) yield return null;
            yield return Wait(2.3f);
            yield return Shot("15c_satellite_warning");
            // the landing shot waits for the crash itself, then catches the crater while the camera still holds it
            float landWait = 0f;
            while (landWait < 14f && !(game.Shift.Events?.Title ?? "").Contains("LANDED")) { landWait += Time.unscaledDeltaTime; yield return null; }
            yield return Wait(0.9f);
            yield return Shot("16_satellite_landed");
            var ev = game.Shift.Events;
            if (ev != null && ev.Marker.HasValue && game.Shift.Pip)
            {
                var m = ev.Marker.Value;
                var up = (m - game.World.Center).normalized;
                game.Shift.Pip.Teleport(m - up * 0.3f, up);
                yield return Wait(1.0f);
            }
            Log($"smoke: satellite test, marker {ev?.Marker}, phase {ev?.Phase}, sprout found {game.Session.S.finds.Contains("sprout_1")}");
            ShiftEvents.Force = ShiftEvents.Kind.None; ShiftEvents.ForceStartAfter = -1f; ShiftEvents.WarningScale = 1f;

            // tunnel camera: dig a shaft + side tunnel well away from the pad, stand Pip in it facing the wall,
            // so the camera has to sit inside rock and the cut-away has to open a window
            {
                var w = game.World; var sc = game.Shift;
                var pu = sc.PadUp;
                var side = Vector3.Cross(pu, Mathf.Abs(pu.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var u = (pu * Mathf.Cos(0.7f) + side * Mathf.Sin(0.7f)).normalized;
                var surf = w.SurfacePoint(u);
                var t = Vector3.ProjectOnPlane(side, u).normalized;
                var dr = new Shatterday.Voxel.DigResult();
                for (float d = 0; d <= 7f; d += 0.7f) w.DigSphere(surf - u * d, 1.3f, 255f * 3f, 9, dr, false);
                var deep = surf - u * 7f;
                for (float k = 0; k <= 7f; k += 0.7f) w.DigSphere(deep + t * k, 1.25f, 255f * 3f, 9, dr, false);
                var b = Vector3.Cross(u, t).normalized;
                sc.Pip.transform.rotation = Quaternion.LookRotation(b, u);
                sc.Pip.Teleport(deep + t * 4.5f - u * 1.0f, u);
                yield return Wait(1.2f);
                sc.CamRig.SnapBehind();
                yield return Wait(0.8f);
                Log($"smoke: tunnel test, dug {dr.totalRemoved:0} m³, cutaway {sc.CamRig.CutawayActive}, pip hidden {sc.CamRig.TooClose}, depth {sc.Depth:0.0} m");
                yield return Shot("19_tunnel_cutaway");
            }
            game.Shift.ForceBoard();
            while (game.Current == GameRoot.Mode.Shift) yield return null;
            yield return Wait(0.5f);
            yield return Shot("17_summary_after_events");
            game.AfterSummary();
            yield return Wait(0.8f);
            game.Hub.OpenStation("curios");
            yield return Wait(1.8f);
            yield return Shot("18_curio_cabinet");
            yield return game.Diorama.ProbeCabinetLamp(game.Cam, Log);   // pass 97: the cabinet lamp's cost, lamp on vs off
            game.Hub.CloseModal();

            // the ending card + New Game+ (pretend the Grumble just shattered)
            int curiosBefore = game.Session.S.finds.Count;
            game.Session.S.won = true;
            game.ShowEnding();
            yield return Wait(1.9f);
            yield return Shot("20a_ending_shatter");
            yield return Wait(1.6f);
            yield return Shot("20b_ending_pebble");
            // a close look at the biggest shard in flight, side on, so its broken faces can be judged
            MeshRenderer big = null;
            foreach (var r in game.World.GetComponentsInChildren<MeshRenderer>())
                if (r.name.StartsWith("Shard ") && (!big || r.bounds.size.sqrMagnitude > big.bounds.size.sqrMagnitude)) big = r;
            if (big)
            {
                game.HubCam.enabled = false;
                var sb = big.bounds;
                var outDir = (sb.center - game.World.Center).normalized;
                var side = Vector3.Cross(outDir, Vector3.up);
                side = side.sqrMagnitude < 0.01f ? Vector3.right : side.normalized;
                var sp = sb.center + side * sb.extents.magnitude * 1.5f + outDir * sb.extents.magnitude * 0.3f;
                game.Cam.transform.SetPositionAndRotation(sp, Quaternion.LookRotation(sb.center - sp, Vector3.up));
                yield return null;
                yield return Shot("20c_shard_close");
                game.HubCam.enabled = true;
            }
            while (game.FinalePlaying) yield return null;
            yield return Wait(1.2f);
            yield return Shot("20_ending_win");
            game.NewGamePlus();
            yield return Wait(1.5f);
            Log($"smoke: ng+ round {game.Session.S.ngPlus}, day {game.Session.S.day}, curios kept {game.Session.S.finds.Count}/{curiosBefore}");
            yield return Shot("21_ngplus_hub");
            Log($"smoke: done in {Time.realtimeSinceStartup - t0:0.0}s; day {game.Session.S.day}, money {game.Session.S.money}, destroyed {game.Session.Destroyed01 * 100f:0.000}%");
            ir.source = InputSource.Human;
            Core.SaveSystem.Delete(game.Slot);
            Application.Quit(0);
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
            ShotLab.Run(cam, _camRT, Path.Combine(_out, "lab"), name);   // -shotlab only
            var sc = GameRoot.I.Shift;
            Log("smoke: shot " + name + (sc != null && sc.State == ShiftController.Phase.Playing && sc.CamRig ? " " + sc.CamRig.Describe() : ""));
            // every shot gets the UI audit the bot runs (overlapping text and panels, spills): menus the bot never
            // opens, like the New Game picker, are only seen here
            _ui.Clear();
            UIAudit.Run(UIRoot.Instance.Root, _ui);
            foreach (var i in _ui) Log($"smoke: ui issue {name} {i.kind} {i.a} {i.b}");
        }

        readonly System.Collections.Generic.List<UIAudit.Issue> _ui = new System.Collections.Generic.List<UIAudit.Issue>();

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

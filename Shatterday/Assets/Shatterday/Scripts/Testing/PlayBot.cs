using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Player;
using Shatterday.UI;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// Plays real days in the built game the way a player would: picks a request, sells, shops, launches,
    /// scans for ore, walks over, digs down to it, heads home before the air runs out. Records what a
    /// playtester would notice (frame times, hitches, feedback on every hit, time between rewards,
    /// getting stuck, the camera inside rock, overlapping text) and writes telemetry.json + a filmstrip.
    ///   Shatterday.x86_64 -batchmode -shatterday-playbot &lt;outDir&gt; [-playbot-days N] [-playbot-seed S]
    /// Rendering is forced every frame at 1920x1080 (batchmode doesn't draw by itself), with a 1-pixel
    /// read-back so the GPU work is inside the measured frame. That's stricter than a real, pipelined frame.
    /// </summary>
    public class PlayBot : MonoBehaviour
    {
        public static bool Active { get; private set; }
        const int W = 1920, H = 1080;

        string _out;
        int _days = 4, _seed = 4242;
        string _startTool;
        RenderTexture _camRT, _uiRT;
        Texture2D _px;
        GameRoot game;
        PlayerInput inp;

        // ── telemetry ──
        // sized for a long run up front so the lists never regrow (and make garbage) mid-measurement
        readonly List<float> _frameMs = new List<float>(1 << 17);   // play frames (shift Playing + hub idle)
        readonly List<float> _shiftFrameMs = new List<float>(1 << 17);
        byte[] _jpgChunk;
        readonly List<(float t, string what)> _hitches = new List<(float, string)>();
        readonly List<float> _rewardTimes = new List<float>();       // play-clock seconds of every reward moment
        readonly List<string> _rewardKinds = new List<string>();
        readonly List<Dictionary<string, object>> _shifts = new List<Dictionary<string, object>>();
        readonly List<Dictionary<string, object>> _hubs = new List<Dictionary<string, object>>();
        readonly HashSet<string> _uiIssueKeys = new HashSet<string>();
        readonly List<UIAudit.Issue> _uiIssues = new List<UIAudit.Issue>();
        readonly List<string> _errors = new List<string>();
        readonly HashSet<string> _eventsSeen = new HashSet<string>();
        float _playClock;            // seconds spent in shift Playing
        int _hits, _hitsWithFx, _hitsWithSfx, _hitsWithShakeOrFx;
        static readonly string[] ImpactKeys = { "breakCavity", "breakChunk", "rubble", "pebbleInFrame", "satInSky", "wreck", "wreckInView",
                                                    "satFall", "cometInView", "cometCaught", "floatInView", "hiccupGems" };   // (pass 105: the new events)
        int _stuck, _blocked, _camInRockFrames, _camFrames, _blackouts, _banks;
        int _pipHidden, _pipOff, _beatFrames, _beatLost;   // frames where Pip is not in the picture (and during camera beats)
        float _firstHitAfterLaunch = -1f, _landingSeconds = -1f;
        float _bootToTitle, _newGameSeconds;
        long _gcStart; int _gcCollectStart;
        int _shotIndex;
        bool _measure;
        int _shotPause;
        string _modeTag = "boot";
        float _lastShotTime = -99f;

        struct PendingHit { public int frame, fx, sfx, sfxLoop, shake; }
        readonly List<PendingHit> _pending = new List<PendingHit>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-playbot");
            if (i < 0) return;
            Active = true;
            Telemetry.On = true;
            var go = new GameObject("PlayBot");
            DontDestroyOnLoad(go);
            var b = go.AddComponent<PlayBot>();
            b._out = i + 1 < args.Length ? args[i + 1] : "playbot";
            int d = Array.IndexOf(args, "-playbot-days");
            if (d >= 0 && d + 1 < args.Length) int.TryParse(args[d + 1], out b._days);
            int s = Array.IndexOf(args, "-playbot-seed");
            if (s >= 0 && s + 1 < args.Length) int.TryParse(args[s + 1], out b._seed);
            // -playbot-tool <id>: start with that tool (and the ones before it) in hand, to film a later tool (pass 87)
            int tl = Array.IndexOf(args, "-playbot-tool");
            if (tl >= 0 && tl + 1 < args.Length) b._startTool = args[tl + 1];
            Application.logMessageReceived += b.OnLog;
        }

        void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                if (_errors.Count < 50) _errors.Add(type + ": " + msg.Split('\n')[0]);
        }

        static void Log(string m) => Debug.Log("[SHATTERDAY] playbot: " + m);

        IEnumerator Start()
        {
            Directory.CreateDirectory(_out);
            Directory.CreateDirectory(Path.Combine(_out, "film"));
            _camRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Shatterday.Core.GraphicsTier.Msaa };   // the player's MSAA (pass 89)
            _uiRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            while (GameRoot.I == null || UIRoot.Instance == null || GameRoot.I.Current == GameRoot.Mode.Boot) yield return null;
            game = GameRoot.I;
            _bootToTitle = Time.realtimeSinceStartup;
            game.Slot = 80 + System.Diagnostics.Process.GetCurrentProcess().Id % 10;
            var ps = UIRoot.Instance.Doc.panelSettings;
            ps.targetTexture = _uiRT;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0, 0, 0, 0);
            StartCoroutine(RenderLoop());
            inp = InputReader.Instance.State;

            yield return WaitReal(2f);
            yield return Shot("title");
            float g0 = Time.realtimeSinceStartup;
            game.NewGame("classic", _seed);
            _newGameSeconds = Time.realtimeSinceStartup - g0;
            Log($"new game in {_newGameSeconds:0.00}s");
            if (_startTool != null && game.Session.Data.Tool(_startTool) != null)
            {
                var S0 = game.Session.S;
                foreach (var t in game.Session.Data.tools) { if (!S0.toolsOwned.Contains(t.id)) S0.toolsOwned.Add(t.id); if (t.id == _startTool) break; }
                S0.currentTool = _startTool;
                Log("starting with " + _startTool);
            }
            game.Shift.Popup += (p, text, c) => { if (text.StartsWith("+") || text.Contains("+$")) Reward("popup"); };
            game.Shift.Haul += (ore, units) => Reward("haul");
            game.Session.Toast += (title, body) => { if (title != "EMERGENCY PUFF") Reward("toast:" + title); };
            game.Session.AchievementUnlocked += id => Reward("achievement");
            _gcStart = GC.GetTotalMemory(false);
            _gcCollectStart = GC.CollectionCount(0);

            for (int day = 1; day <= _days; day++)
            {
                yield return HubDay(day);
                yield return PlayShift(day);
                if (game.Current == GameRoot.Mode.Summary)
                {
                    yield return WaitReal(1.2f);
                    yield return Shot($"d{day}_summary");
                    game.AfterSummary();
                }
                yield return WaitReal(1f);
            }

            Write();
            Log("done");
            InputReader.Instance.source = InputSource.Human;
            SaveSystem.Delete(game.Slot);
            Application.Quit(0);
        }

        // ───────────────────────── hub ─────────────────────────
        IEnumerator HubDay(int day)
        {
            while (game.Current != GameRoot.Mode.Hub) yield return null;
            _modeTag = "hub";
            var S = game.Session;
            yield return WaitReal(1.5f);
            _measure = true;
            var hub = new Dictionary<string, object> { ["day"] = S.S.day, ["moneyIn"] = S.S.money };
            // how many things could a player buy right now? (choice density)
            hub["affordableChoices"] = AffordableChoices(S);
            yield return Shot($"d{day}_hub");
            Audit();

            // the plan LAUNCH opens on a fresh day (requests and the morning boost): audit it and shoot it once
            if (day == 1)
            {
                game.Hub.OpenPlan();
                yield return WaitReal(0.9f);
                Audit();
                yield return Shot("d1_plan");
                game.Hub.CloseModal();
                yield return WaitReal(0.25f);
            }

            long sold = S.SellAll();
            hub["sold"] = sold;
            if (sold > 0) Reward("sale");
            hub["offers"] = S.S.offeredRequests.Select(r => r.text).ToList();   // (pass 94: the day-3 dive offer)
            if (S.S.offeredRequests.Count > 0)
            {
                // a player tempted by the dive takes it (pass 94's day 3-5 offer, 15 m down); otherwise the first card.
                // (Always taking the first card kept the bot at 0-3 m all week: eval20 prep.)
                // Not two curio jobs in a row, so the week still shows the satellite race and the shower.
                // (pass 105: the dive is a dare now, "DARE: Dive for…", with a stake on it)
                int dive = _lastReqKind == "curio" ? -1
                    : S.S.offeredRequests.FindIndex(r => r.kind == "curio" && r.text != null && r.text.Contains("Dive for"));
                // pass 105: the third card can be a dare (double pay, or Clover keeps the stake). A player takes one when
                // they can stand to lose the stake and didn't dare yesterday: the event dares (it's coming anyway), and
                // a depth dare once they've been most of the way down before
                int dare = -1;
                if (dive < 0 && !_daredYesterday)
                    dare = S.S.offeredRequests.FindIndex(r => r.stake > 0 && S.S.money >= r.stake * 3
                        && (r.kind == "satellite" || r.kind == "comet" || r.kind == "hiccup" || r.kind == "depth" && S.S.maxDepthEver >= r.amount * 0.7f));
                int pick = dive >= 0 ? dive : dare >= 0 ? dare : 0;
                S.ChooseRequest(pick);
                if (dive >= 0) hub["dive"] = true;
                var chosen = S.S.activeRequest;
                _daredYesterday = chosen != null && chosen.stake > 0;
                if (_daredYesterday) { hub["dare"] = chosen.text; _daresTaken++; }
                _lastReqKind = chosen?.kind;
            }
            // a morning boost: tea on day 1, then whatever sits first on the board
            var boosts = S.RitualOffer();
            if (boosts.Count > 0) { var pick = day == 1 ? boosts.Find(r => r.id == "tea") ?? boosts[0] : boosts[0]; S.DoRitual(pick.id); hub["boost"] = pick.id; }

            // open every station once on day 1 (UI audit + screenshots), then the shops the bot uses
            string[] stations = day == 1 ? new[] { "trade", "workbench", "suit", "teacup", "garden", "buddies", "curios", "log" } : new[] { "workbench", "garden" };
            foreach (var st in stations)
            {
                game.Hub.OpenStation(st);
                yield return WaitReal(0.9f);
                Audit();
                if (day == 1 || st == "workbench") yield return Shot($"d{day}_{st}");
                game.Hub.CloseModal();
                yield return WaitReal(0.25f);
            }

            // the morning fitting (pass 94): three on Clover's bench, the bot fits one
            hub["bench"] = S.FittingOffer().Select(u => $"{u.id}{S.Lv(u.id) + 1}:${S.Price(u)}").ToList();
            long purse = S.S.money;
            var passed = S.FittingOffer().Where(u => purse >= S.Price(u)).Select(u => u.id).ToList();
            var fit = ChooseFitting(S);
            hub["fitting"] = fit ?? "";
            // the fittings the purse allowed when the bot chose, and that it left on the bench
            hub["leftOnBench"] = passed.Where(id => id != fit).ToList();
            var bought = Shop(S);
            if (fit != null) bought.Insert(0, "fit:" + fit);
            hub["bought"] = bought;
            hub["affordableAfter"] = AffordableChoices(S);
            if (bought.Count > 0) Reward("purchase");
            game.Hub.Refresh();
            yield return WaitReal(0.5f);
            Audit();
            _hubs.Add(hub);
            _measure = false;
        }

        static int AffordableChoices(GameSession S)
        {
            int n = 0;
            var next = S.NextTool();
            if (next != null && S.S.money >= next.price) n++;
            // (a fitting passed over this morning still counts: it was a choice the money allowed, pass 94)
            foreach (var u in S.Data.upgrades)
            {
                var st = S.CanBuy(u);
                if (st == BuyResult.Ok || st == BuyResult.Fitted && u.id != S.S.fittedId && S.OnBenchToday(u) && S.S.money >= S.Price(u)) n++;
            }
            foreach (var c in S.Data.cannons) if (S.S.money >= c.price && S.FreeSlot() >= 0) { n++; break; }
            return n;
        }

        /// <summary>
        /// The morning fitting (pass 94): fit whatever sent Pip home yesterday (air → the suit, a full pouch → the Teacup),
        /// otherwise the tool. Keeps half the next tool's price in hand once it's within three purses, like Shop.
        /// </summary>
        string ChooseFitting(GameSession S)
        {
            if (S.FittedToday) return null;
            var next = S.NextTool();
            long reserve = next != null && next.price < S.S.money * 3 ? next.price / 2 : 0;
            string want = _lastHomeWhy == "air" ? "suit" : _lastHomeWhy == "pouch" ? "teacup" : "tools";
            UpgradeDef pick = null;
            foreach (var u in S.FittingOffer())
            {
                if (S.CanBuy(u) != BuyResult.Ok || S.S.money - S.Price(u) < reserve && S.Price(u) > 100) continue;
                if (pick == null || (u.group == want) && pick.group != want || (u.group == want) == (pick.group == want) && S.Price(u) < S.Price(pick)) pick = u;
            }
            return pick != null && S.Buy(pick.id) == BuyResult.Ok ? pick.id : null;
        }
        string _lastHomeWhy;
        string _lastReqKind;   // yesterday's request kind: the bot takes the dive only after a day off curios
        bool _daredYesterday;  // pass 105: not two dares in a row
        int _daresTaken, _daresWon; long _dareLost;
        int _cueSerial; float _cueShotAt = -99f;   // the events' film cues (a shot as each moment comes into frame)
        readonly List<string> _sites = new List<string>();

        List<string> Shop(GameSession S)
        {
            var bought = new List<string>();
            for (int guard = 0; guard < 20; guard++)
            {
                // a player follows the hub's goal bar: the nearest buy that changes play (a tool, the first cannon,
                // a helper), so the bot buys what it points at the moment it can afford it
                if (S.NextGoal(out _, out _, out _, out string gk, out string gid) && S.BuyGoal() == BuyResult.Ok) { bought.Add(gk + ":" + (gid ?? "slot")); continue; }
                var next = S.NextTool();
                if (next != null && S.BuyTool(next.id) == BuyResult.Ok) { bought.Add("tool:" + next.id); continue; }
                // keep saving for the next tool once it's within reach
                long reserve = next != null && next.price < S.S.money * 3 ? next.price / 2 : 0;
                UpgradeDef best = null; long bestPrice = long.MaxValue;
                foreach (var u in S.Data.upgrades)
                {
                    if (S.CanBuy(u) != BuyResult.Ok) continue;
                    long p = S.Price(u);
                    if (S.S.money - p < reserve) continue;
                    if (p < bestPrice) { bestPrice = p; best = u; }
                }
                if (best != null && S.Buy(best.id) == BuyResult.Ok) { bought.Add(best.id); continue; }
                break;
            }
            foreach (var p in S.Data.poppers)
                if (p.kind != "beacon" && S.PopperCount(p.id) == 0 && S.S.money > p.packPrice * 6)
                    if (S.BuyPopperPack(p.id) == BuyResult.Ok) bought.Add("pop:" + p.id);
            return bought;
        }

        // ───────────────────────── shift ─────────────────────────
        readonly List<Vector3> _ore = new List<Vector3>();
        Vector3 _target; bool _hasTarget; float _targetSince; string _targetKind = "";
        Vector3 _lastPos; float _stillTime; float _jumpHold;
        Vector3 _progPos; float _progAt; int _progHits;   // the seconds-long watchdog (pass 95)

        IEnumerator PlayShift(int day)
        {
            var S = game.Session;
            InputReader.Instance.source = InputSource.Bot;
            inp.ClearFrame(); inp.mine = inp.jump = inp.bungee = false; inp.move = Vector2.zero;
            float launchT = Time.realtimeSinceStartup;
            game.Launch(S.AutoSite());
            _modeTag = "landing";
            var sc = game.Shift;
            sc.Tool.Hit += OnToolHit;                       // Pip and the tool are rebuilt every shift
            sc.Tool.BlockedByHardness += _ => _blocked++;
            // pass 105: a still of the landing shot, the Teacup coming down with the site's own landmark behind it
            bool landShot = false;
            while (sc.State == ShiftController.Phase.Landing)
            {
                // (by the landing's own clock: the cup is a metre off the pad at 1.55 s of 2.2)
                if (!landShot && sc.PhaseTime > 1.55f) { landShot = true; StartCoroutine(Shot($"d{day}_landing")); }
                yield return null;
            }
            if (_landingSeconds < 0) _landingSeconds = Time.realtimeSinceStartup - launchT;
            _modeTag = "shift";
            _measure = true;
            var rec = new Dictionary<string, object> { ["day"] = S.S.day };
            // pass 105: where it landed (each site has its own ground now)
            string siteId = sc.Site >= 0 && sc.Site < S.Data.sites.Length ? S.Data.sites[sc.Site].id : "?";
            rec["site"] = siteId; _sites.Add(siteId);
            _cueSerial = sc.Events != null ? sc.Events.FilmCueSerial : 0;
            float start = Time.time, startClock = _playClock;
            int hits0 = _hits, stuck0 = _stuck, blocked0 = _blocked, rewards0 = _rewardTimes.Count;
            int finds0 = S.S.finds.Count;
            var request = S.S.activeRequest;            // AdvanceDay clears it, so keep it for the report
            var shiftState = S.Shift;                   // (EndShift drops it: keep it for the event costs)
            int shells0 = Automation.ShellsInView;
            // pass 95: the impact layer and the events, per shift (breakthroughs, rubble thrown, pebbles aimed into the
            // frame, the wreck seen a second after the crash)
            var imp0 = new long[ImpactKeys.Length];
            for (int i = 0; i < ImpactKeys.Length; i++) imp0[i] = Telemetry.Get(ImpactKeys[i]);
            _rampDir = Vector3.zero; _rampGaveUp = false; _rampLogAt = -10f; _bankPauseUntil = -1f; _shelterSet = false; _geodeSide = 0; _curioSide = 0; _depthSide = 0;
            var shiftEvents = new List<string>();
            _hasTarget = false; _lastPos = sc.Pip.transform.position; _stillTime = 0;
            _progPos = _lastPos; _progAt = 0f; _progHits = _hits;
            float nextScan = 0, nextAudit = 2f, nextPopper = 15f;
            bool goingHome = false, banking = false;
            string homeWhy = null;
            float bankSince = 0f;
            int banks0 = _banks;
            float firstHitClock = -1;
            int hitsAtStart = _hits;

            while (sc.State == ShiftController.Phase.Playing)
            {
                float dt = Time.deltaTime;
                _playClock += dt;
                float t = Time.time - start;
                inp.ClearFrame();
                var pip = sc.Pip;
                var p = pip.transform.position;
                var up = pip.Up;
                if (sc.Events != null && sc.Events.Current != ShiftEvents.Kind.None)
                {
                    var ek = sc.Events.Current.ToString();
                    _eventsSeen.Add(ek);
                    if (!shiftEvents.Contains(ek)) shiftEvents.Add(ek);
                }
                // an event asked for its moment to be filmed (the satellite falling and down, the comet, the hiccup): a
                // shot now, the camera is framing it
                if (sc.Events != null && sc.Events.FilmCueSerial != _cueSerial)
                {
                    _cueSerial = sc.Events.FilmCueSerial;
                    if (Time.realtimeSinceStartup - _cueShotAt > 1.2f)
                    {
                        _cueShotAt = Time.realtimeSinceStartup;
                        StartCoroutine(Shot($"d{day}_ev_{sc.Events.FilmCue}"));
                    }
                }
                if (firstHitClock < 0 && _hits > hitsAtStart) { firstHitClock = t; if (_firstHitAfterLaunch < 0) _firstHitAfterLaunch = t; }

                // camera inside solid rock with no cut-away = the player sees the inside of a wall
                _camFrames++;
                var camPos = game.Cam.transform.position;
                if (game.World.SampleDensity(camPos) > VoxelWorld.Iso + 12 && !sc.CamRig.CutawayActive) _camInRockFrames++;
                // Pip in the picture? Chest inside the frame and above the air bar; hidden = the rig hid Pip because
                // the lens came too close
                {
                    var vp = game.Cam.WorldToViewportPoint(p + up * 0.8f);
                    bool hidden = sc.CamRig.TooClose;
                    bool off = vp.z <= 0f || vp.x < 0.03f || vp.x > 0.97f || vp.y < 0.12f || vp.y > 0.97f;
                    if (hidden) _pipHidden++; else if (off) _pipOff++;
                    if (sc.CamRig.InBeat) { _beatFrames++; if (hidden || off) _beatLost++; }
                }

                // ── go home? ──
                var sh = S.Shift;
                float eta = sc.BungeeEta + 6f;
                bool full = S.CargoUsed() >= S.CargoCapacity * 0.97f;
                // Clover's request still in hand and air to spare: a full pouch doesn't end the shift (eval18's day 2
                // banked mid-ramp at 2 of 6 m down, the walk back stuck, and the bungee ended the day). A ramp request
                // keeps digging with a full pouch; the others bank and go out again.
                bool reqBusy = RequestBusy(sc, S, sh, t);
                bool rampBusy = reqBusy && (S.S.activeRequest.kind == "depth" || S.S.activeRequest.kind == "curio");
                // a full pouch with plenty of air left: walk it back to the Teacup, bank it, and go out again
                // (the same test the game's prompt uses: a trip that leaves no air for another load is a dead tail)
                if (!goingHome && full && !banking && sc.WorthBankTrip && t < 200f && !rampBusy && t >= _bankPauseUntil)
                { banking = true; bankSince = t; _hasTarget = true; _target = sc.BoardPoint; _targetKind = "bank"; _forRequest = false; _targetSince = t; _bankBest = float.MaxValue; _bankBestAt = t; }
                if (banking)
                {
                    _target = sc.BoardPoint; _targetSince = t;
                    // a walk back that has stopped closing in (a wall between Pip and the Teacup) becomes a bungee:
                    // eval16's day 4 stood 28 s against a ledge with a full pouch
                    float dHome = Vector3.Distance(p, sc.BoardPoint);
                    if (dHome < _bankBest - 1f) { _bankBest = dHome; _bankBestAt = t; }
                    else if (t - _bankBestAt > 6f)
                    {
                        banking = false; _hasTarget = false;
                        if (reqBusy) { _bankPauseUntil = t + 20f; Log($"bank walk blocked day {S.S.day} t={t:0}, back to the request"); }
                        else { goingHome = true; Log($"bank walk blocked day {S.S.day} t={t:0}, bungee"); }
                    }
                    if (S.CargoUsed() < 0.5f) { banking = false; _hasTarget = false; _banks++; if (!sc.WorthGoingOut && !reqBusy) goingHome = true; }
                    else if (t - bankSince > 25f || sh.air < eta) { banking = false; _hasTarget = false; if (!reqBusy || sh.air < eta) goingHome = true; else _bankPauseUntil = t + 20f; }
                }
                if (!goingHome && ((full && !banking && !reqBusy) || sh.air < eta || t > 240f)) goingHome = true;
                // what sent Pip home, for telemetry (pass 87: air, not the pouch, should end most shifts)
                if (goingHome && homeWhy == null)
                {
                    homeWhy = sh.air < eta ? "air" : full ? "pouch" : t > 240f ? "time" : "bank";
                    rec["airLeftAtHome"] = Mathf.Round(sh.air); rec["airMax"] = Mathf.Round(sh.airMax);
                    rec["pouchAtHome"] = $"{S.CargoUsed():0}/{S.CargoCapacity:0}";
                }
                if (goingHome)
                {
                    inp.bungee = true; inp.move = Vector2.zero; inp.mine = false;
                    yield return null;
                    continue;
                }

                // ── trouble: ride it out under rock when Clover asked for that ──
                var ev = sc.Events;
                bool satDown = ev != null && ev.Current == ShiftEvents.Kind.Satellite && ev.Marker.HasValue;
                bool shelterReq = S.S.activeRequest != null && !S.S.activeRequest.complete && S.S.activeRequest.kind == "shelter";
                if (shelterReq && ev != null && ev.ShowShelter && ev.Sheltered)
                {
                    // under cover: wait it out (the shower thumps the roof; the sneeze can't reach 4 m down)
                    inp.move = Vector2.zero; inp.mine = false; _stillTime = 0f;
                    if (t >= nextAudit) { Audit(); nextAudit = t + 2.5f; }
                    if (Time.realtimeSinceStartup - _lastShotTime > 7f) StartCoroutine(Shot($"d{day}_s{_shotIndex:000}"));
                    yield return null;
                    continue;
                }

                // ── scan / pick a target ──
                if (t >= nextScan) { inp.scanPressed = true; nextScan = t + 12f; }
                bool reached = _hasTarget && (_targetKind == "ore" && game.World.SampleDensity(_target) < VoxelWorld.Iso
                                              || _forRequest && (S.S.activeRequest == null || S.S.activeRequest.complete)
                                              || _targetKind == "ramp" && Vector3.Dot(p - _target, _rampUp) < 0.8f
                                              // a satellite down: a player drops everything and races for the salvage
                                              || satDown && _targetKind != "satellite" && _targetKind != "bank" && Vector3.Distance(ev.Marker.Value, p) < 50f
                                              || _targetKind == "satellite" && !satDown
                                              // pass 105: a comet crystal or hiccup gem grabbed (or gone), or a better one
                                              || _targetKind == "crystal" && (ev == null || !ev.NearestCrystal(_target, 0.8f, out _))
                                              || _targetKind == "gem" && (ev == null || !ev.NearestGem(_target, 1.2f, out _))
                                              || _targetKind != "crystal" && _targetKind != "gem" && _targetKind != "bank" && _targetKind != "satellite"
                                                 && ev != null && (ev.NearestCrystal(p, 16f, out _) || ev.NearestGem(p, 12f, out _))
                                              || shelterReq && ev != null && ev.ShowShelter && _targetKind != "shelter");
                if (!_hasTarget || reached || t - _targetSince > 20f) PickTarget(sc, S, p, up, t);

                // ── steer camera at the target and walk/dig toward it ──
                var toT = _target - p;
                var tang = Vector3.ProjectOnPlane(toT, up);
                var cam = game.Cam.transform;
                var camFwdT = Vector3.ProjectOnPlane(cam.forward, up);
                float yawErr = tang.sqrMagnitude > 0.04f ? Vector3.SignedAngle(camFwdT, tang, up) : 0f;
                var aimDir = (_target - sc.CamRig.AimOrigin).normalized;
                float wantPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(Vector3.Dot(aimDir, up), -1f, 1f)) * Mathf.Rad2Deg, -25f, 44f);
                float pitchErr = wantPitch - sc.CamRig.Pitch;
                float k = Mathf.Clamp01(dt * 8f);
                inp.look = new Vector2(Mathf.Clamp(yawErr * k, -12f, 12f), -Mathf.Clamp(pitchErr * k, -8f, 8f));
                float tangDist = tang.magnitude;
                float below = Vector3.Dot(p - _target, up);
                // close enough to dig toward it: keep mining and creep forward, which cuts a ramp down to the ore
                bool near = tangDist < 2.5f + Mathf.Max(0, below) * 0.8f;
                if (tangDist < 1.2f) yawErr = 0f;                                  // don't spin when it's straight below
                inp.look = new Vector2(Mathf.Clamp(yawErr * k, -12f, 12f), inp.look.y);
                inp.move = new Vector2(0, near && !banking ? 0.45f : 1f);
                inp.mine = banking ? _stillTime > 0.8f : near || _stillTime > 0.8f || (sc.Tool.HasTarget && !sc.Tool.TargetTooHard && Vector3.Distance(sc.Tool.TargetPoint, _target) < 4f);
                // pass 105: a crystal or a floating gem is picked up, not dug: walk right under it (dig only if blocked)
                if (_targetKind == "crystal" || _targetKind == "gem")
                {
                    inp.move = new Vector2(0, tangDist < 0.6f ? 0f : tangDist < 2f ? 0.5f : 1f);
                    inp.mine = _stillTime > 0.8f;
                }
                // in a pit with the race overhead (the wreck, a crystal on the rim): climb, jetpack and all
                if ((_targetKind == "satellite" || _targetKind == "crystal") && below < -2.5f && tangDist < 10f) inp.jump = true;

                // ── stuck handling ──
                float moved = Vector3.Distance(p, _lastPos);
                _lastPos = p;
                bool tryingToMove = inp.move.sqrMagnitude > 0.05f;
                bool digging = sc.Tool.Firing && sc.Tool.HasTarget && !sc.Tool.TargetTooHard;
                if (tryingToMove && moved < 0.6f * dt && !digging) _stillTime += dt; else _stillTime = Mathf.Max(0, _stillTime - dt * 2f);
                if (_stillTime > 1.5f && _jumpHold <= 0) _jumpHold = 0.6f;
                if (_jumpHold > 0) { _jumpHold -= dt; inp.jump = true; if (_jumpHold > 0.55f) inp.jumpPressed = true; }
                if (_stillTime > 8f) { _stuck++; Log($"stuck day {S.S.day} t={t:0} at depth {sc.Depth:0.0} target {_targetKind}"); _stillTime = 0; _hasTarget = false; if (_targetKind == "ramp") _rampGaveUp = true; }
                // the same over seconds, not frames: no hit and under 1.5 m in 10 s is stuck too. bot_s7saw's day 1 banked
                // at the Teacup and stood beside it for 100 s with stuck 0 (nothing in the frame test fired); this logs
                // what the bot thought it was doing and sends it off to the side to dig
                if (banking) { _progAt = t; _progPos = p; _progHits = _hits; }
                else if (t - _progAt > 10f)
                {
                    if (Vector3.Distance(p, _progPos) < 1.5f && _hits == _progHits)
                    {
                        _stuck++;
                        Log($"stuck (no progress 10 s) day {S.S.day} t={t:0} target {_targetKind} {Vector3.Distance(p, _target):0.0} m, move {inp.move.y:0.00} mine {inp.mine} firing {sc.Tool.Firing} hasTarget {sc.Tool.HasTarget} onPad {sc.Tool.OnPad} still {_stillTime:0.0}");
                        if (_targetKind == "ramp") _rampGaveUp = true;
                        var aside = Vector3.ProjectOnPlane(UnityEngine.Random.onUnitSphere, up).normalized;
                        if (aside.sqrMagnitude < 0.5f) aside = Vector3.ProjectOnPlane(pip.transform.right, up).normalized;
                        _target = p + aside * 4f - up * 2f; _targetKind = "dig"; _hasTarget = true; _forRequest = false; _targetSince = t;
                        _jumpHold = 0.6f;
                    }
                    _progAt = t; _progPos = p; _progHits = _hits;
                }
                // (an anchored ramp re-picks the same spot, so rock too hard for the tool ends the ramp for the day)
                // (a curio ramp tries two other sides first, like a geode approach: bot_r3's day 5 met a vein its tool couldn't
                // cut 10 m from the curio, gave the request up without a word and filled the pouch instead)
                if (sc.Tool.TargetTooHard && sc.Tool.Firing && t - _targetSince > 3f)
                {
                    _hasTarget = false;
                    bool curioRamp = S.S.activeRequest != null && S.S.activeRequest.kind == "curio" && (_targetKind == "ramp" || _targetKind == "curio-dig");
                    bool depthRamp = S.S.activeRequest != null && S.S.activeRequest.kind == "depth" && _targetKind == "ramp";
                    if (curioRamp && _curioSide < 2) { _curioSide++; _rampDir = Vector3.zero; Log($"day {S.S.day} t={t:0} curio ramp: rock too hard, trying side {_curioSide + 1} of 3"); }
                    // (pass 105: a depth ramp turns a third of the way round from where it stands, twice, before it gives up)
                    else if (depthRamp && _depthSide < 2)
                    {
                        _depthSide++;
                        _rampDir = Quaternion.AngleAxis(120f, _rampUp) * _rampDir; _rampOrigin = p;
                        Log($"day {S.S.day} t={t:0} depth ramp: rock too hard, turning (side {_depthSide + 1} of 3)");
                    }
                    else if (_targetKind == "ramp" || _targetKind == "curio-dig") { _rampGaveUp = true; Log($"day {S.S.day} t={t:0} gave up the {_targetKind}: rock too hard for the tool"); }
                    if (_targetKind == "geode") _geodeSide++;
                }

                // ── gadgets ──
                if (t >= nextPopper && near && !banking)
                {
                    foreach (var pd in S.Data.poppers) if (pd.kind != "beacon" && S.PopperCount(pd.id) > 0) { inp.popperPressed = true; break; }
                    nextPopper = t + 20f;
                }

                if (t >= nextAudit) { Audit(); nextAudit = t + 2.5f; }
                if (Time.realtimeSinceStartup - _lastShotTime > 7f) StartCoroutine(Shot($"d{day}_s{_shotIndex:000}"));
                yield return null;
            }
            _measure = false;
            inp.ClearFrame(); inp.mine = inp.bungee = inp.jump = false; inp.move = Vector2.zero;
            bool blackout = sc.State == ShiftController.Phase.Blackout;
            if (blackout) _blackouts++;
            _modeTag = "leaving";
            while (game.Current == GameRoot.Mode.Shift) yield return null;
            InputReader.Instance.source = InputSource.Human;
            _modeTag = "summary";

            rec["seconds"] = Time.time - start;
            rec["hits"] = _hits - hits0;
            rec["stuck"] = _stuck - stuck0;
            rec["blocked"] = _blocked - blocked0;
            rec["rewards"] = _rewardTimes.Count - rewards0;
            rec["blackout"] = blackout;
            rec["dugByHand"] = S.S.history.Count > 0 ? S.S.history[S.S.history.Count - 1].dugByHand : 0f;
            rec["earned"] = S.S.history.Count > 0 ? S.S.history[S.S.history.Count - 1].earned : 0;
            rec["curios"] = S.S.finds.Count - finds0;
            rec["bankTrips"] = _banks - banks0;
            rec["firstHit"] = firstHitClock;
            rec["destroyedPct"] = S.Destroyed01 * 100f;
            rec["maxDepth"] = S.S.history.Count > 0 ? S.S.history[S.S.history.Count - 1].maxDepth : 0f;
            rec["events"] = shiftEvents;
            rec["homeWhy"] = homeWhy ?? (blackout ? "blackout" : "other");
            _lastHomeWhy = homeWhy;
            // what the trouble cost or paid (pass 88), and the cannon shells that landed in view
            if (shiftState != null)
            {
                rec["bonks"] = shiftState.bonks;
                rec["bonkAir"] = shiftState.bonkAir;
                rec["bonkOre"] = shiftState.bonkOre;
                rec["sunAir"] = shiftState.sunAir;
                rec["salvage"] = shiftState.salvage;
                rec["satRaced"] = shiftState.satRaced;
                rec["eventClean"] = shiftState.eventClean;
                rec["cometCaught"] = shiftState.cometCaught;
                rec["hiccupGems"] = shiftState.hiccupGems;
                rec["eventCash"] = shiftState.eventCash;
                rec["satGrabSecs"] = shiftState.satGrabSecs;
            }
            rec["shellsInView"] = Automation.ShellsInView - shells0;
            for (int i = 0; i < ImpactKeys.Length; i++) rec[ImpactKeys[i]] = Telemetry.Get(ImpactKeys[i]) - imp0[i];
            if (request != null)
            {
                _requestKinds.Add(request.kind);
                rec["request"] = request.text;
                rec["requestKind"] = request.kind;
                rec["requestProgress"] = request.progress;
                rec["requestAmount"] = request.amount;
                rec["requestDone"] = request.complete;
                if (request.complete) _requestsDone++;
                if (request.stake > 0)
                {
                    rec["dareStake"] = request.stake;
                    if (request.complete) _daresWon++;
                    else { _dareLost += request.stake; rec["dareLost"] = request.stake; }
                }
                _requestsTried++;
            }
            _shifts.Add(rec);
            Log($"day {day}: {rec["seconds"]:0}s, hits {rec["hits"]}, rewards {rec["rewards"]}, stuck {rec["stuck"]}, blackout {blackout}, destroyed {S.Destroyed01 * 100f:0.000}%");
        }

        float _bankBest = float.MaxValue, _bankBestAt;
        float _bankPauseUntil = -1f;   // a bank walk that got stuck mid-request: don't try again for a while
        bool _shelterSet; Vector3 _shelterTarget;
        float _rampDepth = -1f;        // a curio ramp ends at the curio's own depth below its start
        int _curioSide;                // sides of the curio tried so far today (hard rock on the way)
        int _depthSide;                // turns of a depth ramp so far today (hard rock on the way, pass 105)
        int _geodeSide;                // approaches to the geode blocked by hard rock so far today
        int _requestsDone, _requestsTried;
        readonly List<string> _requestKinds = new List<string>();

        /// <summary>
        /// Clover's request is still in play and there's air to chase it: a ramp or a geode not reached yet, or
        /// today's trouble (the satellite race, riding out the shower) still to come.
        /// </summary>
        bool RequestBusy(ShiftController sc, GameSession S, ShiftState sh, float t)
        {
            var rq = S.S.activeRequest;
            if (rq == null || rq.complete || t > 200f || sh.air < sh.airMax * 0.4f) return false;
            switch (rq.kind)
            {
                case "depth": case "curio": return !_rampGaveUp;
                case "geode": return true;
                case "satellite": case "shelter":
                    return sc.Events != null && sc.Events.Planned != ShiftEvents.Kind.None && sc.Events.Phase != ShiftEvents.Stage.Done;
            }
            return false;
        }
        Vector3 _rampDir;   // a depth request's heading, kept for the shift
        Vector3 _rampOrigin, _rampUp;   // where the ramp starts and "down" there: the ramp is a fixed slope from that spot
        bool _rampGaveUp;   // strayed or short of air: leave the request for the day
        float _rampLogAt;
        bool _forRequest;   // the current target is a request's (a depth ramp or a geode): drop it once the request is done

        void PickTarget(ShiftController sc, GameSession S, Vector3 p, Vector3 up, float t)
        {
            using var __probe = Telemetry.Watch("PlayBot.PickTarget");
            _targetSince = t;
            _hasTarget = true;
            _forRequest = false;
            var rq = S.S.activeRequest;
            var ev = sc.Events;
            // a satellite down within reach: race for it (the salvage cools by the second)
            if (ev != null && ev.Current == ShiftEvents.Kind.Satellite && ev.Marker.HasValue && Vector3.Distance(ev.Marker.Value, p) < 50f)
            {
                _target = ev.Marker.Value; _targetKind = "satellite"; _forRequest = rq != null && rq.kind == "satellite";
                Log($"day {S.S.day} t={t:0} racing for the satellite, {Vector3.Distance(_target, p):0} m");
                return;
            }
            // pass 105: comet crystals and the hiccup's floating gems are money lying about: a player grabs them first
            if (ev != null && ev.NearestGem(p, 12f, out var gem))
            {
                _target = gem; _targetKind = "gem"; _forRequest = rq != null && rq.kind == "hiccup";
                return;
            }
            if (ev != null && ev.NearestCrystal(p, 16f, out var crystal))
            {
                _target = crystal; _targetKind = "crystal"; _forRequest = rq != null && rq.kind == "comet";
                return;
            }
            // "ride out the shower": dig in the moment it's announced, a short steep tunnel ahead (rock overhead
            // is a roof; 4 m down is shade from the sneeze)
            if (rq != null && !rq.complete && rq.kind == "shelter" && ev != null && ev.ShowShelter)
            {
                if (!_shelterSet)
                {
                    var f = Vector3.ProjectOnPlane(game.Cam.transform.forward, up);
                    f = f.sqrMagnitude > 0.01f ? f.normalized : Vector3.ProjectOnPlane(p - sc.PadPos, up).normalized;
                    _shelterTarget = p + f * 2.5f - up * 4.5f; _shelterSet = true;
                    Log($"day {S.S.day} t={t:0} digging in for \"{rq.text}\"");
                }
                _target = _shelterTarget; _targetKind = "shelter"; _forRequest = true;
                return;
            }
            // the seam painted by the door comes first, as the day-1 tip says ("See the glowing, colourful rock?
            // That's ore!"): a curio 20 m off used to pull the bot past it into 28 s of bare Fluffstone (eval12)
            if (t < 25f && S.CargoUsed() < 1f && S.Shift.banked < 1f)
            {
                Scanner.FindOre(game.World, p, 12f, 1, S.ToolTier, _ore, 24);
                float bd = float.MaxValue; Vector3 bo = default;
                foreach (var o in _ore)
                {
                    if (game.World.SampleDensity(o) < VoxelWorld.Iso) continue;
                    float d = Vector3.Distance(o, p) + Mathf.Max(0, Vector3.Dot(p - o, up)) * 1.1f;
                    if (d < bd) { bd = d; bo = o; }
                }
                if (bd < 14f) { _target = bo; _targetKind = "ore"; return; }
            }
            // a visible curio close by beats everything else, except the curio Clover asked for (bot_r4's day 5 walked to
            // a TV remote and the satellite first and reached its request's ramp at t=76 with 30% air)
            bool curioJob = rq != null && !rq.complete && rq.kind == "curio" && !_rampGaveUp && t > 10f;
            if (sc.Finds != null && !curioJob)
                foreach (var it in sc.Finds.Items)
                    if (it.t && it.t.gameObject.activeInHierarchy && !it.buried && !it.floating && Vector3.Distance(it.anchor, p) < 30f)
                    { _target = it.anchor; _targetKind = "curio"; return; }
            // "dig up the curio: under Frown Crater, 10 m down": find the hinted curio's spot and ramp down to it from
            // the side away from the pad (Padstone can't be dug), at the same 53° slope as a depth ramp
            if (rq != null && !rq.complete && rq.kind == "curio" && !_rampGaveUp && t > 10f && sc.Finds != null)
            {
                CurioField.Pickup cp = null;
                foreach (var it in sc.Finds.Items) if (it.def.id == rq.target && it.t) { cp = it; break; }
                if (cp == null) { _rampGaveUp = true; Log($"day {S.S.day} curio {rq.target} isn't at this site"); }
                else
                {
                    var w = game.World;
                    var cUp = (cp.anchor - w.Center).normalized;
                    if (_rampDir.sqrMagnitude < 0.5f)
                    {
                        var away = Vector3.ProjectOnPlane(cp.anchor - sc.PadPos, cUp);
                        away = away.sqrMagnitude > 0.25f ? away.normalized : Vector3.ProjectOnPlane(p - cp.anchor, cUp).normalized;
                        if (_curioSide > 0) away = Quaternion.AngleAxis(_curioSide * 120f, cUp) * away;
                        float depthC = Mathf.Max(1f, Vector3.Dot(w.SurfacePoint(cUp) - cp.anchor, cUp));
                        // (pass 105: not from the top of a spike or a boulder: the sites have landmarks round them now.
                        // Turn the ramp's side until its start lies on the ground, no higher than the ground over the curio)
                        var over = w.SurfacePoint(cUp);
                        var away0 = away;
                        for (int a = 0; a < 7; a++)
                        {
                            away = Quaternion.AngleAxis((a % 2 == 1 ? 1f : -1f) * ((a + 1) / 2) * 50f, cUp) * away0;
                            _rampOrigin = w.SurfacePoint((cp.anchor + away * Mathf.Max(2f, depthC * 0.75f) - w.Center).normalized);
                            if (Vector3.Dot(_rampOrigin - over, cUp) < 2f) break;
                        }
                        _rampUp = cUp; _rampDir = -away;
                        _rampDepth = Mathf.Max(1f, Vector3.Dot(_rampOrigin - cp.anchor, cUp));
                        Log($"day {S.S.day} t={t:0} curio {rq.target}: {_rampDepth:0.0} m down, ramp from {Vector3.Distance(p, _rampOrigin):0} m away");
                    }
                    float sideways = Vector3.ProjectOnPlane(p - _rampOrigin, _rampUp).magnitude;
                    if (sideways > 40f || S.Shift.air < S.Shift.airMax * 0.4f)
                    {
                        _rampGaveUp = true;
                        Log($"day {S.S.day} t={t:0} gave up the curio ramp: {sideways:0} m off its start, air {S.Shift.air:0}");
                    }
                    else
                    {
                        // targets 3 m deeper than Pip on a 53° line that ends at the curio itself, followed until Pip is
                        // nearly on it (the pickup reaches 2.1 m) and up to 2 m past its depth. Aiming at the curio from
                        // 4 m out put it steeper than the camera's 44° limit, so the dig ran over its top (bot_r4's day 2
                        // spent its last 20 s 3.6 m from the Rubber Chicken)
                        float below0 = Vector3.Dot(_rampOrigin - p, _rampUp);
                        float down = Mathf.Min(Mathf.Max(0f, below0) + 3f, _rampDepth + 2f);
                        bool last = Vector3.Distance(p, cp.anchor) < 2.6f || below0 >= _rampDepth + 1f;
                        _target = last ? cp.anchor : cp.anchor - _rampDir * ((_rampDepth - down) * 0.75f) + _rampUp * (_rampDepth - down);
                        _targetKind = last ? "curio-dig" : "ramp";
                        _forRequest = true;
                        if (t - _rampLogAt > 2f) { _rampLogAt = t; Log($"day {S.S.day} t={t:0} curio ramp: {Vector3.Distance(p, cp.anchor):0.0} m from it"); }
                        return;
                    }
                }
            }
            // a "reach N m below the pad" request: a player tunnels down for it from 10 s in (it was 25 s, with a
            // target 6 m under wherever Pip stood) and keeps going until the request is done. Eval16 and eval17 both
            // missed "Reach 8 m below the pad"
            if (rq != null && !rq.complete && rq.kind == "depth" && !_rampGaveUp && t > 10f)
            {
                // a ramp: a fixed 53° slope from where it starts (near the pad, away from it: Padstone can't be dug),
                // with the target 3 m deeper than Pip along it, so Pip has to dig down to follow it. Targets used to be
                // placed relative to Pip with a fixed world heading: Pip crept forward over the surface, and once the
                // curve of the rock tipped that heading toward "up" the target was re-picked every frame. Eval18's
                // bot walked 84 m from the pad that way, logged 8,696 lines and ran out of air.
                if (_rampDir.sqrMagnitude < 0.5f)
                {
                    var away = Vector3.ProjectOnPlane(p - sc.PadPos, up);
                    _rampDir = away.sqrMagnitude > 1f ? away.normalized : Vector3.ProjectOnPlane(game.Cam.transform.forward, up).normalized;
                    _rampOrigin = p; _rampUp = up;
                }
                float sideways = Vector3.ProjectOnPlane(p - _rampOrigin, _rampUp).magnitude;
                if (sideways > 25f || S.Shift.air < S.Shift.airMax * 0.45f)
                {
                    _rampGaveUp = true;
                    Log($"day {S.S.day} t={t:0} gave up the ramp for \"{rq.text}\": {rq.progress:0.0} of {rq.amount:0} m, {sideways:0} m off its start, air {S.Shift.air:0}");
                }
                else
                {
                    float down = Mathf.Max(0f, Vector3.Dot(_rampOrigin - p, _rampUp)) + 3f;
                    _target = _rampOrigin + _rampDir * (down * 0.75f) - _rampUp * down;
                    _targetKind = "ramp";
                    _forRequest = true;
                    if (t - _rampLogAt > 2f) { _rampLogAt = t; Log($"day {S.S.day} t={t:0} ramp for \"{rq.text}\": {rq.progress:0.0} of {rq.amount:0} m"); }
                    return;
                }
            }
            // "crack open a hollow geode": head for the nearest one and dig into the top of its crystal lining. Rock
            // too hard for the tool on the way in (a Starjam vein over a day-1 geode, bot_r1) swings the approach a
            // third of the way round the geode, to its shoulder on another side
            if (rq != null && !rq.complete && rq.kind == "geode")
            {
                float gd = float.MaxValue; Vector3 gp = default;
                foreach (var g in S.S.geodes)
                {
                    if (g.cracked) continue;
                    var gUp = (g.pos - game.World.Center).normalized;
                    var top = g.pos + gUp * (g.radius - 0.5f);
                    if (_geodeSide > 0)
                    {
                        var round = Quaternion.AngleAxis(_geodeSide * 120f, gUp) * Vector3.ProjectOnPlane(p - g.pos, gUp).normalized;
                        top = g.pos + (gUp * 0.55f + round * 0.85f).normalized * (g.radius - 0.4f);
                    }
                    float d = Vector3.Distance(top, p);
                    if (d < gd) { gd = d; gp = top; }
                }
                if (gd < 45f)
                {
                    _target = gp; _targetKind = "geode"; _forRequest = true;
                    Log($"day {S.S.day} t={t:0} geode {gd:0} m away");
                    return;
                }
            }
            // the best ore voxel this tool can mine: near is good, but deep veins pay 1.5-2x, so a player weighs
            // the climb down against the richer ore
            Scanner.FindOre(game.World, p, 26f, 1, S.ToolTier, _ore, 48);
            float best = float.MaxValue; Vector3 bp = default;
            // a player who took "bring back 20 Rustroot" goes after Rustroot first
            byte reqOre = rq != null && !rq.complete && rq.kind == "ore" ? VoxelMaterials.FromKey(rq.target) : (byte)0;
            foreach (var o in _ore)
            {
                if (game.World.SampleDensity(o) < VoxelWorld.Iso) continue;
                float depth = Mathf.Max(0, Vector3.Dot(p - o, up));
                float d = (Vector3.Distance(o, p) + depth * 1.1f) / GameSession.DeepMulAt(sc.Depth + depth);
                if (reqOre != 0 && game.World.MaterialAt(o) == reqOre) d *= 0.4f;
                if (d < best) { best = d; bp = o; }
            }
            if (best < 60f) { _target = bp; _targetKind = "ore"; return; }
            // nothing scanned in reach: dig down a little way off to the side
            var side = Vector3.ProjectOnPlane(UnityEngine.Random.onUnitSphere, up).normalized;
            _target = p + side * 3f - up * 4f;
            _targetKind = "dig";
        }

        void OnToolHit(Vector3 point, DigResult r, bool crit)
        {
            _hits++;
            // the game reacts to the hit before this handler runs, so compare against the end of the previous frame
            _pending.Add(new PendingHit { frame = Time.frameCount, fx = _snapFx, sfx = _snapSfx, sfxLoop = _snapLoop, shake = _snapShake });
        }

        void Update()
        {
            // resolve hit feedback a few frames later (effects are emitted right after the hit event)
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var h = _pending[i];
                if (Time.frameCount - h.frame < 2) continue;
                bool fx = Telemetry.Get("fx") > h.fx;
                bool sfx = Telemetry.Get("sfx") > h.sfx || Telemetry.Get("sfx_loop") > h.sfxLoop;
                bool shake = Telemetry.Get("shake") > h.shake;
                if (fx) _hitsWithFx++;
                if (sfx) _hitsWithSfx++;
                if (fx || shake) _hitsWithShakeOrFx++;
                _pending.RemoveAt(i);
            }
        }

        int _snapFx, _snapSfx, _snapLoop, _snapShake;
        void LateUpdate()
        {
            _snapFx = Telemetry.Get("fx"); _snapSfx = Telemetry.Get("sfx"); _snapLoop = Telemetry.Get("sfx_loop"); _snapShake = Telemetry.Get("shake");
        }

        void Reward(string kind)
        {
            _rewardTimes.Add(_playClock);
            _rewardKinds.Add(kind);
        }

        void Audit() => StartCoroutine(AuditTwice());

        /// <summary>
        /// Audit now and again next frame; only problems seen both times count. Text whose content changed
        /// this frame has not been laid out yet, and a one-frame mismatch is invisible to a player.
        /// </summary>
        IEnumerator AuditTwice()
        {
            string mode = _modeTag;
            _uiIssues.Clear();
            UIAudit.Run(UIRoot.Instance.Root, _uiIssues);
            if (_uiIssues.Count == 0) yield break;
            var first = new HashSet<string>();
            // numbers in labels tick (distances, counts): compare without them
            foreach (var i in _uiIssues) first.Add(System.Text.RegularExpressions.Regex.Replace($"{i.kind}|{i.a}|{i.b}", "[0-9]", "#"));
            yield return null;
            if (_modeTag != mode) yield break;
            _uiIssues.Clear();
            UIAudit.Run(UIRoot.Instance.Root, _uiIssues);
            foreach (var i in _uiIssues)
            {
                var k = $"{i.kind}|{i.a}|{i.b}";
                if (!first.Contains(System.Text.RegularExpressions.Regex.Replace(k, "[0-9]", "#"))) continue;
                var key = $"{mode}|{k}";
                if (_uiIssueKeys.Add(key)) Log("ui issue " + key);
            }
        }

        // ───────────────────────── rendering + frame timing ─────────────────────────
        int _lastGc;

        IEnumerator RenderLoop()
        {
            var wait = new WaitForEndOfFrame();
            float last = Time.realtimeSinceStartup;
            while (true)
            {
                yield return wait;
                var cam = game.Cam;
                float r0 = Time.realtimeSinceStartup;
                int gc0 = System.GC.CollectionCount(0);
                if (cam && cam.isActiveAndEnabled)
                {
                    var prev = cam.targetTexture;
                    cam.targetTexture = _camRT;
                    cam.Render();
                    cam.targetTexture = prev;
                    var pa = RenderTexture.active;
                    RenderTexture.active = _camRT;
                    _px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    RenderTexture.active = pa;
                }
                float now = Time.realtimeSinceStartup;
                float ms = (now - last) * 1000f;
                float renderMs = (now - r0) * 1000f;          // the bot's own synced render (GPU + driver)
                float loopMs = ms - renderMs;                   // everything else: scripts, physics, the game's own render
                bool gcHere = gc0 != _lastGc; _lastGc = System.GC.CollectionCount(0);
                if (gcHere && _measure) Log($"GC #{_lastGc - _gcCollectStart} at play {_playClock:0}s in {_modeTag} (heap {System.GC.GetTotalMemory(false) / 1048576f:0} MB)");
                last = now;
                if (_measure && _shotPause == 0)
                {
                    _frameMs.Add(ms);
                    if (_modeTag == "shift") _shiftFrameMs.Add(ms);
                    if (ms > 33.4f)
                    {
                        var shc = game != null ? game.Shift : null;
                        string ctx = _modeTag == "shift" && shc != null ? $"[t{shc.PhaseTime:0.0} {_targetKind} ev:{(shc.Events != null ? shc.Events.Current + "/" + shc.Events.Phase : "-")}]" : "";
                        _hitches.Add((_playClock, $"{_modeTag} {ms:0}ms (loop {loopMs:0} sync {renderMs:0}{(gcHere ? " GC" : "")}) {ctx} {Telemetry.MarksSince(Time.frameCount - 1)}".TrimEnd()));
                    }
                }
            }
        }

        IEnumerator Shot(string name)
        {
            _lastShotTime = Time.realtimeSinceStartup;
            _shotIndex++;
            _shotPause++;                             // screenshots stall the GPU; keep them out of the stats
            yield return new WaitForEndOfFrame();
            // reuse two textures and composite in place (the bot must not make garbage of its own)
            if (_shotA == null) { _shotA = new Texture2D(W, H, TextureFormat.RGBA32, false); _shotB = new Texture2D(W, H, TextureFormat.RGBA32, false); }
            ReadInto(_camRT, _shotA);
            ReadInto(_uiRT, _shotB);
            var pa = _shotA.GetPixelData<Color32>(0);
            var pb = _shotB.GetPixelData<Color32>(0);
            for (int i = 0; i < pa.Length; i++)
            {
                var cb = pb[i]; var ca = pa[i];
                float al = cb.a / 255f;
                if (al > 0)
                {
                    ca.r = (byte)Mathf.Clamp(cb.r + ca.r * (1 - al), 0, 255);
                    ca.g = (byte)Mathf.Clamp(cb.g + ca.g * (1 - al), 0, 255);
                    ca.b = (byte)Mathf.Clamp(cb.b + ca.b * (1 - al), 0, 255);
                }
                ca.a = 255;
                pa[i] = ca;
            }
            _shotA.Apply();
            // encode into native memory and stream it out through one reused chunk: EncodeToJPG made ~300 KB of
            // managed garbage per shot, which the GC count then blamed on the game
            var jpg = ImageConversion.EncodeNativeArrayToJPG(pa, _shotA.graphicsFormat, (uint)W, (uint)H, 0, 82);
            using (var fs = new FileStream(Path.Combine(_out, "film", name + ".jpg"), FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                _jpgChunk ??= new byte[1 << 16];
                for (int at = 0; at < jpg.Length; at += _jpgChunk.Length)
                {
                    int len = Mathf.Min(_jpgChunk.Length, jpg.Length - at);
                    NativeArray<byte>.Copy(jpg, at, _jpgChunk, 0, len);
                    fs.Write(_jpgChunk, 0, len);
                }
            }
            jpg.Dispose();
            ShotLab.Run(game != null ? game.Cam : null, _camRT, Path.Combine(_out, "lab"), name);   // -shotlab only
            var shc = game != null ? game.Shift : null;
            if (shc != null && shc.State == ShiftController.Phase.Playing && shc.CamRig)
                Debug.Log($"[SHATTERDAY] bot: film {name} {shc.CamRig.Describe()}");
            yield return null;
            yield return null;
            _shotPause--;
        }

        Texture2D _shotA, _shotB;
        static void ReadInto(RenderTexture rt, Texture2D t)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            RenderTexture.active = prev;
        }

        static IEnumerator WaitReal(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        // ───────────────────────── report ─────────────────────────
        void Write()
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            string F(float v) => v.ToString("0.###", inv);
            string Pct(List<float> l, float q) { if (l.Count == 0) return "0"; var s = l.OrderBy(x => x).ToList(); return F(s[Mathf.Clamp((int)(q * (s.Count - 1)), 0, s.Count - 1)]); }
            var gaps = new List<float>();
            var rt = _rewardTimes.OrderBy(x => x).ToList();
            for (int i = 1; i < rt.Count; i++) gaps.Add(rt[i] - rt[i - 1]);

            sb.Append("{\n");
            sb.Append($"  \"days\": {_days}, \"seed\": {_seed}, \"resolution\": \"{W}x{H}\", \"tier\": \"{GraphicsTier.Effective}\",\n");
            sb.Append($"  \"bootToTitle\": {F(_bootToTitle)}, \"newGameSeconds\": {F(_newGameSeconds)}, \"landingSeconds\": {F(_landingSeconds)}, \"firstHitAfterLanding\": {F(_firstHitAfterLaunch)},\n");
            sb.Append($"  \"frames\": {_frameMs.Count}, \"avgMs\": {F(_frameMs.Count > 0 ? _frameMs.Average() : 0)}, \"p50Ms\": {Pct(_frameMs, 0.5f)}, \"p95Ms\": {Pct(_frameMs, 0.95f)}, \"p99Ms\": {Pct(_frameMs, 0.99f)}, \"maxMs\": {Pct(_frameMs, 1f)},\n");
            sb.Append($"  \"shiftAvgMs\": {F(_shiftFrameMs.Count > 0 ? _shiftFrameMs.Average() : 0)}, \"shiftP99Ms\": {Pct(_shiftFrameMs, 0.99f)},\n");
            sb.Append($"  \"hitches\": {_hitches.Count}, \"hitchList\": [{string.Join(", ", _hitches.Take(30).Select(h => $"\"{F(h.t)}s {h.what}\""))}],\n");
            sb.Append($"  \"gcCollections\": {GC.CollectionCount(0) - _gcCollectStart}, \"heapGrowthMB\": {F((GC.GetTotalMemory(false) - _gcStart) / 1048576f)},\n");
            sb.Append($"  \"playSeconds\": {F(_playClock)}, \"hits\": {_hits}, \"hitsWithFx\": {_hitsWithFx}, \"hitsWithSfx\": {_hitsWithSfx}, \"hitsWithShakeOrFx\": {_hitsWithShakeOrFx},\n");
            sb.Append($"  \"rewards\": {_rewardTimes.Count}, \"rewardGapMedian\": {Pct(gaps, 0.5f)}, \"rewardGapP90\": {Pct(gaps, 0.9f)}, \"rewardGapMax\": {Pct(gaps, 1f)},\n");
            sb.Append($"  \"rewardKinds\": {{{string.Join(", ", _rewardKinds.GroupBy(k => k).Select(g => $"\"{Esc(g.Key)}\": {g.Count()}"))}}},\n");
            sb.Append($"  \"stuck\": {_stuck}, \"blocked\": {_blocked}, \"blackouts\": {_blackouts}, \"camInRockPct\": {F(_camFrames > 0 ? 100f * _camInRockFrames / _camFrames : 0)},\n");
            var rig = game.Shift != null ? game.Shift.CamRig : null;
            if (rig) sb.Append($"  \"camGuard\": {{\"cine\": {rig.GuardCine}, \"lens\": {rig.GuardLens}, \"offset\": {rig.GuardOffset}, \"fixed\": {rig.GuardFixed}}},\n");
            // world labels measured by the HUD itself: frames with a label on Pip, on a panel, on another label (pass 77)
            sb.Append($"  \"impact\": {{{string.Join(", ", ImpactKeys.Select(k => $"\"{k}\": {Telemetry.Get(k)}"))}}},\n");
            // pass 95: CPU cost of the impact layer's step per frame and of one hit's effects (load-independent-ish)
            sb.Append($"  \"impactCost\": {{\"stepFrames\": {Shatterday.Visual.FX.StepCost.n}, \"stepAvgMs\": {F(Shatterday.Visual.FX.StepCost.AvgMs)}, \"stepMaxMs\": {F(Shatterday.Visual.FX.StepCost.maxMs)}, \"hits\": {Shatterday.Visual.FX.HitCost.n}, \"hitAvgMs\": {F(Shatterday.Visual.FX.HitCost.AvgMs)}, \"hitMaxMs\": {F(Shatterday.Visual.FX.HitCost.maxMs)}}},\n");
            sb.Append($"  \"hudLabels\": {{\"frames\": {Telemetry.Get("hudFrames")}, \"onPip\": {Telemetry.Get("hudLabelOnPip")}, \"onPanel\": {Telemetry.Get("hudLabelOnPanel")}, \"overlap\": {Telemetry.Get("hudLabelOverlap")}}},\n");
            // how much of the screen the shift HUD's plates cover on average, frames the crosshair's price tag stood
            // down because every spot for it was on Pip (and frames it was on Pip anyway), and the HUD's own update
            // time per frame, the bot's label check included (pass 93)
            { float hf = Mathf.Max(1, Telemetry.Get("hudFrames")); sb.Append($"  \"hudCover\": {{\"avgPct\": {F(Telemetry.Get("hudCoverPermille") / hf / 10f)}, \"tagHiddenForPip\": {Telemetry.Get("hudTagHiddenForPip")}, \"tagOnPip\": {Telemetry.Get("hudTagOnPip")}, \"tickMs\": {F(Telemetry.Get("hudTickUs") / Mathf.Max(1f, Telemetry.Get("hudTicks")) / 1000f)}}},\n"); }
            // the one-time callouts in the shift and notes in the report, each counted when it first shows (pass 93)
            sb.Append($"  \"intros\": {{\"groove\": {Telemetry.Get("intro_groove")}, \"deep\": {Telemetry.Get("intro_deep")}, \"closeCall\": {Telemetry.Get("intro_closecall")}, \"lostOre\": {Telemetry.Get("intro_lostore")}, \"noteCloseCall\": {Telemetry.Get("note_closecall")}, \"noteLostOre\": {Telemetry.Get("note_lostore")}, \"noteRubble\": {Telemetry.Get("note_rubble")}}},\n");
            if (rig) sb.Append($"  \"camClose\": {{\"pull\": {rig.ClosePull}, \"rock\": {rig.CloseRock}, \"ridge\": {rig.CloseRidge}, \"stoneLift\": {rig.StoneLift}}},\n");
            // the lens over the shift (pass 82): mean tilt below Pip's horizon, frames steeper than 30°, frames with sky
            if (rig) { float vf = Mathf.Max(1, rig.ViewFrames); sb.Append($"  \"camView\": {{\"frames\": {rig.ViewFrames}, \"pitchAvg\": {F((float)(rig.ViewPitchSum / vf))}, \"steepPct\": {F(100f * rig.SteepFrames / vf)}, \"skyPct\": {F(100f * rig.SkyFrames / vf)}, \"cutPct\": {F(100f * rig.CutFrames / vf)}, \"dropPct\": {F(100f * rig.DropFrames / vf)}, \"sidePct\": {F(100f * rig.SideFrames / vf)}}},\n"); }
            if (rig) sb.Append($"  \"camSafe\": {rig.SafeJson()},\n");   // pass 92: Pip's body in the HUD's safe zone
            sb.Append($"  \"pipView\": {{\"frames\": {_camFrames}, \"hiddenPct\": {F(_camFrames > 0 ? 100f * _pipHidden / _camFrames : 0)}, \"offscreenPct\": {F(_camFrames > 0 ? 100f * _pipOff / _camFrames : 0)}, \"beatFrames\": {_beatFrames}, \"beatLostPct\": {F(_beatFrames > 0 ? 100f * _beatLost / _beatFrames : 0)}}},\n");
            sb.Append($"  \"eventsSeen\": [{string.Join(", ", _eventsSeen.Select(e => $"\"{e}\""))}],\n");
            sb.Append($"  \"sites\": [{string.Join(", ", _sites.Select(e => $"\"{e}\""))}],\n");
            sb.Append($"  \"dares\": {{\"taken\": {_daresTaken}, \"won\": {_daresWon}, \"stakeLost\": {_dareLost}}},\n");
            sb.Append($"  \"requestsDone\": {_requestsDone}, \"requestsTried\": {_requestsTried}, \"requestKinds\": [{string.Join(", ", _requestKinds.Select(k => $"\"{k}\""))}],\n");
            sb.Append($"  \"uiIssues\": [{string.Join(",\n    ", _uiIssueKeys.Select(k => $"\"{Esc(k)}\""))}],\n");
            sb.Append($"  \"errors\": [{string.Join(",\n    ", _errors.Select(e => $"\"{Esc(e)}\""))}],\n");
            sb.Append("  \"hubs\": [" + string.Join(", ", _hubs.Select(Obj)) + "],\n");
            sb.Append("  \"shifts\": [" + string.Join(", ", _shifts.Select(Obj)) + "]\n");
            sb.Append("}\n");
            File.WriteAllText(Path.Combine(_out, "telemetry.json"), sb.ToString());
        }

        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        static string Obj(Dictionary<string, object> d)
        {
            var inv = CultureInfo.InvariantCulture;
            return "{" + string.Join(", ", d.Select(kv =>
            {
                string v = kv.Value switch
                {
                    bool b => b ? "true" : "false",
                    float f => f.ToString("0.###", inv),
                    double db => db.ToString("0.###", inv),
                    int i => i.ToString(inv),
                    long l => l.ToString(inv),
                    List<string> ls => "[" + string.Join(", ", ls.Select(x => $"\"{Esc(x)}\"")) + "]",
                    _ => $"\"{Esc(kv.Value?.ToString() ?? "")}\"",
                };
                return $"\"{kv.Key}\": {v}";
            })) + "}";
        }
    }
}

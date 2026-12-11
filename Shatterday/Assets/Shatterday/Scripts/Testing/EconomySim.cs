using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Gameplay;
using Shatterday.Player;
using Shatterday.Voxel;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Shatterday.Testing
{
    /// <summary>
    /// Headless progression bot. Plays whole campaigns against the real voxel asteroid,
    /// the real GameSession economy and the real Automation code (in headless mode), and
    /// writes a per-day CSV plus a summary so balance changes can be judged by numbers.
    ///
    /// Strategies:
    ///   balanced – payback-ranked shopping, saves up for the next tool (a thoughtful player)
    ///   greedy   – buys whatever is cheapest every day (a button-masher)
    ///   toolrush – tools, cargo and air first, everything else later
    /// skill (0..1) – fraction of possible tool hits actually landed + how close to empty air it dares to stay out.
    /// </summary>
    public class EconomySim
    {
        public class Config
        {
            public string name = "classic_balanced";
            public string difficulty = "classic";
            public string strategy = "balanced";
            public float skill = 0.85f;
            public int seed = 4242;
            public int maxDays = 140;
            public float dt = 0.05f;
            public bool followsCoach;   // does what Clover's hub advice says (Coach.AdviceTip) when it shows up
            public string tweak = "";   // tuning knobs for this run only ("notrade;rush=2;latecannon=0.9", SimCI -sim-tweaks)
        }

        /// <summary>
        /// Tuning knobs (pass 104), so one editor run can A/B a change: notrade, rush=&lt;step&gt;, cannon=&lt;mul&gt; (all
        /// cannons' damage), latecannon=&lt;mul&gt; (cannons from $75k), ore=&lt;mul&gt; (ore prices), buddy=&lt;mul&gt;,
        /// tool:&lt;id&gt;=&lt;price&gt;, slot=&lt;mul&gt;, tough.dig / tough.air / tough.price=&lt;value&gt;.
        /// </summary>
        static void ApplyTweaks(GameData d, string tweak)
        {
            GameSession.SimNoTradeUp = false; GameSession.RushStep = GameSession.RushStepDefault;
            if (string.IsNullOrEmpty(tweak)) return;
            foreach (var kv in tweak.Split(';'))
            {
                var parts = kv.Split('=');
                string k = parts[0].Trim();
                float v = parts.Length > 1 ? float.Parse(parts[1], CultureInfo.InvariantCulture) : 1f;
                if (k == "notrade") GameSession.SimNoTradeUp = true;
                else if (k == "rush") GameSession.RushStep = v;
                else if (k == "cannon") foreach (var c in d.cannons) c.damage *= v;
                else if (k == "latecannon") { foreach (var c in d.cannons) if (c.price >= 75000) c.damage *= v; }
                else if (k == "ore") foreach (var o in d.ores) o.usual *= v;
                else if (k == "buddy") { d.buddies.digger.damage *= v; d.buddies.prospector.damage *= v; }
                else if (k == "slot") for (int i = 0; i < d.slots.Length; i++) d.slots[i] = (long)(d.slots[i] * v);
                else if (k.StartsWith("tool:")) { var t = d.Tool(k.Substring(5)); if (t != null) t.price = (long)v; }
                else if (k.StartsWith("tough."))
                {
                    var t = d.Difficulty("tough");
                    if (k == "tough.dig") t.digMul = v; else if (k == "tough.air") t.airMul = v; else if (k == "tough.price") t.priceMul = v;
                }
                else Debug.LogWarning($"[SHATTERDAY] sim: unknown tweak {k}");
            }
        }

        public class Result
        {
            public Config cfg;
            public bool won, lost;
            public int lastDay;
            public float destroyed;
            public long money, earned;
            public readonly Dictionary<string, int> milestones = new Dictionary<string, int>();
            public double seconds;
        }

        readonly Config cfg;
        readonly string outDir;
        GameSession s;
        VoxelWorld w;
        Automation auto;
        System.Random rng;
        readonly DigResult _r = new DigResult();
        readonly DigResult _pop = new DigResult();
        readonly List<Scanner.Blip> _blips = new List<Scanner.Blip>();
        readonly BlockedSet _blocked = new BlockedSet();
        Result result;
        StringBuilder csv;
        readonly List<string> _todayBuys = new List<string>();

        // rolling measurements the shopper uses (EMA over days)
        float mShiftSec = 60, mHandDug = 30, mAutoDug, mOreUnits = 20, mOreValue = 60, mRubble = 30, mRequest = 50;
        float mCargoFullFrac = 1f;   // fraction of the shift at which cargo filled (1 = never)
        static readonly string[] RitualPrefNovice = { "cookie", "tea", "lunchbox", "pep", "leaf", "map" };
        static readonly string[] RitualPrefCargo = { "lunchbox", "pep", "tea", "leaf", "map", "cookie" };
        static readonly string[] RitualPrefAir = { "tea", "pep", "lunchbox", "leaf", "map", "cookie" };
        float mIncome = 100, mSatLoss;
        float lastLost;

        public EconomySim(Config c, string outDir) { cfg = c; this.outDir = outDir; }

        // ═════════════════════════════════ campaign ═════════════════════════════════
        public Result Run()
        {
            var t0 = DateTime.Now;
            rng = new System.Random(cfg.seed * 13 + cfg.strategy.GetHashCode());
            Random.InitState(cfg.seed);
            result = new Result { cfg = cfg };
            Directory.CreateDirectory(outDir);
            csv = new StringBuilder();
            csv.AppendLine("day,money,earnedToday,spentToday,tool,toolRate,air,cargoCap,shiftSec,tMine,tMove,tIdle,tReturn,handDug,autoDug,oreUnits,lostUnits,cargoFullAt,rubble,sales,request,reqDone,reqReward,destroyedPct,blackout,purchases");

            var data = GameData.Load();
            ApplyTweaks(data, cfg.tweak);
            s = new GameSession(data);
            s.NewGame(cfg.difficulty, cfg.seed);
            var go = new GameObject("SimWorld") { hideFlags = HideFlags.HideAndDontSave };
            w = go.AddComponent<VoxelWorld>();
            w.Allocate(WorldBuilder.Chunks, WorldBuilder.VoxelSize);
            AsteroidGenerator.Generate(w, new AsteroidGenerator.Settings { seed = cfg.seed, radius = WorldBuilder.Radius });
            foreach (var site in s.Data.sites)
            {
                var dir = site.Dir;
                var p = w.SurfacePoint(dir);
                AsteroidGenerator.StampPad(w, p, dir.normalized, WorldBuilder.PadRadius);
                AsteroidGenerator.ThinOreNear(w, p, most: WorldBuilder.ThinMost(s.Data, site));
                s.S.pads.Add(p + dir.normalized * 0.5f);
                s.S.padUps.Add(dir.normalized);
            }
            Geodes.Stamp(w, s.S);
            w.RecountVolume();
            w.SetInitialVolume(w.RemainingVolume);
            s.S.initialVolume = w.RemainingVolume;
            s.S.remainingVolume = w.RemainingVolume;

            LogComposition();
            auto = go.AddComponent<Automation>();
            auto.headless = true;
            auto.session = s;
            auto.world = w;

            if (TraceDay > 0) trace = new StringBuilder();
            try
            {
                while (!s.S.won && !s.S.lost && s.S.day <= cfg.maxDays)
                {
                    int day = s.S.day;
                    long money0 = s.S.money;
                    _todayBuys.Clear();
                    long sales = Hub();
                    var sum = Shift(out float fullAt, out float shiftSec, out string reqKind);
                    Measure(sum, fullAt, shiftSec, sales);
                    var st = s.S.history.Count > 0 ? s.S.history[s.S.history.Count - 1] : null;
                    float destroyed = s.Destroyed01 * 100f;
                    csv.AppendLine(string.Join(",",
                        day, s.S.money, st?.earned ?? 0, st?.spent ?? 0, s.S.currentTool, F(DigMath.ToolRate(s, s.CurrentTool)), F(s.AirSeconds), F(s.CargoCapacity), F(shiftSec),
                        F(tMine), F(tMove), F(tIdle), F(tReturn),
                        F(sum.dugByHand), F(sum.dugByAuto), F(sum.cargoUnits + sum.holdUnits), F(sum.lostUnits), F(fullAt),
                        sum.rubbleEarned, sales, reqKind, sum.requestDone ? 1 : 0, sum.requestReward, destroyed.ToString("0.####", CultureInfo.InvariantCulture), sum.blackout ? 1 : 0,
                        string.Join(";", _todayBuys)));
                    MarkProgress(day, destroyed);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }

            result.won = s.S.won;
            result.lost = s.S.lost;
            result.lastDay = s.S.day - 1;
            result.destroyed = s.Destroyed01;
            result.money = s.S.money;
            result.earned = s.S.totalEarned;
            result.seconds = (DateTime.Now - t0).TotalSeconds;
            Debug.Log($"[SHATTERDAY] SIM-PROFILE {cfg.name}: choose {swChoose.ElapsedMilliseconds}ms x{nChoose}, hits {swHit.ElapsedMilliseconds}ms x{nHit}, automation {swAuto.ElapsedMilliseconds}ms");
            File.WriteAllText(Path.Combine(outDir, cfg.name + ".csv"), csv.ToString());
            if (trace != null) File.WriteAllText(Path.Combine(outDir, cfg.name + $"_trace_d{TraceDay}.txt"), trace.ToString());
            return result;
        }

        void LogComposition()
        {
            var vol = new double[VoxelMaterials.MaxMaterials, 5];
            int n = w.Size; var c = w.Center; float R = WorldBuilder.Radius;
            for (int z = 0; z < n; z++)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = w.Index(x, y, z);
                if (w.Density[i] == 0) continue;
                float depth01 = 1f - (w.VoxelToWorld(new Vector3(x, y, z)) - c).magnitude / R;
                int band = Mathf.Clamp((int)(depth01 * 5f), 0, 4);
                vol[w.Material[i], band] += w.Density[i] / 255.0;
            }
            var sb = new StringBuilder("[SHATTERDAY] composition m³ by depth band (0=surface..4=core):\n");
            for (int m = 1; m <= VoxelMaterials.LastOre; m++)
            {
                double tot = 0; for (int b = 0; b < 5; b++) tot += vol[m, b];
                if (tot < 1) continue;
                sb.Append($"  {VoxelMaterials.Get((byte)m).id,-13} total {tot,8:0}  ");
                for (int b = 0; b < 5; b++) sb.Append($"{vol[m, b],8:0}");
                sb.Append('\n');
            }
            Debug.Log(sb.ToString());
        }

        static string F(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);

        void MarkProgress(int day, float destroyed)
        {
            void M(string k) { if (!result.milestones.ContainsKey(k)) result.milestones[k] = day; }
            foreach (var t in s.S.toolsOwned) M("tool:" + t);
            if (s.InstalledCannons().Any()) M("first_cannon");
            if (s.S.slots.Count >= 3) M("slots3");
            if (s.S.slots.Count >= 6) M("slots6");
            if (s.Lv("digger_buddy") > 0) M("digger_buddy");
            if (s.Lv("tractor_vine") > 0) M("tractor_vine");
            foreach (var pct in new[] { 1, 10, 25, 50, 75, 90, 99 }) if (destroyed >= pct) M($"pct{pct}");
            if (s.S.money >= 100_000) M("100k_cash");
        }

        // ═════════════════════════════════ hub ═════════════════════════════════
        long Hub()
        {
            // one morning boost: nervous players take the cookie, cargo-capped ones the lunchbox, the rest air
            var offer = s.RitualOffer();
            var pref = cfg.skill < 0.5f ? RitualPrefNovice : mCargoFullFrac < 0.6f ? RitualPrefCargo : RitualPrefAir;
            foreach (var id in pref) if (offer.Exists(r => r.id == id)) { s.DoRitual(id); break; }
            long sales = SellOre();
            Shop();
            ChooseRequest();
            return sales;
        }

        long SellOre()
        {
            long total = 0;
            for (int i = 0; i < s.OreCount; i++)
            {
                float q = s.S.oreStock[i];
                if (q <= 0.5f) continue;
                var m = s.S.market[i];
                // a thoughtful player holds a small stock through a price dip; a careless one sells everything
                bool hold = cfg.strategy != "greedy" && m.swing < 0.85f && q < s.Demand(i) * 0.25f && s.S.day < s.Data.days - 2;
                if (hold) continue;
                float p0 = s.Price(i);
                long rev = s.Sell(i, q);
                mSatLoss = Mathf.Lerp(mSatLoss, Mathf.Max(0, p0 * q - rev), 0.3f);
                total += rev;
            }
            return total;
        }

        // ───────────── shopping ─────────────
        class Cand { public string label; public long price; public float gain; public Func<bool> buy; }

        void Shop()
        {
            // casual players browse, they don't min-max: a few things a morning, not the whole shop
            int cap = cfg.skill < 0.65f ? 3 : 60;
            for (int guard = 0; guard < cap; guard++)
            {
                var c = PickPurchase();
                if (c == null) break;
                if (!c.buy()) break;
                _todayBuys.Add(c.label);
            }
            // poppers: cheap toys, keep a few around once income allows
            foreach (var p in s.Data.poppers)
            {
                if (p.kind == "beacon") continue;
                if (p.packPrice > mIncome * 0.15f) continue;
                if (s.PopperCount(p.id) < s.PopperMax(p.id) / 2 && s.S.money > p.packPrice * 4)
                    if (s.BuyPopperPack(p.id) == BuyResult.Ok) _todayBuys.Add("pop:" + p.id);
            }
        }

        Cand PickPurchase()
        {
            var cands = Candidates();
            if (cands.Count == 0) return null;
            long money = s.S.money;
            int daysLeft = Mathf.Max(1, s.Data.days + 1 - s.S.day);
            var next = s.NextTool();

            // a new tool is the shiniest thing in the shop: everyone buys it as soon as they can
            var toolC = cands.FirstOrDefault(c => c.label.StartsWith("tool:"));
            if (toolC != null && toolC.price <= money) return toolC;

            var advice = cfg.followsCoach ? Coach.AdviceTip(s) : null;
            if (advice != null && advice.id == "adv_save") return null;   // saving up, as Clover suggests
            if (advice is Coach.Tip adv && adv.station == "garden")
            {
                var pick = cands.Where(c => c.price <= money && (c.label.StartsWith("cannon:") && !c.label.Contains("replace") || c.label.StartsWith("slot")))
                                .OrderByDescending(c => c.gain / Mathf.Max(1f, c.price)).FirstOrDefault();
                if (pick != null) return pick;
            }

            if (cfg.strategy == "greedy")
            {
                // shiny things first (a new cannon or slot they can afford), otherwise whatever is cheapest
                // ...but everyone reacts to "POUCH FULL!" flashing every day
                if (mCargoFullFrac < 0.9f)
                {
                    var cargo = cands.FirstOrDefault(c => c.label.StartsWith("cargo") && c.price <= money);
                    if (cargo != null) return cargo;
                }
                var shiny = cands.Where(c => c.price <= money && (c.label.StartsWith("cannon:") && !c.label.Contains("replace") || c.label.StartsWith("slot"))).OrderByDescending(c => c.price).FirstOrDefault();
                if (shiny != null && rng.NextDouble() < 0.5) return shiny;
                return cands.Where(c => c.price <= money && c.gain > 0).OrderBy(c => c.price).FirstOrDefault();
            }

            // saving: if the next tool is close, only tiny quick-payback buys
            bool saving = false;
            if (next != null)
            {
                float daysToTool = (next.price - money) / Mathf.Max(1f, mIncome);
                saving = daysToTool <= (cfg.strategy == "toolrush" ? 8f : 5f);
            }

            float horizon = Mathf.Min(cfg.strategy == "toolrush" ? 6f : 12f, daysLeft * 0.5f);
            if (!s.Diff.deadline) horizon = cfg.strategy == "toolrush" ? 6f : 12f;
            // nobody sits on a fortune: once the purse holds many days of income, slower paybacks look fine too
            horizon *= 1f + Mathf.Clamp(money / Mathf.Max(1f, mIncome * 10f), 0f, 4f);
            Cand best = null; float bestScore = 0;
            foreach (var c in cands)
            {
                if (c.label.StartsWith("tool:")) continue;
                if (c.price > money) continue;
                if (saving && c.price > money * 0.12f) continue;
                if (cfg.strategy == "toolrush" && s.ToolTier < 3 && !(c.label.StartsWith("cargo") || c.label.StartsWith("tanks") || c.label.StartsWith("oomph") || c.label.StartsWith("zip"))) continue;
                if (c.gain <= 0) continue;
                float payback = c.price / c.gain;
                if (payback > horizon) continue;
                float score = c.gain / c.price;
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        List<Cand> Candidates()
        {
            var list = new List<Cand>();
            float T = Mathf.Max(20f, mShiftSec);
            bool cargoLimited = mCargoFullFrac < 0.95f;
            float orePerUnit = mOreUnits > 1 ? mOreValue / mOreUnits : 5f;
            float handOre = mOreValue;
            float handRubble = mRubble * (mHandDug / Mathf.Max(1f, mHandDug + mAutoDug));
            float autoRubble = mRubble - handRubble;
            float handIncome = handRubble + (cargoLimited ? 0 : handOre) + mRequest * 0.5f;
            float rubblePerM3 = (mHandDug + mAutoDug) > 1 ? mRubble / (mHandDug + mAutoDug) : 1.1f;
            float valuePerHandM3 = mHandDug > 1 ? (handRubble + handOre) / mHandDug : 3f;
            float gv = GoalValuePerM3();
            float handGoal = mHandDug * gv, autoGoal = mAutoDug * gv;

            // tools
            var next = s.NextTool();
            if (next != null)
            {
                var cur = s.CurrentTool;
                float pow(ToolDef t) => DigMath.ToolRate(t);   // shape and spin-up included (pass 94)
                float ratio = pow(next) / Mathf.Max(0.01f, pow(cur));
                float gain = (handIncome + handGoal) * (ratio - 1f) + (next.tier > cur.tier ? 0.6f * (handOre + handRubble) : 0f);
                list.Add(new Cand { label = "tool:" + next.id, price = next.price, gain = Mathf.Max(1, gain), buy = () => s.BuyTool(next.id) == BuyResult.Ok });
            }

            foreach (var u in s.Data.upgrades)
            {
                if (s.Lv(u.id) >= u.maxLevel || !s.Requirement(u)) continue;
                if (u.group == "garden_systems" && s.FreeSlot() < 0) continue;
                // one fitting a morning, from the three on Clover's bench (pass 94)
                var bench = s.CanBuy(u);
                if (bench == BuyResult.NotToday || bench == BuyResult.Fitted) continue;
                int L = s.Lv(u.id);
                float g = 0;
                switch (u.id)
                {
                    case "oomph": g = (handRubble + handGoal + (cargoLimited ? 0 : handOre)) * u.perLevel / (1 + L * u.perLevel); break;
                    case "zip": g = (handRubble + handGoal + (cargoLimited ? 0 : handOre)) * u.perLevel / (1 + L * u.perLevel); break;
                    case "swoosh": g = (handRubble + handGoal + (cargoLimited ? 0 : handOre)) * 2f * u.perLevel / (1 + L * u.perLevel); break;
                    case "lucky": g = (handRubble + handGoal + (cargoLimited ? 0 : handOre)) * 2f * u.perLevel; break;
                    case "tanks": g = (handRubble + autoRubble + handGoal + autoGoal + (cargoLimited ? 0 : handOre)) * u.perLevel / T + mRequest * 0.05f; break;
                    case "cargo":
                        if (cargoLimited) g = handOre * Mathf.Min(0.5f, (1f / Mathf.Max(0.3f, mCargoFullFrac)) - 1f);
                        else g = handOre * 0.02f;
                        break;
                    case "squisher": g = cargoLimited ? handOre * 0.18f : 0; break;
                    case "polish": g = (mOreValue) * u.perLevel / (1 + L * u.perLevel); break;
                    case "word_of_mouth": g = mSatLoss * 0.18f; break;
                    case "sniffer": g = L < 1 ? handOre * 0.06f : handOre * 0.015f; break;
                    case "boots": g = handIncome * 0.015f; break;
                    case "puffpack": g = handIncome * 0.008f; break;
                    // the air a level saves on a typical reel (20 m out, 12 m down: pass 94's reel costs air from deep down)
                    case "bungee": g = (handRubble + autoRubble + handGoal + autoGoal + (cargoLimited ? 0 : handOre)) / T * (s.BungeeAirCost(20f, 12f) - s.BungeeAirCost(20f, 12f, L + 1)); break;
                    case "headlamp": g = 0; break;
                    case "site_picker": g = handIncome * 0.04f; break;
                    case "hop": g = handIncome * 0.04f; break;
                    case "digger_buddy":
                    case "digger_swarm":
                    {
                        var d = s.Data.buddies.digger;
                        float v = VolPerHit(d.damage * MiningTool.DamageToDensity * (1 + s.Lv("digger_power") * 0.25f), d.radius) * d.rate * (1 + s.Lv("digger_speed") * 0.12f) * T * 0.45f;
                        g = v * (rubblePerM3 + gv + (cargoLimited ? 0 : valuePerHandM3 - rubblePerM3));
                        break;
                    }
                    case "digger_power": g = s.Lv("digger_buddy") > 0 ? mAutoBuddyValue * 0.25f / (1 + L * 0.25f) * 0.5f : 0; break;
                    case "digger_speed": g = s.Lv("digger_buddy") > 0 ? mAutoBuddyValue * 0.12f / (1 + L * 0.12f) * 0.5f : 0; break;
                    case "prospector_buddy":
                    {
                        var d = s.Data.buddies.prospector;
                        float v = VolPerHit(d.damage * MiningTool.DamageToDensity, d.radius) * d.rate * T * 0.5f;
                        g = v * s.Data.unitsPerM3 * orePerUnit * (cargoLimited ? 0.25f : 1f);
                        break;
                    }
                    case "prospector_power": case "prospector_range": g = s.Lv("prospector_buddy") > 0 ? mAutoBuddyValue * 0.06f : 0; break;
                    case "puff_buddy": g = (handRubble + autoRubble + handGoal + autoGoal + (cargoLimited ? 0 : handOre)) * (8f * T / 60f) / T; break;
                    case "puff_tank": case "puff_reload": g = (handRubble + autoRubble) * 0.02f; break;
                    case "boomer_buddy":
                    {
                        float v = VolPerHit(Automation.BoomerStrength, s.Data.buddies.boomer.radius) * (T / s.Data.buddies.boomer.interval);
                        g = v * (rubblePerM3 + gv + (cargoLimited ? 0 : 0.3f * valuePerHandM3));
                        break;
                    }
                    case "boomer_blast": case "boomer_reload": g = s.Lv("boomer_buddy") > 0 ? mAutoBuddyValue * 0.08f : 0; break;
                    case "tractor_vine":
                        // turns cannon ore (normally lost) into money, but costs a cannon slot
                        g = mAutoDug * 0.08f * s.Data.unitsPerM3 * orePerUnit * 0.6f - BestCannonGainInSlot() * 0.3f;
                        break;
                    case "air_sprout": g = (handRubble + autoRubble + handGoal + autoGoal + (cargoLimited ? 0 : handOre)) * 30f / T - BestCannonGainInSlot() * 0.5f; break;
                    case "cannon_power": g = (autoRubble + autoGoal + mAutoOreValue) * u.perLevel / (1 + L * u.perLevel); break;
                    case "cannon_radius": g = (autoRubble + autoGoal + mAutoOreValue) * 2.2f * u.perLevel / (1 + L * u.perLevel); break;
                    case "cannon_rate": g = (autoRubble + autoGoal + mAutoOreValue) * u.perLevel / (1 + L * u.perLevel); break;
                    case "popper_blast": case "popper_stock": g = handIncome * 0.01f; break;
                }
                if (g <= 0) continue;
                long price = s.Price(u);
                var id = u.id;
                list.Add(new Cand { label = $"{id}{L + 1}", price = price, gain = g, buy = () => s.Buy(id) == BuyResult.Ok });
            }

            // cannons: best one for an empty slot, or replace the weakest installed one
            int free = s.FreeSlot();
            foreach (var c in s.Data.cannons)
            {
                long price = s.CannonPrice(c.id);
                float g = CannonGain(c, T);
                if (free >= 0)
                {
                    var cid = c.id;
                    list.Add(new Cand { label = "cannon:" + cid, price = price, gain = g, buy = () => s.BuyCannon(cid) == BuyResult.Ok });
                }
                else
                {
                    // replace the weakest cannon (stored cannons are worth nothing to the bot)
                    int weakest = -1; float weakG = float.MaxValue;
                    for (int i = 0; i < s.S.slots.Count; i++)
                    {
                        var ic = s.Data.Cannon(s.S.slots[i]);
                        if (ic == null) continue;
                        float ig = CannonGain(ic, T);
                        if (ig < weakG) { weakG = ig; weakest = i; }
                    }
                    if (weakest >= 0 && g > weakG * 1.3f)
                    {
                        var cid = c.id; int slot = weakest;
                        list.Add(new Cand { label = "cannon:" + cid + "(replace)", price = price, gain = g - weakG, buy = () =>
                        {
                            if (s.S.money < price) return false;
                            s.Uninstall(slot);
                            return s.BuyCannon(cid) == BuyResult.Ok;
                        } });
                    }
                }
            }
            // a new slot (paired with the best cannon it enables)
            long slotPrice = s.SlotPrice;
            if (slotPrice > 0 && free < 0)
            {
                float bestG = 0; long bestP = 0;
                foreach (var c in s.Data.cannons)
                {
                    long p = s.CannonPrice(c.id);
                    float g = CannonGain(c, T);
                    if (g / (p + slotPrice) > (bestG <= 0 ? 0 : bestG / (bestP + slotPrice))) { bestG = g; bestP = p; }
                }
                if (bestG > 0)
                    list.Add(new Cand { label = $"slot{s.S.slots.Count + 1}", price = slotPrice, gain = bestG * slotPrice / (bestP + slotPrice), buy = () => s.OpenSlot() == BuyResult.Ok });
            }
            return list;
        }

        float mAutoBuddyValue, mAutoOreValue;

        /// <summary>
        /// What one more m³ of destruction per day is worth to a player watching the deadline:
        /// zero while on track, rising toward a good chunk of a day's income when falling behind.
        /// </summary>
        float GoalValuePerM3()
        {
            int horizonDays = s.Diff.deadline ? s.Data.days : 120;
            int daysLeft = Mathf.Max(1, horizonDays + 1 - s.S.day - 2);
            double remaining = s.S.remainingVolume - s.S.initialVolume * (1 - GameSession.WinFraction);
            float need = (float)(remaining / daysLeft);
            float have = mHandDug + mAutoDug;
            float pressure = Mathf.Clamp01((need * 1.3f - have) / Mathf.Max(1f, need * 1.3f));
            return pressure * mIncome * 0.6f / Mathf.Max(need, 1f);
        }

        float BestCannonGainInSlot()
        {
            float best = 0;
            foreach (var c in s.InstalledCannons()) best = Mathf.Max(best, CannonGain(c, mShiftSec));
            return best;
        }

        float CannonGain(CannonDef c, float T)
        {
            float vol = DigMath.CannonRate(s, c) / 60f * T * 1.4f; // realised craters run ~40% above the flat-surface estimate
            float rubblePerM3 = 0.45f;
            float oreValue = s.HoldCapacity > 0 ? 0.08f * s.Data.unitsPerM3 * 6f : 0f;
            return vol * (rubblePerM3 + oreValue + GoalValuePerM3());
        }

        public static float VolPerHit(float strength, float radius) => DigMath.VolumePerHit(strength, radius);

        void ChooseRequest()
        {
            int best = -1; float bestScore = -1;
            for (int i = 0; i < s.S.offeredRequests.Count; i++)
            {
                var r = s.S.offeredRequests[i];
                float expect, need = r.amount;
                switch (r.kind)
                {
                    case "dig": expect = mHandDug + mAutoDug; break;
                    case "ore":
                    {
                        int oi = s.Data.OreIndex(r.target);
                        expect = oi >= 0 && VoxelMaterials.Get(s.MaterialOfOre(oi)).hardness <= s.ToolTier ? Mathf.Min(s.CargoCapacity, mOreUnits) * 0.35f : 0;
                        break;
                    }
                    case "depth": expect = 6f + mShiftSec * 0.35f; break;
                    case "geode": expect = NearestGeode(s.S.pads[Mathf.Clamp(s.AutoSite(), 0, s.S.pads.Count - 1)], 35f, out _) ? 1f : 0f; break;
                    case "distance": expect = mShiftSec * 1.2f; break;
                    // (curios, events and the satellite aren't simulated: the sim takes another of the three offers)
                    case "curio": case "satellite": case "shelter": expect = 0f; break;
                    default: expect = (mHandDug + mAutoDug) * 0.35f; break;
                }
                float p = Mathf.Clamp01((expect / Mathf.Max(1f, need) - 0.6f) / 0.8f);
                float score = p * r.reward;
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (best >= 0) s.ChooseRequest(best);
        }

        void Measure(GameSession.ShiftSummary sum, float fullAt, float shiftSec, long sales)
        {
            const float k = 0.4f;
            mShiftSec = Mathf.Lerp(mShiftSec, shiftSec, k);
            mHandDug = Mathf.Lerp(mHandDug, sum.dugByHand, k);
            mAutoDug = Mathf.Lerp(mAutoDug, sum.dugByAuto, k);
            float units = sum.cargoUnits + sum.holdUnits;
            mOreUnits = Mathf.Lerp(mOreUnits, units, k);
            // value the ore brought home at today's quoted prices
            float val = 0;
            for (int i = 0; i < s.OreCount; i++) val += s.Data.ores[i].usual * s.PolishMul * s.Diff.priceMul * 0.9f * OreShare(i, sum);
            mOreValue = Mathf.Lerp(mOreValue, val, k);
            mRubble = Mathf.Lerp(mRubble, sum.rubbleEarned, k);
            mRequest = Mathf.Lerp(mRequest, sum.requestReward, k);
            mCargoFullFrac = Mathf.Lerp(mCargoFullFrac, fullAt < 0 ? 1f : Mathf.Clamp01(fullAt / Mathf.Max(1f, shiftSec)), k);
            mAutoBuddyValue = Mathf.Lerp(mAutoBuddyValue, sum.autoBuddies * 4f, k);
            mAutoOreValue = Mathf.Lerp(mAutoOreValue, sum.holdUnits * (units > 0 ? val / units : 5f), k);
            float income = sales + sum.rubbleEarned + sum.requestReward;
            mIncome = Mathf.Lerp(mIncome, Mathf.Max(income, val + sum.rubbleEarned + sum.requestReward), k);
        }

        float[] _lastCargo;
        float OreShare(int i, GameSession.ShiftSummary sum) => _lastCargo != null && i < _lastCargo.Length ? _lastCargo[i] : 0;

        // ═════════════════════════════════ shift ═════════════════════════════════
        GameSession.ShiftSummary Shift(out float cargoFullAt, out float shiftSec, out string reqKind)
        {
            s.BeginShift();
            var sh = s.Shift;
            reqKind = s.S.activeRequest?.kind ?? "-";
            int site = s.AutoSite();
            Vector3 padPos = WorldBuilder.PadPosition(s, site), padUp = WorldBuilder.PadUp(s, site);
            Vector3 fwd = Vector3.ProjectOnPlane(Vector3.forward, padUp);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(Vector3.right, padUp);
            fwd.Normalize();
            Vector3 board = padPos + padUp * 1.0f;
            Vector3 pos = padPos + fwd * 4.4f + padUp * 0.6f;
            Vector3 prevPos = pos;
            float travelled = 0;

            auto.padPos = padPos;
            auto.turnipPos = w.Center + new Vector3(0.6f, 0.35f, -0.7f).normalized * 165f;
            auto.simPipPos = pos; auto.simPipUp = padUp; auto.simPipFwd = fwd;
            auto.Begin();
            _blocked.Clear();

            float dt = cfg.dt;
            float t = 0, hitCd = 0, scanCd = 0, popCd = 3f;
            Vector3? target = null;
            bool targetIsOre = false;
            exploring = false;
            bool returning = false, bungee = false, banking = false;
            float bungeeHold = 0, reelDepth = 0f, reelDrain = 0f;
            // the pouch-full callout tells everyone to walk it back; better players keep making round trips
            int bankBudget = cfg.skill < 0.65f ? 1 : 99;
            cargoFullAt = -1;
            tMine = tMove = tIdle = tReturn = 0;
            float margin = Mathf.Lerp(9f, 2.5f, cfg.skill);   // seconds of air a player keeps in reserve
            float speed = 5.2f * s.MoveMul * 0.7f;
            var req = s.S.activeRequest;
            // the day's trouble (pass 104): the sim used to skip events. A careful player shelters; the rest get caught
            string trouble = s.PlannedEvent();
            float troubleAt = trouble != "" ? Mathf.Max(18f, sh.airMax * 0.3f) : -1f;

            while (true)
            {
                t += dt; _simTime += dt;
                if (!s.TickAir(dt, bungee ? reelDrain : 0f)) break; // blackout
                Vector3 up = (pos - w.Center).normalized;
                auto.simPipPos = pos; auto.simPipUp = up;
                auto.simPipMining = false;

                if (cargoFullAt < 0 && s.CargoUsed() >= s.CargoCapacity - 0.5f) cargoFullAt = t;
                if (troubleAt > 0f && t >= troubleAt) { Trouble(trouble); troubleAt = -1f; }

                float distHome = Vector3.Distance(pos, board);
                if (!returning)
                {
                    float eta = s.BungeeAirCost(distHome, Mathf.Max(0f, Vector3.Dot(padPos - pos, padUp)));
                    float air = sh.air + (sh.cookieAvailable && !sh.cookieUsed && cfg.skill < 0.5f ? 15f : 0f);
                    if (air <= eta + margin) returning = true;
                    bool full = s.CargoUsed() >= s.CargoCapacity - 0.5f;
                    float walk = distHome * 1.3f / speed;
                    if (!returning && !banking && full && sh.bankTrips < bankBudget && air > walk + eta + margin + 15f) { banking = true; exploring = false; target = null; }
                    // a casual player heads home once the pouch is full (no trips left) and the request is done
                    if (!banking && cfg.skill < 0.65f && cargoFullAt >= 0 && (req == null || req.complete)) returning = true;
                }

                if (banking && !returning)
                {
                    // walking a full pouch back across the surface to the Teacup
                    float stepB = speed * dt / 1.3f;
                    tMove += dt;
                    if (distHome <= stepB + 1.5f) { s.BankCargo(); banking = false; cargoFullAt = -1; target = null; }
                    else pos += (board - pos).normalized * stepB;
                    s.UpdateGroove(false, dt);
                    swAuto.Start(); auto.Tick(dt); swAuto.Stop();
                    travelled += Vector3.Distance(prevPos, pos); prevPos = pos; sh.distance = travelled;
                    continue;
                }

                if (returning)
                {
                    tReturn += dt;
                    if (!bungee)
                    {
                        bungeeHold += dt;
                        if (bungeeHold >= GameSession.BungeeHoldSeconds)
                        {
                            bungee = true;
                            // the reel's speed and air drain are set by the depth it starts from (pass 94)
                            reelDepth = Mathf.Max(0f, Vector3.Dot(padPos - pos, padUp));
                            reelDrain = s.BungeeDrainAt(reelDepth);
                        }
                    }
                    else
                    {
                        float step = s.BungeeSpeedAt(reelDepth) * dt;
                        if (distHome <= step + 0.3f) break; // boarded
                        pos += (board - pos).normalized * step;
                    }
                    swAuto.Start(); auto.Tick(dt); swAuto.Stop();
                    continue;
                }

                // ── choose a target ──
                scanCd -= dt;
                if (target.HasValue)
                {
                    bool stillOre = targetIsOre && IsSolidOre(target.Value);
                    if (targetIsOre && !stillOre) target = null;
                    else if (_reqTarget && req != null && req.complete) { target = null; _reqTarget = false; }
                    else if (!targetIsOre && (target.Value - pos).sqrMagnitude < 0.5f && !IsSolid(target.Value))
                    {
                        // a geode whose lining the cannons have already eaten can't crack: give its top up for the
                        // shift. Otherwise the request re-picked the same empty spot every scan and the sim stood
                        // there all shift (classic_balanced: every 6th day from day 46 once pass 88 rotated geode
                        // requests into the late game, pass 87)
                        if (_reqTarget) _blocked.Add(target.Value);
                        target = null;
                    }
                }
                if (!target.HasValue && scanCd <= 0)
                {
                    target = ChooseTarget(pos, up, padPos, padUp, req, out targetIsOre);
                    scanCd = target.HasValue ? 0.1f : 0.4f;
                }
                if (!target.HasValue) { tIdle += dt; swAuto.Start(); auto.Tick(dt); swAuto.Stop(); continue; }

                // ── move / dig toward it ──
                var to = target.Value - pos;
                float dist = to.magnitude;
                var dir = to / Mathf.Max(0.001f, dist);
                if (exploring)
                {
                    // walking/jetpacking back out of the tunnels and across the surface
                    float stepE = speed * dt;
                    if (dist <= stepE + 0.5f) { exploring = false; target = null; }
                    else pos += dir * stepE;
                    tMove += dt;
                    s.UpdateGroove(false, dt);
                    swAuto.Start(); auto.Tick(dt); swAuto.Stop();
                    travelled += Vector3.Distance(prevPos, pos); prevPos = pos; sh.distance = travelled;
                    s.UpdateRequestProgress();
                    continue;
                }
                bool mining = false;
                float reach = Mathf.Min(s.ToolReach, 30f);
                Vector3 hit; byte mat;
                bool found = w.RaycastVoxels(pos, dir, Mathf.Min(reach, dist + 1.2f), out hit, out mat);
                if (!found && dist < reach && IsSolid(target.Value))
                {
                    // the ray slipped past a voxel right next to Pip: swing at it directly
                    found = true; hit = target.Value; mat = MaterialAtVoxel(target.Value);
                }
                if (found)
                {
                    if (VoxelMaterials.Get(mat).hardness > s.ToolTier)
                    {
                        _blocked.Add(target.Value);
                        target = null;
                    }
                    else
                    {
                        float hd = Vector3.Distance(hit, pos);
                        if (hd > 1.1f) pos += dir * Mathf.Min(speed * dt, hd - 1.0f);
                        mining = true;
                        auto.simPipMining = true;
                        auto.simPipTarget = hit;
                        hitCd -= dt;
                        int g = 0;
                        while (hitCd <= 0 && g++ < 8)
                        {
                            hitCd += 1f / Mathf.Max(0.1f, s.ToolRateNow);
                            if (rng.NextDouble() < cfg.skill) DoHit(hit + dir * 0.15f, dir);
                        }
                        // poppers on buried ore
                        popCd -= dt;
                        if (targetIsOre && popCd <= 0 && dist > 4f && dist < 14f) { TryPopper(target.Value); popCd = 6f; }
                    }
                }
                else
                {
                    pos += dir * Mathf.Min(speed * dt, dist);
                }
                if (mining) tMine += dt; else tMove += dt;
                s.UpdateGroove(mining, dt);
                swAuto.Start(); auto.Tick(dt); swAuto.Stop();

                travelled += Vector3.Distance(prevPos, pos);
                prevPos = pos;
                sh.distance = travelled;
                float depth = Vector3.Dot(padPos - pos, padUp);
                sh.maxDepth = Mathf.Max(sh.maxDepth, depth);
                s.PipDepth = Mathf.Max(0f, depth);
                s.UpdateRequestProgress();
                if (t > 1800f) break; // safety
            }

            auto.End();
            shiftSec = t;
            _lastCargo = new float[s.OreCount];
            for (int i = 0; i < s.OreCount; i++) _lastCargo[i] = sh.cargo[i] + sh.hold[i];
            lastLost = sh.lost.Sum();
            SimWorldCurios(site, sh);
            var sum = s.EndShift();
            return sum;
        }

        /// <summary>
        /// The day's trouble, priced by skill (pass 104). ShiftEvents plays it in the game: a pebble shower bonks a player
        /// caught in the open (4 s of air and GameSession.BonkSpillUnits of the best ore, some scooped back up), and the
        /// sun sneeze burns GameSession.SunBurnDrain extra air a second on an exposed one for its 7 s. A careful player
        /// (skill 0.85) gets caught about a fifth as often as a novice (0.4).
        /// </summary>
        void Trouble(string kind)
        {
            var sh = s.Shift;
            var erng = new System.Random(cfg.seed * 31 + s.S.day * 977);
            s.RecordEvent(kind);
            s.S.SetFlag(kind == "PebbleShower" ? "evt_met_pebble" : kind == "Satellite" ? "evt_met_satellite" : "evt_met_sneeze");
            float caught = Mathf.Clamp01((1f - cfg.skill) * 1.3f);
            if (kind == "SunSneeze")
            {
                float burn = GameSession.SunBurnDrain * 7f * caught;
                sh.air -= burn; sh.sunAir += burn;
            }
            else if (kind == "PebbleShower")
            {
                int bonks = (int)(caught * 2.4f + (float)erng.NextDouble());
                for (int b = 0; b < bonks; b++)
                {
                    sh.air = Mathf.Max(0.5f, sh.air - 4f); sh.bonks++; sh.bonkAir += 4f;
                    int best = -1; float bv = 0f;
                    for (int i = 0; i < s.OreCount; i++) if (sh.cargo[i] >= 1f) { float v = sh.cargo[i] * s.Price(i); if (v > bv) { bv = v; best = i; } }
                    if (best < 0) continue;
                    float knocked = s.BonkSpillUnits(best);
                    sh.cargo[best] -= knocked; sh.bonkOre += knocked;
                    // a careful player runs back for the spilled gems before they fade
                    s.RecoverSpill(best, knocked * cfg.skill * 0.8f);
                }
            }
            Trace($"trouble {kind}: caught {caught:0.00}, air {sh.air:0}, bonks {sh.bonks}, sun {sh.sunAir:0}");
        }

        /// <summary>
        /// The sim can't walk to sparkles, so world curios (CurioField) are rolled with the odds a real player
        /// would plausibly find them: surface finds are easy, buried ones need the depth, floating ones the
        /// jetpack, and Sprout-1 drops in during the Falling Satellite event (day 4+).
        /// </summary>
        void SimWorldCurios(int site, ShiftState sh)
        {
            foreach (var c in Curios.All())
            {
                if (s.S.finds.Contains(c.id)) continue;
                float p = 0f;
                switch (c.source)
                {
                    case "surface": p = c.site == site ? 0.35f : 0f; break;
                    case "buried": p = c.site == site && sh.maxDepth >= c.depth01 * 56f * 0.8f ? 0.3f : 0f; break;
                    case "floating": p = c.site == site && s.JetFuel >= 3f ? 0.2f : 0f; break;
                    case "event": p = s.S.day >= 4 ? 0.5f * 0.22f * 0.8f : 0f; break;
                    case "core": p = sh.maxDepth >= 50f ? 0.5f : 0f; break;
                }
                if (p > 0f && Random.value < p) CurioDrops.Collect(s, c);
            }
        }

        public static int TraceDay = -1;
        public StringBuilder trace;
        void Trace(string msg) { if (trace != null && s.S.day == TraceDay) trace.AppendLine($"{_simTime:0.0} {msg}"); }

        readonly System.Diagnostics.Stopwatch swChoose = new System.Diagnostics.Stopwatch(), swAuto = new System.Diagnostics.Stopwatch(), swHit = new System.Diagnostics.Stopwatch(), swShop = new System.Diagnostics.Stopwatch();
        int nChoose, nHit;

        Vector3? ChooseTarget(Vector3 pos, Vector3 up, Vector3 padPos, Vector3 padUp, RequestState req, out bool isOre)
        {
            swChoose.Start(); nChoose++;
            var r = ChooseTargetInner(pos, up, padPos, padUp, req, out isOre);
            swChoose.Stop();
            Trace($"choose pos={pos} r={(pos - w.Center).magnitude:0.0} -> {(r.HasValue ? r.Value.ToString() : "null")} ore={isOre} explore={exploring} blips={_blips.Count} blocked={_blocked.Count} cargo={s.CargoUsed():0}/{s.CargoCapacity:0}");
            return r;
        }

        bool _reqTarget;   // the current target is the geode a request asked for

        Vector3? ChooseTargetInner(Vector3 pos, Vector3 up, Vector3 padPos, Vector3 padUp, RequestState req, out bool isOre)
        {
            isOre = false;
            _reqTarget = false;
            bool cargoFull = s.CargoUsed() >= s.CargoCapacity - 0.5f && s.HoldCapacity <= 0;
            if (req != null && !req.complete && req.kind == "geode" && NearestGeode(padPos, 35f, out var top) && !IsBlocked(top))
            {
                _reqTarget = true;
                return top;   // dig in from above, as the bot does: the crack completes the request
            }
            if (req != null && !req.complete && req.kind == "depth")
            {
                var side = Vector3.ProjectOnPlane(pos - padPos, padUp);
                side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.ProjectOnPlane(Vector3.forward, padUp).normalized;
                var p0 = padPos + side * 6f - padUp * (req.amount + 2f);
                if (!IsBlocked(p0)) return p0;
            }

            if (!cargoFull)
            {
                float range = Mathf.Min(s.ScannerRange, 32f);
                Scanner.Scan(w, pos, range, 2, _blips, s.ToolTier);
                int reqOre = req != null && !req.complete && req.kind == "ore" ? s.Data.OreIndex(req.target) : -1;
                _ranked.Clear();
                foreach (var b in _blips)
                {
                    if ((b.pos - padPos).sqrMagnitude < 16f || IsBlocked(b.pos)) continue;
                    int oi = s.OreIndexOf(b.material);
                    float price = s.Data.ores[oi].usual * s.S.market[oi].swing;
                    if (oi == reqOre) price *= 3f;
                    float d = Vector3.Distance(b.pos, pos);
                    _ranked.Add((price * Mathf.Sqrt(b.count) / (d + 4f), b.pos));
                }
                _ranked.Sort((a, b) => b.v.CompareTo(a.v));
                float best = 0; Vector3 bp = default;
                for (int k = 0; k < _ranked.Count && k < 12; k++)
                {
                    var cand = _ranked[k].p;
                    if (!VoxelMaterials.IsOre(w.DominantMaterialNear(cand, 1.2f))) { _blocked.Add(cand); continue; } // hollow cluster centre
                    float d = Vector3.Distance(cand, pos);
                    var dir = (cand - pos) / Mathf.Max(0.01f, d);
                    // only worth it if the first rock in the way is diggable
                    if (w.RaycastVoxels(pos, dir, d, out _, out var firstMat) && VoxelMaterials.Get(firstMat).hardness > s.ToolTier)
                    { _blocked.Add(cand); continue; }
                    best = _ranked[k].v; bp = cand;
                    break;
                }
                if (best > 0)
                {
                    if (NearestOreVoxel(bp, pos, 3, out var vox))
                    {
                        // the cluster's nearest voxel can sit behind rock the tool can't cut (a landing pad): the swing
                        // then blocks only that voxel's cell, the next scan picks the same cluster, and the sim stood
                        // still for whole shifts (classic_novice idled 12 late days on the Chin Hollow pad, pass 87)
                        float dv = Vector3.Distance(vox, pos);
                        if (dv > 1.2f && w.RaycastVoxels(pos, (vox - pos) / dv, dv - 0.6f, out _, out var wallMat) && VoxelMaterials.Get(wallMat).hardness > s.ToolTier)
                        { _blocked.Add(bp); _blocked.Add(vox); return null; }
                        isOre = true; return vox;
                    }
                    _blocked.Add(bp);
                    return null; // try again next tick without this cluster
                }
                // with nine-tenths of the Grumble gone there's little ore left to find: dig whatever rock is left
                // rather than roam the surface. The sim used to walk whole shifts without a swing from about 95%
                // and let the cannons crawl through the last few percent (classic_casual: 10 days, pass 87)
                if (s.Destroyed01 < 0.9f) return Explore(up);
            }
            // nothing worth grabbing in range: dig down and outward for rubble/requests
            var lateral = Vector3.ProjectOnPlane(UnityEngine.Random.onUnitSphere, up).normalized;
            var aim = (-up * 0.8f + lateral * 0.6f).normalized * 8f;
            var p = pos + aim;
            if ((p - padPos).sqrMagnitude < 25f) p += lateral * 6f;
            bool hitRock = w.RaycastVoxels(pos, aim.normalized, 12f, out _, out var m);
            if (!hitRock && Scanner.NearestSolid(w, pos, 3, out var rock))
            {
                exploring = true;
                return rock; // the Grumble is getting thin here: fly to the nearest rock
            }
            if (hitRock && VoxelMaterials.Get(m).hardness > s.ToolTier) return Explore(up);
            return p;
        }

        /// <summary>The top of the crystal lining of the uncracked geode nearest <paramref name="from"/>.</summary>
        bool NearestGeode(Vector3 from, float range, out Vector3 top)
        {
            top = default; float bd = range * range;
            foreach (var g in s.S.geodes)
            {
                if (g.cracked) continue;
                float d = (g.pos - from).sqrMagnitude;
                if (d >= bd) continue;
                bd = d;
                top = g.pos + (g.pos - w.Center).normalized * (g.radius - 0.5f);
            }
            return bd < range * range;
        }

        /// <summary>Heads for fresh ground 15–35 m away across the surface.</summary>
        Vector3? Explore(Vector3 up)
        {
            for (int tries = 0; tries < 6; tries++)
            {
                var lateral = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
                var d = (up + lateral * Random.Range(0.3f, 0.7f)).normalized;
                var sp = w.SurfacePoint(d);
                if ((sp - w.Center).sqrMagnitude < 1f) continue;
                if (IsBlocked(sp)) continue;
                exploring = true;
                return sp + d * 0.8f;
            }
            return null;
        }

        bool IsSolid(Vector3 p)
        {
            var v = w.WorldToVoxel(p);
            int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
            return w.InBounds(x, y, z) && w.Density[w.Index(x, y, z)] >= VoxelWorld.Iso;
        }

        byte MaterialAtVoxel(Vector3 p)
        {
            var v = w.WorldToVoxel(p);
            int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
            return w.InBounds(x, y, z) ? w.Material[w.Index(x, y, z)] : (byte)0;
        }

        bool IsSolidOre(Vector3 p)
        {
            var v = w.WorldToVoxel(p);
            int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
            if (!w.InBounds(x, y, z)) return false;
            int i = w.Index(x, y, z);
            return w.Density[i] >= VoxelWorld.Iso && VoxelMaterials.IsOre(w.Material[i]);
        }

        /// <summary>The solid ore voxel near a scanner blip that is closest to Pip.</summary>
        bool NearestOreVoxel(Vector3 around, Vector3 from, int r, out Vector3 best)
        {
            best = default; float bd = float.MaxValue;
            var c = w.WorldToVoxel(around);
            int cx = Mathf.RoundToInt(c.x), cy = Mathf.RoundToInt(c.y), cz = Mathf.RoundToInt(c.z);
            for (int z = cz - r; z <= cz + r; z++)
            for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (!w.InBounds(x, y, z)) continue;
                int i = w.Index(x, y, z);
                if (w.Density[i] < VoxelWorld.Iso) continue;
                byte m = w.Material[i];
                if (!VoxelMaterials.IsOre(m) || VoxelMaterials.Get(m).hardness > s.ToolTier) continue;
                var p = w.VoxelToWorld(new Vector3(x, y, z));
                float d = (p - from).sqrMagnitude;
                if (d < bd) { bd = d; best = p; }
            }
            return bd < float.MaxValue;
        }

        bool IsBlocked(Vector3 p) => _blocked.Contains(p);

        /// <summary>Spots Pip gave up on this shift, bucketed into 3 m cells.</summary>
        class BlockedSet
        {
            readonly HashSet<long> _cells = new HashSet<long>();
            static long Key(Vector3 p) { long x = Mathf.FloorToInt(p.x / 3f) + 512, y = Mathf.FloorToInt(p.y / 3f) + 512, z = Mathf.FloorToInt(p.z / 3f) + 512; return (x << 20) | (y << 10) | z; }
            public void Add(Vector3 p) => _cells.Add(Key(p));
            public bool Contains(Vector3 p) => _cells.Contains(Key(p));
            public void Clear() => _cells.Clear();
            public int Count => _cells.Count;
        }

        float _simTime, _lastPop = -10f;
        readonly List<(float v, Vector3 p)> _ranked = new List<(float v, Vector3 p)>();
        bool exploring;
        float tMine, tMove, tIdle, tReturn;

        void DoHit(Vector3 point, Vector3 dir)
        {
            swHit.Start(); nHit++;
            try { DoHitInner(point, dir); } finally { swHit.Stop(); }
        }

        void DoHitInner(Vector3 point, Vector3 dir)
        {
            _r.Clear();
            bool crit = Random.value < s.CritChance;
            float dmg = s.ToolDamage * MiningTool.DamageToDensity * (crit ? 3f : 1f);
            float radius = s.ToolRadius;
            var up = (point - w.Center).normalized;
            MiningTool.DigShape(w, s.CurrentTool, point, dir, -dir, up, radius, dmg, s.ToolTier, _r, false);
            if (_r.totalRemoved <= 0) return;
            if (crit) s.Shift.crits++;
            CurioDrops.Roll(s, _r);
            s.ApplyDig(_r, true, s.Shift.groove * s.DeepMul);
            Geodes.TryCrack(s, point, _r, out _);
            if (_r.removedByMaterial[VoxelMaterials.Moonmilk] > 0.05f && _simTime - _lastPop > MiningTool.MoonmilkPopCooldown)
            {
                _lastPop = _simTime;
                _pop.Clear();
                w.DigSphere(point, MiningTool.MoonmilkPopRadius, 255f, Mathf.Max(3, s.ToolTier), _pop, false);
                s.ApplyDig(_pop, true, 1.5f);
            }
        }

        void TryPopper(Vector3 at)
        {
            foreach (var id in new[] { "gulp_seed", "popper" })
            {
                if (s.PopperCount(id) <= 0) continue;
                var def = s.Data.Popper(id);
                s.UsePopper(id);
                float rad = def.radius * (1f + s.Lv("popper_blast") * s.Per("popper_blast"));
                _r.Clear();
                w.DigSphere(at, rad, id == "gulp_seed" ? 255f * 3f : Poppers.BlastStrength, id == "gulp_seed" ? 4 : 3, _r, false);
                if (_r.totalRemoved > 0) s.ApplyDig(_r, true);
                return;
            }
        }

        // ═════════════════════════════════ batch ═════════════════════════════════
        public static List<Result> RunMatrix(IEnumerable<Config> configs, string outDir)
        {
            var results = new List<Result>();
            foreach (var c in configs)
            {
                var sim = new EconomySim(c, outDir);
                var r = sim.Run();
                results.Add(r);
                Debug.Log($"[SHATTERDAY] SIM {c.name}: {(r.won ? "WON" : r.lost ? "LOST" : "unfinished")} day {r.lastDay}, destroyed {r.destroyed * 100f:0.0}%, earned ${r.earned:N0}, {r.seconds:0}s; " +
                          string.Join(" ", r.milestones.OrderBy(kv => kv.Value).Select(kv => $"{kv.Key}@{kv.Value}")));
            }
            var md = new StringBuilder();
            md.AppendLine("| run | outcome | day | destroyed | earned | milestones |");
            md.AppendLine("|---|---|---|---|---|---|");
            foreach (var r in results)
                md.AppendLine($"| {r.cfg.name} | {(r.won ? "won" : r.lost ? "lost" : "-")} | {r.lastDay} | {r.destroyed * 100f:0.0}% | ${r.earned:N0} | {string.Join(", ", r.milestones.OrderBy(kv => kv.Value).Select(kv => $"{kv.Key}@{kv.Value}"))} |");
            File.WriteAllText(Path.Combine(outDir, "summary.md"), md.ToString());
            return results;
        }
    }
}

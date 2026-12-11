using System;
using System.Collections.Generic;
using System.Linq;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Core
{
    /// <summary>Live state of one dig shift (not saved).</summary>
    public class ShiftState
    {
        public float airMax, air;
        public bool cookieAvailable, cookieUsed;
        public float[] cargo;          // ore units carried by Pip
        public float[] hold;           // ore units sent to the Turnip hold (tractor vine)
        public float[] stash;          // ore banked in the Teacup mid-shift (safe from blackouts)
        public float banked;           // total units banked this shift
        public float pctStart;         // Destroyed01 when the shift began
        public double remainingStart;  // the Grumble's volume when the shift began (the day's dent is measured from it)
        public int geodesStart;        // geodes cracked before this shift (Clover's "crack a geode" request)
        public bool requestHalfSaid;   // the "HALFWAY!" toast for today's request has fired
        public int bankTrips;
        public int closeCalls; public float closeCallUnits;   // loads brought home on the last fifth of the air
        public float[] lost;           // ore units lost because everything was full
        public float[] dugByMaterial = new float[VoxelMaterials.MaxMaterials];
        public float dugByHand, dugByAuto;
        public float autoCannon, autoBuddies;
        public float maxDepth, distance;
        public float groove = 1f, grooveTimer;
        public float spin;             // 0..1: how far a spin-up tool (the Buzzy Saw) has wound up (pass 94)
        public int crits;
        public long milestoneBonus;
        public bool blackout;
        public List<string> findsCollected = new List<string>();
        public float elapsed;
        public float puffTimer;
        // what the day's trouble cost or paid (pass 88): the shift report and the bot's telemetry show it
        public int bonks;                    // pebbles (or satellite shrapnel) that hit Pip out in the open
        public float bonkAir, bonkOre;       // air seconds and ore units those hits knocked out of Pip
        public float sunAir;                 // extra air the sun sneeze burned off an exposed Pip
        public string eventName = "";        // today's trouble once its warning has started
        public bool eventClean;              // it ended without a bonk or a sunburn (Clover's "ride it out" request)
        public bool satRaced;                // the satellite was grabbed inside its race window
        public long salvage;                 // the satellite's hot-salvage bounty, paid on the grab
        // ── a full pouch (pass 104): better ore pushes the cheapest out; ore that isn't better bounces off ──
        public int tradeUps;                 // swaps a full pouch made (cheap ore out, better in)
        public float tossedUnits;            // cheap ore thrown out for better
        public float lastGainAt;             // shift clock when the pouch last took ore in (or swapped up)
        public int fxTossOre = -1; public float fxTossUnits;   // the latest swap and spill, for the hit's popup (ShiftController reads and clears them)
        public int fxLostOre = -1; public float fxLostUnits;
        public float spillBack;              // bonked-out ore Pip picked back up off the ground
    }

    /// <summary>NotToday: a fitting that isn't on Clover's bench this morning. Fitted: today's one fitting is done.</summary>
    public enum BuyResult { Ok, TooPoor, Maxed, Locked, NoSlot, NotToday, Fitted }

    /// <summary>
    /// All game rules in plain C# so the economy simulator, the bots and the real game
    /// share one implementation.
    /// </summary>
    public class GameSession
    {
        public readonly GameData Data;
        public SaveState S;
        public ShiftState Shift;
        DifficultyDef _diff; string _diffId;
        public DifficultyDef Diff
        {
            get
            {
                if (_diff == null || !ReferenceEquals(_diffId, S.difficulty)) { _diffId = S.difficulty; _diff = Data.Difficulty(S.difficulty); }
                return _diff;
            }
        }
        public int OreCount => Data.ores.Length;

        public event Action<string, string> Toast;      // (title, body)
        public void Notify(string title, string body) { Telemetry.Mark("toast", title); Toast?.Invoke(title, body); }
        public event Action<string> AchievementUnlocked;
        public event Action MoneyChanged;

        public GameSession(GameData data) { Data = data; }

        // ───────────────────────── new game ─────────────────────────
        public void NewGame(string difficulty, int seed)
        {
            S = new SaveState
            {
                seed = seed,
                difficulty = difficulty,
                day = 1,
                money = Data.startMoney,
                oreStock = new float[OreCount],
                market = new MarketEntry[OreCount],
            };
            for (int i = 0; i < OreCount; i++) S.market[i] = new MarketEntry();
            S.slots.Add("");             // slot 1 is free
            S.SetLevel("bungee", 1);     // everyone starts with a short bungee: never get stuck
            S.SetFlag(TiersFlag);        // a new game is on the new upgrade tiers from the start (see EnsureArrays)
            S.SetFlag(Tiers94Flag);
            S.SetCount(S.popperStock, "popper", 0);
            S.milestone = 0;
            OfferRequests();
        }

        // ───────────────────────── dig milestones ─────────────────────────
        /// <summary>
        /// A ladder of named rock-dug totals (m³). Early rungs come every shift or two, so the first hour has
        /// visible progress even though the Grumble's percentage barely moves; each pays a small village bonus.
        /// </summary>
        public static readonly (float m3, string name, int bonus)[] Milestones =
        {
            (60, "First Dent", 15), (150, "Nose Pick", 25), (300, "Bigger than the Bakery", 35),
            (600, "Pothole Pro", 50), (1_200, "Crater Club", 70), (2_500, "Village Pond", 100),
            (5_000, "The Grumble Grumbles", 150), (10_000, "Chipped Tooth", 250), (20_000, "Quarry Queen", 400),
            (40_000, "Hollow Cheek", 700), (80_000, "Missing Eyebrow", 1_200), (150_000, "Lopsided Grumble", 2_000),
            (250_000, "Half a Grumble", 3_000), (400_000, "Grumble-Lite", 4_000), (550_000, "Pebble in Sight", 5_000),
        };

        public event Action<int> MilestoneReached;
        public double RockDug => Math.Max(0.0, S.initialVolume - S.remainingVolume);
        public int NextMilestone => S == null ? 0 : Mathf.Clamp(S.milestone, 0, Milestones.Length);
        /// <summary>0..1 progress from the last rung to the next (1 when the ladder is done).</summary>
        public float MilestoneProgress01
        {
            get
            {
                int i = NextMilestone;
                if (i >= Milestones.Length) return 1f;
                float lo = i == 0 ? 0f : Milestones[i - 1].m3, hi = Milestones[i].m3;
                return Mathf.Clamp01((float)(RockDug - lo) / Mathf.Max(1f, hi - lo));
            }
        }

        void CheckMilestones()
        {
            if (S == null || S.initialVolume <= 0) return;
            double dug = RockDug;
            if (S.milestone < 0)
            {
                int k = 0;
                while (k < Milestones.Length && dug >= Milestones[k].m3) k++;
                S.milestone = k;
                return;
            }
            while (S.milestone < Milestones.Length && dug >= Milestones[S.milestone].m3)
            {
                var m = Milestones[S.milestone];
                long bonus = (long)Mathf.Round(m.bonus * Diff.priceMul);
                S.milestone++;
                Earn(bonus);
                if (Shift != null) Shift.milestoneBonus += bonus;
                Notify("MILESTONE!", $"{m.name}: {m.m3:N0} m³ dug. The village sends ${bonus}");
                MilestoneReached?.Invoke(S.milestone - 1);
            }
        }

        /// <summary>
        /// New Game+: a fresh Grumble with the same difficulty, keeping the Curio Cabinet (so its set bonuses
        /// apply from day 1) and the achievements. A win bumps the NG+ round, which makes the Grumble grumpier
        /// (more shift events). A loss restarts the same round.
        /// </summary>
        public void NewGamePlus(int seed)
        {
            var old = S;
            var finds = new System.Collections.Generic.List<string>(old.finds);
            var ach = new System.Collections.Generic.List<string>(old.achievements);
            int round = old.ngPlus + (old.won ? 1 : 0);
            string diff = string.IsNullOrEmpty(old.difficulty) ? "classic" : old.difficulty;
            NewGame(diff, seed);
            S.finds = finds;
            S.achievements = ach;
            S.ngPlus = round;
        }

        public void EnsureArrays()
        {
            if (S.oreStock == null || S.oreStock.Length != OreCount) Array.Resize(ref S.oreStock, OreCount);
            if (S.market == null || S.market.Length != OreCount)
            {
                var m = S.market ?? new MarketEntry[0];
                Array.Resize(ref m, OreCount);
                for (int i = 0; i < m.Length; i++) if (m[i] == null) m[i] = new MarketEntry();
                S.market = m;
            }
            // pass 70: Oomph, Zip, Swoosh and Lucky went from 12-20 small levels to 4-5 big ones (same bonus at the
            // top). An older save carries its levels across at the bonus it had, once.
            if (!S.HasFlag(TiersFlag))
            {
                S.SetFlag(TiersFlag);
                void Conv(string id, float oldPer)
                {
                    var u = Data.Upgrade(id); int l = S.Level(id);
                    if (u == null || l <= 0 || u.perLevel <= 0f) return;
                    S.SetLevel(id, Mathf.Clamp(Mathf.RoundToInt(l * oldPer / u.perLevel), 0, u.maxLevel));
                }
                Conv("oomph", 0.04f); Conv("zip", 0.02f); Conv("swoosh", 0.015f); Conv("lucky", 0.01f);
            }
            // pass 94 halved the long ladders (twice the step, one fitting a morning): an older save keeps what it had
            if (!S.HasFlag(Tiers94Flag))
            {
                S.SetFlag(Tiers94Flag);
                void Set(string id, int l) { var u = Data.Upgrade(id); if (u != null && S.Level(id) > 0) S.SetLevel(id, Mathf.Clamp(l, 1, u.maxLevel)); }
                Set("tanks", Mathf.RoundToInt(S.Level("tanks") * 13f / 20f));
                foreach (var id in new[] { "puffpack", "boots", "sniffer", "cargo", "squisher" }) Set(id, Mathf.CeilToInt(S.Level(id) / 2f));
            }
            // pass 87 put the Buzzy Saw between the drill and the laser: a save that already owns a later tool gets it,
            // so the "next tool" never points back down the ladder
            for (int i = Data.tools.Length - 1; i > 0; i--)
            {
                if (!S.toolsOwned.Contains(Data.tools[i].id)) continue;
                for (int j = 0; j < i; j++) if (!S.toolsOwned.Contains(Data.tools[j].id)) S.toolsOwned.Add(Data.tools[j].id);
                break;
            }
        }

        const string TiersFlag = "tiers70", Tiers94Flag = "tiers94";

        // ───────────────────────── derived stats ─────────────────────────
        public int Lv(string id) => S.Level(id);
        public float Per(string id) => Data.Upgrade(id)?.perLevel ?? 0f;

        public ToolDef CurrentTool => Data.Tool(S.currentTool) ?? Data.tools[0];
        public int ToolTier => CurrentTool.tier;
        /// <summary>Damage per hit. Tough's harder rock (DifficultyDef.digMul) takes a share off every tool.</summary>
        public float ToolDamage => CurrentTool.damage * (1 + Lv("oomph") * Per("oomph")) * (1 + SetBonus("damage")) * Diff.digMul;
        public float ToolRate => CurrentTool.rate * (1 + Lv("zip") * Per("zip"));
        /// <summary>The Buzzy Saw winds up while it cuts (ShiftState.spin): its rate right now against its rate at rest.</summary>
        public float SpinMul { get { var t = CurrentTool; return t.Spins ? Mathf.Lerp(t.spinFrom, t.spinTo, Shift?.spin ?? 0f) : 1f; } }
        /// <summary>Hits a second right now (a spinning saw's rate climbs as it winds up).</summary>
        public float ToolRateNow => ToolRate * SpinMul;
        public float ToolRadius => CurrentTool.radius * (1 + Lv("swoosh") * Per("swoosh"));
        public float ToolReach => CurrentTool.reach;
        public float CritChance => Lv("lucky") * Per("lucky") + SetBonus("crit") + (Ritual("leaf") ? RitualById("leaf")?.amount ?? 0f : 0f);

        public float AirSeconds
        {
            get
            {
                // Tough's smaller tanks (DifficultyDef.airMul) scale the suit's own air; the Air Sprout is a garden extra
                float a = (Data.baseAir + Lv("tanks") * Per("tanks") + SetBonus("air")) * Diff.airMul;
                if (Installed("air_sprout")) a += 30f;
                return a;
            }
        }
        public float JetFuel => (2f + Lv("puffpack") * Per("puffpack")) * (1 + SetBonus("jetpack"));
        public float MoveMul => 1f + Lv("boots") * Per("boots");
        public float ScannerRange => 25f + Lv("sniffer") * Per("sniffer") + SetBonus("scanner") + (Ritual("map") ? RitualById("map")?.amount ?? 0f : 0f);
        public bool ScannerLabels => Lv("sniffer") >= 1 || Ritual("map");
        public bool ScannerFinds => Lv("sniffer") >= 3;

        // ── the bungee (pass 94): home was always 0-4 s away, so a dive was never a risk (eval19). The reel is slower,
        // slower still from deep down, and Pip burns extra air being hauled up through the rock: from 15 m down on a
        // day-1 bungee it's about 10 s of air instead of 2. Past 18-20 m it gets no worse (the late game digs 40 m
        // shafts). Each Bungee level reels faster and lighter.
        public const float BungeeHoldSeconds = 0.6f;   // holding the key before the reel starts (air ticks meanwhile)
        public const float BungeeSlowDepth = 20f;      // the reel slows with depth, down to half speed at 20 m
        public const float BungeeAirDepth = 12f;       // every 12 m down adds a second of air per second of reel...
        public const float BungeeDeepCap = 18f;        // ...up to 18 m
        int BungeeLv(int lv) => lv < 0 ? Lv("bungee") : lv;
        /// <summary>Reel speed out in the open, m/s.</summary>
        public float BungeeSpeed => 5f + Lv("bungee") * Per("bungee");
        /// <summary>Reel speed for a reel that starts <paramref name="depth"/> metres below the pad (at Bungee level <paramref name="lv"/>, or the current one).</summary>
        public float BungeeSpeedAt(float depth, int lv = -1) => (5f + BungeeLv(lv) * Per("bungee")) / (1f + Mathf.Clamp(depth, 0f, BungeeSlowDepth) / BungeeSlowDepth);
        /// <summary>Extra air drain (on top of breathing) while reeling up from <paramref name="depth"/> metres.</summary>
        public float BungeeDrainAt(float depth, int lv = -1) => Mathf.Clamp(depth, 0f, BungeeDeepCap) / BungeeAirDepth / (1f + 0.5f * Mathf.Max(0, BungeeLv(lv) - 1));
        /// <summary>Seconds of air a bungee home costs from <paramref name="dist"/> metres away and <paramref name="depth"/> down.</summary>
        public float BungeeAirCost(float dist, float depth, int lv = -1) => BungeeHoldSeconds + dist / Mathf.Max(0.5f, BungeeSpeedAt(depth, lv)) * (1f + BungeeDrainAt(depth, lv));
        public int HeadlampLevel => Lv("headlamp");
        public float CargoCapacity => Data.baseCargo * Mathf.Pow(Per("cargo"), Lv("cargo")) * (1 + SetBonus("cargo") + (Ritual("lunchbox") ? RitualById("lunchbox")?.amount ?? 0f : 0f));
        public float GrooveMax => Data.grooveMax + (Ritual("pep") ? RitualById("pep")?.amount ?? 0f : 0f);
        float GrooveRamp => Data.grooveRampSeconds * (Ritual("pep") ? 0.5f : 1f);
        public float HoldCapacity => Lv("tractor_vine") > 0 || Installed("tractor_vine") ? Data.baseCargo * Mathf.Pow(Per("cargo"), Lv("cargo")) * 0.5f : 0f;
        public float PolishMul => 1f + Lv("polish") * Per("polish") * (1 + SetBonus("polish"));
        public float DemandMul => 1f + Lv("word_of_mouth") * Per("word_of_mouth");

        public float SquishMul(int oreIndex)
        {
            int g = Data.ores[oreIndex].squishGroup;
            var row = Data.squisher[Mathf.Clamp(Lv("squisher"), 0, Data.squisher.Length - 1)];
            return g < row.mult.Length ? row.mult[g] : 1f;
        }

        // ───────────────────────── museum set bonuses ─────────────────────────
        // set bonuses only change when a curio is found: cache them (this is read many times a frame)
        readonly Dictionary<string, float> _setBonus = new Dictionary<string, float>();
        SaveState _setBonusFor; int _setBonusFinds = -1;
        public float SetBonus(string stat)
        {
            if (_setBonusFor != S || _setBonusFinds != S.finds.Count)
            {
                _setBonusFor = S; _setBonusFinds = S.finds.Count;
                _setBonus.Clear();
                foreach (var set in Curios.Sets)
                {
                    bool all = true;
                    foreach (var it in set.items) if (!S.finds.Contains(it.id)) { all = false; break; }
                    if (!all) continue;
                    _setBonus.TryGetValue(set.bonusStat, out var v);
                    _setBonus[set.bonusStat] = v + set.bonusValue;
                }
            }
            return _setBonus.TryGetValue(stat, out var b) ? b : 0f;
        }

        // ───────────────────────── purchases ─────────────────────────
        /// <summary>"requires" is either another upgrade id or "tool:&lt;id&gt;" (unlocks when that tool is owned).</summary>
        /// <summary>Pip's depth below the landing pad right now (m), set each frame by the shift (or the sim).</summary>
        public float PipDepth;
        public const float DeepAt = 6f, DeeperAt = 15f;
        /// <summary>Deep veins are richer: ore dug 6 m below the pad counts 1.25×, 15 m below 1.5×.</summary>
        public static float DeepMulAt(float depth) => depth >= DeeperAt ? 1.5f : depth >= DeepAt ? 1.25f : 1f;
        public float DeepMul => DeepMulAt(PipDepth);

        public bool OwnsAnyCannon()
        {
            foreach (var id in S.slots) if (Data.Cannon(id) != null) return true;
            return S.cannonStorage.Count > 0;
        }

        public bool Requirement(UpgradeDef u)
        {
            if (string.IsNullOrEmpty(u.requires)) return true;
            if (u.requires == "cannon") return OwnsAnyCannon();
            if (u.requires.StartsWith("tool:")) return Owns(u.requires.Substring(5));
            return Lv(u.requires) > 0;
        }

        public string RequirementName(UpgradeDef u)
        {
            if (string.IsNullOrEmpty(u.requires)) return "";
            if (u.requires == "cannon") return "a cannon on the Garden Deck";
            if (u.requires.StartsWith("tool:")) return Data.Tool(u.requires.Substring(5))?.name ?? u.requires;
            return Data.Upgrade(u.requires)?.name ?? u.requires;
        }

        /// <summary>What the next level costs. The bench's other fittings, once today's is on, cost a rush price
        /// (<see cref="RushMul"/>).</summary>
        public long Price(UpgradeDef u) => (long)Math.Round(u.PriceForLevel(Lv(u.id)) * (IsFitting(u) ? RushMul : 1f));

        public BuyResult CanBuy(UpgradeDef u)
        {
            if (Lv(u.id) >= u.maxLevel) return BuyResult.Maxed;
            if (!Requirement(u)) return BuyResult.Locked;
            if (IsFitting(u))
            {
                if (FittedTodayId(u.id)) return BuyResult.Fitted;
                if (!FittingOffer().Contains(u)) return BuyResult.NotToday;
            }
            if (u.group == "garden_systems" && FreeSlot() < 0) return BuyResult.NoSlot;
            return S.money >= Price(u) ? BuyResult.Ok : BuyResult.TooPoor;
        }

        public BuyResult Buy(string upgradeId)
        {
            var u = Data.Upgrade(upgradeId);
            if (u == null) return BuyResult.Locked;
            var r = CanBuy(u);
            if (r != BuyResult.Ok) return r;
            Spend(Price(u));
            S.SetLevel(u.id, Lv(u.id) + 1);
            if (IsFitting(u))
            {
                S.fittedMore ??= new List<string>();
                if (FittedToday) S.fittedMore.Add(u.id);
                else { S.fittedDay = S.day; S.fittedId = u.id; S.fittedMore.Clear(); }
            }
            if (u.group == "garden_systems") S.slots[FreeSlot()] = u.id;
            CheckPurchaseAchievements(u.id);
            return BuyResult.Ok;
        }

        // ───────────────────────── the morning fitting (pass 94) ─────────────────────────
        // Eval19: "Mornings aren't decisions. The bot could afford, and bought, nearly everything." The upgrades Clover
        // fits to Pip's gear (the tools, the suit and the Teacup) come one a morning: three are on the bench, one from
        // each, and Pip picks one. Market, garden and buddy buys, tools, cannons and poppers are not fittings.
        static readonly string[] FitGroups = { "tools", "suit", "teacup" };
        static readonly string[] FirstFittings = { "oomph", "tanks", "cargo" };
        public static bool IsFitting(UpgradeDef u) => u != null && (u.group == "tools" || u.group == "suit" || u.group == "teacup");
        public bool FittedToday => S != null && S.fittedDay == S.day && !string.IsNullOrEmpty(S.fittedId);
        public bool OnBenchToday(UpgradeDef u) => IsFitting(u) && FittingOffer().Contains(u);

        // ── a rush job (pass 104): eval20's d5_workbench sat on $3,025 with $150-250 fittings "back on the shelf", and
        // the bot's mornings had three affordable things left untouched. The morning's first fitting is at the list price;
        // Clover will fit the bench's others the same morning, at three times the list price, then five: spend now, or
        // save for the tool. (Step 1, double then triple, made the sim's balanced player win on day 61; step 2 gives 68.) ──
        /// <summary>Fittings Clover has done this morning (0 before the first).</summary>
        public int FitsToday => FittedToday ? 1 + (S.fittedMore?.Count ?? 0) : 0;
        public bool FittedTodayId(string id) => FittedToday && (S.fittedId == id || (S.fittedMore != null && S.fittedMore.Contains(id)));
        /// <summary>The price multiplier on a fitting right now: 1 for the morning's first, then 3, then 5.</summary>
        public float RushMul => 1f + FitsToday * RushStep;
        public const float RushStepDefault = 2f;
        /// <summary>Only the economy sim's tuning tweaks (EconomySim.Config.tweak) change these; the game keeps the defaults.</summary>
        public static bool SimNoTradeUp; public static float RushStep = RushStepDefault;

        readonly List<UpgradeDef> _fitOffer = new List<UpgradeDef>(3);
        int _fitDay = -1, _fitSeed; SaveState _fitFor;

        /// <summary>
        /// This morning's three fittings: one each from the tools, the suit and the Teacup, drawn with the day's seed: each
        /// ladder's weight is its "bench" (the pouch, the tanks and Oomph come up most) over 1 + its level, so the ladders
        /// furthest behind come round sooner. Day 1 always offers Oomph, Bubble
        /// Tanks and the Cargo Pouch: air or a bigger pouch, with $60. A group with nothing left lends its place.
        /// </summary>
        public List<UpgradeDef> FittingOffer()
        {
            if (ReferenceEquals(_fitFor, S) && _fitDay == S.day && _fitSeed == S.seed) return _fitOffer;
            _fitFor = S; _fitDay = S.day; _fitSeed = S.seed;
            _fitOffer.Clear();
            // a save reloaded after the fitting keeps it on the bench, so the station can say "fitted today"
            if (FittedToday && Data.Upgrade(S.fittedId) is UpgradeDef done) _fitOffer.Add(done);
            if (S.day <= 1 && S.ngPlus <= 0)
                foreach (var id in FirstFittings) { var u = Data.Upgrade(id); if (OpenFitting(u) && !_fitOffer.Exists(o => o.group == u.group)) _fitOffer.Add(u); }
            var rng = new System.Random(S.seed * 7151 + S.day * 3391 + S.ngPlus * 17);
            foreach (var g in FitGroups)
            {
                if (_fitOffer.Exists(o => o.group == g)) continue;
                var pick = DrawFitting(rng, g);
                if (pick != null) _fitOffer.Add(pick);
            }
            while (_fitOffer.Count < 3) { var pick = DrawFitting(rng, null); if (pick == null) break; _fitOffer.Add(pick); }
            return _fitOffer;
        }

        bool OpenFitting(UpgradeDef u) => u != null && Lv(u.id) < u.maxLevel && Requirement(u) && !_fitOffer.Contains(u);

        UpgradeDef DrawFitting(System.Random rng, string group)
        {
            float total = 0f;
            foreach (var u in Data.upgrades) if (IsFitting(u) && (group == null || u.group == group) && OpenFitting(u)) total += u.bench / (1 + Lv(u.id));
            if (total <= 0f) return null;
            float roll = (float)rng.NextDouble() * total;
            UpgradeDef last = null;
            foreach (var u in Data.upgrades)
            {
                if (!IsFitting(u) || (group != null && u.group != group) || !OpenFitting(u)) continue;
                last = u;
                roll -= u.bench / (1 + Lv(u.id));
                if (roll <= 0f) return u;
            }
            return last;
        }

        public BuyResult BuyTool(string toolId)
        {
            var t = Data.Tool(toolId);
            if (t == null) return BuyResult.Locked;
            if (S.toolsOwned.Contains(toolId)) return BuyResult.Maxed;
            int idx = Data.ToolIndex(toolId);
            if (idx > 0 && !S.toolsOwned.Contains(Data.tools[idx - 1].id)) return BuyResult.Locked;
            if (S.money < t.price) return BuyResult.TooPoor;
            Spend(t.price);
            S.toolsOwned.Add(toolId);
            S.currentTool = toolId;
            Unlock("tool_" + toolId);
            if (S.toolsOwned.Count == Data.tools.Length) Unlock("full_toolbox");
            return BuyResult.Ok;
        }

        public ToolDef NextTool()
        {
            foreach (var t in Data.tools) if (!S.toolsOwned.Contains(t.id)) return t;
            return null;
        }

        public long SlotPrice => S.slots.Count < Data.slots.Length ? Data.slots[S.slots.Count] : -1;

        /// <summary>
        /// The nearest buy that changes how a day plays (the hub's goal bar, and what the play bot saves for): the
        /// cheapest of the next tool, the first cannon for a free slot (or the next slot once all are in use) and the
        /// first helper unlocked. kind is "tool", "cannon", "slot" or "helper"; id names it.
        /// </summary>
        public bool NextGoal(out string label, out long price, out string station, out string kind, out string id)
        {
            label = null; price = long.MaxValue; station = null; kind = null; id = null;
            void Offer(string l, long p, string st, string k, string i, ref string lb, ref long pr, ref string sta, ref string kd, ref string idd)
            {
                if (p > 0 && p < pr) { lb = l; pr = p; sta = st; kd = k; idd = i; }
            }
            var nt = NextTool();
            if (nt != null) Offer("Next tool: " + nt.name, nt.price, "workbench", "tool", nt.id, ref label, ref price, ref station, ref kind, ref id);
            if (FreeSlot() >= 0)
            {
                foreach (var c in Data.cannons)
                    if (S.Count(S.cannonCopiesBought, c.id) == 0) { Offer("Next cannon: " + c.name, CannonPrice(c.id), "garden", "cannon", c.id, ref label, ref price, ref station, ref kind, ref id); break; }
            }
            else if (SlotPrice > 0) Offer($"Cannon slot {S.slots.Count + 1}", SlotPrice, "garden", "slot", null, ref label, ref price, ref station, ref kind, ref id);
            foreach (var u in Data.upgrades)
                if (u.group == "buddies" && u.maxLevel == 1 && Lv(u.id) == 0 && Requirement(u)) { Offer("New helper: " + u.name, Price(u), "buddies", "helper", u.id, ref label, ref price, ref station, ref kind, ref id); break; }
            // between big buys the bar points at the next big tool upgrade (each one is a felt +8-12%): from the drill
            // to the second cannon slot was a $5,000 wall against ~$300 a day, and the bar sat still for a week
            // (eval14). Only while the big step is more than three of them away, so a tool is never pushed back.
            UpgradeDef stepU = null; long stepP = long.MaxValue;
            foreach (var sid in StepUpgrades)
            {
                var u = Data.Upgrade(sid);
                if (u == null) continue;
                var st = CanBuy(u);
                if (st == BuyResult.Maxed || st == BuyResult.Locked || st == BuyResult.NotToday || st == BuyResult.Fitted) continue;
                long p = Price(u);
                if (p < stepP) { stepP = p; stepU = u; }
            }
            if (stepU != null && (label == null || stepP * 3 < price))
            {
                label = $"Upgrade: {stepU.name} {Lv(stepU.id) + 1}"; price = stepP; station = "workbench"; kind = "upgrade"; id = stepU.id;
            }
            return label != null;
        }

        static readonly string[] StepUpgrades = { "oomph", "zip", "swoosh", "lucky" };

        /// <summary>Buy what <see cref="NextGoal"/> points at.</summary>
        public BuyResult BuyGoal()
        {
            if (!NextGoal(out _, out long price, out _, out string kind, out string id)) return BuyResult.Maxed;
            if (S.money < price) return BuyResult.TooPoor;
            switch (kind)
            {
                case "tool": return BuyTool(id);
                case "cannon": return BuyCannon(id);
                case "slot": return OpenSlot();
                case "helper": return Buy(id);
                case "upgrade": return Buy(id);
            }
            return BuyResult.Locked;
        }

        public BuyResult OpenSlot()
        {
            long p = SlotPrice;
            if (p < 0) return BuyResult.Maxed;
            if (S.money < p) return BuyResult.TooPoor;
            Spend(p);
            S.slots.Add("");
            return BuyResult.Ok;
        }

        public int FreeSlot() => S.slots.IndexOf("");
        public bool Installed(string id) => S.slots.Contains(id);

        public long CannonPrice(string cannonId)
        {
            var c = Data.Cannon(cannonId);
            int copies = S.Count(S.cannonCopiesBought, cannonId);
            return (long)Math.Round(c.price * Math.Pow(Data.cannonDuplicateMul, copies));
        }

        public BuyResult BuyCannon(string cannonId)
        {
            var c = Data.Cannon(cannonId);
            if (c == null) return BuyResult.Locked;
            long p = CannonPrice(cannonId);
            if (S.money < p) return BuyResult.TooPoor;
            Spend(p);
            S.SetCount(S.cannonCopiesBought, cannonId, S.Count(S.cannonCopiesBought, cannonId) + 1);
            int free = FreeSlot();
            if (free >= 0) S.slots[free] = cannonId; else S.cannonStorage.Add(cannonId);
            Unlock("first_cannon");
            return BuyResult.Ok;
        }

        public void Uninstall(int slot)
        {
            if (slot < 0 || slot >= S.slots.Count || S.slots[slot] == "") return;
            var id = S.slots[slot];
            if (Data.Upgrade(id) != null) return; // systems stay installed
            S.cannonStorage.Add(id);
            S.slots[slot] = "";
        }

        public void InstallFromStorage(string id)
        {
            int free = FreeSlot();
            if (free < 0 || !S.cannonStorage.Remove(id)) return;
            S.slots[free] = id;
        }

        public IEnumerable<CannonDef> InstalledCannons()
        {
            foreach (var s in S.slots) { var c = Data.Cannon(s); if (c != null) yield return c; }
        }

        public int PopperMax(string id)
        {
            var p = Data.Popper(id);
            return Mathf.RoundToInt(p.stock * (1 + Lv("popper_stock") * Per("popper_stock")));
        }

        public int PopperCount(string id) => S.Count(S.popperStock, id);

        public BuyResult BuyPopperPack(string id)
        {
            var p = Data.Popper(id);
            int have = PopperCount(id), max = PopperMax(id);
            if (have >= max) return BuyResult.Maxed;
            if (S.money < p.packPrice) return BuyResult.TooPoor;
            Spend(p.packPrice);
            S.SetCount(S.popperStock, id, Mathf.Min(max, have + p.packSize));
            return BuyResult.Ok;
        }

        public bool UsePopper(string id)
        {
            int have = PopperCount(id);
            if (have <= 0) return false;
            S.SetCount(S.popperStock, id, have - 1);
            return true;
        }

        void Spend(long amount)
        {
            S.money -= amount;
            if (S.history.Count > 0) S.history[S.history.Count - 1].spent += amount;
            MoneyChanged?.Invoke();
        }

        public void Earn(long amount, bool countsAsEarned = true)
        {
            S.money += amount;
            if (countsAsEarned) S.totalEarned += amount;
            MoneyChanged?.Invoke();
            if (S.money >= 100_000) Unlock("hundred_grand");
            if (S.totalEarned >= 1_000_000) Unlock("millionaire");
        }

        // ───────────────────────── market ─────────────────────────
        public float Price(int ore)
        {
            var m = S.market[ore];
            return Data.ores[ore].usual * m.swing * (1f - m.saturation) * PolishMul * Diff.priceMul;
        }

        public float Demand(int ore) => Data.ores[ore].demand * DemandMul;

        public long QuoteSell(int ore, float qty)
        {
            if (qty <= 0) return 0;
            float p0 = Price(ore), d = Demand(ore);
            return (long)Math.Floor(p0 * d * Math.Log(1 + qty / d));
        }

        public float PriceAfterSell(int ore, float qty) => Price(ore) / (1 + qty / Demand(ore));

        /// <summary>Units of an ore Pip holds: stock at home, plus the pouch and the Teacup stash on a shift.</summary>
        public float Held(int ore) => S.oreStock[ore] + (Shift != null ? Shift.cargo[ore] + Shift.stash[ore] : 0f);

        /// <summary>What one more unit adds when everything held is sold together (the shift HUD's price).</summary>
        public float NextUnitPrice(int ore) => PriceAfterSell(ore, Held(ore));

        /// <summary>
        /// What the last <paramref name="qty"/> units held add at the Trade Post, sold with the rest. The haul
        /// ticker sums this, so its dollars match the sale: at the spot price "+38 Rustroot · $226" sold for $194.
        /// </summary>
        public float MarginalValue(int ore, float qty)
        {
            if (qty <= 0f) return 0f;
            float d = Demand(ore), hi = Mathf.Max(Held(ore), qty), lo = hi - qty;
            return Price(ore) * d * (Mathf.Log(1f + hi / d) - Mathf.Log(1f + lo / d));
        }

        public long Sell(int ore, float qty)
        {
            qty = Mathf.Min(qty, S.oreStock[ore]);
            if (qty <= 0) return 0;
            long rev = QuoteSell(ore, qty);
            var m = S.market[ore];
            float d = Demand(ore);
            m.saturation = Mathf.Clamp(1f - (1f - m.saturation) / (1f + qty / d), 0f, 0.95f);
            S.oreStock[ore] -= qty;
            if (S.oreStock[ore] < 0.5f) S.oreStock[ore] = 0;
            Earn(rev);
            if (S.history.Count > 0) S.history[S.history.Count - 1].earned += rev;
            Unlock("first_paycheck");
            if (rev >= 100_000) Unlock("big_sale");
            return rev;
        }

        public long SellAll()
        {
            long total = 0;
            for (int i = 0; i < OreCount; i++) total += Sell(i, S.oreStock[i]);
            return total;
        }

        public long StockValue()
        {
            long v = 0;
            for (int i = 0; i < OreCount; i++) v += QuoteSell(i, S.oreStock[i]);
            return v;
        }

        void TickMarket(System.Random rng)
        {
            for (int i = 0; i < OreCount; i++)
            {
                var m = S.market[i];
                float old = m.swing;
                float shock = (float)(rng.NextDouble() * 2 - 1);
                float step = Mathf.Sign(shock) * Mathf.Lerp(0.10f, 0.40f, Mathf.Abs(shock));
                // mean-reverting multiplicative walk
                float next = old * (1 + step) + (1 - old) * 0.35f;
                m.swing = Mathf.Clamp(next, 0.55f, 1.65f);
                m.lastChange = m.swing / Mathf.Max(0.01f, old) - 1f;
                m.saturation *= 1f - 0.15f;
                if (m.saturation < 0.005f) m.saturation = 0;
            }
        }

        public float RockPrice(byte mat)
        {
            int r = mat - VoxelMaterials.FirstRock;
            if (r < 0 || r >= Data.rocks.Length) return 0;
            return Data.rocks[r].price * Diff.priceMul;
        }

        public int OreIndexOf(byte mat) => VoxelMaterials.IsOre(mat) ? mat - VoxelMaterials.FirstOre : -1;
        public byte MaterialOfOre(int ore) => (byte)(VoxelMaterials.FirstOre + ore);

        // ───────────────────────── shift ─────────────────────────
        public void BeginShift()
        {
            EnsureArrays();
            // prices move when Pip launches, not overnight: the price on the haul ticker is then the price the
            // ore sells for at the Trade Post next morning ("+38 Rustroot · $226" sold for $194 after the
            // overnight swing). Same daily seed as before, so the walk is the same; day 1 opens at list prices.
            if (S.day > 1 && S.marketDay < S.day)
            {
                S.marketDay = S.day;
                TickMarket(new System.Random(S.seed * 7919 + S.day * 104729));
            }
            var sh = new ShiftState
            {
                cargo = new float[OreCount],
                hold = new float[OreCount],
                stash = new float[OreCount],
                pctStart = Destroyed01,
                remainingStart = S.remainingVolume,
                geodesStart = S.geodesCracked,
                lost = new float[OreCount],
            };
            float air = AirSeconds;
            if (Ritual("tea")) air += RitualById("tea")?.air ?? 0f;
            sh.airMax = sh.air = air;
            sh.cookieAvailable = S.ritualsToday.Contains("cookie");
            Shift = sh;
            if (S.activeRequest == null && S.offeredRequests.Count > 0) S.activeRequest = S.offeredRequests[0];
            // the kind taken today: tomorrow's and the day after's offers steer around it (no repeat within 3 days)
            S.history.Add(new DayStat { day = S.day, request = S.activeRequest?.kind ?? "" });
        }

        public float CargoUsed()
        {
            float used = 0;
            for (int i = 0; i < OreCount; i++) used += Shift.cargo[i] / SquishMul(i);
            return used;
        }

        public float HoldUsed()
        {
            float used = 0;
            for (int i = 0; i < OreCount; i++) used += Shift.hold[i] / SquishMul(i);
            return used;
        }

        /// <summary>
        /// Empties Pip's pouch into the Teacup (walk back to the pad mid-shift): the ore is safe from blackouts and is
        /// sold with the rest at home, and the pouch is free for another trip. Returns the units banked.
        /// </summary>
        public float BankCargo()
        {
            var sh = Shift;
            if (sh == null) return 0f;
            float bonus = CloseCallNow ? CloseCallBonus : 0f;
            float n = 0;
            for (int i = 0; i < OreCount; i++) { float c = sh.cargo[i] * (1f + bonus); n += c; sh.stash[i] += c; sh.cargo[i] = 0; }
            if (n > 0.01f)
            {
                sh.banked += n; sh.bankTrips++;
                if (bonus > 0f) { sh.closeCalls++; sh.closeCallUnits += n * bonus / (1f + bonus); }
            }
            return n;
        }

        // ── what trouble costs (pass 104). Eval20: "bonks and sun exposure cost something the player feels (dropped ore
        // you can see ...)". A bonk knocks a real share of the pouch out onto the ground (SpilledOre: grab it back
        // before it fades), and the sneeze's sun burns air five times as fast. ──
        /// <summary>Share of the pouch (by slots) one bonk knocks out, from its most valuable ore.</summary>
        public const float BonkSpillShare = 0.15f;
        /// <summary>Extra air burned a second in the sun sneeze's open sun (on top of breathing: 5× in all).</summary>
        public const float SunBurnDrain = 4f;
        /// <summary>Spilled ore lies on the ground this long before it fades away.</summary>
        public const float SpillSeconds = 12f;

        /// <summary>Units of <paramref name="ore"/> a bonk knocks out of the pouch: a share of the whole pouch, at least 3.</summary>
        public float BonkSpillUnits(int ore)
        {
            if (Shift == null || ore < 0) return 0f;
            float want = Mathf.Max(3f, Mathf.Round(CargoUsed() * BonkSpillShare * SquishMul(ore)));
            return Mathf.Min(Mathf.Floor(Shift.cargo[ore]), want);
        }

        /// <summary>Spilled ore picked back up off the ground: straight back into the pouch.</summary>
        public float RecoverSpill(int ore, float units)
        {
            if (Shift == null) return 0f;
            float got = CollectOre(ore, units, false);
            Shift.spillBack += got;
            Shift.bonkOre = Mathf.Max(0f, Shift.bonkOre - got);
            return got;
        }

        /// <summary>Cutting it fine pays: a load brought home on the last fifth of the air earns a fifth more ore
        /// (Clover's "danger money"), so pushing your luck out in the rich ground is worth the risk.</summary>
        public const float CloseCallAir = 0.2f, CloseCallBonus = 0.2f;
        public bool CloseCallNow => Shift != null && Shift.air > 0f && Shift.air < Shift.airMax * CloseCallAir;

        // ── a full pouch (pass 104) ──
        // Eval20: "The pouch, not air, ends almost every shift ... with 28-76 s of air left", and digging on into a full
        // pouch did nothing you could see. Now a full pouch is a choice: ore worth more a slot than the cheapest in the
        // pouch pushes that out (you watch the Pebblite tumble out as the Starjam goes in), and ore that isn't better
        // bounces off. A good day ends with a pouch of the best you could reach and the air running out.
        /// <summary>A swap needs the new ore to be worth this much more a slot (no churn between two near-equal ores).</summary>
        public const float TradeUpMargin = 1.15f;

        /// <summary>What one pouch slot of an ore sells for today: its price times how many units squeeze into a slot.</summary>
        public float SlotValue(int ore) => Price(ore) * SquishMul(ore);

        /// <summary>The cheapest ore in the pouch by slot value, or -1 when the pouch is empty.</summary>
        public int CheapestInPouch()
        {
            if (Shift == null) return -1;
            int worst = -1; float wv = float.MaxValue;
            for (int i = 0; i < OreCount; i++)
                if (Shift.cargo[i] > 0.01f) { float v = SlotValue(i); if (v < wv) { wv = v; worst = i; } }
            return worst;
        }

        /// <summary>True if a full pouch would take <paramref name="ore"/> in, swapping the cheapest out.</summary>
        public bool WouldTradeUp(int ore)
        {
            int w = CheapestInPouch();
            return w >= 0 && w != ore && SlotValue(ore) > SlotValue(w) * TradeUpMargin;
        }

        /// <summary>Swaps cheap ore out of a full pouch for up to <paramref name="units"/> of a better one. Returns the units taken in.</summary>
        float TradeUp(int ore, float units)
        {
            if (SimNoTradeUp) return 0f;
            var sh = Shift;
            float got = 0f, sq = SquishMul(ore);
            for (int guard = 0; guard < OreCount && units > 0.01f; guard++)
            {
                int worst = CheapestInPouch();
                if (worst < 0 || worst == ore || SlotValue(ore) <= SlotValue(worst) * TradeUpMargin) break;
                float sw = SquishMul(worst);
                float slots = Mathf.Min(units / sq, sh.cargo[worst] / sw);
                if (slots <= 0f) break;
                float toss = slots * sw, add = slots * sq;
                sh.cargo[worst] -= toss; sh.lost[worst] += toss; sh.tossedUnits += toss;
                sh.cargo[ore] += add; got += add; units -= add;
                sh.tradeUps++; sh.fxTossOre = worst; sh.fxTossUnits += toss;
            }
            return got;
        }

        /// <summary>Adds dug ore to cargo (overflow → hold → lost). Returns units actually kept.</summary>
        public float CollectOre(int ore, float units, bool fromAutomation)
        {
            if (units <= 0) return 0;
            var sh = Shift;
            float squish = SquishMul(ore);
            float kept = 0;
            if (!fromAutomation)
            {
                float space = Mathf.Max(0, CargoCapacity - CargoUsed()) * squish;
                float take = Mathf.Min(space, units);
                sh.cargo[ore] += take; kept += take; units -= take;
                // a full pouch trades up: ore worth more a slot pushes the cheapest out (pass 104)
                if (units > 0.01f) { float up = TradeUp(ore, units); kept += up; units -= up; }
                if (kept > 0.01f) sh.lastGainAt = sh.elapsed;
                if (units > 0.01f) { sh.fxLostOre = ore; sh.fxLostUnits += units; }
            }
            if (units > 0 && HoldCapacity > 0)
            {
                float space = Mathf.Max(0, HoldCapacity - HoldUsed()) * squish;
                float take = Mathf.Min(space, units);
                sh.hold[ore] += take; kept += take; units -= take;
            }
            if (units > 0) sh.lost[ore] += units;
            if (kept > 0)
            {
                var id = Data.ores[ore].id;
                if (!S.seenOres.Contains(id))
                {
                    string why = DiscoveryLine(ore);
                    S.seenOres.Add(id);
                    Toast?.Invoke("NEW ORE!", why);
                    if (S.seenOres.Count == Data.ores.Length) Unlock("mineralogist");
                }
            }
            return kept;
        }

        // ─────────── one price, said one way (pass 93) ───────────
        /// <summary>"$11", or "$2.7" under ten dollars: every screen writes a price the same way.</summary>
        public static string PriceText(float p) => p < 9.95f ? "$" + p.ToString("0.0") : "$" + Mathf.Round(p).ToString("N0");

        /// <summary>Today's drift, the arrow Mossby's board explains ("▲ up, ▼ down"): " ▲", " ▼" or nothing.</summary>
        public string DriftArrow(int ore)
        {
            float c = S.market != null && ore >= 0 && ore < S.market.Length ? S.market[ore].lastChange : 0f;
            return c > 0.005f ? " ▲" : c < -0.005f ? " ▼" : "";
        }

        /// <summary>
        /// The live price of one more unit of an ore (today's drift, and the dip from what Pip already holds, as it
        /// will sell) with today's arrow. The crosshair and the NEW ORE! card quote this, and Mossby's board writes
        /// today's price the same way (<see cref="PriceText"/>), so a find never reads "$16" here and "$11" there.
        /// </summary>
        public string PriceTag(int ore) => PriceText(NextUnitPrice(ore)) + DriftArrow(ore);

        /// <summary>
        /// What the "NEW ORE!" card says about an ore met for the first time (call before adding it to seenOres).
        /// Its usual price against Pebblite, the cheapest ore and the one the door seam starts everyone on, so a new
        /// find never reads as a step down (eval16: "the NEW ORE! Frostcandy pays $2, less than plain Pebblite").
        /// The odd ore that is worth less than one already found says what it's good for instead of claiming more.
        /// </summary>
        public string DiscoveryLine(int ore)
        {
            var o = Data.ores[ore];
            int peb = Data.OreIndex("pebblite");
            float basis = peb >= 0 ? Data.ores[peb].usual : 0f;
            float best = 0f;
            foreach (var seen in S.seenOres) { int i = Data.OreIndex(seen); if (i >= 0 && i != ore) best = Mathf.Max(best, Data.ores[i].usual); }
            // today's live price, the one the crosshair and Mossby's board show, with its drift arrow: the list
            // price here read "$16 each" beside "$11" at the crosshair on a down day (eval19 d5_s072)
            string price = $"{o.name} · {PriceTag(ore)} each today";
            if (ore == peb || basis <= 0f) return best > o.usual ? $"{price} · the commonest ore" : $"{price} · the first of {Data.ores.Length}";
            string mult = $"×{o.usual / basis:0.#} Pebblite";
            if (best <= 0f || o.usual > best) return $"{price} · {mult}";
            byte mat = MaterialOfOre(ore);
            string perk = VoxelMaterials.Get(mat).digSpeed > 1.05f ? "and it digs fast" : SquishMul(ore) > 1.01f ? "and it squishes small" : "and Mossby always buys it";
            return $"{price} · {mult} {perk}";
        }

        /// <summary>Applies a dig result coming from the player or automation.</summary>
        /// <param name="toCargo">automation whose ore still goes to Pip's pouch (buddies)</param>
        public void ApplyDig(DigResult r, bool byHand, float yieldMul = 1f, bool toCargo = false)
        {
            var sh = Shift;
            if (sh == null) return;
            for (int m = 0; m < VoxelMaterials.MaxMaterials; m++)
            {
                float v = r.removedByMaterial[m];
                if (v <= 0) continue;
                sh.dugByMaterial[m] += v;
                int ore = OreIndexOf((byte)m);
                if (ore >= 0) CollectOre(ore, v * Data.unitsPerM3 * yieldMul, !(byHand || toCargo));
            }
            if (byHand) sh.dugByHand += r.totalRemoved; else sh.dugByAuto += r.totalRemoved;
            S.remainingVolume -= r.totalRemoved;
            UpdateRequestProgress();
            CheckMilestones();
        }

        public void UpdateGroove(bool mining, float dt)
        {
            var sh = Shift;
            // a spin-up tool winds up while it cuts and runs down twice as fast when it stops
            var tool = CurrentTool;
            if (tool.Spins) sh.spin = mining ? Mathf.Min(1f, sh.spin + dt / tool.spinUp) : Mathf.Max(0f, sh.spin - dt * 2f / tool.spinUp);
            if (mining)
            {
                sh.grooveTimer += dt;
                sh.groove = Mathf.Lerp(1f, GrooveMax, Mathf.Clamp01(sh.grooveTimer / GrooveRamp));
                if (sh.groove >= Data.grooveMax - 0.001f) Unlock("in_the_groove");
            }
            else
            {
                sh.grooveTimer = Mathf.Max(0, sh.grooveTimer - dt * 3f);
                sh.groove = Mathf.Lerp(1f, GrooveMax, Mathf.Clamp01(sh.grooveTimer / GrooveRamp));
            }
        }

        /// <summary>Ticks air; returns false when the shift must end (blackout).</summary>
        public bool TickAir(float dt, float extraDrain = 0f)
        {
            var sh = Shift;
            sh.elapsed += dt;
            sh.air -= dt * (1f + extraDrain);
            if (Lv("puff_buddy") > 0)
            {
                sh.puffTimer += dt;
                float interval = Data.buddies.puff.interval / (1f + Lv("puff_reload") * Per("puff_reload"));
                if (sh.puffTimer >= interval)
                {
                    sh.puffTimer = 0;
                    float add = Data.buddies.puff.seconds + Lv("puff_tank");
                    sh.air = Mathf.Min(sh.air + add, sh.airMax + 60f);
                    Toast?.Invoke("PUFF!", $"+{add:0} s air");
                }
            }
            if (sh.air <= 0)
            {
                if (sh.cookieAvailable && !sh.cookieUsed)
                {
                    sh.cookieUsed = true;
                    float puff = RitualById("cookie")?.air ?? 15f;
                    sh.air = puff;
                    Toast?.Invoke("EMERGENCY PUFF", $"+{puff:0} s - get back to the Teacup!");
                    Unlock("second_wind");
                    return true;
                }
                sh.blackout = true;
                return false;
            }
            return true;
        }

        public class ShiftSummary
        {
            public float cargoUnits, holdUnits, lostUnits;
            public long rubbleEarned;
            public float dugByHand, dugByAuto, autoCannon, autoBuddies;
            public bool requestDone; public long requestReward;
            public bool blackout;
            public float cargoLostToBlackout;
            public List<string> finds = new List<string>();
            public long milestoneBonus;
            public int bankTrips; public float bankedUnits;
            public int closeCalls; public float closeCallUnits;
            public float pctToday, pctPip, pctAuto, pctOther;   // percentage points of the Grumble, and who removed them
            public string requestMissed;
            public long requestPartial;      // half the reward for a request that got at least halfway
            public string eventName;         // today's trouble, and what it cost or paid (pass 88)
            public int bonks; public float bonkAir, bonkOre, sunAir;
            public long salvage;
        }

        /// <summary>Ends the shift: moves cargo to storage, sells rubble, pays requests, advances the day.</summary>
        public ShiftSummary EndShift()
        {
            var sh = Shift;
            UpdateRequestProgress();   // a geode cracked by the very last swing still counts
            var sum = new ShiftSummary { blackout = sh.blackout, dugByHand = sh.dugByHand, dugByAuto = sh.dugByAuto, autoCannon = sh.autoCannon, autoBuddies = sh.autoBuddies, milestoneBonus = sh.milestoneBonus };
            // boarding on the last of the air is a close call too: the pouch earns its danger money
            float cc = !sh.blackout && CloseCallNow ? CloseCallBonus : 0f;
            if (cc > 0f)
            {
                float extra = 0f;
                for (int i = 0; i < OreCount; i++) { extra += sh.cargo[i] * cc; sh.cargo[i] *= 1f + cc; }
                if (extra > 0.01f) { sh.closeCalls++; sh.closeCallUnits += extra; }
            }
            sum.closeCalls = sh.closeCalls; sum.closeCallUnits = sh.closeCallUnits;
            sum.eventName = sh.eventName; sum.bonks = sh.bonks; sum.bonkAir = sh.bonkAir; sum.bonkOre = sh.bonkOre; sum.sunAir = sh.sunAir; sum.salvage = sh.salvage;
            for (int i = 0; i < OreCount; i++)
            {
                float c = sh.cargo[i];
                if (sh.blackout)
                {
                    float loss = c * Data.blackoutCargoLoss;
                    sum.cargoLostToBlackout += loss;
                    c -= loss;
                }
                S.oreStock[i] += c + sh.hold[i] + sh.stash[i];
                sum.cargoUnits += c + sh.stash[i]; sum.holdUnits += sh.hold[i]; sum.lostUnits += sh.lost[i];
            }
            // rubble: every m³ of rock removed (hand + automation) is bought by Mossby at a flat price
            double rubble = 0;
            for (byte m = VoxelMaterials.FirstRock; m <= VoxelMaterials.LastRock; m++) rubble += sh.dugByMaterial[m] * RockPrice(m);
            sum.rubbleEarned = (long)Math.Round(rubble);
            if (sum.rubbleEarned > 0) { Earn(sum.rubbleEarned); S.history[S.history.Count - 1].earned += sum.rubbleEarned; }

            if (S.activeRequest != null && S.activeRequest.complete)
            {
                sum.requestDone = true; sum.requestReward = S.activeRequest.reward;
                Earn(S.activeRequest.reward);
                S.requestsCompleted++;
                Unlock("quota_met");
                if (S.requestsCompleted >= 10) Unlock("employee_of_the_month");
            }
            else if (S.activeRequest != null)
            {
                // half done still counts for something: Clover pays half (a miss used to be all or nothing, and
                // most days ended on "try again")
                var r = S.activeRequest;
                if (r.amount > 0f && r.progress >= r.amount * 0.5f) { sum.requestPartial = Math.Max(1, r.reward / 2); Earn(sum.requestPartial); }
                sum.requestMissed = r.text;
            }
            if (sh.blackout) { S.blackouts++; Unlock("nap_time"); }
            sum.finds.AddRange(sh.findsCollected);
            sum.bankTrips = sh.bankTrips; sum.bankedUnits = sh.banked;
            if (S.initialVolume > 0)
            {
                sum.pctToday = Mathf.Max(0f, (Destroyed01 - sh.pctStart) * 100f);
                sum.pctPip = (float)(sh.dugByHand / S.initialVolume * 100.0);
                sum.pctAuto = (float)(sh.dugByAuto / S.initialVolume * 100.0);
                sum.pctOther = Mathf.Max(0f, sum.pctToday - sum.pctPip - sum.pctAuto);
            }

            S.dugByHandTotal += sh.dugByHand;
            S.dugByAutoTotal += sh.dugByAuto;
            S.maxDepthEver = Mathf.Max(S.maxDepthEver, sh.maxDepth);
            float ore = 0; for (int i = 0; i < OreCount; i++) ore += sh.cargo[i] + sh.hold[i] + sh.stash[i];
            S.emaDug = Mathf.Lerp(S.emaDug, sh.dugByHand + sh.dugByAuto, 0.4f);
            S.emaOreUnits = Mathf.Lerp(S.emaOreUnits, ore, 0.4f);
            S.emaDistance = Mathf.Lerp(S.emaDistance, Mathf.Max(60, sh.distance), 0.4f);

            var st = S.history[S.history.Count - 1];
            st.dugByHand = sh.dugByHand; st.dugByAuto = sh.dugByAuto; st.maxDepth = sh.maxDepth; st.blackout = sh.blackout;

            CheckProgressAchievements();
            Shift = null;
            AdvanceDay();
            st.moneyEnd = S.money; st.remaining = S.remainingVolume;
            // the day's dent, measured across the shift itself: the hub's "+N m³ yesterday" used to difference two
            // days' end volumes, which also swept up the rim bites carved in between (eval17: the d3 report said
            // 230 m³ and the d4 hub "+1,906 m³ yesterday")
            st.dent = Math.Max(0.0, sh.remainingStart - S.remainingVolume);
            return sum;
        }

        public float Destroyed01 => S.initialVolume <= 0 ? 0 : (float)(1.0 - S.remainingVolume / S.initialVolume);
        public int DaysLeft => Data.days + 1 - S.day;
        /// <summary>The Grumble cracks apart once 99% of it is gone (the last crumbs hide under the pads).</summary>
        public const float WinFraction = 0.99f;
        public bool Won => Destroyed01 >= WinFraction;

        // ───────────────────────── at this pace (pass 94) ─────────────────────────
        /// <summary>
        /// Clover's plan: % of the Grumble a steady player has dug away by the end of each day (the median of the economy
        /// sim's Classic balanced, casual and novice runs on seeds 4242-4244, pass 94). The early game grows with every
        /// tool, so a straight line from day 5's rate says "day 1,200": the projection reads the player's pace against
        /// this curve instead.
        /// </summary>
        static readonly (float day, float pct)[] Par =
        {
            (1, 0.006f), (2, 0.018f), (3, 0.036f), (5, 0.08f), (8, 0.24f), (10, 0.43f), (15, 1.17f), (20, 2.34f), (25, 5.4f),
            (30, 9.9f), (35, 16.1f), (40, 26.7f), (45, 38f), (50, 49.8f), (55, 61.2f), (60, 70.4f), (65, 79.6f), (70, 89.9f),
            (75, 97.7f), (78, 99f),
        };
        static float ParFinish => Par[Par.Length - 1].day;

        /// <summary>The (fractional) day Clover's plan reaches <paramref name="pct"/>% dug away.</summary>
        static float ParDayAt(float pct)
        {
            if (pct <= Par[0].pct) return Par[0].day * Mathf.Max(0f, pct) / Par[0].pct;
            for (int i = 1; i < Par.Length; i++)
            {
                if (pct > Par[i].pct) continue;
                // the curve is near-exponential early on: interpolate the log of the percentage
                float t = Mathf.InverseLerp(Mathf.Log(Par[i - 1].pct), Mathf.Log(Par[i].pct), Mathf.Log(pct));
                return Mathf.Lerp(Par[i - 1].day, Par[i].day, t);
            }
            return ParFinish;
        }

        /// <summary>
        /// The day the Grumble would crack at the player's pace (the hub's "at this pace: day 84"), or -1 before the first
        /// shift. Against Clover's plan: a player N days behind it finishes N days late. From a third of the Grumble on,
        /// the tools stop changing much, and the last three days' dent carried straight on takes over by 70%.
        /// </summary>
        public int ProjectedFinishDay()
        {
            if (S == null || S.initialVolume <= 0) return -1;
            int done = S.day - 1;   // shifts played (the hub shows the morning of S.day)
            if (S.won) return Mathf.Max(1, done);
            if (done <= 0) return -1;
            float pct = Destroyed01 * 100f;
            float byPar = ParFinish + (done - ParDayAt(pct));
            float w = Mathf.InverseLerp(30f, 70f, pct);
            float day = byPar;
            if (w > 0f)
            {
                double rate = 0; int n = 0;
                for (int i = S.history.Count - 1; i >= 0 && n < 3; i--, n++)
                {
                    var h = S.history[i];
                    double prev = i > 0 ? S.history[i - 1].remaining : S.initialVolume;
                    rate += h.dent > 0 ? h.dent : Math.Max(0.0, prev - h.remaining);
                }
                double left = S.remainingVolume - S.initialVolume * (1.0 - WinFraction);
                float byRate = n > 0 && rate > 1 ? done + (float)Math.Min(999.0, left / (rate / n)) : byPar;
                day = Mathf.Lerp(byPar, byRate, w);
            }
            return Mathf.Clamp(Mathf.CeilToInt(day), done + 1, 999);
        }

        void AdvanceDay()
        {
            if (Won) { S.won = true; Unlock("shattered"); }
            S.day++;
            S.ritualsToday.Clear();
            S.activeRequest = null;
            if (Diff.deadline && S.day > Data.days && !S.won) S.lost = true;
            OfferRequests();
        }

        /// <summary>Missed Shatterday? Keep the asteroid and carry on without a deadline (Cozy rules).</summary>
        public void ContinueWithoutDeadline()
        {
            S.lost = false;
            S.difficulty = "cozy";
            S.SetFlag("overtime");
        }

        // ───────────────────────── morning boosts (pick one of three) ─────────────────────────
        public bool Ritual(string id) => S.ritualsToday.Contains(id);
        public RitualDef RitualById(string id) { foreach (var r in Data.rituals) if (r.id == id) return r; return null; }
        public bool RitualChosenToday => S.ritualsToday.Count > 0;

        readonly List<RitualDef> _ritualOffer = new List<RitualDef>(3);
        int _ritualOfferDay = -1, _ritualOfferSeed;

        /// <summary>Today's three morning boosts. Day 1 always offers the basics; later days rotate the pool.</summary>
        public List<RitualDef> RitualOffer()
        {
            if (_ritualOfferDay == S.day && _ritualOfferSeed == S.seed && _ritualOffer.Count > 0) return _ritualOffer;
            _ritualOfferDay = S.day; _ritualOfferSeed = S.seed;
            _ritualOffer.Clear();
            var pool = new List<RitualDef>(Data.rituals);
            if (S.day <= 1)
            {
                foreach (var id in new[] { "tea", "cookie", "lunchbox" }) { var r = RitualById(id); if (r != null) _ritualOffer.Add(r); }
            }
            var rng = new System.Random(S.seed * 613 + S.day * 7907);
            for (int i = pool.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (pool[i], pool[j]) = (pool[j], pool[i]); }
            foreach (var r in pool) { if (_ritualOffer.Count >= 3) break; if (!_ritualOffer.Contains(r)) _ritualOffer.Add(r); }
            return _ritualOffer;
        }

        public void DoRitual(string id)
        {
            if (S.ritualsToday.Contains(id) || RitualChosenToday) return;
            S.ritualsToday.Add(id);
            if (id == "tea") Unlock("tea_time");
        }

        // ───────────────────────── requests ─────────────────────────
        /// <summary>
        /// The kinds Clover asks for on any day. Two more join when the day's trouble is known in the morning:
        /// "satellite" (grab the salvage while it's hot) and "shelter" (ride the shower or the sneeze out unhurt).
        /// The first week runs a schedule (FirstWeekLure); after it the pool rotates, and a kind taken on either of the
        /// last two days isn't offered again (eval18: in five days only the geode request, on days 1, 3 and 5, and
        /// "Reach 6 m below the pad", on days 2 and 4).
        /// </summary>
        static readonly string[] PoolKinds = { "dig", "ore", "depth", "distance", "rock", "geode", "curio" };

        public void OfferRequests()
        {
            S.offeredRequests.Clear();
            var rng = new System.Random(S.seed * 31 + S.day * 977);
            float power = Mathf.Max(30f, S.emaDug);
            float dayIncome = RecentDailyIncome();
            string[] diffs = { "easy", "medium", "hard" };
            float[] mul = { 0.75f, 1.05f, 1.45f };
            float[] rewardMul = { 0.3f, 0.55f, 0.9f };
            var used = new HashSet<string>();
            var recent = RecentRequestKinds();
            string evt = PlannedEvent();
            string lure = FirstWeekLure(recent, evt);
            for (int k = 0; k < 3; k++)
            {
                // days 3–5: the hard offer is a dive for a buried curio, about 15 m down (pass 94; eval19's bot topped
                // out at 4.6 m by day 3 while the HUD advertised curios 12–24 m down)
                bool dive = k == 2 && S.ngPlus == 0 && S.day >= 3 && S.day <= 5 && !used.Contains("curio") && HintedCurio(true) != null;
                string kind = k == 0 && lure != null ? lure : dive ? "curio" : PickKind(rng, used, recent, evt, k);
                used.Add(kind);
                var r = new RequestState { kind = kind, difficulty = diffs[k] };
                float m = mul[k];
                switch (kind)
                {
                    case "dig":
                        r.amount = RoundNice(power * m);
                        r.text = $"Dig out {r.amount:N0} m³ today";
                        break;
                    case "ore":
                    {
                        // the first-week lure asks for an ore not found yet (a NEW ORE! moment, priced above Pebblite)
                        int fresh = k == 0 && lure == "ore" ? UnseenCuttableOre() : -1;
                        var options = new List<int>();
                        for (int i = 0; i < OreCount; i++)
                        {
                            byte mat = MaterialOfOre(i);
                            if (VoxelMaterials.Get(mat).hardness <= ToolTier && (S.seenOres.Contains(Data.ores[i].id) || i < 3)) options.Add(i);
                        }
                        int ore = fresh >= 0 ? fresh : options[rng.Next(options.Count)];
                        r.target = Data.ores[ore].id;
                        float share = Mathf.Lerp(0.35f, 0.15f, ore / (float)OreCount);
                        r.amount = fresh >= 0 ? 10 : RoundNice(Mathf.Max(10, Mathf.Min(CargoCapacity, S.emaOreUnits) * share * m * 2f));
                        r.text = fresh >= 0 ? $"Bring back {r.amount:N0} {Data.ores[ore].name} (a new ore!)" : $"Bring back {r.amount:N0} {Data.ores[ore].name}";
                        break;
                    }
                    case "depth":
                        // the first week's lure starts just past the 6 m mark where veins pay ×1.25, then a few metres
                        // deeper than Pip has been (a flat 8 m was missed by the bot on two evals running)
                        r.amount = k == 0 && lure == "depth"
                            ? Mathf.Round(Mathf.Max(GameSession.DeepAt, S.maxDepthEver + 2f))
                            : Mathf.Round(Mathf.Max(8, S.maxDepthEver + 4 + 6 * k));
                        r.text = $"Reach {r.amount:0} m below the pad";
                        break;
                    case "geode":
                        r.amount = 1;
                        r.text = "Crack open a hollow geode (scan to find one)";
                        break;
                    case "curio":
                    {
                        // the Curio Cabinet's own hint, for a buried find at today's landing site: the cabinet says
                        // "??? — Under Frown Crater, 10 m down." and Clover sends Pip to dig it up
                        var c = HintedCurio(dive);
                        r.amount = 1;
                        r.target = c.id;
                        r.text = dive ? $"Dive for the curio: {c.hint.TrimEnd('.')}" : $"Dig up the curio: {c.hint.TrimEnd('.')}";
                        break;
                    }
                    case "satellite":
                        r.amount = 1;
                        r.target = "Satellite";
                        r.text = S.finds.Contains("sprout_1")
                            ? $"A satellite falls today: grab the salvage within {SatRaceSeconds:0} s"
                            : $"Sprout-1 falls today: grab it within {SatRaceSeconds:0} s of the crash";
                        break;
                    case "shelter":
                        r.amount = 1;
                        r.target = evt;
                        r.text = evt == "SunSneeze"
                            ? "A sun sneeze is due: stay in the shade till it's over"
                            : "A pebble shower is due: ride it out without a bonk";
                        break;
                    case "distance":
                        r.amount = RoundNice(S.emaDistance * (0.9f + 0.35f * k));
                        r.text = $"Travel {r.amount:N0} m in one shift";
                        break;
                    default:
                    {
                        byte rock = (byte)Mathf.Clamp(1 + rng.Next(Mathf.Clamp(ToolTier + 1, 1, 5)), 1, 5);
                        if (VoxelMaterials.Get(rock).hardness > ToolTier) rock = 2;
                        r.target = VoxelMaterials.Get(rock).id;
                        r.amount = RoundNice(power * 0.45f * m);
                        r.text = $"Dig {r.amount:N0} m³ of {VoxelMaterials.Get(rock).displayName}";
                        break;
                    }
                }
                // a floor per difficulty, so early on "hard" is still worth more than "easy"
                float[] floor = { 60f, 90f, 130f };
                // (the floor pays Tough's rate too: the first week's requests mostly pay the floor, and at full value
                // they took Tough from day 67 to day 60, sim after pass 80)
                r.reward = (long)RoundNice(Mathf.Max(floor[k] * Diff.priceMul, dayIncome * rewardMul[k]));
                S.offeredRequests.Add(r);
            }
        }

        /// <summary>Seconds after the crash inside which the satellite's grab counts for Clover's race request.</summary>
        public const float SatRaceSeconds = 25f;

        /// <summary>The request kinds taken on the last two days (the third day of a window can't repeat them).</summary>
        List<string> RecentRequestKinds()
        {
            var l = new List<string>(2);
            for (int i = S.history.Count - 1; i >= 0 && l.Count < 2; i--)
            {
                var h = S.history[i];
                if (h.day < S.day - 2) break;
                if (h.day < S.day && !string.IsNullOrEmpty(h.request)) l.Add(h.request);
            }
            return l;
        }

        bool KindAvailable(string kind, string evt) => kind switch
        {
            "depth" => S.maxDepthEver <= 70f,
            "rock" => S.day >= 6,
            "geode" => GeodeNearToday(),
            "curio" => HintedCurio() != null,
            "satellite" => evt == "Satellite",
            "shelter" => evt == "PebbleShower" || evt == "SunSneeze",
            _ => true,
        };

        readonly List<string> _kindPick = new List<string>(12);

        /// <summary>
        /// A kind for an offer from day 6 on (and the second and third offers every day): not one already on the
        /// board, not one taken on either of the last two days, and one Pip can actually do today. On a day with
        /// trouble due, the first offer names it more often than not.
        /// </summary>
        string PickKind(System.Random rng, HashSet<string> used, List<string> recent, string evt, int k)
        {
            if (k == 0)
                foreach (var ek in new[] { "shelter", "satellite" })
                    if (!used.Contains(ek) && !recent.Contains(ek) && KindAvailable(ek, evt) && rng.NextDouble() < 0.6) return ek;
            for (int pass = 0; pass < 2; pass++)
            {
                _kindPick.Clear();
                foreach (var kind in PoolKinds)
                    if (!used.Contains(kind) && (pass == 1 || !recent.Contains(kind)) && KindAvailable(kind, evt)) _kindPick.Add(kind);
                if (_kindPick.Count > 0) return _kindPick[rng.Next(_kindPick.Count)];
            }
            return used.Contains("dig") ? "distance" : "dig";
        }

        /// <summary>
        /// The first five days' first request pulls Pip somewhere new, and three of them hang on that day's trouble:
        ///  1 · a hollow geode out past the seam (no event: the landing day);
        ///  2 · the curio the cabinet hints at, a few metres under Left Cheek (the pebble shower: dig in);
        ///  3 · grab Sprout-1 while it's hot (the falling satellite);
        ///  4 · below the 6 m line (the sun sneeze: 4 m down is shade);
        ///  5 · ride out the day's trouble unhurt, or a new ore, or another hinted curio.
        /// Each falls through to the next idea when it can't be done (an ore already seen, no curio left, a kind used
        /// in the last two days). The bot played the same few metres by the Teacup for five days (eval16, eval17), and
        /// then the same two requests (eval18).
        /// </summary>
        string FirstWeekLure(List<string> recent, string evt)
        {
            if (S.ngPlus > 0 || S.day > 5) return null;
            string[] plan = S.day switch
            {
                1 => new[] { "geode" },
                2 => new[] { "curio", "depth" },
                3 => new[] { "satellite", "newore", "curio", "geode" },
                4 => new[] { "depth", "curio" },
                _ => new[] { "shelter", "satellite", "newore", "curio", "geode" },
            };
            foreach (var want in plan)
            {
                string kind = want == "newore" ? "ore" : want;
                if (recent.Contains(kind)) continue;
                if (want == "newore" ? UnseenCuttableOre() >= 0 : want == "depth" ? S.maxDepthEver <= 60f : KindAvailable(kind, evt)) return kind;
            }
            return null;
        }

        /// <summary>An uncracked geode near today's pad (a new game offers before the world is built: all fresh).</summary>
        bool GeodeNearToday()
        {
            if (S.geodes.Count == 0) return true;
            int site = AutoSite();
            if (site < 0 || site >= S.pads.Count) return S.geodes.Exists(g => !g.cracked);
            var pad = S.pads[site];
            foreach (var g in S.geodes) if (!g.cracked && (g.pos - pad).sqrMagnitude < 35f * 35f) return true;
            return false;
        }

        /// <summary>
        /// The shallowest buried curio still waiting at today's landing site that the tool in hand can reach (the
        /// curio field puts it 3–10 m round from the pad at its hinted depth), or null. A dive (pass 94) asks for the
        /// deepest one down to 18 m at least: the drill bores 2.5 m a hit, and the bungee home costs air from there.
        /// </summary>
        public CurioDef HintedCurio(bool dive = false)
        {
            int site = AutoSite();
            float padR = site >= 0 && site < S.pads.Count && S.pads[site].sqrMagnitude > 1f ? S.pads[site].magnitude : 56f;
            // Grumblestone (any tool) runs to about 40% of the way in; past it the drill's tier is needed
            float reach = Mathf.Min(Mathf.Max(dive ? 18f : 9f, S.maxDepthEver + 6f), ToolTier >= 2 ? 30f : 18f);
            CurioDef best = null; float bestDepth = dive ? -1f : float.MaxValue;
            foreach (var c in Curios.All())
            {
                if (c.source != "buried" || c.site != site || S.finds.Contains(c.id)) continue;
                float depth = Mathf.Max(2.5f, c.depth01 * padR);
                if (depth > reach || (dive ? depth <= bestDepth : depth >= bestDepth)) continue;
                best = c; bestDepth = depth;
            }
            return best;
        }

        /// <summary>
        /// Today's trouble, settled in the morning so Clover can name it in a request ("A pebble shower is due: ride
        /// it out without a bonk"); ShiftEvents plays it. The first week introduces each event once, on a schedule
        /// (an event only counts as met once its warning starts, so a shift that ends first meets it on day 5). After
        /// that the odds climb as Shatterday nears (EventChance), the same trouble never twice within three days, and the
        /// satellite keeps coming back once Sprout-1 is home, as salvage. "" = a quiet day.
        /// </summary>
        public string PlannedEvent()
        {
            if (S == null) return "";
            int day = S.day;
            bool sprout = !S.finds.Contains("sprout_1");
            bool pebbleMet = S.HasFlag("evt_met_pebble"), satMet = S.HasFlag("evt_met_satellite"), sneezeMet = S.HasFlag("evt_met_sneeze");
            if (S.ngPlus <= 0)
            {
                if (day == 2 && !pebbleMet) return "PebbleShower";
                if (day == 3 && sprout && !satMet) return "Satellite";
                if (day == 4 && !sneezeMet) return "SunSneeze";
                if (day == 5)
                {
                    if (!pebbleMet) return "PebbleShower";
                    if (!sneezeMet) return "SunSneeze";
                    if (!satMet) return "Satellite";
                }
            }
            if (day < 5) return "";
            var rng = new System.Random(S.seed * 7349 + day * 1931 + S.ngPlus * 211);
            if (rng.NextDouble() > EventChance(day)) return "";
            double roll = rng.NextDouble();
            string k = roll < 0.24 ? "Satellite" : roll < 0.62 ? "SunSneeze" : "PebbleShower";
            // none comes back within three days (eval19: the satellite fell on day 3 and again on day 5): the roll's
            // kind if it's free, else the next free one round the ring. Three kinds and a three-day gap always leave one.
            if (!EventRecent(k, day)) return k;
            string k2 = k == "Satellite" ? "SunSneeze" : k == "SunSneeze" ? "PebbleShower" : "Satellite";
            if (!EventRecent(k2, day)) return k2;
            string k3 = k2 == "Satellite" ? "SunSneeze" : k2 == "SunSneeze" ? "PebbleShower" : "Satellite";
            return EventRecent(k3, day) ? "" : k3;
        }

        /// <summary>Days that must pass before the same event can strike again (day 2's shower may come back on day 5).</summary>
        public const int EventRepeatGap = 3;

        /// <summary>True if <paramref name="kind"/> struck fewer than <see cref="EventRepeatGap"/> days before <paramref name="day"/>.</summary>
        public bool EventRecent(string kind, int day)
        {
            var days = S.eventDays; var kinds = S.eventKinds;
            if (days == null || kinds == null || kinds.Count == 0) return kind == S.lastEvent;   // (older saves: yesterday's)
            for (int i = 0; i < kinds.Count && i < days.Count; i++)
            {
                int ago = day - days[i];
                if (ago > 0 && ago < EventRepeatGap && kinds[i] == kind) return true;
            }
            return false;
        }

        /// <summary>The day's event has struck (ShiftEvents, as its warning starts): remembered for the no-repeat window.</summary>
        public void RecordEvent(string kind)
        {
            S.eventDays ??= new List<int>();
            S.eventKinds ??= new List<string>();
            S.lastEvent = kind;
            int n = Mathf.Min(S.eventDays.Count, S.eventKinds.Count);
            if (n > 0 && S.eventDays[n - 1] == S.day && S.eventKinds[n - 1] == kind) return;
            S.eventDays.Add(S.day); S.eventKinds.Add(kind);
            while (S.eventDays.Count > 8) { S.eventDays.RemoveAt(0); S.eventKinds.RemoveAt(0); }
            while (S.eventKinds.Count > S.eventDays.Count) S.eventKinds.RemoveAt(0);
        }

        /// <summary>
        /// The odds of trouble on a shift: certain on day 5, 80% in the second week, then rising again from 55% on
        /// day 20 to 95% in the last ten days, so the deadline presses (eval18: "events come more often" as it nears).
        /// Cozy has no deadline and stays at 55%; NG+ is a grumpier Grumble.
        /// </summary>
        public float EventChance(int day)
        {
            if (S.ngPlus > 0) return S.ngPlus == 1 ? 0.7f : 0.85f;
            if (day <= 5) return 1f;
            if (day <= 10) return 0.8f;
            if (!Diff.deadline) return 0.55f;
            return Mathf.Lerp(0.55f, 0.95f, Mathf.InverseLerp(20f, Data.days - 10f, day));
        }

        /// <summary>The cheapest ore the current tool can cut that Pip hasn't found yet, or -1.</summary>
        int UnseenCuttableOre()
        {
            int best = -1;
            for (int i = 0; i < OreCount; i++)
            {
                if (S.seenOres.Contains(Data.ores[i].id) || VoxelMaterials.Get(MaterialOfOre(i)).hardness > ToolTier) continue;
                if (best < 0 || Data.ores[i].usual < Data.ores[best].usual) best = i;
            }
            return best;
        }

        /// <summary>Average sales+rubble of the last few days (request rewards excluded so they can't snowball).</summary>
        public float RecentDailyIncome()
        {
            int n = 0; double sum = 0;
            for (int i = S.history.Count - 1; i >= 0 && n < 3; i--, n++) sum += S.history[i].earned;
            float est = EstimateDailyIncome();
            return n == 0 ? est : Mathf.Max((float)(sum / n), est * 0.25f);
        }

        public float EstimateDailyIncome()
        {
            float ore = S.emaOreUnits;
            float avgPrice = 0; int n = 0;
            for (int i = 0; i < OreCount; i++)
            {
                if (VoxelMaterials.Get(MaterialOfOre(i)).hardness > ToolTier) continue;
                avgPrice += Data.ores[i].usual; n++;
            }
            avgPrice = n > 0 ? avgPrice / n * 0.6f : 3f;
            return ore * avgPrice * PolishMul + S.emaDug * 0.4f;
        }

        static float RoundNice(float v)
        {
            if (v < 100) return Mathf.Round(v / 5f) * 5f;
            float mag = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(v)) - 1);
            return Mathf.Round(v / mag) * mag;
        }

        /// <summary>Without a Site Picker the Teacup tours the landing pads, one per day.</summary>
        public int AutoSite() => Data.sites.Length == 0 ? 0 : (S.day - 1) % Data.sites.Length;

        public void ChooseRequest(int index)
        {
            if (index >= 0 && index < S.offeredRequests.Count) S.activeRequest = S.offeredRequests[index];
        }

        public void UpdateRequestProgress()
        {
            var r = S.activeRequest;
            var sh = Shift;
            if (r == null || sh == null || r.complete) return;
            switch (r.kind)
            {
                case "dig": r.progress = sh.dugByHand + sh.dugByAuto; break;
                case "ore":
                {
                    int i = Data.OreIndex(r.target);
                    r.progress = i >= 0 ? sh.cargo[i] + sh.hold[i] + sh.stash[i] : 0;
                    break;
                }
                case "depth": r.progress = sh.maxDepth; break;
                case "distance": r.progress = sh.distance; break;
                case "geode": r.progress = S.geodesCracked - sh.geodesStart; break;
                case "rock": r.progress = sh.dugByMaterial[VoxelMaterials.FromKey(r.target)]; break;
                case "curio": r.progress = S.finds.Contains(r.target) ? 1 : 0; break;
                case "satellite": r.progress = sh.satRaced ? 1 : 0; break;
                case "shelter": r.progress = sh.eventClean ? 1 : 0; break;
            }
            if (r.progress >= r.amount)
            {
                r.complete = true;
                Toast?.Invoke("REQUEST DONE!", $"+${r.reward:N0} when you get home");
            }
            else if (!sh.requestHalfSaid && r.amount > 1f && r.progress >= r.amount * 0.5f)
            {
                // the half-pay line is a real milestone (EndShift pays half from here), and on a long dig toward a
                // depth or a distance it's the only thing that happens between leaving the pad and arriving
                sh.requestHalfSaid = true;
                long half = Math.Max(1, r.reward / 2);
                Toast?.Invoke("HALFWAY!", r.kind == "ore"
                    ? $"{r.progress:0} of {r.amount:0} {(Data.OreIndex(r.target) is int oi && oi >= 0 ? Data.ores[oi].name : r.target)} · bring them home for ${half:N0} at least"
                    : $"{RequestSoFar(r)} · ${half:N0} of Clover's ${r.reward:N0} is already yours");
            }
        }

        static string RequestSoFar(RequestState r) => r.kind switch
        {
            "depth" => $"{r.progress:0} of {r.amount:0} m down",
            "distance" => $"{r.progress:0} of {r.amount:0} m out",
            _ => $"{r.progress:0} of {r.amount:0} m³",
        };

        // ───────────────────────── achievements ─────────────────────────
        public void Unlock(string id)
        {
            if (S == null || S.achievements.Contains(id)) return;
            if (!Achievements.Exists(id)) return;
            S.achievements.Add(id);
            AchievementUnlocked?.Invoke(id);
        }

        void CheckPurchaseAchievements(string id)
        {
            if (id == "digger_buddy" || id == "prospector_buddy" || id == "puff_buddy" || id == "boomer_buddy")
            {
                Unlock("first_buddy");
                if (Lv("digger_buddy") > 0 && Lv("prospector_buddy") > 0 && Lv("puff_buddy") > 0 && Lv("boomer_buddy") > 0) Unlock("buddy_band");
            }
            if (id == "tanks" && Lv("tanks") >= Data.Upgrade("tanks").maxLevel) Unlock("deep_breath");
        }

        void CheckProgressAchievements()
        {
            float d = Destroyed01;
            if (d >= 0.01f) Unlock("one_percent");
            if (d >= 0.10f) Unlock("ten_percent");
            if (d >= 0.25f) Unlock("quarter");
            if (d >= 0.50f) Unlock("halfway");
            if (d >= 0.75f) Unlock("three_quarters");
            if (S.maxDepthEver >= 25) Unlock("deep_25");
            if (S.maxDepthEver >= 50) Unlock("deep_50");
            if (S.dugByHandTotal >= 100_000) Unlock("hand_digger");
        }

        public bool Owns(string toolId) => S.toolsOwned.Contains(toolId);
    }
}

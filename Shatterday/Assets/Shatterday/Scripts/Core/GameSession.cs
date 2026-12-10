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
        public float[] lost;           // ore units lost because everything was full
        public float[] dugByMaterial = new float[VoxelMaterials.MaxMaterials];
        public float dugByHand, dugByAuto;
        public float autoCannon, autoBuddies;
        public float maxDepth, distance;
        public float groove = 1f, grooveTimer;
        public int crits;
        public bool blackout;
        public List<string> findsCollected = new List<string>();
        public float elapsed;
        public float puffTimer;
    }

    public enum BuyResult { Ok, TooPoor, Maxed, Locked, NoSlot }

    /// <summary>
    /// All game rules in plain C# so the economy simulator, the bots and the real game
    /// share one implementation.
    /// </summary>
    public class GameSession
    {
        public readonly GameData Data;
        public SaveState S;
        public ShiftState Shift;
        public DifficultyDef Diff => Data.Difficulty(S.difficulty);
        public int OreCount => Data.ores.Length;

        public event Action<string, string> Toast;      // (title, body)
        public void Notify(string title, string body) => Toast?.Invoke(title, body);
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
            S.SetCount(S.popperStock, "popper", 0);
            OfferRequests();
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
        }

        // ───────────────────────── derived stats ─────────────────────────
        public int Lv(string id) => S.Level(id);
        public float Per(string id) => Data.Upgrade(id)?.perLevel ?? 0f;

        public ToolDef CurrentTool => Data.Tool(S.currentTool) ?? Data.tools[0];
        public int ToolTier => CurrentTool.tier;
        public float ToolDamage => CurrentTool.damage * (1 + Lv("oomph") * Per("oomph")) * (1 + SetBonus("damage"));
        public float ToolRate => CurrentTool.rate * (1 + Lv("zip") * Per("zip"));
        public float ToolRadius => CurrentTool.radius * (1 + Lv("swoosh") * Per("swoosh"));
        public float ToolReach => CurrentTool.reach;
        public float CritChance => Lv("lucky") * Per("lucky") + SetBonus("crit");

        public float AirSeconds
        {
            get
            {
                float a = Data.baseAir + Lv("tanks") * Per("tanks") + SetBonus("air");
                if (Installed("air_sprout")) a += 30f;
                return a;
            }
        }
        public float JetFuel => (2f + Lv("puffpack") * Per("puffpack")) * (1 + SetBonus("jetpack"));
        public float MoveMul => 1f + Lv("boots") * Per("boots");
        public float ScannerRange => 25f + Lv("sniffer") * Per("sniffer") + SetBonus("scanner");
        public bool ScannerLabels => Lv("sniffer") >= 2;
        public bool ScannerFinds => Lv("sniffer") >= 6;
        public float BungeeSpeed => 6f + Lv("bungee") * Per("bungee");
        public int HeadlampLevel => Lv("headlamp");
        public float CargoCapacity => Data.baseCargo * Mathf.Pow(Per("cargo"), Lv("cargo")) * (1 + SetBonus("cargo"));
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
        public float SetBonus(string stat)
        {
            float b = 0;
            foreach (var set in Curios.Sets)
                if (set.bonusStat == stat && set.items.All(i => S.finds.Contains(i.id))) b += set.bonusValue;
            return b;
        }

        // ───────────────────────── purchases ─────────────────────────
        /// <summary>"requires" is either another upgrade id or "tool:&lt;id&gt;" (unlocks when that tool is owned).</summary>
        public bool Requirement(UpgradeDef u)
        {
            if (string.IsNullOrEmpty(u.requires)) return true;
            if (u.requires.StartsWith("tool:")) return Owns(u.requires.Substring(5));
            return Lv(u.requires) > 0;
        }

        public string RequirementName(UpgradeDef u)
        {
            if (string.IsNullOrEmpty(u.requires)) return "";
            if (u.requires.StartsWith("tool:")) return Data.Tool(u.requires.Substring(5))?.name ?? u.requires;
            return Data.Upgrade(u.requires)?.name ?? u.requires;
        }

        public long Price(UpgradeDef u) => u.PriceForLevel(Lv(u.id));

        public BuyResult CanBuy(UpgradeDef u)
        {
            if (Lv(u.id) >= u.maxLevel) return BuyResult.Maxed;
            if (!Requirement(u)) return BuyResult.Locked;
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
            if (u.group == "garden_systems") S.slots[FreeSlot()] = u.id;
            CheckPurchaseAchievements(u.id);
            return BuyResult.Ok;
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
            var sh = new ShiftState
            {
                cargo = new float[OreCount],
                hold = new float[OreCount],
                lost = new float[OreCount],
            };
            float air = AirSeconds;
            if (S.ritualsToday.Contains("tea")) air += 10f;
            if (S.ritualsToday.Contains("leaf")) air *= 1.01f;
            sh.airMax = sh.air = air;
            sh.cookieAvailable = S.ritualsToday.Contains("cookie");
            Shift = sh;
            S.history.Add(new DayStat { day = S.day });
            if (S.activeRequest == null && S.offeredRequests.Count > 0) S.activeRequest = S.offeredRequests[0];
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
                    S.seenOres.Add(id);
                    Toast?.Invoke("NEW ORE!", Data.ores[ore].name);
                    if (S.seenOres.Count == Data.ores.Length) Unlock("mineralogist");
                }
            }
            return kept;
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
        }

        public void UpdateGroove(bool mining, float dt)
        {
            var sh = Shift;
            if (mining)
            {
                sh.grooveTimer += dt;
                sh.groove = Mathf.Lerp(1f, Data.grooveMax, Mathf.Clamp01(sh.grooveTimer / Data.grooveRampSeconds));
                if (sh.groove >= Data.grooveMax - 0.001f) Unlock("in_the_groove");
            }
            else
            {
                sh.grooveTimer = Mathf.Max(0, sh.grooveTimer - dt * 3f);
                sh.groove = Mathf.Lerp(1f, Data.grooveMax, Mathf.Clamp01(sh.grooveTimer / Data.grooveRampSeconds));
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
                    sh.air = 15f;
                    Toast?.Invoke("EMERGENCY PUFF", "+15 s - get back to the Teacup!");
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
        }

        /// <summary>Ends the shift: moves cargo to storage, sells rubble, pays requests, advances the day.</summary>
        public ShiftSummary EndShift()
        {
            var sh = Shift;
            var sum = new ShiftSummary { blackout = sh.blackout, dugByHand = sh.dugByHand, dugByAuto = sh.dugByAuto, autoCannon = sh.autoCannon, autoBuddies = sh.autoBuddies };
            for (int i = 0; i < OreCount; i++)
            {
                float c = sh.cargo[i];
                if (sh.blackout)
                {
                    float loss = c * Data.blackoutCargoLoss;
                    sum.cargoLostToBlackout += loss;
                    c -= loss;
                }
                S.oreStock[i] += c + sh.hold[i];
                sum.cargoUnits += c; sum.holdUnits += sh.hold[i]; sum.lostUnits += sh.lost[i];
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
            if (sh.blackout) { S.blackouts++; Unlock("nap_time"); }
            sum.finds.AddRange(sh.findsCollected);

            S.dugByHandTotal += sh.dugByHand;
            S.dugByAutoTotal += sh.dugByAuto;
            S.maxDepthEver = Mathf.Max(S.maxDepthEver, sh.maxDepth);
            float ore = 0; for (int i = 0; i < OreCount; i++) ore += sh.cargo[i] + sh.hold[i];
            S.emaDug = Mathf.Lerp(S.emaDug, sh.dugByHand + sh.dugByAuto, 0.4f);
            S.emaOreUnits = Mathf.Lerp(S.emaOreUnits, ore, 0.4f);
            S.emaDistance = Mathf.Lerp(S.emaDistance, Mathf.Max(60, sh.distance), 0.4f);

            var st = S.history[S.history.Count - 1];
            st.dugByHand = sh.dugByHand; st.dugByAuto = sh.dugByAuto; st.maxDepth = sh.maxDepth; st.blackout = sh.blackout;

            CheckProgressAchievements();
            Shift = null;
            AdvanceDay();
            st.moneyEnd = S.money; st.remaining = S.remainingVolume;
            return sum;
        }

        public float Destroyed01 => S.initialVolume <= 0 ? 0 : (float)(1.0 - S.remainingVolume / S.initialVolume);
        public int DaysLeft => Data.days + 1 - S.day;
        /// <summary>The Grumble cracks apart once 99% of it is gone (the last crumbs hide under the pads).</summary>
        public const float WinFraction = 0.99f;
        public bool Won => Destroyed01 >= WinFraction;

        void AdvanceDay()
        {
            if (Won) { S.won = true; Unlock("shattered"); }
            S.day++;
            S.ritualsToday.Clear();
            S.activeRequest = null;
            var rng = new System.Random(S.seed * 7919 + S.day * 104729);
            TickMarket(rng);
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

        public void DoRitual(string id)
        {
            if (S.ritualsToday.Contains(id)) return;
            S.ritualsToday.Add(id);
            if (id == "tea") Unlock("tea_time");
        }

        // ───────────────────────── requests ─────────────────────────
        public void OfferRequests()
        {
            S.offeredRequests.Clear();
            var rng = new System.Random(S.seed * 31 + S.day * 977);
            float power = Mathf.Max(30f, S.emaDug);
            float dayIncome = RecentDailyIncome();
            string[] kinds = { "dig", "ore", "depth", "distance", "rock" };
            string[] diffs = { "easy", "medium", "hard" };
            float[] mul = { 0.75f, 1.05f, 1.45f };
            float[] rewardMul = { 0.3f, 0.55f, 0.9f };
            var used = new HashSet<string>();
            for (int k = 0; k < 3; k++)
            {
                string kind;
                int guard = 0;
                do { kind = kinds[rng.Next(kinds.Length)]; guard++; }
                while ((used.Contains(kind) || (kind == "depth" && S.maxDepthEver > 70) || (kind == "rock" && S.day < 6)) && guard < 20);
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
                        var options = new List<int>();
                        for (int i = 0; i < OreCount; i++)
                        {
                            byte mat = MaterialOfOre(i);
                            if (VoxelMaterials.Get(mat).hardness <= ToolTier && (S.seenOres.Contains(Data.ores[i].id) || i < 3)) options.Add(i);
                        }
                        int ore = options[rng.Next(options.Count)];
                        r.target = Data.ores[ore].id;
                        float share = Mathf.Lerp(0.35f, 0.15f, ore / (float)OreCount);
                        r.amount = RoundNice(Mathf.Max(10, Mathf.Min(CargoCapacity, S.emaOreUnits) * share * m * 2f));
                        r.text = $"Bring back {r.amount:N0} {Data.ores[ore].name}";
                        break;
                    }
                    case "depth":
                        r.amount = Mathf.Round(Mathf.Max(8, S.maxDepthEver + 4 + 6 * k));
                        r.text = $"Reach {r.amount:0} m below the pad";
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
                r.reward = (long)RoundNice(Mathf.Max(60, dayIncome * rewardMul[k]));
                S.offeredRequests.Add(r);
            }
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
                    r.progress = i >= 0 ? sh.cargo[i] + sh.hold[i] : 0;
                    break;
                }
                case "depth": r.progress = sh.maxDepth; break;
                case "distance": r.progress = sh.distance; break;
                case "rock": r.progress = sh.dugByMaterial[VoxelMaterials.FromKey(r.target)]; break;
            }
            if (r.progress >= r.amount)
            {
                r.complete = true;
                Toast?.Invoke("REQUEST DONE!", $"+${r.reward:N0} when you get home");
            }
        }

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

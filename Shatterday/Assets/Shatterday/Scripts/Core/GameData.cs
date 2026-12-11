using System;
using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Core
{
    /// <summary>A difficulty. priceMul scales what Mossby pays; digMul scales how much rock each of Pip's hits takes
    /// (Tough's harder rock); airMul scales the suit's tanks (base air plus Bubble Tanks).</summary>
    [Serializable] public class DifficultyDef { public string id, name, desc; public float priceMul = 1, digMul = 1, airMul = 1; public bool deadline = true; }
    [Serializable] public class OreDef { public string id, name, desc; public float usual; public float demand; public int squishGroup; }
    [Serializable] public class RockDef { public string id, name; public float price; }
    [Serializable] public class ToolDef { public string id, name, kind, desc; public long price; public int tier; public float damage, radius, rate, reach; }
    [Serializable] public class UpgradeDef
    {
        public string id, group, name, desc, requires;
        public int maxLevel;
        public double basePrice, growth;
        public float perLevel;
        public long PriceForLevel(int currentLevel) => (long)Math.Round(basePrice * Math.Pow(growth, currentLevel));
    }
    [Serializable] public class CannonDef { public string id, name, pattern, desc; public long price; public float damage, radius, interval; }
    [Serializable] public class PopperDef { public string id, name, kind, desc; public long packPrice; public int packSize, stock; public float radius, length; }
    [Serializable] public class BuddyStats { public float damage, radius, rate, range, interval, seconds; public int tier; }
    [Serializable] public class BuddyDefs { public BuddyStats digger, prospector, boomer, puff; }
    [Serializable] public class SquishRow { public float[] mult; }
    [Serializable] public class RitualDef { public string id, name, desc, sfx; public float air, airPct, amount; }
    [Serializable] public class SiteDef { public string id, name; public float[] dir; public Vector3 Dir => new Vector3(dir[0], dir[1], dir[2]).normalized; }

    [Serializable]
    public class GameData
    {
        public int version;
        public int days;
        public long startMoney;
        public float baseAir, baseCargo, unitsPerM3, grooveMax, grooveRampSeconds, saturationDecayPerDay, blackoutCargoLoss;
        public DifficultyDef[] difficulties;
        public OreDef[] ores;
        public RockDef[] rocks;
        public ToolDef[] tools;
        public UpgradeDef[] upgrades;
        public long[] slots;
        public CannonDef[] cannons;
        public float cannonDuplicateMul;
        public PopperDef[] poppers;
        public BuddyDefs buddies;
        public SquishRow[] squisher;
        public RitualDef[] rituals;
        public SiteDef[] sites;

        [NonSerialized] Dictionary<string, UpgradeDef> _up;
        [NonSerialized] Dictionary<string, ToolDef> _tools;
        [NonSerialized] Dictionary<string, CannonDef> _cannons;
        [NonSerialized] Dictionary<string, PopperDef> _poppers;

        static GameData _instance;
        public static GameData Instance
        {
            get
            {
                if (_instance == null) _instance = Load();
                return _instance;
            }
        }

        public static GameData Load()
        {
            var ta = Resources.Load<TextAsset>("Data/gamedata");
            if (ta == null) throw new Exception("gamedata.json missing from Resources/Data");
            return FromJson(ta.text);
        }

        public static GameData FromJson(string json)
        {
            var d = JsonUtility.FromJson<GameData>(json);
            d.Index();
            return d;
        }

        void Index()
        {
            _up = new Dictionary<string, UpgradeDef>();
            foreach (var u in upgrades) _up[u.id] = u;
            _tools = new Dictionary<string, ToolDef>();
            foreach (var t in tools) _tools[t.id] = t;
            _cannons = new Dictionary<string, CannonDef>();
            foreach (var c in cannons) _cannons[c.id] = c;
            _poppers = new Dictionary<string, PopperDef>();
            foreach (var p in poppers) _poppers[p.id] = p;
        }

        public UpgradeDef Upgrade(string id) => _up.TryGetValue(id, out var u) ? u : null;
        public ToolDef Tool(string id) => _tools.TryGetValue(id, out var t) ? t : null;
        public CannonDef Cannon(string id) => _cannons.TryGetValue(id, out var c) ? c : null;
        public PopperDef Popper(string id) => _poppers.TryGetValue(id, out var p) ? p : null;
        public int ToolIndex(string id) => Array.FindIndex(tools, t => t.id == id);
        public int OreIndex(string id) => Array.FindIndex(ores, o => o.id == id);
        public DifficultyDef Difficulty(string id) => Array.Find(difficulties, d => d.id == id) ?? difficulties[1];
    }
}

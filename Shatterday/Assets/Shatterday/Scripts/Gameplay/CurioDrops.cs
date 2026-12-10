using System;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Gameplay
{
    public static class CurioDrops
    {
        public const float DropChancePerOreM3 = 0.0035f;
        public static event Action<CurioDef, bool> Collected; // curio, completed a set

        /// <summary>Rolls "From the Deep" style drops for ores removed in a dig.</summary>
        public static void Roll(GameSession s, DigResult r)
        {
            foreach (var c in Curios.All())
            {
                if (c.source == null || !c.source.StartsWith("ore:") || s.S.finds.Contains(c.id)) continue;
                int ore = s.Data.OreIndex(c.source.Substring(4));
                if (ore < 0) continue;
                float removed = r.removedByMaterial[s.MaterialOfOre(ore)];
                if (removed <= 0) continue;
                if (UnityEngine.Random.value < removed * DropChancePerOreM3) Collect(s, c);
            }
        }

        public static void Collect(GameSession s, CurioDef c)
        {
            if (s.S.finds.Contains(c.id)) return;
            s.S.finds.Add(c.id);
            s.Shift?.findsCollected.Add(c.id);
            s.Earn(c.cash);
            s.Unlock("first_find");
            int inSets = 0;
            foreach (var set in Curios.Sets) foreach (var i in set.items) if (s.S.finds.Contains(i.id)) inSets++;
            if (inSets >= 10) s.Unlock("ten_finds");
            if (inSets >= Curios.TotalInSets) s.Unlock("all_finds");
            var setDef = Curios.SetOf(c.id);
            bool completed = false;
            if (setDef != null)
            {
                completed = Array.TrueForAll(setDef.items, i => s.S.finds.Contains(i.id));
                if (completed) s.Unlock("first_set");
                if (completed && setDef.id == "grumble_diary") s.Unlock("diary");
            }
            Collected?.Invoke(c, completed);
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Core
{
    /// <summary>
    /// Closed-form estimates of how much rock one hit removes, matching VoxelWorld.DigSphere
    /// (centre-weighted falloff, sub-iso voxels vanish). Used by the hub cards and the balance bot.
    /// </summary>
    public static class DigMath
    {
        public const float DamageToDensity = 38f;
        const int Iso = 128;
        static readonly Dictionary<(int, int), float> _cache = new Dictionary<(int, int), float>();

        /// <summary>m³ removed by one hit centred on a flat, full-density surface.</summary>
        public static float VolumePerHit(float strength, float radius)
        {
            var key = (Mathf.RoundToInt(strength), Mathf.RoundToInt(radius * 20));
            if (_cache.TryGetValue(key, out var v)) return v;
            float sum = 0; int R = Mathf.CeilToInt(radius);
            for (int z = -R; z <= 0; z++)
            for (int y = -R; y <= R; y++)
            for (int x = -R; x <= R; x++)
            {
                float d2 = x * x + y * y + z * z;
                if (d2 > radius * radius) continue;
                float fall = 1f - Mathf.Sqrt(d2) / radius;
                int take = Mathf.Min(255, Mathf.Max(1, Mathf.RoundToInt(strength * (0.35f + 0.65f * fall))));
                if (255 - take < Iso) take = 255;
                sum += take / 255f;
            }
            _cache[key] = sum;
            return sum;
        }

        /// <summary>Base dig speed of a tool in m³/s on soft rock (no upgrades).</summary>
        public static float ToolRate(ToolDef t) =>
            VolumePerHit(t.damage * DamageToDensity, t.radius) * t.rate * (t.kind == "swarm" ? 3f : 1f);

        /// <summary>Dig speed with the player's current tool upgrades (with <paramref name="bump"/> one level
        /// higher, for a "what you'd get" preview on the upgrade card).</summary>
        public static float ToolRate(GameSession s, ToolDef t, string bump = null)
        {
            int L(string id) => s.Lv(id) + (id == bump ? 1 : 0);
            float dmg = t.damage * (1 + L("oomph") * s.Per("oomph")) * (1 + s.SetBonus("damage")) * s.Diff.digMul;
            float rate = t.rate * (1 + L("zip") * s.Per("zip"));
            float rad = t.radius * (1 + L("swoosh") * s.Per("swoosh"));
            return VolumePerHit(dmg * DamageToDensity, rad) * rate * (t.kind == "swarm" ? 3f : 1f);
        }

        public static int ShotsPerVolley(string pattern) => pattern switch
        {
            "burst" => 3, "shaft" => 8, "salvo" => 5, "carpet" => 4, _ => 1
        };

        /// <summary>Approximate m³ per minute for a cannon with the player's cannon upgrades.</summary>
        public static float CannonRate(GameSession s, CannonDef c)
        {
            float dmg = c.damage * DamageToDensity * (1f + s.Lv("cannon_power") * s.Per("cannon_power")) * (c.pattern == "gulp" ? 2f : 1f);
            float rad = c.radius * (1f + s.Lv("cannon_radius") * s.Per("cannon_radius"));
            float perSec = (1f + s.Lv("cannon_rate") * s.Per("cannon_rate")) / c.interval;
            return VolumePerHit(dmg, rad) * ShotsPerVolley(c.pattern) * perSec * 60f;
        }
    }
}

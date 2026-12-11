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

        /// <summary>Base dig speed of a tool in m³/s on soft rock (no upgrades), going full tilt (a spun-up saw).</summary>
        public static float ToolRate(ToolDef t) =>
            ShapeVolumePerHit(t.damage * DamageToDensity, t.radius, t.shape) * t.rate * t.SpinTop * (t.kind == "swarm" ? 3f : 1f);

        /// <summary>Dig speed with the player's current tool upgrades (with <paramref name="bump"/> one level
        /// higher, for a "what you'd get" preview on the upgrade card), going full tilt.</summary>
        public static float ToolRate(GameSession s, ToolDef t, string bump = null)
        {
            int L(string id) => s.Lv(id) + (id == bump ? 1 : 0);
            float dmg = t.damage * (1 + L("oomph") * s.Per("oomph")) * (1 + s.SetBonus("damage")) * s.Diff.digMul;
            float rate = t.rate * (1 + L("zip") * s.Per("zip")) * t.SpinTop;
            float rad = t.radius * (1 + L("swoosh") * s.Per("swoosh"));
            return ShapeVolumePerHit(dmg * DamageToDensity, rad, t.shape) * rate * (t.kind == "swarm" ? 3f : 1f);
        }

        // ───────────── tool shapes (pass 94) ─────────────
        // Each tier carves its own shape (MiningTool.DigShape), as spheres placed round the hit point. Offsets and radii
        // are in units of the tool's radius r, in a frame where the aim runs along -z into rock filling z <= 0.
        public const float CraterRing = 1.0f, CraterRingR = 0.5f;            // the hammer: six thumps round the middle one
        public const float BoreStep = 0.9f, BoreR = 0.75f; public const int BoreN = 3;   // the drill: three along the aim (metres apart)
        public const float SlotStep = 1.0f, SlotR = 0.8f;                     // the saw: three across the aim (metres apart)

        static readonly Dictionary<(int, int, string), float> _shapeCache = new Dictionary<(int, int, string), float>();
        static readonly Dictionary<Vector3Int, int> _grid = new Dictionary<Vector3Int, int>();
        static readonly Vector3[] Jitter =
        {
            new Vector3(0.11f, -0.27f, 0.02f), new Vector3(-0.38f, 0.19f, -0.09f), new Vector3(0.29f, 0.41f, 0.12f), new Vector3(-0.13f, -0.44f, -0.03f),
            new Vector3(0.47f, -0.06f, 0.07f), new Vector3(-0.21f, 0.33f, -0.12f), new Vector3(0.04f, 0.08f, 0.14f), new Vector3(-0.46f, -0.31f, 0.05f),
        };

        /// <summary>
        /// m³ one hit of a tool shape takes out of fresh, flat, full-density rock, averaged over eight off-grid hit points
        /// (real hits never land on a voxel centre, and a grid-centred sphere jumps a whole shell at some radii). Each
        /// sphere is carved in turn with VoxelWorld.DigSphere's falloff, so overlaps count the way they do in the game.
        /// </summary>
        public static float ShapeVolumePerHit(float strength, float radius, string shape)
        {
            if (string.IsNullOrEmpty(shape)) shape = "bite";
            var key = (Mathf.RoundToInt(strength * 4f), Mathf.RoundToInt(radius * 40f), shape);
            if (_shapeCache.TryGetValue(key, out var v)) return v;
            float sum = 0f;
            foreach (var j in Jitter)
            {
                _grid.Clear();
                var c = new Vector3(j.x, j.y, j.z - 0.15f);
                switch (shape)
                {
                    case "crater":
                        sum += Carve(c, radius, strength);
                        for (int k = 0; k < 6; k++)
                        {
                            float a = k * Mathf.PI / 3f;
                            sum += Carve(c + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (CraterRing * radius) + new Vector3(0, 0, 0.15f), radius * CraterRingR, strength);
                        }
                        break;
                    case "bore":
                        for (int k = 0; k < BoreN; k++) sum += Carve(c - new Vector3(0, 0, k * BoreStep), radius * BoreR, strength);
                        break;
                    case "slot":
                        for (int k = -1; k <= 1; k++) sum += Carve(c + new Vector3(k * SlotStep, 0, 0), radius * SlotR, strength);
                        break;
                    default:
                        sum += Carve(c, radius, strength);
                        break;
                }
            }
            v = sum / Jitter.Length;
            _shapeCache[key] = v;
            return v;
        }

        /// <summary>VoxelWorld.DigSphere on the scratch half-space (1 m voxels, digSpeed 1): the m³ it takes.</summary>
        static float Carve(Vector3 c, float r, float strength)
        {
            float removed = 0f;
            int x0 = Mathf.FloorToInt(c.x - r), x1 = Mathf.CeilToInt(c.x + r);
            int y0 = Mathf.FloorToInt(c.y - r), y1 = Mathf.CeilToInt(c.y + r);
            int z0 = Mathf.FloorToInt(c.z - r), z1 = Mathf.CeilToInt(c.z + r);
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = x - c.x, dy = y - c.y, dz = z - c.z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > r * r) continue;
                var p = new Vector3Int(x, y, z);
                if (!_grid.TryGetValue(p, out int d)) d = z <= 0 ? 255 : 0;
                if (d == 0) continue;
                float fall = 1f - Mathf.Sqrt(d2) / Mathf.Max(0.001f, r);
                int take = Mathf.Min(d, Mathf.Max(1, Mathf.RoundToInt(strength * (0.35f + 0.65f * fall))));
                if (d - take < Iso) take = d;
                _grid[p] = d - take;
                removed += take / 255f;
            }
            return removed;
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
